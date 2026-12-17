# Target architecture and gap analysis

This page is the bridge between the **approved target architecture** and the **code in this
repository**. It answers four questions in order:

1. What is actually built today, measured against the eight architecture decisions?
2. What has to be added, and where does it live in the solution?
3. Which technology do we use for each missing capability, and why that one?
4. In what order do we build it, and what are we accepting while we wait?

It is deliberately blunt. A gap that is not written down is a gap somebody will discover during an
incident.

> **Scope.** `OptimaQB` (**Optima Query Broker**) is **ours** — a new host in this solution
> (`OptimaFY.QueryBroker`) and the integration and orchestration engine between OptimaFY and the
> external webhook services. `OptimaWH` (a collection of webhook services belonging to an
> **independently owned, already-built client-facing integration project**) and `OptimaPI` (the
> external client integration API) **exist outside this repository** and are treated as external
> systems that this repository integrates with over HTTP. This repository owns `OptimaQB` and the ODS
> views that reporting and `OptimaQB` read. `SCE Portal` and `IMS_UI` are external front-ends.

> **Decision of record — D2 and the ODS (approved 2026-11-25).** All engines write to **one shared
> SQL Server database, `OptimaFY`**, in a shared schema with *logical* ownership: each host maps only
> its own tables and is granted rights only on those tables. **The operational data store is that
> database** — there is no separate ODS host and no separate internal read store. Reporting and
> `OptimaQB` read the shared database through a read-only login over stable views.
> `OptimaFY_Analytics` stays a separate, derived database written by ReportingEngine. What this costs —
> consolidation, a migrations history per context, the `ServiceDbContext` table-name collision, and
> grants — is worked through in [§B4](#b4-database-organisation) and scheduled as R1 and R8.

> **Decision of record — external clients never touch the ODS (Q11, 2026-11-25).** Integrated clients
> are served from a **dedicated client-serving database, `OptimaCacheDB`**, populated
> **asynchronously** by `OptimaQB` from Kafka case-stage events. **`OptimaPI` reads `OptimaCacheDB`
> and nothing else: there is no `OptimaPI → ODS` connection, no ODS view grant for `OptimaPI`, and no
> 3-part-name join from the client path.** The ODS keeps one reader class — reporting and `OptimaQB` —
> so a client traffic spike cannot become a case-processing incident: `OptimaQB`'s ODS reads are
> proportional to **case-stage changes**, while client query volume lands only on `OptimaCacheDB`.
> This corrects the earlier reading of D2 in which OptimaPI read ODS views directly: that relationship
> is **withdrawn**, not deferred. The flow is drawn below and specified as ADR-010; the work is R13.

> **Decision of record — `OptimaQB` is the only door to `OptimaWH` (Q16, 2026-11-29).** `OptimaWH` is a
> collection of webhook services in a **separately owned, already-built client-facing integration
> project**. It is integrated with, not absorbed: it has **no Kafka client, no ODS access, no
> `OptimaFY` connection string and no database login of any kind**. Everything it receives arrives as
> an **HTTP/HTTPS webhook request initiated by `OptimaQB`** — the new `OptimaFY.QueryBroker` host,
> which consumes the case-stage events, retrieves the case from the ODS views, prepares the
> client-facing payload, resolves the endpoint, invokes it, and records the delivery. `OptimaQB` is
> also the **sole writer of `OptimaCacheDB`**, because the store has to be fed by something that may
> read the ODS, and `OptimaWH` may not. One direction, one caller, one contract: specified as ADR-011
> and scheduled as R14, with the endpoint contract itself still open (Q17).

> **`OptimaCacheDB` is not the distributed cache.** `OptimaCacheDB` is a *database* that holds prepared
> client-facing case rows and is the client path's only source of truth for reads. The **distributed
> application cache** (Redis, R12) is a per-host performance device in front of internal reads: it is
> never a system of record, never serves external clients, and losing it costs latency, not data. They
> share a word and nothing else.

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

The picture below is the approved target state, kept as a committed drawing (embedded here and on
[Home](Home)) so it changes only when the architecture does. The two call-flow drawings live in
[The request path in four stages](#the-request-path-in-four-stages): a diagram is used where layout,
phase boundaries or the inside of a stage carry meaning a graph description would lose, and the
step-by-step tables that specify the behaviour stay in text, so a change to it is reviewable in the
same pull request as the code.

![OptimaFY_SA.png](/.attachments/OptimaFY_SA-2bdc7b96-7e98-4e99-9564-59e5276c2c5d.png)



### The two data flows

The diagram carries two flows that only touch in one place — the Kafka log — and that separation is
the point: **operational processing and external data consumption share an event contract, not a
database.** Flow A is `OptimaQB` doing the work; Flow B is *our* database serving the
client — and `OptimaWH` appears in neither as a reader of anything we own.

**Flow A — case-stage event to `OptimaWH` webhook (asynchronous trigger, synchronous egress)**

| Step | What happens | Where |
|---|---|---|
| 1 | A case moves: the aggregate raises `case.status-changed` (and `case.submitted` when the case is created) | CaseEngine domain → outbox, one `SaveChanges` |
| 2 | The outbox row is published to `fy.case.events` | `OutboxDispatcher<CaseDbContext>` → Kafka |
| 3 | `OptimaQB` consumes the event from its own consumer group; the inbox makes redelivery a no-op and `(CaseId, ChangedAt)` settles out-of-order arrivals | Kafka → OptimaQB |
| 4 | `OptimaQB` retrieves the case facts the payload needs from the **ODS views** — a point lookup by `CaseId` through `dbo.vw_*` as `optimafy_read`, never a base-table read and never a scan | OptimaQB → ODS |
| 5 | `OptimaQB` prepares the client-facing payload: map the internal stage onto the client-facing status (`PortalStatus`), attach reference and customer, apply the field allow-list (Q14), stamp `CorrelationId` and `traceparent` | OptimaQB |
| 6 | `OptimaQB` upserts the serving row into `OptimaCacheDB` **before** the push, so a client query can never be behind the notification it just received | OptimaQB → `OptimaCacheDB` |
| 7 | `OptimaQB` resolves the endpoint from its routing table and invokes the **`OptimaWH` webhook over HTTPS** with an idempotency key; every attempt is a row in `WebhookDeliveries` (endpoint, key, status code, latency, correlation id) | OptimaQB → OptimaWH |
| 8 | `OptimaWH` receives the prepared payload and runs it through its own project's client-delivery logic. It consumes no Kafka, reads no ODS and holds no database login of ours | OptimaWH (its own infrastructure) |
| 9 | On 5xx or timeout `OptimaQB` retries with backoff and jitter; exhaustion writes a failure event to `fy.integration.events` and parks the delivery for replay. A 4xx is a contract error — alerted, not retried | OptimaQB → `fy.integration.events` + `.dlq` |

**Flow B — external client query (synchronous, read-only)**

| Step | What happens | Where |
|---|---|---|
| 1 | An integrated client sends a case-status query | Client → OptimaPI |
| 2 | OptimaPI authenticates the caller, authorises the requested case, and reads the prepared row | OptimaPI → `OptimaCacheDB` |
| 3 | `OptimaCacheDB` returns the prepared case data | `OptimaCacheDB` → OptimaPI |
| 4 | OptimaPI formats the response in its agreed contract and returns it | OptimaPI → Client |

**Arrow legend.** Every numbered arrow above maps onto the categories this page must keep distinct:

| Arrow | Category | Direction |
|---|---|---|
| ① | Event consumption — a case-stage change arrives from Kafka | bus → OptimaQB |
| ② | Case data retrieval — read-only `dbo.vw_*`, one point lookup per event; the same arrow carries the delivery-ledger tables OptimaQB owns | OptimaQB → ODS |
| ③ | Cache projection — the serving row is written **before** the client is told anything | OptimaQB → `OptimaCacheDB` |
| ④ | Webhook invocation — prepared payload, HTTPS, idempotency key, retries, delivery ledger | OptimaQB → OptimaWH |
| ⑤ | Client API request — authenticated, rate-limited, no database work yet | client → OptimaPI |
| ⑥ | Database read — read-only login, `OptimaCacheDB` only | OptimaPI → `OptimaCacheDB` |
| ⑦ | Prepared case data — the only rows OptimaPI can see | `OptimaCacheDB` → OptimaPI |
| ⑧ | API response — formatted, enveloped, stable error codes | OptimaPI → client |
| ⑨ | Reconcile read — scheduled, capped, ODS **views** only; **never on the client query path** (Q12) | ODS → OptimaQB |
| — | Event publishing (engines → bus), Elsa orchestration and the gateway route to OptimaQB's own endpoints are drawn unnumbered because they are unchanged | engines ↔ bus, CaseEngine ↔ Elsa, gateway → OptimaQB |

Three edges are **deliberately absent** and must stay absent: `OptimaWH → Kafka`, `OptimaWH → ODS` and
`OptimaPI → ODS`. Each one has an owner who would have to hold a credential it must not hold, which is
why absence here is checkable in `grants.sql` rather than a matter of review discipline.

> **Main database protection — mandatory, not an optimisation.** The ODS answers exactly two reader
> classes: the engines that own it, and the read-only internal surface (`optimafy_read` over
> `dbo.vw_*`) used by the reporting ETL and by `OptimaQB`'s per-event retrieval and reconcile. It has
> **no** external client access, **no** `OptimaPI` connection, and **no** path where client query volume
> becomes ODS load: `OptimaQB`'s reads scale with **case-stage changes** (one indexed point lookup per
> event), while a client refresh storm lands entirely on `OptimaCacheDB`. Every client read is served
> from `OptimaCacheDB`, and the only links between the two stores are the Kafka log and `OptimaQB`'s
> controlled write. If a future requirement needs a client to read something the cache does not hold,
> the answer is a **new cache table fed by an event** — not a new ODS grant and not a new party with a
> database login.



| Target box | Where it lives | State |
|---|---|---|
| API Gateway | `src/OptimaFY.Gateway` (YARP, 11 routes including `/api/applicant/{**catch-all}`, `/api/insufficiencies/{**catch-all}`, `/api/v1/{**catch-all}`, `/gateway/routes`) | **Built**, not hardened |
| Elsa BPM | `OptimaFY.Core/Workflows` (`AddOptimaFyWorkflows`, definitions `optimafy-case-lifecycle`, `-insufficiency-escalation`, `-qa-handover`) | **Wired, disabled by default, never run** |
| CaseEngine, SpokeEngine, InsuffEngine, CaseSlaEngine, NotificationEngine | one web host each, ports 5081–5085 | **Built** |
| OptimaQB — Optima Query Broker | **New host** `src/OptimaFY.QueryBroker` — Kafka consumer, ODS view reads, payload preparation, webhook egress with retries and a delivery ledger, cache projection | **Missing** (R13 store, R14 engine) |
| OptimaWH | external system, **webhook endpoints only** — no Kafka client, no ODS access, no database login | **Exists elsewhere** as an independently owned client-facing project; this repo holds no part of the relationship — the CSG handover and its acknowledgement webhook went with `OptimaFY.IntegrationEngine` in C0 (the handover never had a live endpoint), and the push towards the client side is R14 |
| OptimaPI | external system, reads `OptimaCacheDB` only | **Exists elsewhere**; no ODS dependency, no ODS grant, no code in this repository |
| Package Engine | — | **Missing** |
| Reporting Engine | — | **Missing** |
| Operational data store | The shared `OptimaFY` database itself — **no separate host to build** | **Decided** (there are seven databases today, not one) |
| `OptimaCacheDB` (client serving) | Separate database, written by `OptimaQB` (R13), read by OptimaPI — the writer is in this repository, the reader is not | **Missing** (R13) |
| Analytics store, distributed cache | — | **Missing** (R9, R12) |
| Event bus | `OptimaFY.Core/Messaging` (Confluent.Kafka, `KafkaEventBus`, `KafkaConsumerBase`, transactional outbox) | **Built**; 10 topics + 10 `.dlq` |
| Databases | today one SQL Server database per host, `OptimaFY_<Host>`; target one `OptimaFY` database with logical ownership | **Built** (`EnsureCreated`) — consolidation is R1 |
| Elsa tables | Elsa's own `Elsa` schema inside `OptimaFY` when `Workflows:Enabled=true` | **Not created** (R7) |

The two things this diagram makes obvious: **the whole left half is built and the whole right half is
not** — with one exception that matters commercially. The ODS is not a store anyone has to build: it is
the shared database the platform already runs, so the missing work on the right (reporting,
dashboards) starts from a **read-access layer** — views, a read-only login, query indexes — rather than
from a new pipeline. The client path is the opposite: it is a **new store with a new contract**
(`OptimaCacheDB`, R13) *and* a new engine to fill and serve it (`OptimaQB`, R14), precisely so that
external query volume never lands on that same read layer while the external webhook project stays
outside our blast radius. And *every* future component attaches to the same Kafka log, so the event
contracts, not the new services, are the expensive part.

### The request path in four stages

The two drawings below show the same target twice: first the **whole request path**, split into the
four stages it is organised into, then a **double-click on stage 2**, where the orchestrator and the
business engines meet. They stay as pictures rather than Mermaid because their value is the layout —
which phase a box belongs to, what is inside stage 2, and where the client boundary is drawn.

![OptimaFY_Request_01.png](/.attachments/OptimaFY_Request_01.png)

*Four stages, three phases.* Colour is the **phase**, not the owner. **Blue** is the operational
transaction, steps 1–5: gateway, orchestrator, engines, and one commit per host. **Orange** is the
event-driven preparation, steps 6–10: Kafka, `OptimaQB`, the ODS read, the `OptimaCacheDB` projection
and the webhook to `OptimaWH`. **Green** is the isolated read serving, steps 11–14: an external client
asks `OptimaPI` for a case and is answered from `OptimaCacheDB`, with no operational store on the
query path. The box in the top right is the rule the whole right half exists to enforce — **zero
direct external client queries on the operational data store**.

What each stage is today:

| Stage | Picture | State |
|---|---|---|
| 1 — Request ingestion and routing | SCE Portal / IMS_UI → `OptimaFY.Gateway` (TLS, authentication, rate limiting, correlation id) | **Built** — 7 YARP routes; auth hardening and rate limiting are R6 |
| 2 — Workflow orchestration and operational processing | Core orchestrator + CaseEngine, ChecksEngine, InsuffEngine, CaseSlaEngine, NotificationEngine → the operational stores | **Built**, with two gaps: orchestration runs disabled by default (`Workflows:Enabled=false`, D5) and dispatch is HTTP + Kafka, not gRPC yet (R6) |
| 3 — Asynchronous event bus and data enrichment | Kafka `fy.case_stage.changed` → `OptimaQB` → ODS read → `OptimaCacheDB` write + `OptimaWH` webhook | **Missing** — `OptimaQB` is the new `OptimaFY.QueryBroker` host (R13 store, R14 engine) |
| 4 — External client query and fast data serving | `OptimaPI` → `OptimaCacheDB`, 200 with pre-computed case data | **Missing** — the store is R13; the caller exists outside this repository (ADR-010) |

> **The `OptimaFY Database (ODS)` box is drawn as one database** because that is the approved
> topology (ADR-001, [§B4](#b4-database-organisation)). The release still creates **one database per
> engine** — `OptimaFY_OptimumCore`, `OptimaFY_CaseEngine`, `OptimaFY_SpokeEngine`,
> `OptimaFY_InsuffEngine`, `OptimaFY_CaseSlaEngine`, `OptimaFY_NotificationEngine` — so until the
> consolidation in R1 lands, read that box as *the operational stores collectively*. Nothing else in
> the picture depends on it being one database: stage 3 reads the store through **views**, and views
> can be pointed at whichever databases hold the tables.

#### Stage 2 in detail

![OptimaFY_Engine_01.png](/.attachments/OptimaFY_Engine_01.png)

*Stage 2, zoomed.* The **main core orchestrator** on the left is Elsa's half of ADR-004: the workflow
definition and instance, the authoritative workflow state and context, the step coordinator that
dispatches, retries and compensates, and the timer/escalation scheduler. It owns **when** something
must happen. The **business engines** in the middle own **what** happened, each dispatched its own
task (3a–3e) and each writing its result to the operational store in step 4 before publishing its
state change to the event bus in step 5 (`fy.events`, `fy.commands`, `fy.case_stage.changed`).
PackageEngine and ReportingEngine are drawn grey because they are planned, not built. The right-hand
column is the communication contract: gRPC inside the platform, Kafka between stages, and VMs or
container pods depending on load.

> In today's code the orchestrator holds no state of its own: `Workflows:Enabled=false` registers
> `NoOpWorkflowOrchestrator`, and the case state machine inside CaseEngine stays authoritative. That
> is exactly the gap D5/R7 closes — see [Workflows (Elsa)](06-Workflows-Elsa).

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
| Security | HS256 JWT issued by OptimumCore, PBKDF2 password sign-in with lockout and a single-use OTP challenge, policy-based authorization, internal API key handler | `OptimaFY.Core/Security`, `OptimaFY.OptimumCore/Application` |
| Tests | xUnit 2.9.3 + EF Core InMemory provider, 606 tests in 13 folders | `tests/OptimaFY.Tests` |
| Local infrastructure | `docker-compose.yml` — SQL Server 2022 (14334), Kafka 3.9.1 KRaft (29092), Kafka UI (8090) | `docker-compose.yml` |
| Tooling | `scripts/dev-up.sh` (picks the arm64 overlay on Apple Silicon), `scripts/smoke.sh` (lifecycle against real SQL) | `scripts/` |

Not present anywhere in the repository — verified by search, not assumption: **gRPC**,
**OpenTelemetry**, **any cache**, **rate limiting**, **circuit breakers / resilience handlers**,
**EF migrations**, **Dockerfile**, **CI/CD pipeline**, **reporting**, **package assembly**, any
**client-serving projection** into `OptimaCacheDB`, any **outbound webhook adapter** with retries or a
delivery ledger, and any **host that reads the ODS through the read surface**. The surface itself is no
longer absent: `deploy/sql/ods_read_surface.sql` commits the four `dbo.vw_*` views and their covering
indexes, and `ods_read_login.sql` commits the `optimafy_read` grants — but no pipeline applies them and
no reader is connected, so R8 is still open. The constants
`integration.optimawh-push-requested` / `-pushed` / `-failed` exist in `EventTypes`, but no handler
publishes or consumes them today — `OptimaQB` is the host that will.
(The ODS is not on this list: per the approved decision it is the shared database, not a component —
and the client path never reads it, by design.)

Two pins in `Directory.Packages.props` are never referenced:
`Microsoft.AspNetCore.Identity.EntityFrameworkCore` and `Microsoft.AspNetCore.Mvc.Testing`. The first
confirms OptimumCore is a hand-rolled roster rather than ASP.NET Identity; the second means there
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
| D2 | Shared database, shared schema, logical ownership — **the ODS is that database**; external clients are served from `OptimaCacheDB`, never from it | **Approved, not yet implemented** | Decision recorded 2026-11-25. Today: a physical database per service (`OptimaFY_<Host>`), no cross-database reads, cross-service data only over HTTP/Kafka — which is the *stricter* variant being replaced | One `OptimaFY` database, per-host logins granted on their own tables only, a migrations history per context, ODS views and a read-only login **for reporting and `OptimaQB` only**. Consolidated in R1, exposed in R8; the client path is `OptimaCacheDB` (R13) fed by `OptimaQB` (R14), with no OptimaPI-to-ODS dependency and no `OptimaWH` database credential anywhere ([ADR-010, ADR-011](#g-decision-log)) |
| D3 | Multi-VM production deployment | **Partial** | `dotnet publish` per host, systemd unit template, config overlay, start order and health gates; `scripts/release.sh` packages a versioned, checksummed artifact (`v<version>-build<build>` tag, build number stamped into every assembly) with the database scripts inside it | No pipeline, no VM images or IaC, no automated rollout |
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
| T3 | Committed development secrets (`Jwt:SigningKey`, `InternalAuth:ApiKey`) | A repository reader can call internal endpoints | every `appsettings.json` | R3 |
| T4 | Gateway forwards `X-Internal-Api-Key` and enforces no rate limit | A public caller can present the internal key and bypass role checks; no burst protection | `ReverseProxy` config, no `AddRateLimiter` | R3 |
| T5 | Swagger always mounted | The whole API surface is disclosed in production | `UseOptimaFyPipeline(exposeSwagger: true)` default | R3 |
| T6 | Bootstrap administrator (`OptimumCore:Bootstrap`) | A seeded admin with a known credential | `AccessBootstrap` | R3 |
| T7 | No OpenTelemetry | Cross-service diagnosis is log-grepping by correlation id | no OTel packages | R4 |
| T8 | No alerting on Kafka lag, outbox backlog or DLQ depth | Silent stalls: events pile up and nobody notices until a case stops moving | no metric export | R4/R5 |
| T9 | Event schemas are agreed by convention, not versioned; no registry | A field rename breaks a consumer still on the previous release | `EventEnvelope`, `EventTypes` constants | R5 |
| T10 | Retry is in-process only; no retry topics | A poison message blocks its partition until someone intervenes | `KafkaConsumerBase` | R5 |
| T11 | `Outbox:PollInterval` is never bound (`OutboxOptions` reads `PollIntervalMs`) | Operators tune a key that does nothing | `OutboxOptions`, `appsettings.json` | R5 (small) |
| T12 | `Messaging:TopicPrefix` exists but `KafkaEventBus` ignores it | Two environments on one cluster read each other's events | `KafkaEventBus` | R5 (small) |
| T13 | No gRPC; synchronous calls carry no deadline or breaker | A slow OptimumCore stalls case submission with a fixed 10 s timeout and no fallback | `AgentDirectoryClient`, workflow HTTP activities | R6 |
| T14 | Elsa runtime unproven; the `Elsa` schema has never been created | The orchestrator is a documented intention, not a capability | `Workflows:Enabled=false` everywhere | R7 |
| T15 | No case-side consumer for `insuff.handed-to-qa` / `insuff.window-expired` | The case and its insufficiency do not close together | no subscriber on `fy.insuff.events` in CaseEngine | R7 |
| T16 | Background loops have no lease (sweepers, outbox dispatchers) | Replicas duplicate work, so every host is pinned to one instance | `InsufficiencySweeper`, `SlaSweeper`, `OutboxDispatcher<T>` | R12 |
| T17 | Evidence on local disk | Not shared across replicas, not backed up with the row, no retention, no malware scan | `FollowUpEvidenceStore` | R12 |
| T18 | No analytics store, cache or reporting; no sanctioned ODS read surface | Dashboards would query the transactional tables directly and the reporting ETL has no stable views to read. The ODS exists (the shared database) but exposes no read surface | views, indexes and reader login committed as DDL (`deploy/sql/`), not applied; no reader | R8 (apply the views + read-only login), R9 (analytics), R12 (cache) |
| T19 | No CI/CD, no Dockerfile | A release is a human executing eleven documented steps | no `Dockerfile`, no pipeline | R2 |
| T20 | The in-memory bus is one flag away in production | Half the platform silently goes single-process and still looks healthy | `Kafka:Enabled=false` + `Messaging:UseInMemory=true` defaults | R2 (validate the flag at startup) |
| T21 | `ServiceDbContext` hard-codes the table names `OutboxMessages` and `InboxMessages` for every context | On one shared database every context would claim the same two tables: the migrations collide, and one service's rows would sit in another service's table — ownership gone at the first commit | `ServiceDbContext.ApplyOutboxModel` | R1 — name them per service (`CaseEngineOutboxMessages`, …) and give each context its own `__EFMigrationsHistory_<Service>` |
| T22 | No client-serving path and no integration engine: nothing projects case state into a store an external client is allowed to read, and nothing calls the `OptimaWH` webhooks | OptimaPI's only source for a client query would be the ODS — the one dependency the architecture forbids — and the client-facing integration project would have to consume our Kafka log to learn anything. Either way a client-facing concern lands inside our operational infrastructure | `case.status-changed` is published and no consumer outside the engines subscribes to it; there is no `OptimaCacheDB` schema, writer or contract anywhere; `integration.optimawh-push-requested` has neither publisher nor handler | R13 (store + projection) and R14 (`OptimaQB` host + webhook egress), plus a contract test that fails if OptimaPI is configured with an ODS connection string |
| T23 | ~~`case.status-changed` carries `CaseId, From, To, Status, PortalStatus, ChangedAt` — no `ReferenceNumber`, `CustomerId` or applicant identity~~ | **Withdrawn 2026-11-29.** The reader of the event is now `OptimaQB`, which retrieves reference and customer from the ODS views (step 4 of Flow A), so the event no longer has to carry identity for the client path. Enriching the payload was a prerequisite of the *old* design, where a third-party consumer had no ODS access | `CaseEventPayloads.CaseStatusChangedPayload`, raised in `CaseFile.MoveTo`; `case.submitted` carries `ReferenceNumber` and `ApplicantId` | None — the payload stays as it is. If a future consumer ever needs identity without ODS access, that is a new debt row and a new event version, not a silent widening of this one |
| T24 | No outbound webhook adapter: the `OptimaWH` push exists as three event constants and nothing else — no HTTP client, no idempotency key, no retry policy, no delivery ledger | A 20-second `OptimaWH` outage silently loses a client notification; a retry re-sends an update whose acceptance nobody recorded; "did client X ever get told?" can only be answered by grepping logs | `EventTypes.IntegrationWhPushRequested` / `-WhPushed` / `-WhFailed` have no publisher and no handler; the one host that held an outbound HTTP client (`IntegrationEngine`'s `CsgGateway`) was deleted in C0 and nothing replaced it; no `WebhookDeliveries` table exists | R14 — `OptimaQB` host, `HttpClient` + resilience pipeline, idempotency key, `WebhookDeliveries` ledger, DLQ and replay |

| T25 | Session revocation: `CoreUserSessions` (refresh-token hash only), `POST /auth/refresh` rotation with replay detection, `logout` writing `CoreTokenDenylist`, and `deactivate` / password reset / role change revoking the subject's sessions | The **refresh** chain dies with the session, but the access token already in a browser keeps working until `exp`: the denylist is keyed on a `jti` somebody signed out, and a session row does not record the jtis minted under it | `AuthSessions`, `CoreUserSession`, `CoreTokenDenylist`, `ITokenDenylist` consulted by the shared JWT validation — all shipped and test-pinned (`AuthSessionTests`) | T25 is closed for the refresh half; the in-flight half needs a per-subject "revoked before" mark (or a jti set per session) compared against `iat` |
| T26 | `OptimumCore:Auth:AllowDevOtpResponse` ships as `true` in the development `appsettings.json`, and the one-time code is issued *after* a successful password sign-in rather than in place of it | A host deployed with the development file lets any caller read a live one-time code out of the sign-in response — and even with the flag off, the code is decorative because the password step already returned a working token | `AuthOptions.AllowDevOtpResponse`, `PasswordSignIn.SignInAsync`, `appsettings.json`; `verify-otp` is the only consumer of a challenge | R3 — `false` everywhere but a demo (it is in the go-live checklist), and step 1 returns a challenge instead of a token once a delivery channel exists ([Roadmap](10-Roadmap-and-Known-Gaps#12-the-second-factor-is-issued-but-not-required-and-nothing-delivers-it)) |

T2–T5 are one afternoon of work each and they are the ones an auditor will ask about first. T25 and T26
join them: "we deactivated the user" and "sign-in needs a second factor" are both claims a reviewer will
test by asking an ex-employee to keep using their browser tab. T1 and T21
are the pair that gates everything else: **no consolidation and no first schema change is safe until
both are closed**, and both are R1. T22 and T24 are the client-path pair: the store is new and the
egress does not exist, so neither can be deferred past the first integrated client — and T24 is the one
that turns "we sent it" into evidence, which is what a client dispute asks for.

## B. Target solution structure

### B1. Service boundaries

A service earns its own host only when it owns a **distinct write model** or a **distinct failure
mode**. Everything else is a module inside an existing service. Applying that test to the target
picture gives **four** new units — not twelve — because the ODS decision removes two that a
projection-per-store design would have needed, and the webhook decision removes a third that an
"OptimaWH joins our platform" design would have needed.

| Existing unit | Owns (authoritative writes) | Publishes | Consumes | Synchronous surface |
|---|---|---|---|---|
| `OptimaFY.Gateway` | — (routing only) | — | — | `/gateway/routes` |
| `OptimaFY.OptimumCore` | User directory (users, roles, permissions, org hierarchy), client and agreement configuration, check catalogue, token issuance, assignment lookup | `identity.agent-upserted`, `identity.agent-deactivated` | — | `/api/auth/*`, `/api/agents`, `/api/core/*` |
| `OptimaFY.CaseEngine` | Case aggregate, state machine, spoke projection, finalisation | `fy.case.events` (15 types) | `fy.spoke.events` | `/api/cases/*` |
| `OptimaFY.SpokeEngine` | Education / employment / certification checks | `fy.spoke.events` | `fy.spoke.commands` | `/api/checks/*` (deprecated alias `/api/spokes/*`) |
| `OptimaFY.InsuffEngine` | Insufficiency aggregate, follow-up plan, evidence metadata, audit trail | `fy.insuff.events` (11 types) | `fy.case.events`, `fy.notification.events` | `/api/insufficiencies/*` |
| `OptimaFY.CaseSlaEngine` | SLA clocks, bands, breach record | `fy.sla.events` | `fy.case.events` | `/api/sla/*` |
| `OptimaFY.NotificationEngine` | Templates, rendered messages, delivery attempts | `fy.notification.events` | `fy.notification.commands` | `/api/notifications/*` |

| Proposed unit | Owns | Publishes | Consumes | Why it is separate |
|---|---|---|---|---|
| `OptimaFY.QueryBroker` (**OptimaQB**) | Webhook delivery ledger (`WebhookDeliveries`), endpoint routing table, client payload templates, cache-projection checkpoints | `fy.integration.events` (delivery results) | `fy.case.events`, `fy.integration.commands` | It is the only component allowed to reach `OptimaWH` and the only writer of `OptimaCacheDB`. Its failure mode — an external endpoint refusing, throttling or changing shape — is nothing like an engine's, and its retry/backlog behaviour must be tunable without redeploying case processing. R14, with the projection in R13 |
| `OptimaFY.Contracts.Grpc` (+ `protos/`) | Nothing — shared `.proto` contracts and generated clients/servers | — | — | A contract library, not a host; prevents each service inventing its own DTOs for the same call |
| `OptimaFY.ReportingEngine` | Analytics store, scheduled report definitions, generated report artifacts | `report.generated` | every `fy.*.events`, plus an ETL read of the shared database | Report schedules and heavy aggregation must not compete with case processing for SQL CPU |
| `OptimaFY.PackageEngine` | The document bundle a finalised case hands over: assembly, validation, package status | `package.assembled`, `package.rejected` | `fy.case.events`, `fy.insuff.events` | It validates external document constraints that will change independently of case lifecycle |

Deliberately **not** separate services:

- **ODS / internal read-store host** — the ODS *is* the shared database (approved D2). Reporting, and
  `OptimaQB`'s retrieval and reconcile, read it through `dbo.vw_*` with a read-only login; a projection
  host that copied the operational tables *internally* would add a second consistency problem for no
  isolation gain, because those readers are batch and point-lookup workloads, not customers.
- **A second host for the `OptimaCacheDB` projection** — the store is separate (its readers are
  customers with their own volume, SLAs and schema expectations) but the writer is **not** a new unit:
  it is `OptimaQB`, which already has the event, the ODS read and the transformed payload in memory.
  Splitting the projection out would mean a second consumer of the same topic and a second copy of the
  mapping rules.
- **Cache** — a capability (`IDistributedCache` + an invalidation hook) in front of the ODS views, not
  a bounded context, and never the client path (see the callout at the top of this page).
- **Scheduler** — Elsa already owns timers; a second scheduler is a second source of truth.
- **Audit** — already an append-only table inside the owning service (Insufficiency audit trail) and
  the Kafka log; a separate audit service adds a network hop to every write.
- **OptimaWH as one of our services** — it is an independently owned, already-built client-facing
  project. Absorbing it would put its release cadence, its client contracts and its incidents inside
  this repository's blast radius. It stays external and webhook-only (ADR-011), and `OptimaQB` owns the
  whole of the push: payload preparation, endpoint resolution, signing, retries and the delivery
  ledger. The former *inbound* half — the CSG handover and its acknowledgement webhook — was
  decommissioned in C0: nothing ever published a handover, so the endpoint could only acknowledge a
  table nobody wrote.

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
│   ├── sql/ods_read_surface.sql     # COMMITTED (R8) — the four dbo.vw_* views and their covering indexes
│   ├── sql/ods_read_login.sql       # COMMITTED (R8) — optimafy_read login/user, SELECT on those views only
│   └── sql/grants.sql               # one login per host, granted only on its own tables; read-only ODS login for reporting and OptimaQB (R8); optimacache_writer for OptimaQB; no OptimaPI login and no OptimaWH login at all
├── pipelines/azure-pipelines.yml    # NEW — build → test → package → migrate → deploy
├── protos/                          # NEW — .proto shared by gRPC contracts (R6)
├── docs/wiki/                       # this wiki (source of truth)
├── scripts/                         # dev-up.sh, smoke.sh
├── src/
│   ├── OptimaFY.Core/               # domain, persistence, messaging, security, web, workflows
│   ├── OptimaFY.Contracts.Grpc/     # NEW (R6) — generated server/client from protos/
│   ├── OptimaFY.Gateway/
│   ├── OptimaFY.OptimumCore/
│   ├── OptimaFY.CaseEngine/
│   ├── OptimaFY.SpokeEngine/
│   ├── OptimaFY.InsuffEngine/
│   ├── OptimaFY.CaseSlaEngine/
│   ├── OptimaFY.NotificationEngine/
│   ├── OptimaFY.QueryBroker/        # NEW (R13/R14) — OptimaQB: Kafka → ODS → payload → OptimaWH webhook + OptimaCacheDB
│   ├── OptimaFY.ReportingEngine/    # NEW (R9)
│   └── OptimaFY.PackageEngine/      # NEW (R10)
└── tests/
    ├── OptimaFY.Tests/              # unit (today's 185)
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

**One database** (`OptimaFY`) holds every engine's tables, Elsa's schema and `OptimaQB`'s delivery
ledger; **one derived database** (`OptimaFY_Analytics`) holds the reporting star schema; **one serving
database** (`OptimaCacheDB`) holds the prepared rows external clients are allowed to read, written only
by `OptimaQB`. Logical ownership — the core of D2 — is enforced by SQL grants, not by convention,
because a shared schema has no walls unless the logins create them; the same rule gives the client path
its single door and gives `OptimaWH` no door at all.

> **Amendment 2026-11-30 — the workflow engine's database and client tenancy (ADR-001).** Two
> corrections to the table below, both about OptimaWF:
>
> - **`Elsa.*` moves out of `OptimaFY`.** The engine keeps its own database, `OptimaWF_DB` (`Elsa`
>   schema, `__ElsaMigrationsHistory`), provisioned by `deploy/sql/create_workflow_database.sql` with
>   `READ_COMMITTED_SNAPSHOT` on and two logins: `optimafy_workflow` (runtime — `db_datareader` +
>   `db_datawriter`, no DDL) and `optimafy_workflow_deploy` (`db_ddladmin`, the migration step only).
>   Workflow history grows with every timer, bookmark and activity execution, and it is the one schema
>   in the platform the repository does not own — its retention, backup cadence and restore point have
>   nothing to do with case data. "A second restore point for one schema" is the cheaper of the two
>   costs once the size and write rate are real.
> - **Clients are separated by tenant, not by database.** Elsa 3.10.2 keeps a tenant id on the
>   definition (`TenantScopedDefinitionIds`), so each client has its own copy of a definition inside
>   `OptimaWF_DB` and cannot read another's. The client → definition binding (definition id, version,
>   effective from) is a business fact and stays in CaseEngine's tables (`WorkflowBindings`), written on
>   publish and read on dispatch.
>
>   Rejected: **a database (or schema) per client** — N copies of the Elsa schema, N migration runs per
>   engine upgrade, N restore points and a connection-string router, for one row-set with a tenant
>   column; and **a published-JSON snapshot per client** — versioning, the publish flag, the materialised
>   graph and the instance → version binding are all Elsa's store, so moving definitions out means
>   reimplementing `IWorkflowDefinitionStore` and losing those semantics.
>
>   The definition cache this relies on is in-process and evicted per host on publish. With more than one
>   CaseEngine replica, add the distributed cache and single dispatcher described under R12 — that replica
>   count, not latency, is the trigger.

| Table(s) | Sole writer | Contents | Access |
|---|---|---|---|
| `Cases`, `CaseSpokeChecks` | CaseEngine | Case aggregate and spoke checks as an owned collection | `optimafy_case` — DML on its own tables |
| `SpokeChecks` | SpokeEngine | Check requests and provider responses | `optimafy_spoke` |
| `Insufficiencies`, `InsufficiencyAttempts`, `InsufficiencySlaProfiles`, `InsufficiencyFollowUpEvidence`, `InsufficiencyAuditTrail` | InsuffEngine | Insufficiencies, follow-up plan, evidence rows, SLA profiles, audit trail | `optimafy_insuff` |
| `SlaTimers` | CaseSlaEngine | SLA clocks, bands, breaches (one clock per case and kind) | `optimafy_sla` |
| `NotificationTemplates`, `NotificationMessages` | NotificationEngine | Templates, rendered messages, delivery attempts | `optimafy_notification` |
| `WebhookDeliveries`, `WebhookEndpoints` | **OptimaQB** | Delivery ledger — one row per attempt (endpoint, idempotency key, HTTP status, latency, correlation id, payload hash) — and the client/stage → endpoint routing table | `optimafy_qb` — DML on its own tables only |
| `Agents`, `UserRoles`, `Applicants`, `Roles`, `Permissions`, `RolePermissions`, `OrgUnits`, `CaseloadEntries`, `UserAudit` | OptimumCore | Roster, role catalogue, four-level hierarchy, caseload ledger and audit trail (clients, agreements and check definitions follow in Phases 2–3); schema owned by EF migrations, not `EnsureCreated` | `optimafy_core` |
| `Elsa.*` | Elsa runtime | Definitions, instances, bookmarks, execution log | `optimafy_workflow` |
| `dbo.vw_*` (the ODS views) | nobody — read-only | Case status, document state, SLA state, insufficiency state as reporting and `OptimaQB` need them | `optimafy_read` — `SELECT` on `dbo.vw_*` only, held by ReportingEngine and `OptimaQB`. **`OptimaPI` and `OptimaWH` do not get this login** |
| `OptimaFY_Analytics` | ReportingEngine | Facts, dimensions, report artifacts | its own database and login |
| `OptimaCacheDB` (separate database) | **OptimaQB** | Prepared client-facing case rows: reference, customer, stage, client status, last change | written by `optimacache_writer` (OptimaQB), read by `optimacache_reader` (OptimaPI) — neither login exists in `OptimaFY`, and `OptimaWH` holds no login on either database |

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
- **Reads are separated from writes.** Reporting, and `OptimaQB`'s per-event retrieval and scheduled
  reconcile, read `dbo.vw_*`, never base tables, so a schema refactor does not break them. Heavy reads
  are further isolated with Resource Governor (classifier on `APP_NAME()`, which the read-only login
  sets), so one bad report cannot starve case submission — and `OptimaQB`'s retrieval is one indexed
  point lookup per event, never a scan.
- **The client path has exactly one door, and `OptimaWH` has none.** `OptimaPI` holds a connection
  string to `OptimaCacheDB` and no other database. `OptimaQB` holds two grants — `optimacache_writer`
  on `OptimaCacheDB` and `optimafy_read` on the ODS views — and is the only party on both sides of the
  client boundary. `OptimaWH` holds **no** SQL login anywhere: it is reached over HTTPS, by `OptimaQB`
  alone (ADR-011). That is what makes "external clients never query the ODS" and "the external webhook
  project never touches our data" enforced properties rather than diagram conventions: there is no
  login that could do either.
- **No cross-database queries.** No 3-part names (`OptimaFY.dbo.Cases` from `OptimaCacheDB`), no
  `EXEC AT`, no linked servers. A join across the client boundary would put client latency back on the
  operational database — the exact coupling `OptimaCacheDB` exists to remove — and it would fail on the
  first DR failover, when the two databases are not at the same point in time anyway.
- **Referential integrity stops at the service boundary**, and so does backup arithmetic: `OptimaFY` is
  one restore point for every engine. `OptimaFY_Analytics` and `OptimaCacheDB` are both *derived* —
  rebuildable from the ODS plus the Kafka log — so they need a baseline and a documented rebuild, not a
  matching RPO. That is the one thing the client-serving store buys as well as isolation: its loss costs
  a rebuild window, never a case.

## C. Technology recommendations

Guided by one constraint: **the existing stack is the default answer**. A new dependency is justified
only where the current stack cannot meet a decision (D1, D5, D6, D8) or fails an audit.

### C1. Platform and communication

| Concern | Recommendation | Why | Considered and not chosen |
|---|---|---|---|
| Runtime | Stay on .NET 10, keep `net10.0` central in `Directory.Build.props` | Current LTS, already proven by this suite | Upgrading per-project TFMs — splits the package graph for no benefit |
| Internal synchronous calls | `Grpc.AspNetCore` + `Grpc.Net.Client` + `Grpc.Tools`, HTTP/2 on the internal network | D1 asks for gRPC; typed contracts stop the DTO drift the two HTTP clients already show; streaming fits evidence and bulk lookups | OpenAPI-generated clients (already the status quo, no compile-time safety); WCF — no |
| Resilience on those calls | `Microsoft.Extensions.Http.Resilience` (Polly v8 pipeline) for the HTTP hops, gRPC deadlines + `RetryPolicy` on the client | A dead OptimumCore must degrade, not hang case submission (T13) | Hand-rolled retry loops — that is how the current `Try/Catch` seams began |
| Event bus | Keep Confluent.Kafka 2.16.0 and the outbox/inbox as-is | It already satisfies at-least-once + idempotency; the broker is not the problem | RabbitMQ (loses the log and the replay we rely on to rebuild projections), Event Hubs (Kafka-compatible, viable on Azure, but couples local dev to a cloud resource) |
| Event governance | Confluent Schema Registry or Apicurio, Protobuf or JSON Schema, `BACKWARD` compatibility | T9: a rename today breaks a consumer silently | Convention-only governance — the current state |
| Cross-region events | Kafka MirrorMaker 2 (active → standby) | D6; keeps topic names and offsets per region | Application-level dual publish — two writers, one truth, endless reconciliation |
| Workflow | Elsa 3.10.x, pinned; its tables live in `OptimaWF_DB` (`Elsa` schema) — **amended 2026-11-30, see [§B4](#b4-database-organisation)** — with its own logins and migration step | D4/D5 and D2; already wired behind `Workflows:Enabled` | A schema inside `OptimaFY` (the original recommendation): one retention policy and restore point shared with case data, for tables that grow with every timer and activity execution |

### C2. Data, security and operations

| Concern | Recommendation | Why | Considered and not chosen |
|---|---|---|---|
| Primary databases | **One** SQL Server 2022 database (`OptimaFY`) for every engine plus Elsa's schema; Always On availability group, synchronous inside the region, asynchronous to the standby region | D2 as approved, and D6 with the least new technology: one database is one restore point and one failover unit instead of seven | Database-per-service (what the code does today — seven restore points to reconcile); Cosmos DB / MongoDB — no relational workflow data, no AG story |
| Migrations | `dotnet ef migrations add <Name>` per context (the `Design` package is already referenced by all seven hosts), one idempotent script per context applied to `OptimaFY` in a single release step, `Database:EnsureCreated=false` outside Development | T1/T21; `DbInitializer` already prefers `MigrateAsync` when migrations exist | Running `EnsureCreated` in production — on a shared database it creates one context's tables and nothing for the rest |
| Cache | Redis (`Microsoft.Extensions.Caching.StackExchangeRedis`), cache-aside and short TTLs for roster, templates and internal read queries; invalidation driven by `identity.*` / `notification.*` events | Removes the roster hop from the case hot path once replicas > 1 | In-memory cache per host (diverges across replicas); caching case status (a cache must never decide a transition); using it as the client-serving store — that is `OptimaCacheDB`, a database with a contract |
| ODS read surface | `dbo.vw_*` views over the operational tables, `optimafy_read` with `SELECT` on those views only, covering indexes added for the documented reporting, retrieval and reconcile queries, Resource Governor classifier on `APP_NAME()`. **Two consumers only: ReportingEngine's ETL and `OptimaQB` (per-event point lookup and scheduled reconcile) — `OptimaPI` and `OptimaWH` are not consumers and hold no `OptimaFY` connection string** | The ODS is the shared database (D2), so the internal work is exposure and load isolation, not a pipeline to build | Debezium CDC into a second store (couples every schema change to the pipeline); a bespoke projection host duplicating data the platform already owns |
| Client-serving database | **`OptimaCacheDB`**: its own SQL Server database, ideally its own instance (at minimum its own availability group and filegroup), written only by `OptimaQB` and read only by `OptimaPI`. Small and denormalised on purpose — one row per case with the client-facing fields, indexed on reference and customer | It is the only shape that satisfies both halves of the requirement: clients get a fast, stable contract *and* the ODS keeps a workload that never sees a client. It is also the platform's cheapest failover unit — derived, rebuildable, never a source of truth | OptimaPI reading the ODS views (withdrawn — client volume lands on the operational database and every ODS refactor becomes a client outage); a `cache` schema inside `OptimaFY` (same instance, same blast radius, no isolation); materialising the cache from CDC instead of events (a second pipeline over every table) |
| External webhook egress | `HttpClient` behind an `IWebhookGateway` seam in `OptimaQB`, with `Microsoft.Extensions.Http.Resilience`: per-endpoint 10 s timeout, retry on 5xx/timeout with exponential backoff and jitter, a circuit breaker per endpoint, `Idempotency-Key` derived from `CaseId:ChangedAt` (the same key a replay reuses), HMAC-SHA256 signature over the body with a per-client secret, and one `WebhookDeliveries` row per attempt. Exhaustion parks the delivery for replay and publishes `integration.optimawh-failed` | The resilience stack is the one already chosen for internal hops, so no new dependency; the ledger is what makes an independently deployed external endpoint auditable, and the idempotency key is what makes at-least-once delivery safe on the other side | A broker connector or Kafka Connect sink (puts our cluster, broker ACLs and event contract inside another team's deployment); fire-and-forget calls retried only by the consumer (after an outage that turns our retry loop into a denial-of-service against `OptimaWH`) |
| Analytics | `OptimaFY_Analytics` star schema ETL'd by ReportingEngine from the shared database; Power BI (or equivalent) reads it | Keeps heavy aggregation off the operational database and off the resource-governor path (T18) | Direct BI queries against `OptimaFY` — the thing that melts production |
| DR topology | One availability group for `OptimaFY`, asynchronous to the standby region, MirrorMaker 2 for Kafka. `OptimaCacheDB` gets its own AG or log shipping but the **lowest** failover priority: it is rebuildable from the ODS and the Kafka log, so it is rehydrated rather than failed over. Note the licensing limit: a **readable** secondary needs Enterprise Edition, so on Standard the standby is a log-shipped, restored copy and read scale comes from a scheduled restore or transactional replication | D6; one database means one failover unit and one restore point — and because the client store is derived, adding it does not add a reconciliation obligation for case data | Per-service AGs (seven failover steps, seven points in time to reconcile); log shipping only, with no automatic failover |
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
| Service mesh | **Rejected** | gRPC + mTLS + the internal key covers the same needs for seven hosts |
| Event sourcing as the write model | **Rejected** | The case aggregate needs current state and an audit trail; the Kafka log plus append-only audit tables already give both |
| CQRS on every read | **Rejected** | Only two read paths get projections: the analytics ETL and the client-serving store `OptimaCacheDB` (B1, ADR-010). Everything else reads its own database |
| Separate audit service | **Rejected** | Adds a hop to every write and a second consistency problem |
| `OptimaWH` consuming our Kafka topics or reading the ODS | **Rejected** | It is an independently owned, already-built project: a Kafka client there would put our event contract, our broker ACLs and our schema changes inside someone else's deployment, and an ODS grant would undo ADR-010 for a reader we do not control. The `OptimaQB` + webhook boundary keeps the coupling to one HTTP contract (ADR-011) |
| RabbitMQ, GraphQL, MongoDB, Dapper, MediatR, AutoMapper | **Rejected** | No decision requires them; the existing patterns (minimal APIs, EF Core, `Result<T>`) are sufficient |

## D. Implementation roadmap

Rules for every phase:

- The build and the 606 tests stay green at the end of the increment, or the increment is not done.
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
| **R6** | gRPC: `protos/` + `OptimaFY.Contracts.Grpc`, servers for agent lookup, case status, SLA clock and evidence metadata; clients with deadlines, retry and breaker; REST kept for the public surface | R4 | Case submission survives OptimumCore being down (degraded, not hung) and the trace shows the retry | 6–10 d |
| **R7** | Elsa runtime: the `Elsa` schema migrated inside `OptimaFY`, `optimafy-case-lifecycle` runs a real case from `case.activated` to finalisation, workflow-status projection exposed for the case screen, CaseEngine consumer for `insuff.handed-to-qa` / `insuff.window-expired` | R1, R5 | One case completes the workflow; the case screen reads workflow state from the projection, and Elsa restarts mid-instance and resumes | 8–12 d |
| **R8** | ODS read surface **for the internal read-only consumers**: `dbo.vw_*` views for case status, document state, SLA state and insufficiency state; `optimafy_read` login; covering indexes for the documented ETL, per-event retrieval and reconcile queries; Resource Governor classifier; replay/rebuild procedure for `OptimaFY_Analytics`. The views, indexes and reader-grant DDL are already committed (`deploy/sql/ods_read_surface.sql`, `deploy/sql/ods_read_login.sql`); what remains is applying them in the release, the classifier and the readers | R1, R7 | A `SELECT` from the read login succeeds against a `vw_*` view and fails against every base table; the ODS has exactly one non-engine reader identity, held by ReportingEngine and `OptimaQB` and by nobody else | 5–8 d |
| **R9** | Reporting: `OptimaFY_Analytics` schema, ETL from the shared database, scheduled definitions, dashboard dataset; the executive view reads only the analytics server | R8 | Every CXO dashboard tile resolves without touching `OptimaFY` | 10–15 d |
| **R10** | Package Engine: bundle assembly from case + insufficiency documents, validation rules, package status on `fy.package.events`, the finalised case references the package id | R7 | A case with evidence produces a validated package that the client accepts | 8–12 d |
| **R11** | DR: availability group, MirrorMaker 2, standby VMs from Bicep, replication monitoring, failover and failback runbooks, one rehearsed failover with measured RPO/RTO | R1, R5, R8 | A rehearsed regional failover measured on the clock, with the numbers written into the DR plan | 15–25 d |
| **R12** | Horizontal scale: leases for sweepers and outbox dispatchers (T16), evidence to object storage with retention and scanning (T17), Redis cache-aside for roster, templates and internal reads | R3, R8 | Two replicas of every host run concurrently with no duplicated attempts and no duplicated publishes | 8–12 d |
| **R13** | **Client-serving store:** `OptimaCacheDB` schema (this repository's DDL, since `OptimaQB` writes it), grants (`optimacache_writer` for `OptimaQB`, `optimacache_reader` for OptimaPI), the cache projection inside `OptimaQB` with dedupe on `(CaseId, ChangedAt)` and last-writer-wins ordering, `LastEventAt` freshness exposed on a health probe, scheduled reconcile against the ODS views (Q12), the client-facing data contract (#16 in §E), a contract test that fails if OptimaPI is given an `OptimaFY` connection string, and a load test at 10× expected client peak | R1, R5, R8, R14 | A stage change reaches `OptimaCacheDB` inside the agreed freshness SLO (Q13); a duplicated event and an out-of-order event both leave the correct row; client load at 10× peak does not move ODS p95; dropping `OptimaCacheDB` and replaying rebuilds it with no case data lost | 5–8 d |
| **R14** | **`OptimaQB` — Optima Query Broker (`src/OptimaFY.QueryBroker`):** host on the shared libraries, its own consumer group on `fy.case.events` with inbox dedupe, ODS retrieval through `dbo.vw_*` (`optimafy_read`), client payload templates and the field allow-list (Q14), the endpoint routing table, `IWebhookGateway` with timeout/retry/breaker and HMAC signature, `Idempotency-Key`, the `WebhookDeliveries` ledger, failure events on `fy.integration.events` with a replay command, correlation-id and `traceparent` propagation, a stub-`OptimaWH` contract test in CI, and the runbook for a stuck or rejected delivery | R5, R8 | A stage change produces exactly one signed webhook call with a recorded delivery row; a stopped `OptimaWH` converges once restarted with no lost or duplicated client notification; a replayed event reuses its idempotency key and creates no second delivery | 8–12 d |

### D1. Milestones

| Milestone | Phases | What it means commercially |
|---|---|---|
| **M1 — Deployable** | R1–R3 | Production can be built, released and audited; schema changes are safe |
| **M2 — Observable and contract-safe** | R4–R6 | Incidents are diagnosable and internal calls fail predictably |
| **M3 — Orchestrated** | R7, R10 | The BPM engine is real, and the document package is produced by the platform |
| **M4 — Insight, client serving and resilience** | R8, R9, R11, R12, R13, R14 | Integrated clients read case status from `OptimaCacheDB` with zero ODS contact, receive `OptimaWH` webhooks that are signed, retried and recorded; reporting and dashboards read the analytics database; the platform survives a region loss and a replica count above one |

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
    R5 --> R14[R14 OptimaQB + webhook egress]
    R7 --> R8[R8 ODS read surface]
    R7 --> R10[R10 package engine]
    R8 --> R9[R9 reporting]
    R8 --> R14
    R14 --> R13[R13 client-serving store]
    R3 --> R12[R12 scale-out]
    R8 --> R12
:::

1. **R1 first, always.** Every later phase changes schema or ships an artifact, and R1 is what turns
   seven databases into the one the approved decision requires. Without it every other phase reopens the
   "drop the database" risk *and* builds on a topology that is going away.
2. **R5 before R7.** Elsa's bookmarks and the event contracts both become load-bearing once workflows
   run. Versioning the events afterwards means re-running live instances.
3. **R8 before R9, R12 and R14 (and therefore R13).** Reporting needs the views before it has anything to
   ETL, `OptimaQB` needs them to enrich an event and to repair drift, and the Redis cache in R12 fronts
   them. DR (R11) does not wait for R8 — it waits for R1, because the topology is decided there.
4. **R6 is independent of the business phases.** It can run in parallel with R5/R7 by a second engineer.
5. **R12 is last on purpose.** Nothing before it needs more than one replica; doing it early means
   inventing leases and cache invalidation for traffic that does not exist yet.
6. **R14 is the client commitment, and it does not wait for Elsa.** It needs versioned events (R5) and
   the read surface (R8) — not R7, R9 or R10. If an integrated client's date moves forward, R14 can be
   pulled ahead of R7/R10 without reopening any decision on this page: the event contract it depends on
   is already published today.
7. **R13 follows R14, not the other way round.** The store is filled by `OptimaQB`, so the engine's
   consumer and ODS read must exist before the projection has anything to write. Building the store
   first would mean a second consumer of `fy.case.events` that R14 then has to retire.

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
| `OptimaCacheDB` drifts: events missed, a DLQ abandoned, a consumer group reset — and OptimaPI keeps answering with confidence | Medium | High (a client is told the wrong status) | The reconcile job (arrow ⑨) is the detector and is part of R13, not an optional extra; every row carries `LastEventAt` and its age is exposed on a health probe; the store is rebuildable from the log, which is also the acceptance test |
| The client-serving store quietly becomes a second source of truth — a field only it has, or a writer other than `OptimaQB` | Medium | High (two truths; the ODS stops being authoritative) | `optimacache_writer` is granted to `OptimaQB` alone, every column must be derivable from an ODS view or an event field, and a column that fails that test is rejected in review rather than added |
| `OptimaWH` changes its webhook contract, refuses deliveries, or is down for an hour during a client's audit window (Q17) | Medium | High (a client is not told, and nobody can prove what was sent) | Signed payload with a version field; a stub-`OptimaWH` contract test in CI that fails the build on an unannounced shape change; retry + circuit breaker + `WebhookDeliveries` ledger so an outage becomes a backlog, not a loss; a 4xx-rate alert (a contract error must page, not retry); replay from the ledger and the DLQ |
| `OptimaQB`'s per-event ODS reads compete with case processing | Medium | Medium (slower transitions) | Point lookups only, through `dbo.vw_*` with `optimafy_read` and the Resource Governor classifier; bounded consumer concurrency; a burst of events for one case coalesces to the latest state; ODS read latency from `OptimaQB` is on the dashboard, and the reconcile runs off-peak |
| PII leaves the ODS into a second database (Q14) | Medium | High (regulatory) | The cache holds reference, customer, stage and client status — not applicant contact details; it inherits the same encryption, retention and access review as `OptimaFY`, and the reconcile query selects only the agreed columns |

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
| 16 | Client-serving data contract (`OptimaCacheDB` columns ↔ `OptimaPI` responses) | — | **Missing** — the cache has no published field list, no freshness statement and no rebuild procedure. Because this repository now owns the writer (Q15), the DDL and the contract are one deliverable | R13 |
| 17 | Integration contract with `OptimaWH` (endpoint registry, payload versions, idempotency key, retry/DLQ, replay) | — | **Missing** — the push exists as three event constants with no payload, no endpoint and no delivery contract; the external project's expectations live in a conversation, not in the repository | R14 |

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
| Q2 | **Identity provider:** Microsoft Entra ID for workforce, or keep the in-house `OptimumCore` issuer with RS256 keys? | Entra ID for workforce; OptimumCore keeps the roster and stops issuing production tokens | T2, R3 |
| Q3 | **Token audience for the portals:** do SCE Portal and IMS_UI authenticate against the same tenant and audience (`optima-fy`)? | Yes — one audience, roles as today | R3 |
| Q4 | **OptimaPI read model ownership** — **superseded by Q11 on 2026-11-25.** The earlier answer ("OptimaPI reads `dbo.vw_*` inside `OptimaFY`") is **withdrawn**: OptimaPI reads only `OptimaCacheDB`. This repository owns that store's DDL (Q15) but never a client-facing view over `OptimaFY`, and never the client API | — (withdrawn) | §B4, R8, R13 |
| Q5 | **OptimaWH contract** — **answered 2026-11-29: push-only, and the pusher is `OptimaQB`.** `OptimaWH` calls back into nothing and holds no Kafka client, so the earlier "no Kafka dependency on OptimaWH" holds by construction rather than by agreement. This repository keeps no inbound direction: the CSG acknowledgement webhook and its host were decommissioned in C0, so nothing calls back into OptimaFY | — (answered) | §B1, R14 |
| Q6 | **Document package format:** one bundle per case with a manifest, or per-document upload? | Bundle + manifest, validated against a client sample before R10 | R10 |
| Q7 | **RPO / RTO:** what does the business require per region, and per data set? | No number is claimed; R11 measures and publishes what is actually achieved | D6, R11 |
| Q8 | **Retention:** how long are evidence files, notifications and audit rows kept per customer/regulator? | No policy configured; R12 requires a per-customer value before go-live | T17, R12 |
| Q9 | **Tenancy:** one deployment per customer, or one shared deployment discriminated by `CustomerId`? | Shared, discriminated by `CustomerId` — which is what the per-customer SLA profiles already assume | §B4, R8, R9 |
| Q10 | **Kafka platform:** self-managed brokers on the VMs, or a managed Kafka-compatible service? | Self-managed, three brokers per region, MirrorMaker 2 to the standby | R5, R11 |
| Q11 | **External client read path** — **answered 2026-11-25: `OptimaPI` reads `OptimaCacheDB` only.** The store is populated asynchronously by `OptimaQB` from Kafka case-stage events — the writer was re-attributed on 2026-11-29 when the `OptimaWH` boundary changed (Q16) — and no OptimaPI-to-ODS connection exists ([ADR-010](#g-decision-log)) | — (answered) | Diagram, §B4, R8, R13 |
| Q12 | **Reconcile access** — **answered 2026-11-29: the reconcile runs inside `OptimaQB`**, against `dbo.vw_*` as `optimafy_read`. No external party holds an ODS login any more; the job runs off-peak with `MAXDOP` and Resource Governor capped, and it is never reachable from the client query path | — (answered) | R13, R8 |
| Q13 | **Freshness SLO:** how stale may a client-visible status be before it counts as an incident? | p95 ≤ 30 s from event to visible; alert when consumer lag or `LastEventAt` age passes 5 minutes | R13, R4 |
| Q14 | **Client-facing field set and PII:** which columns may `OptimaCacheDB` hold, and for how long after a case closes? | Reference, customer, stage and client status only — no applicant contact details; closed cases purged on the same clock as the notification trail (Q8) | R13, §C2 |
| Q15 | **Who owns the `OptimaCacheDB` schema** — **answered 2026-11-29: this repository does**, because `OptimaQB` is the writer. The `DbContext` and its migrations are the DDL, and the published field list is the client-facing data contract (#16). OptimaPI's owners review that contract; they do not own the schema | — (answered) | R13, §E |
| Q16 | **`OptimaWH` integration boundary** — **answered 2026-11-29: `OptimaQB` is the only caller.** `OptimaWH` owns no Kafka client, no ODS access and no database login; every update reaches it as an HTTP/HTTPS webhook request from `OptimaQB` ([ADR-011](#g-decision-log)). It is an independently owned, already-built project, so the coupling is one HTTP contract rather than a shared cluster | — (answered) | Diagram, §B4, R14 |
| Q17 | **Webhook endpoint contract:** one endpoint per client, per stage, or one endpoint with a discriminator? Which authentication — HMAC-SHA256 shared secret, mTLS or bearer? Which payload version header, and what does a "duplicate, already applied" response look like? | Per-client HTTPS base URL + per-stage path from `WebhookEndpoints`; HMAC-SHA256 over the raw body in `X-Optima-Signature`; `Idempotency-Key: <CaseId>:<ChangedAt>`; `2xx` means accepted (duplicates included), `4xx` means contract error — do not retry, page instead | R14, R13 |
| Q18 | **Confirm the cache writer** — the brief forbids `OptimaWH` from touching `OptimaFY` databases, which leaves `OptimaQB` as the only party able to populate `OptimaCacheDB`. Is `OptimaQB` the writer, and does this repository therefore own the DDL? | **Yes** — `optimacache_writer` goes to `OptimaQB`, the schema is this repository's, `OptimaPI` keeps `optimacache_reader`, and `OptimaWH` holds no login anywhere. Assumed on 2026-11-29 to keep the client path consistent; a one-line confirmation closes it | R13, §B4 |
| Q19 | **Naming for roadmap item 19** — the screens say "Corporate" (*List Corporate*, Corporate Name), the business says PRO / business partner, and the existing `Pro` register is an individual officer. What is the entity called in code and on the wire? | **`Corporate`** — table `Corporates`, permissions `corporates.*`, IMS `/api/v1/core/corporates`, portal `/api/v1/core/corporate`. The docs keep "PRO / corporate / business partner" as the business wording | §E (#18, #19) |
| Q20 | **Relationship between a corporate and the existing `Pro` person register** — a second table, or `Pro` rows that belong to a corporate? | **One table** — `Pro` gains `CorporateId` and `IsPrimaryOwner`; the registering user is the primary owner and its e-mail is the sign-in; `ProCode` stays a display code | §E (#19) |
| Q21 | **Which role is the "Finance" that reviews the payment method and tops up the wallet?** No finance role exists today | New system role **`finance`** with `corporates.read`, `corporates.review`, `corporates.wallet`, `clients.read`; `key_account_manager` gets `corporates.read` and `corporates.review`; `admin` keeps everything | §E (#19) |
| Q22 | **How is a wallet topped up, and is the corporate payment method the same as `Client.PaymentType`?** | Manual top-up recorded by Finance with an external reference (the solution has no payment gateway); monthly invoice is a billing note on the ledger, not a document; the corporate payment method is its own enum and does not touch `Client.PaymentType`, which stays the applicant B2C/B2B switch | §E (#19) |
| Q23 | **What is a "Demo Request" in the List Corporate counters?** | `CorporateDemoRequest` rows (New / Contacted / Closed) submitted from the public portal and listed in IMS; the counter is unfiltered unless a filter is asked for | §E (#19) |
| Q24 | **What do the client B2B switches from item 18 do?** — *Enable business partners*, *Auto-approve business partners* | *Enable* gates portal registration of a corporate under that client; *auto-approve* skips Pending and activates the corporate with the payment method it supplied; without it, a registration lands Pending with no payment method until Finance sets one. Reference-based registration and feedback are configuration flags with no behaviour in item 18 | §E (#18, #19) |

## G. Decision log

Recorded here so that a later change is a deliberate edit rather than a drift.

| ADR | Decision | Status |
|---|---|---|
| ADR-001 | One shared SQL Server database (`OptimaFY`), shared schema, logical ownership enforced by per-host SQL grants; **the ODS is that database** — approved 2026-11-25. Its read surface serves reporting and reconcile; **external clients are not a reader of it** (ADR-010). **Amended 2026-11-30:** the workflow engine keeps its state in its own database `OptimaWF_DB` (see [§B4](#b4-database-organisation)), and clients are separated by Elsa tenant inside it rather than by database | Decided; implemented in R1 (the code still runs one database per service), **and in the workflow engine for the OptimaWF_DB/tenancy amendment** |
| ADR-002 | Kafka with a transactional outbox; never a dual write to broker and database | Implemented |
| ADR-003 | REST/HTTPS on the public edge, gRPC on the internal network | Partially implemented — REST exists, gRPC is R6 |
| ADR-004 | Elsa is authoritative for workflow state; each engine is authoritative for its business result | Decided, not yet implemented (D5, R7) |
| ADR-005 | Two derived stores, both rebuildable and neither authoritative: `OptimaFY_Analytics` (ETL from the ODS) and `OptimaCacheDB` (projected by `OptimaQB` from Kafka events, enriched from the ODS views). There is no separate internal ODS or read-store database — the ODS is `OptimaFY`, exposed through views | Decided, not yet implemented (R8, R9, R13) |
| ADR-006 | VMs with systemd in preference to containers/orchestration, until replica counts demand otherwise | Implemented (documented deployment) |
| ADR-007 | No shared DTOs between services: `.proto` for synchronous contracts, `EventTypes` for asynchronous ones | Decided, enforced from R5/R6 |
| ADR-008 | The cache is never authoritative and never decides a state transition | Decided, applies from R12 |
| ADR-009 | Sharing a database does not create a shared transaction: each host writes only its own tables and publishes through its outbox | Decided, enforced from R1 |
| ADR-010 | **External clients never read the ODS.** `OptimaQB` projects case-stage changes from Kafka into `OptimaCacheDB`; `OptimaPI` reads `OptimaCacheDB` and nothing else. No grant, connection string or cross-database query links `OptimaPI` to `OptimaFY`. Client query volume therefore cannot become operational load | Decided 2026-11-25; implemented in R13. Supersedes the "OptimaPI reads ODS views" reading of D2 recorded earlier the same day (Q4 withdrawn). Writer re-attributed from `OptimaWH` to `OptimaQB` on 2026-11-29 (ADR-011) |
| ADR-011 | **`OptimaQB` is the only integration path to `OptimaWH`.** `OptimaWH` is an independently owned, already-built client-facing project that exposes webhook endpoints and nothing else: no Kafka client, no ODS access, no `OptimaFY` connection string, no database login of any kind. `OptimaQB` — the new `OptimaFY.QueryBroker` host — consumes `fy.case.events`, retrieves the case from the ODS views (`optimafy_read`), prepares the client-facing payload, resolves the endpoint, invokes it over HTTP/HTTPS with an idempotency key and a signature, records every attempt in `WebhookDeliveries`, and retries or parks the delivery. It is also the sole writer of `OptimaCacheDB` (`optimacache_writer`), because it is the only party allowed to read the ODS | Decided 2026-11-29; implemented in R14 (engine) and R13 (store) |

## Change log

| Date | Change |
|---|---|
| 2026-11-25 | Page created: target architecture as Mermaid, current-state assessment against D1–D8, debt register T1–T20, service boundaries, technology recommendations, phased roadmap R1–R12, documentation coverage, open decisions Q1–Q10 and the ADR log |
| 2026-11-25 | **D2 approved by the business: one shared database, and the ODS is that database.** Diagram, §A3, §A4 (T1 restated, T18 rewritten, T21 added), §B1 (5 → 3 new units at the time — 4 since 2026-11-29), §B4 rewritten as an ownership map with grant-enforced boundaries, §C2 recommendations, R1/R8/R9/R11/R12, risk register, Q1/Q4 answered, ADR-001/ADR-005 rewritten and ADR-009 added |
| 2026-11-25 | **External client data serving corrected: `OptimaPI` reads only `OptimaCacheDB`, populated asynchronously from Kafka case-stage events (ADR-010, Q11).** The `OptimaPI → ODS` edge and its `optimafy_read` grant are withdrawn. Diagram redrawn with a separate client-serving database, two labelled flows and an arrow legend; §A1, §A3 (D2), §A4 (T18 restated, **T22/T23 added**), §B1, §B4 (`OptimaCacheDB` ownership, "one door" rule, no cross-database queries, restore arithmetic), §C2 (client-serving database row, ODS reader list, DR priority), §C3, **R8 re-scoped**, **R13 added**, M4 re-labelled, critical path, sequencing notes and three new risks, Q4 withdrawn, Q11 answered, **Q12–Q15 opened**, ADR-001/ADR-005 amended, ADR-010 added |
| 2026-11-29 | **`OptimaQB` (Optima Query Broker) introduced as the integration engine; `OptimaWH` reduced to a webhook-only external project (ADR-011, Q16).** The `Kafka → OptimaWH` and `OptimaWH → OptimaCacheDB` edges are withdrawn and replaced by `Kafka → OptimaQB`, `OptimaQB → ODS (read)`, `OptimaQB → OptimaWH (HTTP/HTTPS)` and `OptimaQB → OptimaCacheDB`. Diagram redrawn with `OptimaQB` as a sixth business engine (`OptimaFY.QueryBroker`) and `OptimaWH` carrying no broker, ODS or database access; **Flow A rewritten as nine steps** (consume, ODS retrieval, payload preparation, cache upsert, webhook, retry/DLQ) and Flow B unchanged; §A1 absent-list, §A3 (D2), §A4 (**T22 re-scoped, T23 withdrawn, T24 added**), §B1 (**four** new units), §B2 layout, §B4 (ownership map, grants, one-door rule), §C2 (ODS readers, client store, new webhook-egress row), §C3, **R8 re-scoped, R13 re-scoped, R14 added**, M4, critical path, sequencing notes, two new risks, §E (#17 added), Q5/Q12/Q15 answered, Q11 rewritten, **Q16 answered, Q17–Q18 opened**, ADR-005/ADR-010 amended and ADR-011 added |
| 2026-11-30 | **Two call-flow drawings added** (committed PNGs rather than Mermaid, because their value is the layout): the four-stage request path with its three colour-coded phases, and the stage-2 deep dive into the core orchestrator and the five engines. New sections **The request path in four stages** and **Stage 2 in detail**, each mapped to what is built today (stages 1–2 built, stages 3–4 missing in R13/R14) and each stating that the `OptimaFY Database (ODS)` box is drawn as the approved single database while the release still creates one database per engine. Cross-linked from [Solution architecture](01-Solution-Architecture) and [Workflows (Elsa)](06-Workflows-Elsa); the sentence that promised Mermaid-only behaviour diagrams rewritten |
| 2026-11-30 | **ADR-001 §B4 amended for OptimaWF: the engine keeps its own database, and clients are separated by tenant inside it.** `Elsa.*` leaves `OptimaFY` for `OptimaWF_DB` (`Elsa` schema, `__ElsaMigrationsHistory`, `READ_COMMITTED_SNAPSHOT`, two logins — runtime without DDL and a deploy identity used only for the migration step). Definitions are tenant-scoped by Elsa (`TenantScopedDefinitionIds`), and the client → definition binding lives in CaseEngine's `WorkflowBindings` rather than in a database per client or a published-JSON snapshot per client. §B4 gains the amendment block, the §C1 workflow row is re-pointed, and ADR-001's status is updated. Cross-link from [Workflows (Elsa)](06-Workflows-Elsa), which also records that Elsa 3.10.2's definition and trigger caches are opt-in and are now enabled, and that a second CaseEngine replica is the trigger for R12's distributed cache |
| 2026-12-17 | **Roadmap items 18 and 19 added** — the client management surface (profile fields, branding links, logo, counters, filters/sorts/export the IMS client screens expect) and the PRO / corporate portal (public registration, Pending → Active review, three payment methods, wallet, corporate users, demo requests) — with the field list from the screens, the dead Jira columns dropped, and a "not an R phase" mapping in [Roadmap](10-Roadmap-and-Known-Gaps). §F gains **Q19 (naming: `Corporate`), Q20 (`Pro` carries the corporate's users), Q21 (new `finance` role), Q22 (manual wallet top-up; corporate payment method is its own enum), Q23 (demo requests), Q24 (the client B2B switches)** — all defaults governing until answered |












