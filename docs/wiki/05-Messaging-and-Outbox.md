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
| `fy.notification.commands` | CaseEngine, anyone | NotificationEngine |
| `fy.notification.events` | NotificationEngine | audit / reporting |
| `fy.integration.commands` | CaseEngine | IntegrationEngine |
| `fy.integration.events` | IntegrationEngine | CaseEngine, NotificationEngine |
| `fy.identity.events` | IdentityEngine | CaseEngine (agent caseload projection) |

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
| Spoke reporting a terminal result | `POST /internal/cases/{id}/spokes/{spoke}/result` | The aggregation must be visible immediately |

Synchronous internal calls never retry on 4xx: a rejected transition or a missing case is a
programming error to be logged, not a transient fault.
