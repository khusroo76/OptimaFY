# Messaging and outbox

## Two transports, one interface

`IEventBus` is the only abstraction the services use. Which implementation backs it is a
configuration decision made once in `AddOptimaFyCore`:

| Setting | Bus |
|---|---|
| `Kafka:Enabled=false` **or** `Messaging:UseInMemory=true` | `InMemoryEventBus` (process-local) |
| `Kafka:Enabled=true` **and** `Messaging:UseInMemory=false` | `KafkaEventBus` |

The in-process bus exists so tests and single-service debugging need no broker. It cannot cross a
process boundary, so when it is selected the host logs a warning at startup
(`InMemoryBusNotice`) — an event for another service is dropped, not queued.

## Topics

| Topic | Producer | Consumers |
|---|---|---|
| `fy.case.events` | CaseEngine | SpokeEngine, InsuffEngine, CaseSlaEngine, NotificationEngine |
| `fy.spoke.commands` | CaseEngine | SpokeEngine |
| `fy.spoke.events` | SpokeEngine | CaseEngine |
| `fy.insuff.events` | InsuffEngine | CaseEngine, NotificationEngine |
| `fy.sla.events` | CaseSlaEngine | NotificationEngine |
| `fy.notification.commands` | CaseEngine, SpokeEngine, InsuffEngine, anyone | NotificationEngine |
| `fy.notification.events` | NotificationEngine | InsuffEngine (follow-up outcomes), audit / reporting |
| `fy.integration.events` | none today — reserved for the client-facing egress (R14, `OptimaQB`) | — |
| `fy.identity.events` | OptimumCore | CaseEngine (agent caseload projection) |

Every topic has a dead-letter twin, `Topics.Dlq(topic)` → `<topic>.dlq`. Consumer groups are declared
per service (`ConsumerGroups.Case`, `.Spoke`, …), so adding a consumer never rebalances an existing
one onto a new offset.

## Event types

`EventTypes` holds the names as constants (`"case.submitted"`, `"insuff.raised"`, `"sla.breached"`, …).
**Never rename a published event type** — add a versioned name instead, because consumers may be one
deployment behind. Anything carried on the wire is a stable contract in `EventEnvelope`:

```json
{ "messageId": "…", "eventType": "case.activated", "occurredAt": "2026-03-02T09:00:00Z",
  "correlationId": "…", "causationId": "…", "topic": "fy.case.events", "payload": { } }
```

### `fy.insuff.events`

| Event type | When | Payload highlights |
|---|---|---|
| `insuff.raised` | A gap was raised (idempotent per case) | case, insufficiency, customer, type, band, clock state |
| `insuff.status-changed` | Any status change (nine statuses, including `HandedToQa`) | status, band, clock state, elapsed/remaining working days |
| `insuff.attempt-scheduled` | The next contact attempt was queued | attempt number, channel, due date, attempts remaining |
| `insuff.attempt-due` | The sweeper saw a due attempt (once per attempt) | attempt number, channel, due date, remaining working days |
| `insuff.attempt-recorded` | An agent recorded the outcome (or the provider did) | attempt number, channel, outcome, attempts remaining |
| `insuff.sla-band-changed` | The traffic-light band moved | previous/current band, remaining time |
| `insuff.window-expired` | The response window elapsed → QA | window end, elapsed working days |
| `insuff.handed-to-qa` | The window elapsed: the insufficiency is `HandedToQa` (BRD §6.5) | status, window end, attempts made |
| `insuff.resolved`, `insuff.returned`, `insuff.fulfilment-unsuccessful` | Terminal outcomes | status, resolved at |

`insuff.attempt-due` is published once per attempt (`LastNotifiedAttemptNumber` on the aggregate), so
a five-minute sweep cannot flood NotificationEngine with reminders.

```json
{ "caseId": "…", "insufficiencyId": "…", "customerId": "acme", "type": 1, "status": 2,
  "band": 1, "clockState": 1, "elapsedWorkingDays": 10.5, "remainingWorkingDays": 10.5,
  "attemptCount": 2, "nextAttemptDueAt": "2026-03-12T08:00:00Z",
  "windowEndsAt": "2026-04-01T08:00:00Z", "reason": "Bank statement missing" }
```

### `notification.requested`

The only command NotificationEngine consumes. A producer names the notification **type** and supplies
the facts; the wording lives in the template store, so changing an email never means redeploying a
producer:

```json
{ "caseId": "…", "recipientId": "applicant-42", "recipient": "katherine@example.com",
  "channel": 1, "templateKey": "case.submitted", "locale": "en",
  "data": { "referenceNumber": "FY-260302-0001", "applicantName": "Katherine Johnson" } }
```

The engine answers on `fy.notification.events` with `notification.sent` or `notification.failed`, and
`payload.templateId` says which wording produced the text (see
[API Reference](04-API-Reference) for the resolution rules).

**CaseEngine is the second producer.** The intake writes one `notification.requested` in the same outbox
transaction as the case it creates: `templateKey: case.intake-received` (email, with `{{referenceNumber}}`,
`{{applicantName}}`, `{{checks}}`, `{{packageCode}}`, `{{quoteTotal}}` and `{{currency}}`), plus a `case.intake-received`
SMS template. `case.intake-rejected` ships for the refusal path (the portal shows the refusal synchronously,
so the engine does not enqueue it). Both are seeded with the other templates and are editable through
`/api/notification-templates` like any other: the *key* is the contract, the wording is not.

### Follow-up notifications (InsuffEngine ⇄ NotificationEngine)

InsuffEngine is a producer on `fy.notification.commands` and a consumer of `fy.notification.events`
(consumer group `fy-insuff-notifications`). The two directions are deliberately asymmetrical:

| Direction | Event | What it carries |
|---|---|---|
| InsuffEngine → NotificationEngine | `notification.requested` | `case.insufficiency-raised` (email **and** SMS), `insufficiency.attempt-N` (one per planned attempt), `case.corrections-rejected`, `insuff.window-expired` |
| NotificationEngine → InsuffEngine | `notification.sent` / `notification.failed` | the outcome of an `insufficiency.attempt-N` message |

`Channel` uses the notification values — `1` email, `2` SMS, `3` in-app, `4` WhatsApp — so a plan step of
WhatsApp is a `channel: 4` request with a `insufficiency.attempt-7` template key. The attempt number is
recovered from the template key by the consumer, which is why **the `insufficiency.attempt-N` naming is
a contract**: renaming it silently stops the follow-up log from being closed.

The command is written into the outbox in the same transaction as the attempt, so there is no window in
which an attempt exists but was never handed to the communication module. Only a final outcome settles
it: a first `notification.failed` (status `Failed`) is the module's own retry and is ignored by
InsuffEngine, while an abandoned message closes the attempt as `DeliveryFailed` and schedules the next
one. Duplicate delivery is harmless — the log row is keyed by attempt number and provider message id.

## The outbox

A domain method never publishes directly. It appends an outbox row in the same aggregate change, and
`OutboxDispatcher<TContext>` publishes afterwards.

::: mermaid
sequenceDiagram
    autonumber
    participant S as Application service
    participant D as DbContext
    participant O as OutboxDispatcher
    participant K as Kafka

    S->>D: domain change + outbox rows
    S->>D: SaveChanges (one transaction)
    O->>D: unpublished rows (batch, SKIP LOCKED style claim)
    O->>K: publish
    alt published
        O->>D: mark published, attempt = 1
    else broker unavailable
        O->>D: attempt + 1, retry after PollInterval
    end
:::

| Setting (`Outbox`) | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | Disable for pure read-only hosts |
| `BatchSize` | `100` | Rows claimed per poll |
| `PollInterval` | `00:00:05` | Idle delay between polls |
| `MaxAttempts` | `10` | After this the row is parked as failed and logged at error level |

The dispatcher is generic over the context (`OutboxDispatcher<CaseDbContext>`) and is registered by
`AddOptimaFyDatabase<TContext>`, so each service drains **its own** outbox. There is no central
publisher process and no shared database.

## The inbox

Consumers apply effects exactly once:

```csharp
// KafkaConsumerBase<TContext> — one SaveChanges for all three
db.Inbox.Add(MessageId, EventType);      // unique index on MessageId
domain.Mutate(envelope);                  // aggregate change
db.Outbox.AddRange(newRows);              // follow-up events
await db.SaveChangesAsync(ct);
```

A duplicate delivery hits the unique index on the inbox row and the whole unit of work becomes a
no-op, which is why the same event can be redelivered after a crash without double-counting.

## Delivery semantics in one sentence

At-least-once transport plus a transactional inbox/outbox equals **effectively once** business
effects, with idempotency enforced by database constraints rather than caller discipline.

## Choosing HTTP instead

Some rules need an immediate answer, so those calls are synchronous with the internal API key:

| Caller | Callee | Why not Kafka |
|---|---|---|
| CaseEngine auto-assignment | `GET /api/agents/next?role=` | The case needs an owner before the response |
| Workflow activities | CaseEngine, InsuffEngine, NotificationEngine | A workflow branch depends on the result |
| Spoke reporting a terminal result | `POST /internal/cases/{id}/checks/{checkCode}/result` | The aggregation must be visible immediately |

Synchronous internal calls never retry on 4xx: a rejected transition or a missing case is a
programming error to be logged, not a transient fault.
