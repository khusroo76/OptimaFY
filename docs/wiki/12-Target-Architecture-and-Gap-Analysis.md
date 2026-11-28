# Target architecture and gap analysis

This page is the bridge between the **approved target architecture** and the **code in this
repository**. It answers four questions in order:

1. What is actually built today, measured against the eight architecture decisions?
2. What has to be added, and where does it live in the solution?
3. Which technology do we use for each missing capability, and why that one?
4. In what order do we build it, and what are we accepting while we wait?

It is deliberately blunt. A gap that is not written down is a gap somebody will discover during an
incident.

> **Scope.** `OptimaWH` (webhook service) and `OptimaPI` (external client integration API) **already
> exist outside this repository** and are treated as external systems. This repository owns the
> *adapter* to them (`OptimaFY.IntegrationEngine`) and the read model `OptimaPI` needs — nothing
> else. `SCE Portal` and `IMS_UI` are external front-ends.

## Reading order

| If you are | Read |
|---|---|
| Reviewing the design | [Target architecture](#the-target-architecture), [Decision compliance](#a3-compliance-with-the-eight-architecture-decisions) |
| Planning delivery | [Roadmap](#d-implementation-roadmap), [Risks](#d3-risk-register) |
| About to build a missing piece | [Service boundaries](#b1-service-boundaries), [Technology](#c-technology-recommendations) |
| Auditing documentation | [Documentation coverage](#e-documentation-coverage) |
| Blocked on an open decision | [Open decisions](#f-open-decisions-awaiting-approval) |

The current-state picture of the code — projects, layering rules, request flow — stays in
[Solution architecture](01-Solution-Architecture). Deliberate shortcuts stay in
[Roadmap and known gaps](10-Roadmap-and-Known-Gaps). This page supersedes neither: it sequences both
against the target.

## The target architecture

The picture below is the approved target state, redrawn as Mermaid so it can be reviewed in the same
pull request as the code (the wiki keeps one binary diagram — the architecture picture on
[Home](Home) — and every other diagram as text, including this redraw).

::: mermaid
flowchart TB
    subgraph CLIENT["Client and user access layer"]
        SCE["SCE Portal<br/>(web front-end, external)"]
        IMS["IMS_UI<br/>(internal management, external)"]
        EXT["External clients / consumers"]
    end

    subgraph EDGE["API gateway and routing layer"]
        GW["OptimaFY.Gateway (YARP)<br/>TLS · authentication · rate limiting<br/>correlation id · trace headers"]
    end

    subgraph CORE["Central orchestrator"]
        BPM["Elsa BPM<br/>authoritative workflow state<br/>timers · retries · compensation"]
    end

    subgraph ENGINES["Business engines"]
        CE["CaseEngine"]
        SP["SpokeEngine"]
        INS["InsuffEngine"]
        SLA["CaseSlaEngine"]
        NT["NotificationEngine"]
        PK["Package Engine<br/>(planned)"]
        RP["Reporting Engine<br/>(planned)"]
    end

    subgraph EXTERNAL["External-facing services (owned elsewhere)"]
        WH["OptimaWH<br/>webhooks in / out"]
        PI["OptimaPI<br/>client integration API"]
    end

    subgraph DATA["Database, ODS, analytics, cache"]
        SDB[("Seven service databases<br/>SQL Server 2022")]
        WDB[("WorkflowDb<br/>Elsa persistence")]
        ODS[("Operational data store<br/>(planned)")]
        AN[("Analytics store<br/>(planned)")]
        RD[("Read store for OptimaPI<br/>(planned)")]
        CA[("Distributed cache<br/>(planned)")]
    end

    BUS{{"Apache Kafka event bus<br/>fy.*.events / fy.*.commands<br/>outbox + inbox, .dlq per topic"}}

    SCE --> GW
    IMS --> GW
    EXT --> PI
    GW --> CE
    GW --> SP
    GW --> INS
    GW --> SLA
    GW --> NT
    GW -->|"/api/integration/*"| WH
    PI --> RD
    CE <--> BPM
    CE <--> BUS
    SP <--> BUS
    INS <--> BUS
    SLA <--> BUS
    NT <--> BUS
    PK <--> BUS
    RP <--> BUS
    ODS <--> BUS
    WH <--> BUS
    CE --- SDB
    SP --- SDB
    IN --- SDB
    SLA --- SDB
    NT --- SDB
    BPM --- WDB
    ODS --- SDB
    BUS -.-> ODS
    BUS -.-> RD
    BUS -.-> AN
    RP --- AN
    RP --- CA
    ODS --> AN
    RD --- CA
    BUS --- CA
:::

### How each box maps onto the repository

| Target box | Where it lives | State |
|---|---|---|
| API Gateway | `src/OptimaFY.Gateway` (YARP, 8 routes including `/api/insufficiencies/{**catch-all}`, `/gateway/routes`) | **Built**, not hardened |
| Elsa BPM | `OptimaFY.Core/Workflows` (`AddOptimaFyWorkflows`, definitions `optimafy-case-lifecycle`, `-insufficiency-escalation`, `-csg-handover`, `-qa-handover`) | **Wired, disabled by default, never run** |
| CaseEngine, SpokeEngine, InsuffEngine, CaseSlaEngine, NotificationEngine | one web host each, ports 5081–5085 | **Built** |
| OptimaWH, OptimaPI | external systems | **Exist elsewhere**; this repo has the CSG handover, the OptimaWH push command and the signed inbound webhook in `OptimaFY.IntegrationEngine` (5086) |
| Package Engine | — | **Missing** |
| Reporting Engine | — | **Missing** |
| Operational data store | — | **Missing** |
| Analytics store, read store, cache | — | **Missing** |
| Event bus | `OptimaFY.Core/Messaging` (Confluent.Kafka, `KafkaEventBus`, `KafkaConsumerBase`, transactional outbox) | **Built**; 10 topics + 10 `.dlq` |
| Service databases | one SQL Server database per host, `OptimaFY_<Host>` | **Built** (`EnsureCreated`) |
| WorkflowDb | Elsa's own schema when `Workflows:Enabled=true` | **Not created** |

The two things this diagram makes obvious: **the whole left half is built and the whole right half is
not**, and *every* future component attaches to the same Kafka log — so the event contracts, not the
new services, are the expensive part.

## A. Current-state assessment

### A1. Stack as built

| Layer | Choice in the code | Evidence |
|---|---|---|
| Runtime | .NET 10 (`net10.0`), SDK pinned `10.0.404` with `rollForward: latestFeature` | `Directory.Build.props`, `global.json` |
| Language settings | C# latest, nullable enabled, implicit usings, warnings not treated as errors, no XML docs | `Directory.Build.props` |
| Package management | Central versions in `Directory.Packages.props`, transitive pinning **off** | `Directory.Packages.props` |
| Web | ASP.NET Core minimal APIs, `ProblemDetails`, `ApiResponse<T>` envelope, Swashbuckle 10.3.1 | `OptimaFY.Core/Web` |
| Persistence | EF Core 10.0.15 + SQL Server provider; one `DbContext` per host; `Microsoft.EntityFrameworkCore.Design` referenced by **all seven hosts**, so migrations can be generated without adding packages | `src/*/*.csproj` |
| Messaging | Confluent.Kafka 2.16.0, `KafkaEventBus`, `KafkaConsumerBase`, transactional outbox + inbox; in-memory bus fallback | `OptimaFY.Core/Messaging` |
| Workflow | Elsa 3.10.2 (`Elsa`, `.Http`, `.Scheduling`, `.Workflows.Api`, `.Persistence.EFCore.SqlServer`), optional behind `Workflows:Enabled` | `WorkflowExtensions` |
| Gateway | YARP 2.3.0, config-driven routes and clusters, `/gateway/routes` introspection | `OptimaFY.Gateway` |
| Security | HS256 JWT issued by IdentityEngine, policy-based authorization, internal API key handler, HMAC webhook signature | `OptimaFY.Core/Security` |
| Tests | xUnit 2.9.3 + EF Core InMemory provider, 184 tests in 9 folders | `tests/OptimaFY.Tests` |
| Local infrastructure | `docker-compose.yml` — SQL Server 2022 (14334), Kafka 3.9.1 KRaft (29092), Kafka UI (8090) | `docker-compose.yml` |
| Tooling | `scripts/dev-up.sh` (picks the arm64 overlay on Apple Silicon), `scripts/smoke.sh` (lifecycle against real SQL) | `scripts/` |

Not present anywhere in the repository — verified by search, not assumption: **gRPC**,
**OpenTelemetry**, **any cache**, **rate limiting**, **circuit breakers / resilience handlers**,
**EF migrations**, **Dockerfile**, **CI/CD pipeline**, **ODS**, **reporting**, **package assembly**.

Two pins in `Directory.Packages.props` are never referenced:
`Microsoft.AspNetCore.Identity.EntityFrameworkCore` and `Microsoft.AspNetCore.Mvc.Testing`. The first
confirms IdentityEngine is a hand-rolled roster rather than ASP.NET Identity; the second means there
are **no `WebApplicationFactory` integration tests** — the suite is unit-level plus an external shell
script.

### A2. What is genuinely done

Worth stating plainly, because the gap list can read as if nothing works:

| Capability | Why it holds up |
|---|---|
| Case aggregate + state machine | Transitions, actor rules and aggregation are domain code with unit tests, not endpoint branches |
| Transactional outbox | Domain change, inbox row and outbox rows commit in one `SaveChanges`; `OutboxDispatcher<TContext>` publishes and marks |
| Idempotent consumption | The `InboxMessage` unique index makes redelivery a no-op — that is what makes at-least-once safe |
| Insufficiency loop | Per-customer SLA profiles, live clock, seven attempts, evidence, QA handover, audit trail: the most complete business flow in the system |
| Authorization | Seven roles mapped one-to-one onto `CaseActor`, a policy per endpoint, defence in depth (gateway validates, service re-authorizes) |
| Readiness surface | `/health/live` and `/health/ready` on every host, with per-check durations |
| Correlation | `CorrelationIdMiddleware` on every host; the id appears in the response header and the logs |
| Deployability | A documented publish + systemd path with an exit criterion per step ([Deployment](11-Deployment)) |

### A3. Compliance with the eight architecture decisions

Status vocabulary: **Met** (implemented and exercised), **Partial** (implemented, a material part
missing), **Not met** (absent), **Deviates** (implemented differently — needs approval, see
[§F](#f-open-decisions-awaiting-approval)).

| # | Decision | Status | What exists | What is missing |
|---|---|---|---|---|
| D1 | Hybrid Kafka + gRPC | **Partial** | Kafka: outbox/inbox, 10 topics, `.dlq` per topic, consumer group per feed. Synchronous hops: HTTP + `X-Internal-Api-Key` | gRPC entirely; typed contracts; deadlines, retries and circuit breakers on synchronous hops |
| D2 | Shared database, shared schema, logical ownership | **Deviates** | A physical database per service (`OptimaFY_<Host>`), no cross-database reads, cross-service data only over HTTP/Kafka | A written decision record and approval. The implementation is *stricter* than the decision and is what makes the DR story tractable |
| D3 | Multi-VM production deployment | **Partial** | `dotnet publish` per host, systemd unit template, config overlay, start order and health gates | No pipeline, no artifact versioning, no VM images or IaC, no automated rollout |
| D4 | Elsa BPM as orchestrator | **Partial** | `AddOptimaFyWorkflows`, four definition ids, two workflow classes, a custom HTTP activity, no-op fallback | Elsa has never run a case; the `WorkflowDb` schema does not exist; no compensation or timeout proof |
| D5 | Elsa is the authoritative workflow status | **Not met** | The case aggregate is authoritative and Elsa is disabled; `IWorkflowOrchestrator.StartAsync` returns `null` | A workflow-status projection, and a rule that no engine mutates workflow state directly |
| D6 | Cross-region warm standby | **Not met** | Nothing: one SQL instance, one Kafka cluster, no replication config, no failover runbook | SQL geo-replica or AG, Kafka replication, standby VMs, reconciliation, tested failover, agreed RPO/RTO |
| D7 | API-first external integration | **Met in this repo** | Every capability is an HTTP endpoint with Swagger, an envelope and stable error codes; OptimaPI consumes them | Contract-first OpenAPI (today it is generated), a versioning policy, client-facing rate limits |
| D8 | OpenTelemetry observability | **Partial** | Structured console logs, correlation id, health probes, per-check timings | OTel SDK and OTLP export, traces across HTTP→outbox→Kafka→consumer, metrics (outbox lag, DLQ depth, breach rate), alerting |

The single most consequential mismatch is **D5**: today nothing but the case aggregate decides where a
case stands. That is fine while the workflow is a no-op, and it becomes the hardest problem in the
programme the moment Elsa starts running instances — which is why the roadmap sequences the Elsa
runtime *after* migrations and messaging governance, not before.

### A4. Technical debt register

Ordered by what breaks first in production, not by effort.

| # | Item | Impact if left | Evidence | Fix |
|---|---|---|---|---|
| T1 | No migrations; `EnsureCreated` on every start | The first schema change is a manual drop-and-recreate: data loss, or a blocked release | `DbInitializer.InitializeAsync` prefers `MigrateAsync` **when pending migrations exist** and otherwise `EnsureCreated` — the plumbing is done, the migration files are not | R1 |
| T2 | HS256 with one symmetric key in eight `appsettings.json` files | Anyone holding one host's config can mint admin tokens for the whole platform | `JwtOptions.SigningKey`, committed value | R3 |
| T3 | Committed development secrets (`Jwt:SigningKey`, `InternalAuth:ApiKey`, `Csg:WebhookSecret`) | A repository reader can call internal endpoints | every `appsettings.json` | R3 |
| T4 | Gateway forwards `X-Internal-Api-Key` and enforces no rate limit | A public caller can present the internal key and bypass role checks; no burst protection | `ReverseProxy` config, no `AddRateLimiter` | R3 |
| T5 | Swagger always mounted | The whole API surface is disclosed in production | `UseOptimaFyPipeline(exposeSwagger: true)` default | R3 |
| T6 | Bootstrap administrator (`Identity:Bootstrap`) | A seeded admin with a known credential | `IdentityBootstrap` | R3 |
| T7 | No OpenTelemetry | Cross-service diagnosis is log-grepping by correlation id | no OTel packages | R4 |
| T8 | No alerting on Kafka lag, outbox backlog or DLQ depth | Silent stalls: events pile up and nobody notices until a case stops moving | no metric export | R4/R5 |
| T9 | Event schemas are agreed by convention, not versioned; no registry | A field rename breaks a consumer still on the previous release | `EventEnvelope`, `EventTypes` constants | R5 |
| T10 | Retry is in-process only; no retry topics | A poison message blocks its partition until someone intervenes | `KafkaConsumerBase` | R5 |
| T11 | `Outbox:PollInterval` is never bound (`OutboxOptions` reads `PollIntervalMs`) | Operators tune a key that does nothing | `OutboxOptions`, `appsettings.json` | R5 (small) |
| T12 | `Messaging:TopicPrefix` exists but `KafkaEventBus` ignores it | Two environments on one cluster read each other's events | `KafkaEventBus` | R5 (small) |
| T13 | No gRPC; synchronous calls carry no deadline or breaker | A slow IdentityEngine stalls case submission with a fixed 10 s timeout and no fallback | `AgentDirectoryClient`, workflow HTTP activities | R6 |
| T14 | Elsa runtime unproven; the `WorkflowDb` schema is absent | The orchestrator is a documented intention, not a capability | `Workflows:Enabled=false` everywhere | R7 |
| T15 | No case-side consumer for `insuff.handed-to-qa` / `insuff.window-expired` | The case and its insufficiency do not close together | no subscriber on `fy.insuff.events` in CaseEngine | R7 |
| T16 | Background loops have no lease (sweepers, outbox dispatchers) | Replicas duplicate work, so every host is pinned to one instance | `InsufficiencySweeper`, `SlaSweeper`, `OutboxDispatcher<T>` | R12 |
| T17 | Evidence on local disk | Not shared across replicas, not backed up with the row, no retention, no malware scan | `FollowUpEvidenceStore` | R12 |
| T18 | No ODS, read store, cache or reporting store | Every dashboard query would hit a transactional database; OptimaPI has nothing to read | absent | R8/R9 |
| T19 | No CI/CD, no Dockerfile | A release is a human executing eleven documented steps | no `Dockerfile`, no pipeline | R2 |
| T20 | The in-memory bus is one flag away in production | Half the platform silently goes single-process and still looks healthy | `Kafka:Enabled=false` + `Messaging:UseInMemory=true` defaults | R2 (validate the flag at startup) |

T2–T5 are one afternoon of work each and they are the ones an auditor will ask about first. T1 is the
only item in the list that can block a release outright.

## B. Target solution structure

### B1. Service boundaries

A service earns its own host only when it owns a **distinct write model** or a **distinct failure
mode**. Everything else is a module inside an existing service. Applying that test to the target
picture gives five new units — not twelve.

| Existing unit | Owns (authoritative writes) | Publishes | Consumes | Synchronous surface |
|---|---|---|---|---|
| `OptimaFY.Gateway` | — (routing only) | — | — | `/gateway/routes` |
| `OptimaFY.IdentityEngine` | Agent roster, applicant accounts, token issuance, assignment lookup | `identity.agent-upserted`, `identity.agent-deactivated` | — | `/api/auth/token`, `/api/agents` |
| `OptimaFY.CaseEngine` | Case aggregate, state machine, spoke projection, CSG handover record | `fy.case.events` (15 types) | `fy.spoke.events` | `/api/cases/*` |
| `OptimaFY.SpokeEngine` | Education / employment / certification checks | `fy.spoke.events` | `fy.spoke.commands` | `/api/spokes/*` |
| `OptimaFY.InsuffEngine` | Insufficiency aggregate, follow-up plan, evidence metadata, audit trail | `fy.insuff.events` (11 types) | `fy.case.events`, `fy.notification.events` | `/api/insufficiencies/*` |
| `OptimaFY.CaseSlaEngine` | SLA clocks, bands, breach record | `fy.sla.events` | `fy.case.events` | `/api/sla/*` |
| `OptimaFY.NotificationEngine` | Templates, rendered messages, delivery attempts | `fy.notification.events` | `fy.notification.commands` | `/api/notifications/*` |
| `OptimaFY.IntegrationEngine` | CSG handover, OptimaWH push, inbound webhook dedupe | `fy.integration.events` | `fy.integration.commands` | `/api/integration/*` (public webhook) |

| Proposed unit | Owns | Publishes | Consumes | Why it is separate |
|---|---|---|---|---|
| `OptimaFY.Contracts.Grpc` (+ `protos/`) | Nothing — shared `.proto` contracts and generated clients/servers | — | — | A contract library, not a host; prevents each service inventing its own DTOs for the same call |
| `OptimaFY.Ods` | The consolidated operational projection (case + SLA + insufficiency + notification + integration facts) | `ods.case-view-updated` (only if something downstream needs it) | every `fy.*.events` topic | Rebuildable, replayable, and *not* a transactional store — replaying these topics must be possible without touching the write databases |
| `OptimaFY.ReadStore` | The query model **OptimaPI reads** (per-customer case status, document state) | — | `fy.case.events`, `fy.integration.events` | OptimaPI must not query service tables (target diagram: "No Kafka connection" for OptimaPI — it reads this store directly) |
| `OptimaFY.ReportingEngine` | Analytics store, scheduled report definitions, generated report artifacts | `report.generated` | every `fy.*.events` + `ods.*` | Report schedules and heavy aggregation must not compete with case processing for SQL CPU |
| `OptimaFY.PackageEngine` | The document bundle CSG expects: assembly, validation, package status | `package.assembled`, `package.rejected` | `fy.case.events`, `fy.insuff.events` | It validates external document constraints that will change independently of case lifecycle |

Deliberately **not** separate services:

- **Cache** — a capability (`IDistributedCache` + an invalidation hook), not a bounded context.
- **Scheduler** — Elsa already owns timers; a second scheduler is a second source of truth.
- **Audit** — already an append-only table inside the owning service (Insufficiency audit trail) and
  the Kafka log; a separate audit service adds a network hop to every write.
- **Webhook service** — OptimaWH exists outside this repository; `IntegrationEngine` stays the adapter.

### B2. Proposed repository layout

```
Backend/
├── Directory.Build.props            # TFM, nullable, version stamp
├── Directory.Packages.props         # central versions (add new pins here only)
├── OptimaFY.slnx
├── docker-compose.yml               # local infrastructure (SQL + Kafka + UI)
├── docker-compose.arm64.yml         # Apple Silicon overlay
├── deploy/                          # NEW — deployment artifacts live with the code
│   ├── systemd/optima-fy@.service   # templated unit, one instance per host name
│   ├── env/production.env.template  # every key the hosts read, no values
│   └── sql/migrate.sh               # idempotent script per database
├── pipelines/azure-pipelines.yml    # NEW — build → test → package → migrate → deploy
├── protos/                          # NEW — .proto shared by gRPC contracts (R6)
├── docs/wiki/                       # this wiki (source of truth)
├── scripts/                         # dev-up.sh, smoke.sh
├── src/
│   ├── OptimaFY.Core/               # domain, persistence, messaging, security, web, workflows
│   ├── OptimaFY.Contracts.Grpc/     # NEW (R6) — generated server/client from protos/
│   ├── OptimaFY.Gateway/
│   ├── OptimaFY.IdentityEngine/
│   ├── OptimaFY.CaseEngine/
│   ├── OptimaFY.SpokeEngine/
│   ├── OptimaFY.InsuffEngine/
│   ├── OptimaFY.CaseSlaEngine/
│   ├── OptimaFY.NotificationEngine/
│   ├── OptimaFY.IntegrationEngine/
│   ├── OptimaFY.Ods/                # NEW (R8) — projection host + its own DbContext
│   ├── OptimaFY.ReadStore/          # NEW (R8) — OptimaPI's query model
│   ├── OptimaFY.ReportingEngine/    # NEW (R9)
│   └── OptimaFY.PackageEngine/      # NEW (R10)
└── tests/
    ├── OptimaFY.Tests/              # unit (today's 184)
    └── OptimaFY.IntegrationTests/   # NEW (R2) — WebApplicationFactory + a real SQL container
```

Every new host reuses `AddOptimaFyApi`, `AddOptimaFyCore`, `AddOptimaFyDatabase<TContext>` and
`AddOptimaFyConsumer<T>` — the cost of a new service stays a `Program.cs`, a `DbContext` and a
projection, exactly as the existing seven do it.

### B3. Shared-library rules

These keep `OptimaFY.Core` from turning into a distributed monolith by accident:

1. **Core holds mechanisms, never policies of one service.** A rule that only CaseEngine needs stays
   in CaseEngine, even if a second service would find it convenient.
2. **No shared DTOs for HTTP between services.** Service-to-service contracts are `.proto` files (R6);
   public API DTOs live in the owning service.
3. **Event names are constants.** `EventTypes` is the only source of event type strings; a rename is a
   new version, never an edit.
4. **No new abstraction for a single caller.** Two implementations (or a real test double) is the bar.
5. **Every key added to `appsettings.json` must be bound** by an options class in the same change —
   T11 and T12 exist precisely because that rule was skipped twice.
6. **No `.proto` reference from `OptimaFY.Core`** — Core defines the seam interfaces; the generated
   client is injected by the host.

### B4. Database organisation

| Database | Owner | Contents | Backup / DR | Rebuildable |
|---|---|---|---|---|
| `OptimaFY_CaseEngine` | CaseEngine | Cases, transitions, spoke projection, CSG handover, inbox/outbox | Full + log, AG replica | No |
| `OptimaFY_SpokeEngine` | SpokeEngine | Spoke check requests, provider responses | Full + log | No |
| `OptimaFY_InsuffEngine` | InsuffEngine | Insufficiencies, follow-up plan, evidence rows, SLA profiles, audit trail | Full + log | No (evidence files separately — T17) |
| `OptimaFY_CaseSlaEngine` | CaseSlaEngine | SLA clocks, bands, breaches | Full + log | No |
| `OptimaFY_NotificationEngine` | NotificationEngine | Templates, rendered messages, attempts | Full + log | Templates rebuildable, history not |
| `OptimaFY_IntegrationEngine` | IntegrationEngine | CSG handover, OptimaWH push, webhook receipts | Full + log | No |
| `OptimaFY_IdentityEngine` | IdentityEngine | Agent roster, accounts, refresh state | Full + log | Roster rebuildable from HR feed, accounts not |
| `OptimaFY_Workflow` | Elsa | Definitions, instances, execution history, bookmarks | Full + log | No — this is the BPM audit trail |
| `OptimaFY_Ods` | Ods | Consolidated operational projection | Baseline only | **Yes** — replay the topics |
| `OptimaFY_ReadStore` | ReadStore | OptimaPI query model | Baseline only | **Yes** — replay the topics |
| `OptimaFY_Analytics` | ReportingEngine | Facts, dimensions, report artifacts | Baseline + snapshots | **Yes** — replay + regenerate |

Rules that keep this workable:

- **No cross-database joins, no linked servers, no synonyms between service databases.** If a screen
  needs two services' data it reads a projection (ODS/ReadStore) or calls both APIs.
- **One connection string per host**, named after the host — the existing `RequireConnectionString("CaseEngine")`
  pattern already enforces it.
- **Rebuildable databases are not backed up like system-of-record databases.** That asymmetry is the
  main reason to build ODS/ReadStore as pure projections rather than as shared write stores.
- **Referential integrity stops at the service boundary.** Foreign keys only inside one database; the
  cross-service link is the `CaseId` carried in the event envelope, and every consumer validates it.

## C. Technology recommendations

Guided by one constraint: **the existing stack is the default answer**. A new dependency is justified
only where the current stack cannot meet a decision (D1, D5, D6, D8) or fails an audit.

### C1. Platform and communication

| Concern | Recommendation | Why | Considered and not chosen |
|---|---|---|---|
| Runtime | Stay on .NET 10, keep `net10.0` central in `Directory.Build.props` | Current LTS, already proven by this suite | Upgrading per-project TFMs — splits the package graph for no benefit |
| Internal synchronous calls | `Grpc.AspNetCore` + `Grpc.Net.Client` + `Grpc.Tools`, HTTP/2 on the internal network | D1 asks for gRPC; typed contracts stop the DTO drift the two HTTP clients already show; streaming fits evidence and bulk lookups | OpenAPI-generated clients (already the status quo, no compile-time safety); WCF — no |
| Resilience on those calls | `Microsoft.Extensions.Http.Resilience` (Polly v8 pipeline) for the HTTP hops, gRPC deadlines + `RetryPolicy` on the client | A dead IdentityEngine must degrade, not hang case submission (T13) | Hand-rolled retry loops — that is how the current `Try/Catch` seams began |
| Event bus | Keep Confluent.Kafka 2.16.0 and the outbox/inbox as-is | It already satisfies at-least-once + idempotency; the broker is not the problem | RabbitMQ (loses the log/replay we rely on for ODS), Event Hubs (Kafka-compatible, viable on Azure, but couples local dev to a cloud resource) |
| Event governance | Confluent Schema Registry or Apicurio, Protobuf or JSON Schema, `BACKWARD` compatibility | T9: a rename today breaks a consumer silently | Convention-only governance — the current state |
| Cross-region events | Kafka MirrorMaker 2 (active → standby) | D6; keeps topic names and offsets per region | Application-level dual publish — two writers, one truth, endless reconciliation |
| Workflow | Elsa 3.10.x, pinned; `WorkflowDb` migrated like any other database | D4/D5; already wired behind `Workflows:Enabled` | Camunda/Temporal — a new platform decision, not a gap fix |

### C2. Data, security and operations

| Concern | Recommendation | Why | Considered and not chosen |
|---|---|---|---|
| Primary databases | SQL Server 2022 per service; Always On availability group, synchronous inside the region, asynchronous to the standby region | D6 with the least new technology; the provider is already EF Core's SQL Server | Cosmos DB / MongoDB — no relational workflow data, no AG story; Azure SQL MI only if the VMs are retired |
| Migrations | `dotnet ef migrations add <Name>` per context (the `Design` package is already referenced by all seven hosts), `dotnet ef migrations script --idempotent` as the release artifact, `Database:EnsureCreated=false` outside Development | T1; `DbInitializer` already prefers `MigrateAsync` when migrations exist | Running `EnsureCreated` in production — schema drift with no history |
| Cache | Redis (`Microsoft.Extensions.Caching.StackExchangeRedis`), cache-aside and short TTLs for roster, templates and read-store queries; invalidation driven by `identity.*` / `notification.*` events | Removes the roster hop from the case hot path once replicas > 1 | In-memory cache per host (diverges across replicas); caching case status (a cache must never decide a transition) |
| Read models (ODS, ReadStore) | Plain projection tables written by `KafkaConsumerBase` consumers, keyed by `CaseId`, idempotent via the inbox | Reuses the existing consumer machinery — no new framework, no second write path | Debezium CDC on the service databases (couples every schema change to the pipeline); Elasticsearch as the store of record |
| Analytics | `OptimaFY_Analytics` star schema written by ReportingEngine; Power BI (or equivalent) reads it | Keeps heavy aggregation off the transactional databases (T18) | Direct BI queries against service databases — the thing that melts production |
| Workforce identity | Microsoft Entra ID over OIDC; keep `JwtBearer` and populate the existing `Jwt:Authority` / `Jwt:Audience` keys | T2/T3: RS256 with a published key set removes the shared symmetric secret and the fake issuer | Keeping the custom HS256 issuer for production (an in-house IdP is a product, not a gap fix) |
| Service-to-service identity | Client-credentials tokens from the same IdP, or mTLS between hosts; internal API key retained only during the transition, rotated on a schedule | Removes the "one key opens everything" property (T4) while allowing an incremental cutover | Keeping the static `InternalAuth:ApiKey` forever |
| Secrets | Azure Key Vault + managed identity; environment variables on the VMs; nothing with a real value in `appsettings.json` | T3; also satisfies "no secrets in source" | Committed keys per environment — the current state |
| Gateway edge | YARP plus the built-in `AddRateLimiter` (no new package on .NET 10), header sanitisation for `X-Internal-Api-Key`, TLS termination, Swagger off in production, Front Door / Application Gateway with WAF in front if Azure | T4, T5 and D3; no new proxy to operate | Replacing YARP with a third-party gateway — the routing table is nine lines |
| Observability | OpenTelemetry SDK (`Extensions.Hosting`, `Instrumentation.AspNetCore`, `.Http`, `.EntityFrameworkCore`, `.Runtime`) exporting OTLP to Azure Monitor or a Grafana/Tempo/Loki stack; keep console JSON logs and the correlation middleware | D8; one trace across HTTP → outbox → Kafka → consumer is the only way to debug a stuck case | Log-only diagnosis; per-host agents |
| CI/CD | Azure Pipelines YAML in `pipelines/`: build → unit tests → publish per host → migration script → deploy to environment with approval → smoke stage. Artifacts versioned from `Directory.Build.props` | D3 and T19; the repository already lives in Azure DevOps | Manual publish per the deployment page; GitHub Actions (repo is Azure DevOps) |
| Infrastructure as code | Bicep (Azure-native) for VMs, load balancer, SQL AG, Key Vault, Redis, Front Door | Rebuildable environments; DR failover needs the standby defined as code, not as a memory | Click-ops warm standby — untestable |
| Configuration management | systemd template units + a versioned env file rendered from Key Vault at deploy time | Matches the documented deployment path in [Deployment](11-Deployment) | Kubernetes — see below |

### C3. Deferred or rejected

Recorded so the next reviewer does not relitigate them:

| Option | Verdict | Reason |
|---|---|---|
| Kubernetes | **Deferred** | Five business engines on VMs do not need an orchestrator; the operational cost lands on a team that today runs systemd. Revisit if replica counts pass ~20 or DR failover must be automated end-to-end |
| Service mesh | **Rejected** | gRPC + mTLS + the internal key covers the same needs for eight hosts |
| Event sourcing as the write model | **Rejected** | The case aggregate needs current state and an audit trail; the Kafka log plus append-only audit tables already give both |
| CQRS on every read | **Rejected** | Only the read paths OptimaPI and reporting need get projections (B1); everything else reads its own database |
| Separate audit service | **Rejected** | Adds a hop to every write and a second consistency problem |
| RabbitMQ, GraphQL, MongoDB, Dapper, MediatR, AutoMapper | **Rejected** | No decision requires them; the existing patterns (minimal APIs, EF Core, `Result<T>`) are sufficient |

## D. Implementation roadmap

Rules for every phase:

- The build and the 184 tests stay green at the end of the increment, or the increment is not done.
- A phase is finished when its exit criterion is **observable in a running environment**, not when the
  code merges.
- No phase silently changes an API or event contract; a contract change ships with the consumer that
  needs it.
- Every phase updates this wiki in the same commit.

Effort below is engineer-days for one senior engineer, excluding procurement and environment lead
time (a SQL availability group or a Redis instance can add calendar weeks).

| Phase | Scope | Depends on | Exit criterion (observable) | Effort |
|---|---|---|---|---|
| **R1** | Migrations baseline: `InitialCreate` per `DbContext`, idempotent script, `Database:EnsureCreated=false` outside Development, Elsa persistence context included | — | A fresh database is created by script only; a second schema change ships as a migration without data loss | 3–5 d |
| **R2** | CI/CD: pipeline in `pipelines/`, per-host artifacts stamped from `Directory.Build.props`, migration job, `WebApplicationFactory` integration test project, startup validation that refuses `Messaging:UseInMemory=true` in a non-Development environment | R1 | A merge to `main` produces a deployable artifact set and a migration script with no manual step | 3–4 d |
| **R3** | Security hardening: RS256 / Entra ID, Key Vault, gateway header stripping + rate limits, Swagger off in production, bootstrap admin removed, key rotation runbook | R2 | `appsettings.json` contains no working credential; a request carrying `X-Internal-Api-Key` from the public edge is rejected | 4–6 d |
| **R4** | Observability: OTel SDK in `ServiceDefaults`, OTLP export, traces across HTTP → outbox → Kafka → consumer, metrics for outbox age, consumer lag, DLQ depth, breach count; alert rules + dashboards | R2 | One trace shows a case submission's outbox publish and the downstream consumer handling of it | 4–5 d |
| **R5** | Messaging productionisation: schema registry with compatibility checks, retry topic + DLQ replay tooling, bind `Outbox:PollInterval` (T11) or rename it, apply or delete `Messaging:TopicPrefix` (T12), lag alerts | R1, R4 | Removing a field from an event fails the compatibility check; a poisoned message is replayable from the DLQ without a redeploy | 5–8 d |
| **R6** | gRPC: `protos/` + `OptimaFY.Contracts.Grpc`, servers for agent lookup, case status, SLA clock and evidence metadata; clients with deadlines, retry and breaker; REST kept for the public surface | R4 | Case submission survives IdentityEngine being down (degraded, not hung) and the trace shows the retry | 6–10 d |
| **R7** | Elsa runtime: `WorkflowDb` migrated, `optimafy-case-lifecycle` runs a real case from `case.activated` to CSG handover, workflow-status projection exposed for the case screen, CaseEngine consumer for `insuff.handed-to-qa` / `insuff.window-expired` | R1, R5 | One case completes the workflow; the case screen reads workflow state from the projection, and Elsa restarts mid-instance and resumes | 8–12 d |
| **R8** | ODS + ReadStore: projection hosts, replay tool, backfill procedure, OptimaPI cut over to ReadStore | R5, R7 | OptimaPI answers a status query with the case database unplugged | 10–15 d |
| **R9** | Reporting: analytics schema, scheduled definitions, dashboard dataset; the executive view reads only `OptimaFY_Analytics` | R8 | Every CXO dashboard tile resolves without touching a transactional database | 10–15 d |
| **R10** | Package Engine: bundle assembly from case + insufficiency documents, validation rules, package status on `fy.package.events`, CSG handover consumes the package id | R7 | A case with evidence produces a validated package that CSG accepts | 8–12 d |
| **R11** | DR: availability group, MirrorMaker 2, standby VMs from Bicep, replication monitoring, failover and failback runbooks, one rehearsed failover with measured RPO/RTO | R1, R5, R8 | A rehearsed regional failover measured on the clock, with the numbers written into the DR plan | 15–25 d |
| **R12** | Horizontal scale: leases for sweepers and outbox dispatchers (T16), evidence to object storage with retention and scanning (T17), Redis cache-aside for roster/templates/read store | R3, R8 | Two replicas of every host run concurrently with no duplicated attempts and no duplicated publishes | 8–12 d |

### D1. Milestones

| Milestone | Phases | What it means commercially |
|---|---|---|
| **M1 — Deployable** | R1–R3 | Production can be built, released and audited; schema changes are safe |
| **M2 — Observable and contract-safe** | R4–R6 | Incidents are diagnosable and internal calls fail predictably |
| **M3 — Orchestrated** | R7, R10 | The BPM engine is real, and the CSG package is produced by the platform |
| **M4 — Insight and resilience** | R8, R9, R11, R12 | OptimaPI, reporting and dashboards read projections; the platform survives a region loss and a replica count above one |

### D2. Critical path and sequencing notes

::: mermaid
flowchart LR
    R1[R1 migrations] --> R2[R2 CI/CD]
    R1 --> R5[R5 messaging]
    R2 --> R3[R3 security]
    R2 --> R4[R4 observability]
    R4 --> R5
    R4 --> R6[R6 gRPC]
    R5 --> R7[R7 Elsa runtime]
    R7 --> R8[R8 ODS + read store]
    R7 --> R10[R10 package engine]
    R8 --> R9[R9 reporting]
    R5 --> R11[R11 DR]
    R8 --> R11
    R3 --> R12[R12 scale-out]
    R8 --> R12
:::

1. **R1 first, always.** Every later phase changes schema or ships an artifact; without migrations each
   of them reopens the "drop the database" risk.
2. **R5 before R7.** Elsa's bookmarks and the event contracts both become load-bearing once workflows
   run. Versioning the events afterwards means re-running live instances.
3. **R8 before R9 and R11.** Reporting and DR both need a projection that can be rebuilt from the log;
   building them on transactional databases means rebuilding twice.
4. **R6 is independent of the business phases.** It can run in parallel with R5/R7 by a second engineer.
5. **R12 is last on purpose.** Nothing before it needs more than one replica; doing it early means
   inventing leases and cache invalidation for traffic that does not exist yet.

### D3. Risk register

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| Elsa 3.10 API or behaviour drifts while R7 is in flight | Medium | High (blocks M3) | Pin the package versions; keep `IWorkflowOrchestrator` as the only seam so the engine can be swapped without touching domain code; time-box a spike before committing to definitions |
| Migrations arrive after production data exists | Medium | High (data loss) | R1 is the first phase; until then no production database is created with `EnsureCreated` |
| Symmetric key leak before R3 lands | Low | High (full impersonation) | Rotate the committed development keys now; treat any environment built from this repository as non-production |
| Schema registry / compatibility checks block a needed change | Medium | Medium | `BACKWARD` compatibility plus a documented breaking-change procedure (new event type, dual-publish window) |
| ODS/ReadStore projections diverge from the write model | Medium | Medium (wrong dashboards, wrong client answers) | Replay tool from day one, a reconciliation query per projection, and a nightly count comparison in R8 |
| Procurement lag on SQL AG, Redis, Key Vault | High | Medium | Order in R1; every phase before R11 runs on a single SQL instance |
| DR rehearsal reveals an RPO/RTO the business will not accept | Medium | High | Measure in R11, publish the numbers, and let the business decide the target — do not promise numbers before the rehearsal |
| Scope creep from the CXO dashboard picture | High | Medium | Dashboards are R9 and read only `OptimaFY_Analytics`; a tile that needs a new write path is a new phase |
| Two services start writing the same projection | Low | High (dual writers) | Ownership table in B1 is the contract; a projection has exactly one writer |

## E. Documentation coverage

The programme mandates fifteen documents. This is where each one stands, and which phase closes it.

| # | Required document | Current home | State | Closes in |
|---|---|---|---|---|
| 1 | Solution architecture | [Solution architecture](01-Solution-Architecture) + this page | **Covered** | — |
| 2 | Application architecture | [Solution architecture](01-Solution-Architecture#layering-inside-a-service) | **Covered** | — |
| 3 | Component design (per service) | — | **Missing** — no per-service page (owns / endpoints / consumers / tables / failure modes) | R3 (cheap, do it alongside hardening) |
| 4 | Database design | [Operations](08-Operations) covers creation only | **Partial** — no entity model, keys, indexes or retention per database | R1 (the migrations make the model explicit) |
| 5 | API specification | [API reference](04-API-Reference) + generated Swagger | **Partial** — no checked-in OpenAPI artifact, no versioning policy | R2 (publish the JSON as a build artifact) |
| 6 | Kafka event catalogue | [Messaging and outbox](05-Messaging-and-Outbox) | **Partial** — topics and type names, no per-event payload schema | R5 (the registry becomes the catalogue) |
| 7 | gRPC service contracts | — | **Missing** — no gRPC exists | R6 |
| 8 | Workflow design | [Workflows (Elsa)](06-Workflows-Elsa) | **Partial** — definitions and timeline documented, runtime unproven | R7 |
| 9 | Security architecture | [Security model](07-Security-Model) + §C2 here | **Partial** — no threat model, no OIDC/mTLS design | R3 |
| 10 | Deployment architecture | [Deployment](11-Deployment) + §B2/§C2 here | **Partial** — no pipeline, no IaC, no DR topology | R2, R11 |
| 11 | DR plan | — | **Missing** | R11 |
| 12 | Installation and configuration guide | [Getting started](02-Getting-Started), [Operations](08-Operations), [Deployment](11-Deployment) | **Covered** | — |
| 13 | Developer guide | [Getting started](02-Getting-Started), `README.md` | **Partial** — no "add a service / add an event" walkthrough, no ADR folder | R2 |
| 14 | Testing strategy | [Testing](09-Testing) | **Partial** — inventory and gaps, no CI gate, no integration project | R2 |
| 15 | Operational runbook | [Operations](08-Operations), [Deployment](11-Deployment) | **Partial** — no alert-by-alert runbook, no DLQ replay, no failover procedure | R4, R5, R11 |

Deliberate choices in that table:

- **Nothing is marked "covered" that a new engineer could not act on.** 1, 2 and 12 are covered because
  they state rules and commands that are true today.
- **Migrations are documentation.** #4 is scheduled with R1 rather than written by hand: an EF model
  plus migrations describes the schema more reliably than prose, and it cannot drift.
- **The event catalogue moves into the registry** for the same reason — a schema the broker enforces
  beats a table in Markdown.
- **Per-service component pages (#3) are cheap and overdue.** Four headings each: owns, endpoints,
  consumes, fails how.

## F. Open decisions awaiting approval

Each question carries the default this page assumes. Until answered, the default governs the plan —
and answering one changes the plan, not the code, until the owning phase starts.

| # | Question | Default if unanswered | Affected |
|---|---|---|---|
| Q1 | **D2 deviation:** the code uses one physical database per service instead of one shared database. Adopt that as the architecture of record? | Keep database-per-service — DR, backup and ownership all depend on it | D2, §B4, R11 |
| Q2 | **Identity provider:** Microsoft Entra ID for workforce, or keep the in-house `IdentityEngine` issuer with RS256 keys? | Entra ID for workforce; IdentityEngine keeps the roster and stops issuing production tokens | T2, R3 |
| Q3 | **Token audience for the portals:** do SCE Portal and IMS_UI authenticate against the same tenant and audience (`optima-fy`)? | Yes — one audience, roles as today | R3 |
| Q4 | **OptimaPI read model ownership:** does this repository own and write `OptimaFY_ReadStore`, with OptimaPI reading it read-only? | Yes — this repo owns the writer, OptimaPI gets a read-only login | §B1, R8 |
| Q5 | **OptimaWH contract:** does OptimaWH call back into `IntegrationEngine`, or do we only push to its HTTP API? | Push to its existing HTTP API; no Kafka dependency on OptimaWH | §B1, R5 |
| Q6 | **CSG package format:** one bundle per case with a manifest, or per-document upload? | Bundle + manifest, validated against a CSG sample before R10 | R10 |
| Q7 | **RPO / RTO:** what does the business require per region, and per data set? | No number is claimed; R11 measures and publishes what is actually achieved | D6, R11 |
| Q8 | **Retention:** how long are evidence files, notifications and audit rows kept per customer/regulator? | No policy configured; R12 requires a per-customer value before go-live | T17, R12 |
| Q9 | **Tenancy:** one deployment per customer, or one shared deployment discriminated by `CustomerId`? | Shared, discriminated by `CustomerId` — which is what the per-customer SLA profiles already assume | §B4, R8, R9 |
| Q10 | **Kafka platform:** self-managed brokers on the VMs, or a managed Kafka-compatible service? | Self-managed, three brokers per region, MirrorMaker 2 to the standby | R5, R11 |

## G. Decision log

Recorded here so that a later change is a deliberate edit rather than a drift.

| ADR | Decision | Status |
|---|---|---|
| ADR-001 | One physical database per service, no cross-database access | Implemented, awaiting approval (Q1) |
| ADR-002 | Kafka with a transactional outbox; never a dual write to broker and database | Implemented |
| ADR-003 | REST/HTTPS on the public edge, gRPC on the internal network | Partially implemented — REST exists, gRPC is R6 |
| ADR-004 | Elsa is authoritative for workflow state; each engine is authoritative for its business result | Decided, not yet implemented (D5, R7) |
| ADR-005 | ODS, read store and analytics are pure projections, rebuildable by replay | Decided, not yet implemented (R8, R9) |
| ADR-006 | VMs with systemd in preference to containers/orchestration, until replica counts demand otherwise | Implemented (documented deployment) |
| ADR-007 | No shared DTOs between services: `.proto` for synchronous contracts, `EventTypes` for asynchronous ones | Decided, enforced from R5/R6 |
| ADR-008 | The cache is never authoritative and never decides a state transition | Decided, applies from R12 |

## Change log

| Date | Change |
|---|---|
| 2026-11-25 | Page created: target architecture as Mermaid, current-state assessment against D1–D8, debt register T1–T20, service boundaries, technology recommendations, phased roadmap R1–R12, documentation coverage, open decisions Q1–Q10 and the ADR log |











