# Solution architecture

This page describes the system **as built in this repository**: seven ASP.NET Core hosts on one shared
class library, one SQL Server, one Kafka broker, nine topics — and the four places where the runtime
graph and the approved target differ. Every box, port, topic name, database name and consumer in the
diagrams below was read out of the source (`src/*/Program.cs`, `appsettings.json`,
`Endpoints/*.cs`, `Messaging/*Consumer.cs`, `*DbContext.cs`), not from intent.

The **target** picture — gRPC contracts, `OptimaQB`, `OptimaCacheDB`, the reporting engine, one shared
`OptimaFY` database as the ODS — lives in
[Target architecture and gap analysis](12-Target-Architecture-and-Gap-Analysis). Read that page before
adding a host or a topic; the ownership table there decides which service may write what.

## System context

Who calls the platform, and what the platform calls back.

::: mermaid
graph TB
    subgraph outside["Outside this repository"]
        PORTAL["IMS portal and agent workspace<br/>React SPAs"]
        IMS["IMS upstream case feed"]
    end

    subgraph platform["OptimaFY backend"]
        GW["OptimaFY.Gateway<br/>YARP, :5080"]
        SVC["Six owning services<br/>:5081 to :5087"]
    end

    SQL[("SQL Server 2022<br/>:14334 - six databases")]
    KAFKA[("Kafka 3.9.1 KRaft<br/>:29092 - nine topics")]

    PORTAL -->|"HTTPS + Bearer JWT"| GW
    IMS -->|"HTTP/JSON"| GW
    GW -->|"path prefix routing"| SVC
    SVC --> SQL
    SVC <-->|"outbox out / consumers in"| KAFKA
    SVC -.->|"Issuer optima-fy-identity<br/>Audience optima-fy"| SVC
:::

Nothing outside the gateway is reachable from a browser: the six services listen on loopback ports and
trust the `Jwt` section, which every host reads from its own `appsettings.json`. The dotted edge is the
token contract — OptimumCore mints it, all seven hosts validate it with the same signing key, issuer and
audience. There is no external identity provider wired up: `Jwt:Authority` is empty string, so the
signing key in configuration *is* the trust anchor.

## Containers — what runs, where, and on which port

::: mermaid
graph LR
    subgraph edge["Edge"]
        GW["Gateway<br/>:5080"]
    end

    subgraph caseflow["Case flow"]
        CE["CaseEngine<br/>:5081"]
        SE["SpokeEngine<br/>:5082"]
        IE["InsuffEngine<br/>:5083"]
        SLA["CaseSlaEngine<br/>:5084"]
    end

    subgraph comms["Communication and identity"]
        NE["NotificationEngine<br/>:5085"]
        OC["OptimumCore<br/>:5087"]
    end

    GW -->|"/api/cases, /api/applicant"| CE
    GW -->|"/api/checks (alias /api/spokes)"| SE
    GW -->|"/api/insufficiencies"| IE
    GW -->|"/api/sla"| SLA
    GW -->|"/api/notifications"| NE
    GW -->|"/api/auth, /api/agents, /api/core"| OC

    CE -->|"GET /api/agents/next<br/>internal key"| OC
    CE -->|"spoke.commands"| SE
    SE -->|"spoke.events"| CE
    CE -->|"case.events"| IE
    IE -->|"notification.commands"| NE
    NE -->|"notification.events"| IE
    CE -->|"case.events"| SLA
    CE -->|"case.events"| OC
:::

Two things are easy to misread in that picture. First, `CaseEngine → OptimumCore` is the **only
synchronous service-to-service call** in the codebase: a typed `HttpClient` (`AgentDirectoryClient`,
10-second timeout) asking `GET /api/agents/next` who should own a new case. Everything else crosses
over Kafka. Second, `InsuffEngine` both publishes to and consumes from the notification module — it owns
*when* a follow-up happens, NotificationEngine owns *how* it is worded and sent.

## Host reference

| Host | Port | Routes owned | Database | Consumes | Produces |
|---|---|---|---|---|---|
| `OptimaFY.Gateway` | 5080 | `/gateway/routes` | — | — | — |
| `OptimaFY.CaseEngine` | 5081 | `/api/cases` (including `POST /api/cases/intake`), `/internal/cases/{caseId}/checks/{checkCode}/result` (+ the legacy `/spokes/{spoke}` alias) | `OptimaFY_CaseEngine`, `OptimaWF_DB` | `fy.spoke.events` | `fy.case.events`, `fy.spoke.commands`, `fy.notification.commands` |
| `OptimaFY.SpokeEngine` | 5082 | `/api/checks` (deprecated alias `/api/spokes`, legacy `/{spoke}` routes) | `OptimaFY_SpokeEngine` | `fy.spoke.commands` | `fy.spoke.events` |
| `OptimaFY.InsuffEngine` | 5083 | `/api/insufficiencies`, `/api/insufficiency-sla-profiles` | `OptimaFY_InsuffEngine` | `fy.case.events`, `fy.notification.events` | `fy.insuff.events`, `fy.notification.commands` |
| `OptimaFY.CaseSlaEngine` | 5084 | `/api/sla` | `OptimaFY_CaseSlaEngine` | `fy.case.events` | `fy.sla.events` |
| `OptimaFY.NotificationEngine` | 5085 | `/api/notifications`, `/api/notification-templates` | `OptimaFY_NotificationEngine` | `fy.notification.commands` | `fy.notification.events` |
| `OptimaFY.OptimumCore` | 5087 | `/api/auth`, `/api/agents`, `/api/core/{users,roles,permissions,org-units,audit}`, `/api/v1/core/{auth,users,roles,permissions,audit}` | `OptimaFY_OptimumCore` | `fy.case.events` | `fy.identity.events` |

Gateway is the only host with no database and no consumer. It authenticates and forwards; it owns no
domain state, so it can be restarted without losing anything. Its twelve route entries live in
`src/OptimaFY.Gateway/appsettings.json` → `ReverseProxy.Routes` — `cases`, `applicant`, `case-checks`,
`case-spokes`, `case-insufficiencies`, `insufficiency-sla-profiles`, `case-sla`, `notifications`, `auth`,
`agents`, `core`, `v1` — and each one names a cluster whose destination address is in the same file.
`/api/checks` is the canonical check prefix and `/api/spokes` the deprecated alias (`case-spokes`); both
forward to `spoke-engine`. One prefix a service *does* serve is absent from that table, so it is reachable
service-direct only: `/api/notification-templates` (5085); `/internal/**` is likewise unrouted.
`v1` carries the whole signed-in surface the SPA uses —
`/api/v1/core/auth` (sign-in, the second step, the password policy), `/api/v1/core/users`,
`/api/v1/core/roles`, `/api/v1/core/permissions` and `/api/v1/core/audit` — and forwards to the same
cluster as `/api/core`, so a screen can move to the v1 envelope without a second host.


Background work inside the hosts — these are `IHostedService`s, not separate processes:

| Host | Hosted services |
|---|---|
| every host with a database | `DatabaseInitializer<TContext>`, `OutboxDispatcher<TContext>` (from `AddOptimaFyDatabase`) |
| every host with Kafka disabled | `InMemoryBusNotice` (logs the fallback once, so nobody debugs a "silent" broker) |
| `CaseEngine` | Elsa workflow runner, when `Workflows:Enabled` |
| `InsuffEngine` | `InsufficiencySweeper` — moves due follow-ups and expired windows forward |
| `CaseSlaEngine` | `SlaSweeper` — evaluates clocks and raises `sla.breached` |
| `NotificationEngine` | `NotificationTemplateSeeder` — seeds the template set on first start |
| `OptimumCore` | `AccessBootstrap` — seeds permissions, the `admin`/`internal` roles and the first administrator |

## Data ownership — one database per host today

Each host owns one database on the same SQL Server instance (`localhost,14334`), and no host opens
another host's database. Cross-service data moves over HTTP or Kafka, never by join.

| Database | Owned by | Tables |
|---|---|---|
| `OptimaFY_OptimumCore` | OptimumCore | `Agents`, `Applicants`, `Roles`, `Permissions`, `RolePermissions`, `UserRoles`, `OrgUnits`, `CaseloadEntries`, `AuditEntries` |
| `OptimaFY_CaseEngine` | CaseEngine | `Cases`, `WorkflowBindings` |
| `OptimaFY_SpokeEngine` | SpokeEngine | `Checks` |
| `OptimaFY_InsuffEngine` | InsuffEngine | `Insufficiencies`, `SlaProfiles`, `FollowUpEvidence`, `AuditTrail` |
| `OptimaFY_CaseSlaEngine` | CaseSlaEngine | `Timers` |
| `OptimaFY_NotificationEngine` | NotificationEngine | `Messages`, `Templates` |
| `OptimaWF_DB` | CaseEngine (Elsa) | the `Elsa` schema, only when `Workflows:Enabled` |
| every database above | the same host | `OutboxMessages`, `InboxMessages` — added by `ServiceDbContext` |

Two schema-management styles already coexist: five hosts bootstrap with `Database:EnsureCreated=true`,
while **OptimumCore migrates** (`EnsureCreated=false`, `Migrate=true`, `Migrations/` folder) because its
roles, permissions and org tree carry real data across releases. That asymmetry is deliberate and is the
reason OptimumCore is the one host whose schema survives a drop-and-recreate cycle.

The approved target collapses all six into one shared `OptimaFY` database that also serves as the ODS,
with per-host logins scoped to their own tables. The code has not moved yet —
[§B4](12-Target-Architecture-and-Gap-Analysis#b4-database-organisation) sequences that change.

## Event topology — nine topics, four of them write-only

::: mermaid
graph LR
    CE["CaseEngine"]
    SLA["CaseSlaEngine"]
    IE["InsuffEngine"]
    OC["OptimumCore"]
    SE["SpokeEngine"]
    NE["NotificationEngine"]
    QB["OptimaQB - target only"]
    VOID["published, nobody subscribes"]

    CE -->|"fy.case.events"| SLA
    CE -->|"fy.case.events"| IE
    CE -->|"fy.case.events"| OC
    CE -->|"fy.spoke.commands"| SE
    SE -->|"fy.spoke.events"| CE
    IE -->|"fy.notification.commands"| NE
    NE -->|"fy.notification.events"| IE
    IE -->|"fy.insuff.events"| VOID
    SLA -->|"fy.sla.events"| VOID
    OC -->|"fy.identity.events"| VOID
    QB -.->|"fy.integration.events"| VOID
:::

| Topic | Producer | Consumer group | Subscribers |
|---|---|---|---|
| `fy.case.events` | CaseEngine | `fy-sla`, `fy-insuff`, `fy-core` | CaseSlaEngine, InsuffEngine, OptimumCore |
| `fy.spoke.commands` | CaseEngine | `fy-spoke` | SpokeEngine |
| `fy.spoke.events` | SpokeEngine | `fy-case` | CaseEngine |
| `fy.notification.commands` | InsuffEngine | `fy-notification` | NotificationEngine |
| `fy.notification.events` | NotificationEngine | `fy-insuff-notifications` | InsuffEngine |
| `fy.insuff.events` | InsuffEngine | — | **none in code** |
| `fy.sla.events` | CaseSlaEngine | — | **none in code** |
| `fy.identity.events` | OptimumCore | — | **none in code** |
| `fy.integration.events` | — | — | reserved for `OptimaQB` |

Four topics are published into the void: `fy.insuff.events`, `fy.sla.events`, `fy.identity.events` and
`fy.integration.events`. That is not a defect to fix by wiring a consumer — it is the audit and
integration surface. The insuff and SLA feeds carry the full state history for reporting and for
`OptimaQB` to project later; the identity feed carries `identity.agent-upserted` /
`identity.agent-deactivated` so that a future projection can exist at all. Today the practical
consequence is concrete: **registering a user in OptimumCore changes nothing anywhere else**, and a SLA
breach does not notify anyone — the breach is a row plus an event, not an email.

Each topic also has a `<topic>.dlq` sibling; `KafkaConsumerBase` writes the failed envelope there after
the retry budget is spent. Topic names, consumer groups and the `.dlq` suffix all live in one file,
`src/OptimaFY.Core/Messaging/EventTypes.cs` — the single place to look when a topic question comes up,
and the file whose constants must never be renamed (add a version instead).

Delivery guarantees, the inbox/outbox mechanics and the at-least-once → effectively-once story are in
[Messaging and outbox](05-Messaging-and-Outbox).

## Layering inside a service

Every host is cut the same way, which is what makes seven services cost roughly one service to maintain.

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

The folder names are literal: `Endpoints/`, `Application/`, `Domain/`, `Persistence/`, `Messaging/`,
`Clients/`, `Channels/`, `Rendering/`, `Templates/`. A service that needs a folder outside that list is
usually a sign the responsibility belongs elsewhere.

## What `OptimaFY.Core` owns

`OptimaFY.Core` is a **class library** (`Microsoft.NET.Sdk`), not a host: no `Program.cs`, no
`appsettings.json`, no `Endpoints/`. Each of the seven hosts references it and nothing else — there is no
service-to-service project reference anywhere in the solution, which is what keeps the services
independently deployable.

::: mermaid
graph TB
    subgraph Core
        C0[Common / Result / Error / ErrorCodes]
        C1[Domain / CaseFile, Insufficiency, SpokeCheck]
        C2[StateMachine / transitions + aggregation]
        C3[Persistence / ServiceDbContext, outbox, inbox, DbInitializer]
        C4[Messaging / EventTypes, Topics, Kafka + in-memory bus, DLQ]
        C5[Security / Permissions, policies, CurrentUser, internal key]
        C6[Web / pipeline, ApiResponse, correlation id, Swagger]
        C7[Workflows / Elsa or no-op]
        C8[Time / clock, working days]
    end
:::

Everything in Core is registered by two calls, and this pair is the whole wiring contract:

```csharp
builder.Services.AddOptimaFyCore(builder.Configuration);           // cross-cutting
builder.Services.AddOptimaFyDatabase<CaseDbContext>(               // persistence + outbox + health
    builder.Configuration.RequireConnectionString("CaseEngine"),
    typeof(CaseDbContext).Assembly.GetName().Name);
```

`AddOptimaFyDatabase` wires the context, the health check, the schema bootstrap and the per-service
`OutboxDispatcher<TContext>`; publishing the outbox is therefore never a separate deployment step.
`AddOptimaFyApi(name, description)` is the third call every host makes — it sets camelCase JSON, the
envelope, ProblemDetails, Swagger with the `Bearer` and `InternalKey` security definitions, and the
`/health/live` + `/health/ready` probes.

## The insufficiency loop

The follow-up plan (BRD §6) is the one flow where a domain decision in one module ends up as traffic in
another:

::: mermaid
graph LR
    SW[InsufficiencySweeper] --> APP[InsufficiencyService]
    APP --> DOM[Insufficiency aggregate]
    APP -->|"notification.requested"| OB[(Outbox)]
    OB --> NE[NotificationEngine]
    NE -->|"notification.sent / failed"| CONS[NotificationEventsConsumer]
    CONS --> APP
    AGENT[IMT agent] -->|"call-attempts + evidence"| APP
    APP --> FS[(FollowUpEvidence rows)]
:::

InsuffEngine owns *when* a follow-up happens and *what* was recorded; NotificationEngine owns the
wording, the template and the transport. A planned email/SMS/WhatsApp attempt is written to the outbox in
the same transaction that records the plan, and the outcome comes back as `notification.sent` /
`notification.failed`. Telephone calls have no transport — an IMT agent records them with evidence
through the API, and the evidence lands in the same `OptimaFY_InsuffEngine` database, so there is no
separate file store to back up. The behaviour is documented in
[Case lifecycle](03-Case-Lifecycle#the-follow-up-log) and [Messaging](05-Messaging-and-Outbox).

NotificationEngine's four channels are `Email`, `Sms`, `InApp` and `WhatsApp`, but one sender —
`SimulatedNotificationSender` — serves all of them: it logs the message and records the attempt. There is
no SMTP or SMS-gateway integration in this repository yet; swapping in a real provider means implementing
`INotificationSender` per channel, which is why `NotificationChannelRouter` dispatches on the channel
enum instead of branching inside one method.

## Request flow — one write, from HTTP to the broker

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

The HTTP response never waits for the broker: publication is a background concern with its own retry
loop. The reverse holds for consumers — an event is only acknowledged after the inbox row, the domain
change and the outbox rows are committed together.

The target version of this path — four stages, three phases, and the asynchronous preparation that sits
between the operational commit and the client read — is drawn in
[Target architecture › the request path in four stages](12-Target-Architecture-and-Gap-Analysis#the-request-path-in-four-stages).
The sequence above is stages 1–2 of that picture: route, dispatch, commit, publish.

## Trust boundaries — who may call what

::: mermaid
graph TB
    subgraph anon["Anonymous"]
        R1["/health/live and /health/ready"]
        R2["/swagger/v1/swagger.json"]
        R3["/gateway/routes"]
        R4["/api/v1/core/auth/<br/>(login, verify-otp, password-policy),<br/>/api/auth/applicant-token"]
    end
    subgraph user["Bearer JWT - any signed-in principal"]
        R5["/api/cases, /api/checks (alias /api/spokes),<br/>/api/sla, /api/notifications,<br/>/api/core/roles, /api/v1/core/roles"]
    end
    subgraph perm["Bearer JWT + permission claim"]
        R6["/api/core/users, /api/core/org-units,<br/>/api/core/audit, /api/agents,<br/>/api/v1/core/users, /api/v1/core/audit"]
    end
    subgraph internal["X-Internal-Api-Key"]
        R7["/internal/cases/{id}/checks/{checkCode}/result<br/>(legacy /spokes/{spoke} alias)"]
    end
:::

- The token is minted by `OptimumCore` (`TokenService`) with issuer `optima-fy-identity`, audience
  `optima-fy`, a `subject` that is the user's GUID and a `permission` claim list. Every host validates it
  from its own `Jwt` section — the same development signing key is duplicated in seven
  `appsettings.json` files, which is fine locally and is the first thing to override per host in
  production (`Jwt__SigningKey`).
- The gateway validates the token only to reject anonymous traffic early; each service re-authorizes
  (defence in depth), so a gateway misconfiguration cannot widen access.
- Authorization is **on permissions, not role names** (`RequirePermission(Permissions.UsersWrite)`), so
  widening a role in the catalogue is enough to grant access — no redeploy, no code change.
- Internal endpoints use the shared `X-Internal-Api-Key` header instead of a user token, because the
  caller is a service and not a person. It is a shared secret in configuration, so it authenticates the
  network, not the caller's identity.

The permission vocabulary, the role catalogue and the org hierarchy that fills the `permission` claim are
in [OptimumCore](13-OptimumCore); the policy names and the failure modes are in
[Security model](07-Security-Model).

## Configuration switches — what the same binary can be

Each host ships an `appsettings.json` with the same shape. Five keys change the topology without a code
change, and all seven hosts agree on their defaults:

| Key | Default | Effect |
|---|---|---|
| `Kafka:Enabled` | `false` | `false` registers the in-process `InMemoryEventBus`; `true` registers `KafkaEventBus` against `localhost:29092` |
| `Messaging:UseInMemory` | `true` | companion switch to the above; `Messaging:TopicPrefix` lets one broker serve several environments |
| `Outbox:Enabled` | `true` | `BatchSize` 100, `PollInterval` 5 s, `MaxAttempts` 10 — the dispatcher's loop |
| `Workflows:Enabled` | `false` | `false` registers the no-op orchestrator; `true` starts Elsa with its own `Elsa` schema in `OptimaWF_DB` |
| `Database:EnsureCreated` / `Database:Migrate` | `true` / `false` (OptimumCore `false` / `true`) | bootstrap the schema, or apply migrations |

The important consequence: **the whole platform runs with no broker**. In-memory mode keeps every
producer/consumer pair working, but only inside one process — `CaseEngine`'s event can never reach
`InsuffEngine` when they are separate processes on an in-memory bus. For any multi-process work, set
`Kafka:Enabled=true` (and create the topics, since auto-creation is off).

## Deployment topology

Local: `docker compose` for the infrastructure, `dotnet run` for the seven hosts.

::: mermaid
graph TB
    subgraph machine["Developer machine"]
        subgraph compose["docker compose - project optimafy"]
            SQL["optimafy-sql<br/>mssql 2022, :14334"]
            KF["optimafy-kafka<br/>KRaft, :29092"]
            UI["optimafy-kafka-ui<br/>:8090"]
        end
        subgraph dotnet["dotnet run - seven processes"]
            GW2["Gateway :5080"]
            ENG["engines :5081 to :5085"]
            COREH["OptimumCore :5087"]
        end
    end
    ENG --> SQL
    COREH --> SQL
    ENG --> KF
    COREH --> KF
    UI --> KF
:::

Kafka runs in KRaft mode with `KAFKA_AUTO_CREATE_TOPICS_ENABLE=false`, three partitions and seven-day
retention, so topics are created deliberately by `scripts/dev-up.sh` rather than by a typo. SQL Server
listens on **14334** on the host, not 1433, so it cannot collide with a local instance. `scripts/` holds
`dev-up.sh` (picks the arm64 overlay on Apple Silicon), `smoke.sh` (end-to-end probe), `release.sh` and
`sqlcmd.sh`.

Windows/IIS, from `deploy/`:

- `deploy/windows/publish-optimafy.ps1` publishes the hosts, `Install-OptimaFY.ps1` creates the app pools
  and sites.
- `deploy/sql/` creates the databases and per-engine logins (`create_databases.sql`,
  `create_engine_logins.sql`), the workflow database and its logins, plus `ods_read_login.sql` and
  `ods_read_surface.sql` — the read-only login and the views that reporting and `OptimaQB` will use.
  Those two scripts are the only part of the ODS decision that already exists as code.

The step-by-step release procedure is in [Deployment](11-Deployment); probes, log locations and the
configuration reference are in [Operations](08-Operations).

## Repository layout

```
Backend/
├── Directory.Build.props          # shared TFM, nullable, analyzers
├── Directory.Packages.props       # central package versions
├── OptimaFY.slnx                  # solution (new .slnx format)
├── docker-compose.yml             # SQL Server 14334 + Kafka 29092 + Kafka UI 8090
├── deploy/                        # sql bootstrap scripts, Windows/IIS publish + install
├── docs/wiki/                     # this wiki (source of truth)
├── scripts/                       # dev-up.sh, smoke.sh, release.sh, sqlcmd.sh
├── src/
│   ├── OptimaFY.Core/               # class library - no routes, no Program.cs
│   ├── OptimaFY.Gateway/            # :5080
│   ├── OptimaFY.CaseEngine/         # :5081
│   ├── OptimaFY.SpokeEngine/        # :5082
│   ├── OptimaFY.InsuffEngine/       # :5083
│   ├── OptimaFY.CaseSlaEngine/      # :5084
│   ├── OptimaFY.NotificationEngine/ # :5085
│   └── OptimaFY.OptimumCore/        # :5087
└── tests/OptimaFY.Tests/          # xUnit suite
```

## Why microservices here

The BRD describes four independent responsibility areas that change at different speeds: the case
lifecycle, the three external checks, the SLA clocks, and notifications. Splitting them means:

- a failing spoke or notification provider cannot block case transitions,
- each service scales on its own signal (spoke checks are chatty, case transitions are not),
- the SLA and escalation rules can be redeployed without touching the case aggregate,
- the audit trail stays a single Kafka log instead of a shared database table.

`OptimaFY.Core` keeps the cost of the split low: the domain model, state machine and messaging patterns
are shared code, not copied code. Identity joined the same list later as `OptimumCore`, which is why the
token issuer, the user directory and the caseload ledger now live in one host instead of inside
`CaseEngine`.

## What this page does not cover

Four differences between the picture above and the approved target are worth knowing before you extend
anything:

| Gap | Consequence today |
|---|---|
| One database per host instead of one shared `OptimaFY` | cross-service reads need HTTP or a projection; reporting has no single place to query |
| No `OptimaQB` / `OptimaCacheDB` | nothing projects case-stage events for external clients, and `fy.integration.events` has no publisher |
| No gRPC contracts | all synchronous traffic is HTTP/JSON |
| Notification transports simulated | a "sent" message is a row and a log line, not an email |

## Target state

[Target architecture and gap analysis](12-Target-Architecture-and-Gap-Analysis) is the companion page: the
target diagram, the compliance status of each architecture decision, the debt register (T1–T24), the
proposed project layout, the technology recommendations and the phased roadmap (R1–R14). Read it before
adding a new host or a new topic — the ownership table there decides which service may write what.

The approved target adds four units to the picture above — gRPC contracts, a reporting engine, a package
engine and **`OptimaQB`** (`OptimaFY.QueryBroker`, the integration engine) — plus the production concerns
the current code does not carry yet (migrations for every host, OTel, rate limiting, DR) and one topology
change: **one shared `OptimaFY` database, which is also the ODS**. An operational-data-store host and a
separate *internal* read-store database were dropped from the plan once that decision was made, because
both would duplicate data the platform already owns. The one store that stays separate is the
**client-serving** `OptimaCacheDB`: external query volume is a different failure mode from operational
load, so `OptimaQB` projects case-stage events into it and OptimaPI reads only that — never the ODS. The
outbound edge to `OptimaWH` belongs to `OptimaQB` too: prepared payload, resolved endpoint, signed
HTTP/HTTPS webhook, delivery ledger, retries — and `OptimaWH` holds no Kafka client, no ODS access and no
database login (ADR-011).


