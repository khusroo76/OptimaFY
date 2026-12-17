# OptimaFY Backend

OptimaFY is the case-management platform behind the IMS portal: an applicant submits a case, three
external "spoke" checks verify education, employment and certification, and the file walks a fixed
lifecycle through validation, sufficiency, finalisation and QA.

This wiki documents the **backend** solution in this repository: seven ASP.NET Core hosts built on a
shared `OptimaFY.Core` library.

> **Diagrams.** Three pictures in this wiki are committed images under `.attachments/`: the target
> architecture below, and — on the target-architecture page — the
> [four-stage request path](12-Target-Architecture-and-Gap-Analysis#the-request-path-in-four-stages)
> with its [stage-2 deep dive](12-Target-Architecture-and-Gap-Analysis#stage-2-in-detail). Every other
> diagram is Mermaid text inside `::: mermaid` / `:::` delimiters, so it renders natively in Azure
> DevOps and stays reviewable in the same pull request as the code it describes.

## Service map
![OptimaFY_ver2.png](/.attachments/OptimaFY_ver2-18e33a3a-8627-4fa5-ab32-5135f9fa5494.png)


The picture above is the **approved target architecture**: clients reach the gateway, Elsa coordinates
the engines over Kafka and gRPC, `OptimaQB` and `OptimaPI` face the outside world, and the ODS,
analytics, client-serving store and cache sit underneath. One box is not a new component: **the ODS is
the shared `OptimaFY` database itself**
([ADR-001](12-Target-Architecture-and-Gap-Analysis#g-decision-log)), which reporting and `OptimaQB`
read through views. External clients never read it: OptimaPI is served from the separate
**`OptimaCacheDB`**, populated by the new **`OptimaQB`** (Optima Query Broker,
`OptimaFY.QueryBroker`) from Kafka case-stage events, and `OptimaWH` receives its updates as
HTTP/HTTPS webhooks from `OptimaQB` — it gets no Kafka client, no ODS access and no database login
([ADR-010 and ADR-011](12-Target-Architecture-and-Gap-Analysis#g-decision-log)). Only part of the
picture exists in this repository today —
[Target architecture and gap analysis](12-Target-Architecture-and-Gap-Analysis#the-target-architecture)
redraws it as Mermaid and maps every box onto a project, or marks it missing.

The same architecture followed through **one request** — gateway, orchestrator, engines, Kafka,
`OptimaQB`, and the client read — is drawn stage by stage in
[the request path in four stages](12-Target-Architecture-and-Gap-Analysis#the-request-path-in-four-stages),
with [stage 2](12-Target-Architecture-and-Gap-Analysis#stage-2-in-detail) opened up underneath it.

| Box in the picture | In this repository |
|---|---|
| API Gateway / reverse proxy | `OptimaFY.Gateway` (YARP, 12 route prefixes) |
| OptimaFY Core + Elsa BPM | `OptimaFY.CaseEngine` with the shared `OptimaFY.Core` state machine; Elsa is registered but disabled by default |
| Notification Module | `OptimaFY.NotificationEngine` |
| Insuff Engine | `OptimaFY.InsuffEngine` |
| CASE SLA Engine | `OptimaFY.CaseSlaEngine` |
| `OptimaFY.QueryBroker` (**OptimaQB**) | **Target state only** — the new integration engine. Consumes `fy.case.events`, reads the ODS views, prepares the client-facing payload, writes `OptimaCacheDB`, and delivers signed webhooks to `OptimaWH` with retries and a delivery ledger (R13/R14) |
| OptimaWH | External system in an **independently owned, already-built** client-facing project. **Webhook endpoints only**: no Kafka client, no ODS access, no database login. This repository holds no part of the relationship: the CSG handover and its signed acknowledgement webhook were decommissioned in C0 (the handover never had a live endpoint), and the outbound push towards the client side is `OptimaQB`'s job (R14) |
| OptimaPI | External system. The client-facing API: reads `OptimaCacheDB` only, with **no connection string to `OptimaFY`** |
| ODS | **The shared `OptimaFY` database itself** — approved, no separate store to build. The read views and the read-only login serve the reporting ETL and `OptimaQB` (R8) and are **not** available to OptimaPI or OptimaWH |
| `OptimaCacheDB` | **Target state only** — the separate client-serving database `OptimaQB` writes and OptimaPI reads (R13) |
| Analysis layer, distributed cache, Reporting Engine, Package Engine, CXO dashboards | **Target state only** — sequenced as R9–R13 in [Target architecture and gap analysis](12-Target-Architecture-and-Gap-Analysis#d-implementation-roadmap) |
| Not drawn at all | `OptimaFY.SpokeEngine` (education, employment and certification checks) and `OptimaFY.OptimumCore` (agent roster, token issuance, assignment lookup) |
| SCE Portal | External front-end, outside this repository |
| OptimaFY back-office SPA | `frontend/` in this repository — the React staff console, planned and tracked item by item in the [Frontend roadmap](17-Frontend-Roadmap) |

## Pages

| Page | What it answers |
|---|---|
| [Solution architecture](01-Solution-Architecture) | System context, the seven containers and their ports, data ownership per database, the nine-topic event graph, trust boundaries, config switches and deployment topology |
| [Getting started](02-Getting-Started) | Prerequisites, docker compose, run order, first smoke test |
| [Case lifecycle](03-Case-Lifecycle) | States, transitions, aggregation rules, insufficiencies, SLA bands |
| [API reference](04-API-Reference) | The complete HTTP contract: every route with its policy, payload and per-failure error code and message, plus the wire conventions, enum spellings and the error catalogue |
| [Messaging and outbox](05-Messaging-and-Outbox) | Topics, event types, inbox/outbox, exactly-once delivery |
| [Workflows (Elsa)](06-Workflows-Elsa) | Optional BPM orchestration, timeline rules, custom activities |
| [Security model](07-Security-Model) | Roles, policies, JWT, internal API key |
| [Operations](08-Operations) | Health checks, configuration reference, schema creation, deployment |
| [Testing](09-Testing) | Test inventory, how to run, what is and is not covered |
| [Roadmap and known gaps](10-Roadmap-and-Known-Gaps) | Deliberate shortcuts and the next steps |
| [Deployment](11-Deployment) | Deployment note for the release plus the step-by-step guide for a deployment engineer |
| [Target architecture and gap analysis](12-Target-Architecture-and-Gap-Analysis) | The approved target architecture, what the code matches today, the debt register and the phased plan |
| [OptimumCore](13-OptimumCore) | The platform service: roles and permissions as data, the four-level organisation (departments → offices → teams, H1–H16), per-office calendars, caseload ledger, audit trail and migrations |
| [Implementation guide](14-Implementation-Guide) | **Front-end (React) API manual**: the gateway, the envelope, a typed client — then one chapter per business-flow step, each endpoint with its request and response strings |
| ↳ [01 User Management](14-Implementation-Guide/01-User-Management) · [02 Client Module](14-Implementation-Guide/02-Client-Module) · [03 Check Creation](14-Implementation-Guide/03-Check-Creation) · [04 Login & Dashboards](14-Implementation-Guide/04-Login-and-Dashboards) · [05 Validation](14-Implementation-Guide/05-Validation) · [06 Insufficiency & Evidence](14-Implementation-Guide/06-Insufficiency-and-Evidence) · [07 Timers & SLA](14-Implementation-Guide/07-Timers-and-SLA) · [08 Templates & Messages](14-Implementation-Guide/08-Templates-and-Messages) · [09 Client Management](14-Implementation-Guide/09-Client-Management-Frontend) · [10 Packages & Check Intake](14-Implementation-Guide/10-Packages-and-Check-Intake) · [11 Client Onboarding](14-Implementation-Guide/11-Client-Onboarding) · [12 Reference & Master Data](14-Implementation-Guide/12-Reference-Data-and-Lookups) · [13 Applicant Case Creation](14-Implementation-Guide/13-Applicant-Case-Creation) · [14 Applicant Website](14-Implementation-Guide/14-Applicant-Website) | The fourteen chapters of that manual, in business-flow order |
| [Packages and check intake](15-Packages-and-Check-Intake) | Why a case now runs 1..N checks: the check code as identity, families as open metadata, client packages, client-scoped keywords, the intake flow and the P0→P8 plan with what is already built |
| [Client onboarding (Stage 1)](16-Client-Onboarding) | The draft → submitted → approved/rejected → published ladder, what blocks a release, the immutable publication snapshot, per-currency prices, personal-data fields, the client audit trail and the country/currency masters |
| [Frontend roadmap](17-Frontend-Roadmap) | The **OptimaFY** back-office SPA: waves 0–7, every screen, dashboard tile and cross-cutting behaviour as a numbered `FR-*` item, and the backend gaps (B1–B13) it depends on |

## Status at a glance

| Area | State |
|---|---|
| Build | `dotnet build OptimaFY.slnx` — clean |
| Tests | 592 xUnit tests, all passing |
| Hosts | 7 services + gateway, all start and expose Swagger and health probes |
| Broker | Kafka optional — `Kafka:Enabled=false` falls back to an in-process bus |
| BPM | Elsa optional — `Workflows:Enabled=false` registers a no-op orchestrator |
| Database | SQL Server — one database per host in the code today; the approved target is one shared `OptimaFY` database, which **is** the ODS (R1). `Database:EnsureCreated=true` bootstraps a local schema |

## Design rules the code follows

1. **One shared database, logical ownership.** Every engine writes to `OptimaFY`; each host's login is
   granted rights only on its own tables, and cross-service data still moves over HTTP (synchronous,
   internal key) or Kafka (asynchronous, outbox). The ODS is that database — reporting and `OptimaQB`
   read it through views with a read-only login, while **OptimaPI never does**: external clients are
   served from `OptimaCacheDB`, written by `OptimaQB` from Kafka events, and `OptimaWH` is reached only
   by `OptimaQB`'s webhooks (ADR-011). (The code still runs one database per *host*; R1 does the
   consolidation — [§B4](12-Target-Architecture-and-Gap-Analysis#b4-database-organisation).)
2. **Effects are written once.** A domain change, its inbox row and its outbox rows are committed in
   a single `SaveChanges`, then published by `OutboxDispatcher<TContext>`.
3. **Idempotency lives in the schema.** Unique indexes (inbox message ids, case reference numbers)
   make duplicate delivery a no-op instead of a code path.
4. **The pipeline is shared.** Validation, ProblemDetails, correlation ids and Swagger come from
   `OptimaFY.Core.Web`, so every host behaves identically.
5. **Optional infrastructure stays optional.** Elsa and Kafka are switches; a laptop with no broker can
   still run the full suite (Elsa adds its own `Elsa` schema to the same database when enabled).
