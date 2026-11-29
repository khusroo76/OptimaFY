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
> *adapter* to them (`OptimaFY.IntegrationEngine`) and the read views `OptimaPI` needs — nothing
> else. `SCE Portal` and `IMS_UI` are external front-ends.

> **Decision of record — D2 and the ODS (approved 2026-11-25).** All engines write to **one shared
> SQL Server database, `OptimaFY`**, in a shared schema with *logical* ownership: each host maps only
> its own tables and is granted rights only on those tables. **The operational data store is that
> database** — there is no separate ODS host and no separate read store. OptimaPI and reporting read
> the shared database through a read-only login over stable views. `OptimaFY_Analytics` stays a
> separate, derived database written by ReportingEngine. What this costs — consolidation, a migrations
> history per context, the `ServiceDbContext` table-name collision, and grants — is worked through in
> [§B4](#b4-database-organisation) and scheduled as R1 and R8.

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

![OptimaFY_SA.png](/.attachments/OptimaFY_SA-a1b8661d-bba0-4909-a329-fc90d2c22821.png)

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

    subgraph DATA["Shared database (the ODS), analytics, cache"]
        SDB[("OptimaFY database<br/>SQL Server 2022 · shared schema<br/>= the operational data store")]
        AN[("OptimaFY_Analytics<br/>(planned)")]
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
    PI -->|"read-only login<br/>over ODS views"| SDB
    CE <--> BPM
    CE <--> BUS
    SP <--> BUS
    INS <--> BUS
    SLA <--> BUS
    NT <--> BUS
    PK <--> BUS
    RP <--> BUS
    WH <--> BUS
    CE --- SDB
    SP --- SDB
    INS --- SDB
    SLA --- SDB
    NT --- SDB
    PK --- SDB
    BPM --- SDB
    RP --- SDB
    SDB -.->|"ETL"| AN
    RP --- AN
    RP --- CA
    SDB --- CA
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
| Operational data store | The shared `OptimaFY` database itself — **no separate host to build** | **Decided** (there are seven databases today, not one) |
| Analytics store, cache | — | **Missing** (R9, R12) |
| Event bus | `OptimaFY.Core/Messaging` (Confluent.Kafka, `KafkaEventBus`, `KafkaConsumerBase`, transactional outbox) | **Built**; 10 topics + 10 `.dlq` |
| Databases | today one SQL Server database per host, `OptimaFY_<Host>`; target one `OptimaFY` database with logical ownership | **Built** (`EnsureCreated`) — consolidation is R1 |
| Elsa tables | Elsa's own `Elsa` schema inside `OptimaFY` when `Workflows:Enabled=true` | **Not created** (R7) |

The two things this diagram makes obvious: **the whole left half is built and the whole right half is
not** — with one exception that matters commercially. The ODS is not a store anyone has to build: it is
the shared database the platform already runs, so the missing work on the right (OptimaPI, reporting,
dashboards) starts from a **read-access layer** — views, a read-only login, query indexes — rather than
from a new pipeline. And *every* future component attaches to the same Kafka log, so the event
contracts, not the new services, are the expensive part.

## A. Current-state assessment

### A1. Stack as built

| Layer | Choice in the code | Evidence |
|---|---|---|
| Runtime | .NET 10 (`net10.0`), SDK pinned `10.0.404` with `rollForward: latestFeature` | `Directory.Build.props`, `global.json` |
| Language settings | C# latest, nullable enabled, implicit usings, warnings not treated as errors, no XML docs | `Directory.Build.props` |
| Package management | Central versions in `Directory.Packages.props`, transitive pinning **off** | `Directory.Packages.props` |
| Web | ASP.NET Core minimal APIs, `ProblemDetails`, `ApiResponse<T>` envelope, Swashbuckle 10.3.1 | `OptimaFY.Core/Web` |
| Persistence | EF Core 10.0.15 + SQL Server provider; one `DbContext` per host; `Microsoft.EntityFrameworkCore.Design` referenced by **all seven hosts**, so migrations can be generated without adding packages | `src/*/*.csproj` |
| Database topology | one physical database per host today (`OptimaFY_CaseEngine`, …); the approved target is **one shared `OptimaFY` database** that doubles as the ODS — see [§B4](#b4-database-organisation) | `appsettings.json`, `DatabaseExtensions` |
| Messaging | Confluent.Kafka 2.16.0, `KafkaEventBus`, `KafkaConsumerBase`, transactional outbox + inbox; in-memory bus fallback | `OptimaFY.Core/Messaging` |
| Workflow | Elsa 3.10.2 (`Elsa`, `.Http`, `.Scheduling`, `.Workflows.Api`, `.Persistence.EFCore.SqlServer`), optional behind `Workflows:Enabled` | `WorkflowExtensions` |
| Gateway | YARP 2.3.0, config-driven routes and clusters, `/gateway/routes` introspection | `OptimaFY.Gateway` |
| Security | HS256 JWT issued by IdentityEngine, policy-based authorization, internal API key handler, HMAC webhook signature | `OptimaFY.Core/Security` |
| Tests | xUnit 2.9.3 + EF Core InMemory provider, 184 tests in 9 folders | `tests/OptimaFY.Tests` |
| Local infrastructure | `docker-compose.yml` — SQL Server 2022 (14334), Kafka 3.9.1 KRaft (29092), Kafka UI (8090) | `docker-compose.yml` |
| Tooling | `scripts/dev-up.sh` (picks the arm64 overlay on Apple Silicon), `scripts/smoke.sh` (lifecycle against real SQL) | `scripts/` |

Not present anywhere in the repository — verified by search, not assumption: **gRPC**,
**OpenTelemetry**, **any cache**, **rate limiting**, **circuit breakers / resilience handlers**,
**EF migrations**, **Dockerfile**, **CI/CD pipeline**, **reporting**, **package assembly**, and any
**read-only access path** for OptimaPI. (The ODS is not on this list: per the approved decision it is
the shared database, not a component.)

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
[§F](#f-open-decisions-awaiting-approval)), **Approved** (decided, work scheduled and sequenced).

| # | Decision | Status | What exists | What is missing |
|---|---|---|---|---|
| D1 | Hybrid Kafka + gRPC | **Partial** | Kafka: outbox/inbox, 10 topics, `.dlq` per topic, consumer group per feed. Synchronous hops: HTTP + `X-Internal-Api-Key` | gRPC entirely; typed contracts; deadlines, retries and circuit breakers on synchronous hops |
| D2 | Shared database, shared schema, logical ownership — **the ODS is that database** | **Approved, not yet implemented** | Decision recorded 2026-11-25. Today: a physical database per service (`OptimaFY_<Host>`), no cross-database reads, cross-service data only over HTTP/Kafka — which is the *stricter* variant being replaced | One `OptimaFY` database, per-host logins granted on their own tables only, a migrations history per context, ODS views and a read-only login. Consolidated in R1, exposed for reads in R8 ([§B4](#b4-database-organisation)) |
| D3 | Multi-VM production deployment | **Partial** | `dotnet publish` per host, systemd unit template, config overlay, start order and health gates | No pipeline, no artifact versioning, no VM images or IaC, no automated rollout |
| D4 | Elsa BPM as orchestrator | **Partial** | `AddOptimaFyWorkflows`, four definition ids, two workflow classes, a custom HTTP activity, no-op fallback | Elsa has never run a case; the `Elsa` schema inside `OptimaFY` has never been created; no compensation or timeout proof |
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
| T1 | No migrations; `EnsureCreated` on every start | The first schema change is a manual drop-and-recreate. It is now **also the blocker for the shared database**: with no migration files every context falls through to `EnsureCreated`, which on a shared database creates only the first context's tables and silently creates nothing for the rest | `DbInitializer.InitializeAsync` prefers `MigrateAsync` **when pending migrations exist** and otherwise falls back to `EnsureCreated` — the plumbing is done, the migration files are not; `DatabaseOptions.EnsureCreated=true` everywhere | R1 (mandatory *before* the consolidation, not after) |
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
| T14 | Elsa runtime unproven; the `Elsa` schema has never been created | The orchestrator is a documented intention, not a capability | `Workflows:Enabled=false` everywhere | R7 |
| T15 | No case-side consumer for `insuff.handed-to-qa` / `insuff.window-expired` | The case and its insufficiency do not close together | no subscriber on `fy.insuff.events` in CaseEngine | R7 |
| T16 | Background loops have no lease (sweepers, outbox dispatchers) | Replicas duplicate work, so every host is pinned to one instance | `InsufficiencySweeper`, `SlaSweeper`, `OutboxDispatcher<T>` | R12 |
| T17 | Evidence on local disk | Not shared across replicas, not backed up with the row, no retention, no malware scan | `FollowUpEvidenceStore` | R12 |
| T18 | No analytics store, cache or reporting; no read-access path for OptimaPI | Dashboards would query the transactional tables directly and OptimaPI has nothing to read against. The ODS exists (the shared database) but has no sanctioned read surface | absent | R8 (views + read-only login), R9 (analytics), R12 (cache) |
| T19 | No CI/CD, no Dockerfile | A release is a human executing eleven documented steps | no `Dockerfile`, no pipeline | R2 |
| T20 | The in-memory bus is one flag away in production | Half the platform silently goes single-process and still looks healthy | `Kafka:Enabled=false` + `Messaging:UseInMemory=true` defaults | R2 (validate the flag at startup) |
| T21 | `ServiceDbContext` hard-codes the table names `OutboxMessages` and `InboxMessages` for every context | On one shared database every context would claim the same two tables: the migrations collide, and one service's rows would sit in another service's table — ownership gone at the first commit | `ServiceDbContext.ApplyOutboxModel` | R1 — name them per service (`CaseEngineOutboxMessages`, …) and give each context its own `__EFMigrationsHistory_<Service>` |

T2–T5 are one afternoon of work each and they are the ones an auditor will ask about first. T1 and T21
are the pair that gates everything else: **no consolidation and no first schema change is safe until
both are closed**, and both are R1.

## B. Target solution structure

### B1. Service boundaries

A service earns its own host only when it owns a **distinct write model** or a **distinct failure
mode**. Everything else is a module inside an existing service. Applying that test to the target
picture gives **three** new units — not twelve — because the ODS decision removes two that a
projection-per-store design would have needed.

| Existing unit | Owns (authoritative writes) | Publishes | Consumes | Synchronous surface |
|---|---|---|---|---|
| `OptimaFY.Gateway` | — (routing only) | — | — | `/gateway/routes` |
| `OptimaFY.IdentityEngine` | Agent roster, applicant accounts, token issuance, assignment lookup | `identity.agent-upserted`, `identity.agent-deactivated` | — | `/api/auth/token`, `/api/agents` |
| `OptimaFY.CaseEngine` | Case aggregate, state machine, spoke projection, CSG handover record | `fy.case.events` (15 types) | `fy.spoke.events` | `/api/cases/*` |
| `OptimaFY.SpokeEngine` | Education / employment / certification checks | `fy.spoke.events` | `fy.spoke.commands` | `/api/spokes/*` |
| `OptimaFY.InsuffEngine` | Insufficiency aggregate, follow-up plan, evidence metadata, audit trail | `fy.insuff.events` (11 types) | `fy.case.events`, `fy.notification.events` | `/api/insufficiencies/*` |
| `OptimaFY.CaseSlaEngine` | SLA clocks, bands, breach record | `fy.sla.events` | `fy.case.events` | `/api/sla/*` |
| `OptimaFY.NotificationEngine` | Templates, rendered messages, delivery attempts | `fy.notification.events` | `fy.notification.commands` | `/api/notifications/*` |
| `OptimaFY.IntegrationEngine` | CSG handover, OptimaWH push state, webhook acknowledgement | `fy.integration.events` | `fy.integration.commands` | `/api/integration/*` (public webhook) |

| Proposed unit | Owns | Publishes | Consumes | Why it is separate |
|---|---|---|---|---|
| `OptimaFY.Contracts.Grpc` (+ `protos/`) | Nothing — shared `.proto` contracts and generated clients/servers | — | — | A contract library, not a host; prevents each service inventing its own DTOs for the same call |
| `OptimaFY.ReportingEngine` | Analytics store, scheduled report definitions, generated report artifacts | `report.generated` | every `fy.*.events`, plus an ETL read of the shared database | Report schedules and heavy aggregation must not compete with case processing for SQL CPU |
| `OptimaFY.PackageEngine` | The document bundle CSG expects: assembly, validation, package status | `package.assembled`, `package.rejected` | `fy.case.events`, `fy.insuff.events` | It validates external document constraints that will change independently of case lifecycle |

Deliberately **not** separate services:

- **ODS / read-store host** — the ODS *is* the shared database (approved D2) and OptimaPI reads it
  through views. A projection host would copy data the platform already owns and add a second
  consistency problem to monitor. A denormalised read table, if one is ever needed, is an indexed view
  inside `OptimaFY`, owned by the service that owns the source rows.
- **Cache** — a capability (`IDistributedCache` + an invalidation hook) in front of the ODS views, not
  a bounded context.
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
│   ├── sql/migrate.sh               # applies every context's idempotent script to OptimaFY in one release step
│   └── sql/grants.sql               # one login per host, granted only on its own tables; read-only ODS login (R8)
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

**One database** (`OptimaFY`) holds every engine's tables plus Elsa's; **one derived database**
(`OptimaFY_Analytics`) holds the reporting star schema. Logical ownership — the core of D2 — is
enforced by SQL grants, not by convention, because a shared schema has no walls unless the logins
create them.

| Table(s) | Sole writer | Contents | Access |
|---|---|---|---|
| `Cases`, `CaseSpokeChecks` | CaseEngine | Case aggregate, spoke checks as an owned collection, CSG handover reference | `optimafy_case` — DML on its own tables |
| `SpokeChecks` | SpokeEngine | Check requests and provider responses | `optimafy_spoke` |
| `Insufficiencies`, `InsufficiencyAttempts`, `InsufficiencySlaProfiles`, `InsufficiencyFollowUpEvidence`, `InsufficiencyAuditTrail` | InsuffEngine | Insufficiencies, follow-up plan, evidence rows, SLA profiles, audit trail | `optimafy_insuff` |
| `SlaTimers` | CaseSlaEngine | SLA clocks, bands, breaches (one clock per case and kind) | `optimafy_sla` |
| `NotificationTemplates`, `NotificationMessages` | NotificationEngine | Templates, rendered messages, delivery attempts | `optimafy_notification` |
| `CsgHandovers` | IntegrationEngine | CSG handover, OptimaWH push state and the webhook acknowledgement (one row per case; the webhook is idempotent by state) | `optimafy_integration` |
| `Agents`, `Applicants` | IdentityEngine | Agent roster and applicant accounts | `optimafy_identity` |
| `Elsa.*` | Elsa runtime | Definitions, instances, bookmarks, execution log | `optimafy_workflow` |
| `dbo.vw_*` (the ODS views) | nobody — read-only | Case status, document state, SLA state, insufficiency state as OptimaPI and reporting need them | `optimafy_read` — `SELECT` on `dbo.vw_*` only |
| `OptimaFY_Analytics` | ReportingEngine | Facts, dimensions, report artifacts | its own database and login |

Rules that keep this workable:

- **Grants are the boundary.** `deploy/sql/grants.sql` creates one login per host and grants it
  `SELECT/INSERT/UPDATE/DELETE` on its own tables and on its own outbox/inbox tables — nothing else.
  Nobody is `db_datareader`; the only exception is `optimafy_read` over the `vw_*` views. Migrations run
  as a separate DDL login that no application uses.
- **One connection string, one name.** Every host resolves `ConnectionStrings:OptimaFY`; the
  `RequireConnectionString("CaseEngine")` call sites become `RequireConnectionString("OptimaFY")`. One
  secret to store, one to rotate.
- **One migrations history per context.** `__EFMigrationsHistory_CaseEngine`, `__EFMigrationsHistory_InsuffEngine`, …
  Seven service contexts plus Elsa cannot share one history table, and they do not need to: because no
  foreign key crosses a table group, each idempotent script applies independently and the deploy script
  can run them in any order.
- **Outbox and inbox tables are per service** (`CaseEngineOutboxMessages`, …). `ServiceDbContext`
  currently hard-codes the shared names (T21); it must take the prefix from the context.
- **No foreign key crosses a table group.** FKs live inside a domain; the cross-service link stays the
  `CaseId` in the event envelope. A shared FK would turn one service's delete into a platform outage.
- **No distributed transactions.** A shared database does not make the platform one transaction: each
  host commits only its own rows and publishes through its outbox. Two services writing one transaction
  would stop them being deployable and replayable separately — that is the distributed monolith D2
  exists to prevent, not the licence it grants.
- **Reads are separated from writes.** OptimaPI and reporting read `dbo.vw_*`, never base tables, so a
  schema refactor does not break them. Heavy reads are further isolated with Resource Governor
  (classifier on `APP_NAME()`, which the read-only login sets), so one bad report cannot starve case submission.
- **Referential integrity stops at the service boundary**, and so does backup arithmetic: one database
  means one restore point for everything except `OptimaFY_Analytics`, which is rebuildable and needs a
  baseline only.

## C. Technology recommendations

Guided by one constraint: **the existing stack is the default answer**. A new dependency is justified
only where the current stack cannot meet a decision (D1, D5, D6, D8) or fails an audit.

### C1. Platform and communication

| Concern | Recommendation | Why | Considered and not chosen |
|---|---|---|---|
| Runtime | Stay on .NET 10, keep `net10.0` central in `Directory.Build.props` | Current LTS, already proven by this suite | Upgrading per-project TFMs — splits the package graph for no benefit |
| Internal synchronous calls | `Grpc.AspNetCore` + `Grpc.Net.Client` + `Grpc.Tools`, HTTP/2 on the internal network | D1 asks for gRPC; typed contracts stop the DTO drift the two HTTP clients already show; streaming fits evidence and bulk lookups | OpenAPI-generated clients (already the status quo, no compile-time safety); WCF — no |
| Resilience on those calls | `Microsoft.Extensions.Http.Resilience` (Polly v8 pipeline) for the HTTP hops, gRPC deadlines + `RetryPolicy` on the client | A dead IdentityEngine must degrade, not hang case submission (T13) | Hand-rolled retry loops — that is how the current `Try/Catch` seams began |
| Event bus | Keep Confluent.Kafka 2.16.0 and the outbox/inbox as-is | It already satisfies at-least-once + idempotency; the broker is not the problem | RabbitMQ (loses the log and the replay we rely on to rebuild projections), Event Hubs (Kafka-compatible, viable on Azure, but couples local dev to a cloud resource) |
| Event governance | Confluent Schema Registry or Apicurio, Protobuf or JSON Schema, `BACKWARD` compatibility | T9: a rename today breaks a consumer silently | Convention-only governance — the current state |
| Cross-region events | Kafka MirrorMaker 2 (active → standby) | D6; keeps topic names and offsets per region | Application-level dual publish — two writers, one truth, endless reconciliation |
| Workflow | Elsa 3.10.x, pinned; its tables live in the `Elsa` schema inside `OptimaFY` and migrate with the release | D4/D5 and D2; already wired behind `Workflows:Enabled` | A separate database for Elsa's tables — a second restore point for one schema |

### C2. Data, security and operations

| Concern | Recommendation | Why | Considered and not chosen |
|---|---|---|---|
| Primary databases | **One** SQL Server 2022 database (`OptimaFY`) for every engine plus Elsa's schema; Always On availability group, synchronous inside the region, asynchronous to the standby region | D2 as approved, and D6 with the least new technology: one database is one restore point and one failover unit instead of seven | Database-per-service (what the code does today — seven restore points to reconcile); Cosmos DB / MongoDB — no relational workflow data, no AG story |
| Migrations | `dotnet ef migrations add <Name>` per context (the `Design` package is already referenced by all seven hosts), one idempotent script per context applied to `OptimaFY` in a single release step, `Database:EnsureCreated=false` outside Development | T1/T21; `DbInitializer` already prefers `MigrateAsync` when migrations exist | Running `EnsureCreated` in production — on a shared database it creates one context's tables and nothing for the rest |
| Cache | Redis (`Microsoft.Extensions.Caching.StackExchangeRedis`), cache-aside and short TTLs for roster, templates and read-store queries; invalidation driven by `identity.*` / `notification.*` events | Removes the roster hop from the case hot path once replicas > 1 | In-memory cache per host (diverges across replicas); caching case status (a cache must never decide a transition) |
| ODS read surface | `dbo.vw_*` views over the operational tables, `optimafy_read` with `SELECT` on those views only, covering indexes added for the documented OptimaPI queries, Resource Governor classifier on `APP_NAME()` | The ODS is the shared database (D2), so the work is exposure and load isolation, not a pipeline to build | Debezium CDC into a second store (couples every schema change to the pipeline); a bespoke projection host duplicating data the platform already owns |
| Analytics | `OptimaFY_Analytics` star schema ETL'd by ReportingEngine from the shared database; Power BI (or equivalent) reads it | Keeps heavy aggregation off the operational database and off the resource-governor path (T18) | Direct BI queries against `OptimaFY` — the thing that melts production |
| DR topology | One availability group for `OptimaFY`, asynchronous to the standby region, MirrorMaker 2 for Kafka. Note the licensing limit: a **readable** secondary needs Enterprise Edition, so on Standard the standby is a log-shipped, restored copy and read scale comes from a scheduled restore or transactional replication | D6; one database means one failover unit and one restore point | Per-service AGs (seven failover steps, seven points in time to reconcile); log shipping only, with no automatic failover |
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
| **R1** | Migrations and the shared database: table prefix per service in `ServiceDbContext` (T21), `InitialCreate` per `DbContext` with its own history table, one `OptimaFY` database, one `ConnectionStrings:OptimaFY`, `grants.sql` (one login per host, DDL login separate), idempotent scripts, `Database:EnsureCreated=false` outside Development, Elsa context included | — | A fresh environment is created by script only; two contexts migrate the same database without collision; a host using another host's login is refused by SQL | 5–8 d |
| **R2** | CI/CD: pipeline in `pipelines/`, per-host artifacts stamped from `Directory.Build.props`, migration job, `WebApplicationFactory` integration test project, startup validation that refuses `Messaging:UseInMemory=true` in a non-Development environment | R1 | A merge to `main` produces a deployable artifact set and a migration script with no manual step | 3–4 d |
| **R3** | Security hardening: RS256 / Entra ID, Key Vault, gateway header stripping + rate limits, Swagger off in production, bootstrap admin removed, key rotation runbook | R2 | `appsettings.json` contains no working credential; a request carrying `X-Internal-Api-Key` from the public edge is rejected | 4–6 d |
| **R4** | Observability: OTel SDK in `ServiceDefaults`, OTLP export, traces across HTTP → outbox → Kafka → consumer, metrics for outbox age, consumer lag, DLQ depth, breach count; alert rules + dashboards | R2 | One trace shows a case submission's outbox publish and the downstream consumer handling of it | 4–5 d |
| **R5** | Messaging productionisation: schema registry with compatibility checks, retry topic + DLQ replay tooling, bind `Outbox:PollInterval` (T11) or rename it, apply or delete `Messaging:TopicPrefix` (T12), lag alerts | R1, R4 | Removing a field from an event fails the compatibility check; a poisoned message is replayable from the DLQ without a redeploy | 5–8 d |
| **R6** | gRPC: `protos/` + `OptimaFY.Contracts.Grpc`, servers for agent lookup, case status, SLA clock and evidence metadata; clients with deadlines, retry and breaker; REST kept for the public surface | R4 | Case submission survives IdentityEngine being down (degraded, not hung) and the trace shows the retry | 6–10 d |
| **R7** | Elsa runtime: the `Elsa` schema migrated inside `OptimaFY`, `optimafy-case-lifecycle` runs a real case from `case.activated` to CSG handover, workflow-status projection exposed for the case screen, CaseEngine consumer for `insuff.handed-to-qa` / `insuff.window-expired` | R1, R5 | One case completes the workflow; the case screen reads workflow state from the projection, and Elsa restarts mid-instance and resumes | 8–12 d |
| **R8** | ODS access layer: `dbo.vw_*` views for case status, document state, SLA state and insufficiency state; `optimafy_read` login; covering indexes from the documented OptimaPI queries; Resource Governor classifier; OptimaPI cut over to the views; replay/rebuild procedure for `OptimaFY_Analytics` | R1, R7 | OptimaPI answers a status query against the views, and a `SELECT` from the read login fails against any base table | 5–8 d |
| **R9** | Reporting: `OptimaFY_Analytics` schema, ETL from the shared database, scheduled definitions, dashboard dataset; the executive view reads only the analytics server | R8 | Every CXO dashboard tile resolves without touching `OptimaFY` | 10–15 d |
| **R10** | Package Engine: bundle assembly from case + insufficiency documents, validation rules, package status on `fy.package.events`, CSG handover consumes the package id | R7 | A case with evidence produces a validated package that CSG accepts | 8–12 d |
| **R11** | DR: availability group, MirrorMaker 2, standby VMs from Bicep, replication monitoring, failover and failback runbooks, one rehearsed failover with measured RPO/RTO | R1, R5, R8 | A rehearsed regional failover measured on the clock, with the numbers written into the DR plan | 15–25 d |
| **R12** | Horizontal scale: leases for sweepers and outbox dispatchers (T16), evidence to object storage with retention and scanning (T17), Redis cache-aside for roster, templates and the ODS views | R3, R8 | Two replicas of every host run concurrently with no duplicated attempts and no duplicated publishes | 8–12 d |

### D1. Milestones

| Milestone | Phases | What it means commercially |
|---|---|---|
| **M1 — Deployable** | R1–R3 | Production can be built, released and audited; schema changes are safe |
| **M2 — Observable and contract-safe** | R4–R6 | Incidents are diagnosable and internal calls fail predictably |
| **M3 — Orchestrated** | R7, R10 | The BPM engine is real, and the CSG package is produced by the platform |
| **M4 — Insight and resilience** | R8, R9, R11, R12 | OptimaPI reads the ODS views, reporting and dashboards read the analytics database; the platform survives a region loss and a replica count above one |

### D2. Critical path and sequencing notes

::: mermaid
flowchart LR
    R1[R1 migrations + shared DB] --> R2[R2 CI/CD]
    R1 --> R5[R5 messaging]
    R1 --> R11[R11 DR]
    R2 --> R3[R3 security]
    R2 --> R4[R4 observability]
    R4 --> R5
    R4 --> R6[R6 gRPC]
    R5 --> R7[R7 Elsa runtime]
    R5 --> R11
    R7 --> R8[R8 ODS access layer]
    R7 --> R10[R10 package engine]
    R8 --> R9[R9 reporting]
    R3 --> R12[R12 scale-out]
    R8 --> R12
:::

1. **R1 first, always.** Every later phase changes schema or ships an artifact, and R1 is what turns
   seven databases into the one the approved decision requires. Without it every other phase reopens the
   "drop the database" risk *and* builds on a topology that is going away.
2. **R5 before R7.** Elsa's bookmarks and the event contracts both become load-bearing once workflows
   run. Versioning the events afterwards means re-running live instances.
3. **R8 before R9 and R12.** Reporting needs the views and the read-only path to exist before it has
   anything to ETL, and the cache in R12 fronts those views. DR (R11) does not wait for R8 — it waits
   for R1, because the topology is decided there.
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
| A service reaches into another service's tables now that the database is shared | High | High (hidden coupling, then an outage at the next schema change) | The grants in `grants.sql` make it a SQL error, not a code review; the R1 exit criterion proves it (a host using another host's login is refused); cross-service reads go through the ODS views or an API |
| Procurement lag on SQL AG, Redis, Key Vault | High | Medium | Order in R1; every phase before R11 runs on a single SQL instance |
| DR rehearsal reveals an RPO/RTO the business will not accept | Medium | High | Measure in R11, publish the numbers, and let the business decide the target — do not promise numbers before the rehearsal |
| Scope creep from the CXO dashboard picture | High | Medium | Dashboards are R9 and read only `OptimaFY_Analytics`; a tile that needs a new write path is a new phase |
| Two services start writing the same table group | Low | High (dual writers) | Ownership table in B4 is the contract, and the grants make the second writer fail on its first insert |

## E. Documentation coverage

The programme mandates fifteen documents. This is where each one stands, and which phase closes it.

| # | Required document | Current home | State | Closes in |
|---|---|---|---|---|
| 1 | Solution architecture | [Solution architecture](01-Solution-Architecture) + this page | **Covered** | — |
| 2 | Application architecture | [Solution architecture](01-Solution-Architecture#layering-inside-a-service) | **Covered** | — |
| 3 | Component design (per service) | — | **Missing** — no per-service page (owns / endpoints / consumers / tables / failure modes) | R3 (cheap, do it alongside hardening) |
| 4 | Database design | [Operations](08-Operations) covers creation only | **Partial** — no entity model, keys, indexes or retention per table group; the ownership map in §B4 is the start | R1 (the migrations make the model explicit) |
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
and answering one changes the plan, not the code, until the owning phase starts. **Answered rows stay
in the table** so that a later reader can see what was decided and when, instead of inferring it.

| # | Question | Default if unanswered | Affected |
|---|---|---|---|
| Q1 | **D2** — **answered 2026-11-25: one shared database, shared schema, logical ownership, and that database is the ODS.** No separate ODS or read-store host | — (answered) | D2, §B4, R1, R8, R11 |
| Q2 | **Identity provider:** Microsoft Entra ID for workforce, or keep the in-house `IdentityEngine` issuer with RS256 keys? | Entra ID for workforce; IdentityEngine keeps the roster and stops issuing production tokens | T2, R3 |
| Q3 | **Token audience for the portals:** do SCE Portal and IMS_UI authenticate against the same tenant and audience (`optima-fy`)? | Yes — one audience, roles as today | R3 |
| Q4 | **OptimaPI read model ownership** — **answered by Q1:** there is no read-store database. OptimaPI reads `dbo.vw_*` inside `OptimaFY` through the `optimafy_read` login, and this repository owns those views | — (answered) | §B4, R8 |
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
| ADR-001 | One shared SQL Server database (`OptimaFY`), shared schema, logical ownership enforced by per-host SQL grants; **the ODS is that database** — approved 2026-11-25 | Decided; implemented in R1 (the code still runs one database per service) |
| ADR-002 | Kafka with a transactional outbox; never a dual write to broker and database | Implemented |
| ADR-003 | REST/HTTPS on the public edge, gRPC on the internal network | Partially implemented — REST exists, gRPC is R6 |
| ADR-004 | Elsa is authoritative for workflow state; each engine is authoritative for its business result | Decided, not yet implemented (D5, R7) |
| ADR-005 | Analytics (`OptimaFY_Analytics`) is the only derived store: rebuildable by ETL and replay. There is no separate ODS or read-store database — the ODS is `OptimaFY`, exposed through views | Decided, not yet implemented (R8, R9) |
| ADR-006 | VMs with systemd in preference to containers/orchestration, until replica counts demand otherwise | Implemented (documented deployment) |
| ADR-007 | No shared DTOs between services: `.proto` for synchronous contracts, `EventTypes` for asynchronous ones | Decided, enforced from R5/R6 |
| ADR-008 | The cache is never authoritative and never decides a state transition | Decided, applies from R12 |
| ADR-009 | Sharing a database does not create a shared transaction: each host writes only its own tables and publishes through its outbox | Decided, enforced from R1 |

## Change log

| Date | Change |
|---|---|
| 2026-11-25 | Page created: target architecture as Mermaid, current-state assessment against D1–D8, debt register T1–T20, service boundaries, technology recommendations, phased roadmap R1–R12, documentation coverage, open decisions Q1–Q10 and the ADR log |
| 2026-11-25 | **D2 approved by the business: one shared database, and the ODS is that database.** Diagram, §A3, §A4 (T1 restated, T18 rewritten, T21 added), §B1 (5 → 3 new units), §B4 rewritten as an ownership map with grant-enforced boundaries, §C2 recommendations, R1/R8/R9/R11/R12, risk register, Q1/Q4 answered, ADR-001/ADR-005 rewritten and ADR-009 added |











