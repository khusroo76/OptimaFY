# Roadmap and known gaps

Everything here is a deliberate stopping point, not an oversight. Each item lists the reason it was
left and what "done" looks like.

> **Where this fits.** This page records *what* was left and *why*. The sequencing across all of it —
> including the gaps that are not listed here because they were never started (gRPC, the ODS read
> surface, reporting, package assembly, DR) — lives in
> [Target architecture and gap analysis](12-Target-Architecture-and-Gap-Analysis#d-implementation-roadmap).
> Where the two disagree about order, that page wins.

## 1. EF migrations

**Now:** schemas are created with `Database:EnsureCreated=true`.

**Why it is fine today:** local only — it is the fastest way to get a working database without
checked-in migration history.

**Done when:** every service context has an `InitialCreate` migration, the deployment pipeline runs
`dotnet ef database update` before starting hosts, and `Database:EnsureCreated` is `false` outside
development. Elsa's persistence context needs its own migrations when
`Workflows:UseEntityFrameworkPersistence=true`.

## 2. Elsa runtime never exercised

**Now:** registration is asserted at descriptor level; the engine has never actually run a case.

**Why:** booting Elsa requires its persistence schema (`Elsa.*` inside the shared database) to exist.

**Done when:** `Workflows:Enabled=true` runs one `optimafy-case-lifecycle` instance from
`case.activated` to CSG handover, with the HTTP activities calling the services back over the
internal key, and the timeline delays proven against the working-day calendar.

## 3. Channel adapters are seams

| Seam | Current behaviour | Needed |
|---|---|---|
| `INotificationSender` (one per channel) | `SimulatedNotificationSender` logs the message and returns a `sim-…` id. Email, SMS and WhatsApp (`NotificationChannel.WhatsApp`) all have templates and are exercised by the follow-up plan | SMTP or Microsoft Graph for email, a gateway for SMS and WhatsApp |
| CSG gateway | Simulated when `Csg:BaseUrl` is empty | Real endpoint + shared `Csg:WebhookSecret` |
| OptimaWH push | Three event constants (`integration.optimawh-push-requested` / `-pushed` / `-failed`), no publisher, no adapter, no retry, no delivery ledger | `OptimaQB`'s webhook egress (R14): endpoint contract and authentication (Q17), idempotency key, retry/DLQ, `WebhookDeliveries` ledger and replay |
| `IFollowUpEvidenceStore` | Files written under `Insufficiency:EvidencePath` on the local disk | Object storage shared by every replica, with retention and malware scanning |

**Done when:** a notification is delivered by a real provider, a handover reaches CSG and is
acknowledged through the signed webhook, and a client-facing status change reaches `OptimaWH` as a
signed webhook with a recorded delivery row (R14).

## 3a. The QA handover has no case-side consumer yet

**Now:** InsuffEngine publishes `insuff.handed-to-qa` and closes its own plan (`HandedToQa`), but
nothing in CaseEngine subscribes to `fy.insuff.events`, so the case stays in `Pending` with its last
mirrored status. The case engine *has* the transition (`HandToQa` → `CaseStage.HandedToQa`, terminal)
and `CaseStatusId.FromInsufficiencyStatus` maps 1-8; status 9 is deliberately absent because it is a
stage change, not a status change.

**Done when:** a CaseEngine consumer turns `insuff.handed-to-qa` (and `insuff.window-expired`) into
`HandToQa` with actor `System`, so the case and its insufficiency close together.

## 3b. Follow-up evidence has no retention policy

**Now:** evidence rows and files are kept forever; the log is the QA evidence trail, so nothing prunes
it. There is no virus scan and no deduplication.

**Done when:** retention is a configured policy per customer, expired files are removed by a scheduled
job, and uploads are scanned before they become downloadable.

## 4. End-to-end automation

**Now:** `scripts/smoke.sh` covers the lifecycle against real SQL Server; cross-service flows need
Kafka running.

**Done when:** a compose profile starts the hosts with Kafka enabled, the smoke script asserts the
CSG handover row, notification rows and published outbox events, and the same scenario runs in CI.

## 5. Container images

**Now:** only infrastructure is containerised; `.dockerignore` exists but there is no `Dockerfile`.

**Done when:** each host has a multi-stage image, `docker-compose.yml` gains a profile for the
services, and `/health/ready` is the compose health check.

## 6. Observability

**Now:** structured console logs, correlation ids and health probes.

**Done when:** OpenTelemetry traces span HTTP → outbox → Kafka → consumer with the same correlation
id, plus metrics for outbox lag, DLQ depth and SLA breaches.

## 7. First-run credentials

**Now:** `Identity:Bootstrap` seeds `EMP-1001` as an administrator so the roster can be created at
all; development keys are committed in `appsettings.json`.

**Done when:** a deployment seeds the first administrator from a secret store, `Identity:Bootstrap`
is disabled, and every key in `appsettings.json` is a placeholder overridden by configuration.

## 8. Gateway hardening

**Now:** YARP forwards everything, including the internal API key header; nothing rate-limits.

**Done when:** the gateway strips `X-Internal-Api-Key` from inbound public traffic, enforces TLS,
applies rate limits per client and exposes only the routes a portal needs.

## 9. Read model, reporting and packaging

**Now:** every service owns its write database and serves its own reads; there is no cross-service read
API, no reporting store and no package assembly. The architecture picture on the
[home page](Home#service-map) shows `OptimaPI`, an analysis layer, a Reporting Engine and a Package
Engine — none of them exist yet.

The **ODS is already here**, though: the approved decision makes the shared `OptimaFY` database the
operational data store, so this item is not "build a store". For internal readers it is "expose one":
the views, the read-only login and the query indexes that let reporting and `OptimaQB` read the ODS
without touching base tables (R8 in the
[target architecture plan](12-Target-Architecture-and-Gap-Analysis#d-implementation-roadmap)). That DDL
is committed — `deploy/sql/ods_read_surface.sql` and `deploy/sql/ods_read_login.sql` — so what R8 still
owes is applying it in a release and pointing the readers at it.

The **client path is the deliberate exception**: integrated clients must never query the ODS, so
`OptimaPI` is served from a separate client-serving database, `OptimaCacheDB`, which the new
**`OptimaQB`** (`OptimaFY.QueryBroker`) populates from Kafka case-stage events (R13, ADR-010 in the same
plan). That is a small projection store with a client contract — one row per case, prepared and
denormalised — not a second copy of the ODS and not the distributed cache. The same engine owns the
outbound edge: it reads the ODS views for the case facts, prepares the payload and delivers it to
`OptimaWH` as a signed webhook, so the external project never needs Kafka, an ODS grant or a database
login at all (ADR-011, R14).

**Why it was left:** CQRS pays off once read volume or cross-case reporting demand it; adding a
projection pipeline before that just doubles the moving parts — and with the ODS decision there is no
second copy of the *operational* data to keep honest. The client store is the one projection with a
customer-facing reason to exist, and it is scoped to exactly the fields a client query needs.

**Done when:** `OptimaPI` answers client status queries from `OptimaCacheDB` while holding no
`OptimaFY` connection string, `OptimaQB` delivers a signed webhook to `OptimaWH` for every client-facing
stage change with a delivery row to prove it, the Reporting Engine ETLs the shared database into
`OptimaFY_Analytics` on a schedule, and the Package Engine assembles the document bundle CSG expects —
all without a second write path.

## 10. Per-customer service levels reach the insufficiency clock only

**Now:** `InsufficiencySlaProfiles` drive the insufficiency window, the bands and the pause rule, and
the sweeper keeps that clock live. The case-level `SlaKind.Insufficiency` clock in CaseSlaEngine still
classifies with `SlaThresholds.Insufficiency`, and the Elsa escalation workflow still derives its
delays from the BRD plan (`WorkflowTimeline`), so a customer on a 10-day contract still gets
21-day-shaped reminders from those two places.

**Why it was left:** the case-level clock is a mirror for the case screen and the workflow delays are
static, code-first activities; moving both means publishing the agreement (or the band) on
`fy.sla.events` and re-tuning live workflow instances.

**Done when:** CaseSlaEngine consumes `insuff.sla-band-changed` (or resolves the same profile) and the
escalation workflow takes its delay from the insufficiency's `NextAttemptDueAt` instead of the fixed
plan.

## Priority order

The order that matters is the phased roadmap in
[Target architecture and gap analysis](12-Target-Architecture-and-Gap-Analysis#d-implementation-roadmap);
this list only maps today's items onto it:

| Here | Phase there |
|---|---|
| 1. EF migrations | **R1** — first, because it blocks any real deployment |
| 4. End-to-end automation | **R2** — the pipeline and the integration test project |
| 7. First-run credentials, 8. Gateway hardening | **R3** |
| 6. Observability | **R4** |
| 3. Channel adapters (CSG, email, evidence storage) | **R5** (contracts) then **R12** (evidence object storage) |
| 2. Elsa runtime, 3a. QA handover consumer | **R7** |
| 9. Read model, reporting and packaging | **R8**, **R9**, **R10** |
| 10. Per-customer service levels | after **R5**, when the profile can be published as an event |
| 5. Container images | not on the critical path — **ADR-006** prefers VMs until replica counts demand otherwise |
