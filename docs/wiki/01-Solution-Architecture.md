# Solution architecture

## Projects

| Project | Type | Responsibility |
|---|---|---|
| `OptimaFY.Core` | class library | Domain model, persistence primitives, messaging, security, web pipeline, workflows |
| `OptimaFY.CaseEngine` | web host | Case aggregate, state machine, spoke projection, assignment |
| `OptimaFY.SpokeEngine` | web host | Education / employment / certification checks (hub-and-spoke) |
| `OptimaFY.InsuffEngine` | web host | Insufficient-information loop: attempts, follow-ups, escalation |
| `OptimaFY.CaseSlaEngine` | web host | SLA clocks per case and per stage, breach sweep |
| `OptimaFY.NotificationEngine` | web host | Notification persistence and dispatch with retry |
| `OptimaFY.IntegrationEngine` | web host | CSG handover, OptimaWH push, inbound webhook |
| `OptimaFY.IdentityEngine` | web host | Agent/applicant roster, token issuance, assignment lookup |
| `OptimaFY.Gateway` | web host | YARP reverse proxy and route introspection |
| `OptimaFY.Tests` | xUnit | Unit and integration tests for Core, CaseEngine and Workflow |

## Layering inside a service

```mermaid
flowchart LR
    EP[Endpoints<br/>minimal APIs] --> APP[Application<br/>services]
    APP --> DOM[Domain<br/>aggregates + state machine]
    APP --> DB[(DbContext)]
    APP --> BUS[IEventBus / outbox]
    CON[Consumers<br/>KafkaConsumerBase] --> APP
    DB --> OUT[OutboxDispatcher<br/>hosted service]
    OUT --> BUS
```

Rules:

- **Endpoints** translate HTTP to calls on an application service and map `Result<T>` to
  `ApiResponse<T>`. No business logic, no `DbContext` usage.
- **Application services** own the unit of work: load the aggregate, call a domain method, append
  outbox rows, `SaveChanges` once.
- **Domain** contains the invariants (transitions, aggregation, retry caps) and has no I/O.
- **Consumers** are thin adapters that call the same application service the API calls, so a given
  business rule exists exactly once.

## What `OptimaFY.Core` owns

```mermaid
flowchart TB
    subgraph Core
        C1[Common<br/>Result / Error / ErrorCodes]
        C2[Domain<br/>CaseFile, Insufficiency, SpokeCheck]
        C3[StateMachine<br/>transitions + aggregation]
        C4[Persistence<br/>ServiceDbContext, outbox, inbox]
        C5[Messaging<br/>Kafka + in-memory bus]
        C6[Security<br/>roles, policies, current user]
        C7[Web<br/>pipeline, ApiResponse, Swagger]
        C8[Workflows<br/>Elsa or no-op]
        C9[Time<br/>clock, working days]
    end
```

Everything in Core is registered by two calls:

```csharp
builder.Services.AddOptimaFyCore(builder.Configuration);           // cross-cutting
builder.Services.AddOptimaFyDatabase<CaseDbContext>(builder.Configuration, "CaseEngine");
```

`AddOptimaFyDatabase` wires the context, the health check, the schema bootstrap and the
per-service `OutboxDispatcher<TContext>`; publishing the outbox is therefore never a separate
deployment step.

## Request flow

```mermaid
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
```

The HTTP response never waits for the broker: publication is a background concern with its own
retry loop. The reverse holds for consumers — an event is only acknowledged after the inbox row,
the domain change and the outbox rows are committed together.

## Why microservices here

The BRD describes four independent responsibility areas that change at different speeds: the case
lifecycle, three external checks, the interaction with CSG, and notifications. Splitting them
means:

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
