# Solution architecture

## Projects

| Project | Type | Responsibility |
|---|---|---|
| `OptimaFY.Core` | class library | Domain model, persistence primitives, messaging, security, web pipeline, workflows |
| `OptimaFY.CaseEngine` | web host | Case aggregate, state machine, spoke projection, assignment |
| `OptimaFY.SpokeEngine` | web host | Education / employment / certification checks (hub-and-spoke) |
| `OptimaFY.InsuffEngine` | web host | Insufficient-information loop: per-customer response window, live clock, seven follow-up attempts (email/SMS/WhatsApp delegated to NotificationEngine, calls made by IMT agents), evidence, QA handover |
| `OptimaFY.CaseSlaEngine` | web host | SLA clocks per case and per stage, breach sweep |
| `OptimaFY.NotificationEngine` | web host | Template-driven notifications: resolve the type, render, persist, dispatch, retry |
| `OptimaFY.OptimumCore` | web host | User directory (users, roles, permissions, org hierarchy), client and agreement configuration, check catalogue, token issuance, assignment lookup |
| `OptimaFY.Gateway` | web host | YARP reverse proxy and route introspection |
| `OptimaFY.Tests` | xUnit | Unit and integration tests for Core, CaseEngine and Workflow |

## Layering inside a service

::: mermaid
graph LR
    EP[Endpoints / minimal APIs] --> APP[Application / services]
    APP --> DOM[Domain / aggregates + state machine]
    APP --> DB[(DbContext)]
    APP --> BUS[IEventBus / outbox]
    CON[Consumers / KafkaConsumerBase] --> APP
    DB --> OUT[OutboxDispatcher / hosted service]
    OUT --> BUS
:::

Rules:

- **Endpoints** translate HTTP to calls on an application service and map `Result<T>` to
  `ApiResponse<T>`. No business logic, no `DbContext` usage.
- **Application services** own the unit of work: load the aggregate, call a domain method, append
  outbox rows, `SaveChanges` once.
- **Domain** contains the invariants (transitions, aggregation, retry caps) and has no I/O.
- **Consumers** are thin adapters that call the same application service the API calls, so a given
  business rule exists exactly once.

## What `OptimaFY.Core` owns

::: mermaid
graph TB
    subgraph Core
        C1[Common / Result / Error / ErrorCodes]
        C2[Domain / CaseFile, Insufficiency, SpokeCheck]
        C3[StateMachine / transitions + aggregation]
        C4[Persistence / ServiceDbContext, outbox, inbox]
        C5[Messaging / Kafka + in-memory bus]
        C6[Security / roles, policies, current user]
        C7[Web / pipeline, ApiResponse, Swagger]
        C8[Workflows / Elsa or no-op]
        C9[Time / clock, working days]
    end
:::

Everything in Core is registered by two calls:

```csharp
builder.Services.AddOptimaFyCore(builder.Configuration);           // cross-cutting
builder.Services.AddOptimaFyDatabase<CaseDbContext>(builder.Configuration, "CaseEngine");
```

`AddOptimaFyDatabase` wires the context, the health check, the schema bootstrap and the
per-service `OutboxDispatcher<TContext>`; publishing the outbox is therefore never a separate
deployment step.

## The insufficiency loop

The follow-up plan (BRD §6) is the one flow where a domain decision ends up in another module:

::: mermaid
graph LR
    SW[InsufficiencySweeper] --> APP[InsufficiencyService]
    APP --> DOM[Insufficiency aggregate]
    APP -->|notification.requested| OB[(Outbox)]
    OB --> NE[NotificationEngine]
    NE -->|notification.sent / failed| CONS[NotificationEventsConsumer]
    CONS --> APP
    AGENT[IMT agent] -->|call-attempts + evidence| APP
    APP --> FS[(Evidence store)]
:::

InsuffEngine owns *when* a follow-up happens and *what* was recorded; the communication module owns
the wording, the template and the transport. A planned email/SMS/WhatsApp attempt is written to the
outbox in the same transaction that records the plan, and the outcome arrives back as
`notification.sent` / `notification.failed`. Telephone calls have no transport — an IMT agent records
them with evidence through the API. The behaviour is documented in
[Case lifecycle](03-Case-Lifecycle#the-follow-up-log) and
[Messaging](05-Messaging-and-Outbox).

## Request flow

::: mermaid
sequenceDiagram
    autonumber
    participant C as Client
    participant G as Gateway
    participant A as Endpoint
    participant S as Application service
    participant D as DbContext
    participant O as OutboxDispatcher
    participant K as Kafka

    C->>G: POST /api/cases
    G->>A: forwarded (path preserved)
    A->>S: SubmitAsync(request)
    S->>S: aggregate + domain validation
    S->>D: case row + outbox rows
    D-->>S: one transaction
    S-->>A: Result<CaseResponse>
    A-->>C: 201 + ApiResponse
    O->>D: poll unpublished outbox rows
    O->>K: publish fy.case.events
    O->>D: mark published
:::

The HTTP response never waits for the broker: publication is a background concern with its own
retry loop. The reverse holds for consumers — an event is only acknowledged after the inbox row,
the domain change and the outbox rows are committed together.

The target version of this path — four stages, three phases, and the asynchronous preparation that
sits between the operational commit and the client read — is drawn in
[Target architecture › the request path in four stages](12-Target-Architecture-and-Gap-Analysis#the-request-path-in-four-stages).
The sequence above is stages 1–2 of that picture: route, dispatch, commit, publish.

## Why microservices here

The BRD describes four independent responsibility areas that change at different speeds: the case
lifecycle, the three external checks, the SLA clocks, and notifications. Splitting them means:

- a failing spoke or notification provider cannot block case transitions,
- each service scales on its own signal (spoke checks are chatty, case transitions are not),
- the SLA and escalation rules can be redeployed without touching the case aggregate,
- the audit trail stays a single Kafka log instead of a shared database table.

`OptimaFY.Core` keeps the cost of the split low: the domain model, state machine and messaging
patterns are shared code, not copied code.

## Repository layout

```
Backend/
├── Directory.Build.props          # shared TFM, nullable, analyzers
├── Directory.Packages.props       # central package versions
├── OptimaFY.slnx                  # solution (new .slnx format)
├── docker-compose.yml             # SQL Server 14334 + Kafka 29092
├── docs/wiki/                     # this wiki (source of truth)
├── scripts/                       # dev helpers (dev-up.sh, smoke tests)
├── src/                           # the seven hosts + Core
└── tests/OptimaFY.Tests/          # xUnit suite
```

## Target state

This page describes the system **as built**. The approved target architecture adds four units to it —
gRPC contracts, a reporting engine, a package engine and **`OptimaQB`** (`OptimaFY.QueryBroker`, the
integration engine) — plus the production concerns the current code does not carry yet (migrations,
OTel, rate limiting, DR) and one topology change: **one shared `OptimaFY` database, which is also the
ODS**. An operational-data-store host and a separate *internal* read-store database were dropped from
the plan once that decision was made, because both would duplicate data the platform already owns. The
one store that stays separate is the **client-serving** `OptimaCacheDB`: external query volume is a
different failure mode from operational load, so `OptimaQB` projects case-stage events into it and
OptimaPI reads only that — never the ODS. The outbound edge to `OptimaWH` belongs to `OptimaQB` too:
prepared payload, resolved endpoint, signed HTTP/HTTPS webhook, delivery ledger, retries — and
`OptimaWH` holds no Kafka client, no ODS access and no database login (ADR-011).

[Target architecture and gap analysis](12-Target-Architecture-and-Gap-Analysis) is the companion page:
the target diagram, the compliance status of each architecture decision, the debt register (T1–T24),
the proposed project layout, the technology recommendations and the phased roadmap (R1–R14). Read it
before adding a new host or a new topic — the ownership table there decides which service may write
what.
