# Roadmap and known gaps

Everything here is a deliberate stopping point, not an oversight. Each item lists the reason it was
left and what "done" looks like.

> **Where this fits.** This page records *what* was left and *why*. The sequencing across all of it —
> including the gaps that are not listed here because they were never started (gRPC, the ODS read
> surface, reporting, package assembly, DR) — lives in
> [Target architecture and gap analysis](12-Target-Architecture-and-Gap-Analysis#d-implementation-roadmap).
> Where the two disagree about order, that page wins.

## 0. Closed: the client lifecycle now governs

The client-management surface used to be complete *as a configuration module* and not as a governing
one: a client could be configured, but nothing read that configuration when a case started, a definition
could not be withdrawn at all, and a client could be deactivated or orphaned with cases running. The
following are now built and covered by tests:

| Rule | Where it lives | Refusal |
|---|---|---|
| A case is pinned to the configuration it started under (workflow version + fingerprint + adopted checks) | `CaseFile.PinConfiguration`, written at activation | `client_not_ready` / `client_inactive` / `client_not_found` / `dependency_unavailable` |
| The checks a case runs are the ones the client adopted | `CaseFile.SpokesToRun`, `CaseFile.StartChecks` | — (falls back to the three defaults only when unpinned) |
| A global definition cannot be retired while a case is in flight on it | `CheckDefinitionCatalog.RetireAsync`, `WorkflowDefinitionCatalog.RetireAsync` | `definition_in_use` (409) |
| A client cannot be left without its KAM while a case is in flight | `ClientAdmin.AssignKamAsync` | `client_has_open_cases` (409) |
| Deactivating a client deactivates its in-flight cases | `ClientAdmin.SetActiveAsync` → `POST /internal/cases/clients/{code}/deactivate` | `dependency_unavailable` (503), client left active |
| Client renames, owner moves and the active flag appear on the client timeline | `ClientAdmin.RecordTimeline`, `ConfigurationChangeType.ClientUpdated` | — |

What is still open from that audit: case-engine materialisation of a client's workflow JSON (5b, gated
on item 2 below), a reverse lookup from a definition to the clients running it, and bulk migration of
every client on a given version. Those are convenience surfaces; the guards above are the correctness
ones and they are in place.

## 0a. Closed: the organisation is a tree with two axes

The hierarchy was five levels of unassigned semantics (`Organization → Region → Department → Section →
Team`) and staff belonged to one node and nothing else. It is now the shape the BRD describes, with the
work calendar and team membership built:

| Rule | Where it lives | Refusal |
|---|---|---|
| `Organization → Department → Unit → Team`, four levels, one root | `OrgUnitLevel` (re-levelled) | `org_unit_level_invalid` |
| Only an office (`Unit`) carries a work calendar, and it must | `OrgUnit.SetCalendar`, `OrgUnitService.ValidateCalendarAsync` | `org_unit_calendar_required` / `_not_allowed` / `_invalid` |
| A staff member is seated in one `Unit`/`Team`, never the root or a department | `OrgUnitService.IsSeat`, `UserAdmin` | `org_unit_not_seat` |
| A staff member belongs to 1..N teams, each with its own hierarchy role and reporting edge | `AgentTeamMemberships`, `TeamAdmin` | `team_membership_required` / `team_role_invalid` / `team_reports_to_invalid` / `team_cycle` / `team_not_in_agent_unit` |
| A team with members cannot be deactivated | `OrgUnitService.SetActiveAsync` | `org_unit_has_members` |
| The standard tree ships with the platform, insert-only | `OrgStructureSeeder` | — (skips, never throws) |

Still open from that audit, and deliberately so:

- **The office calendar is not yet an input to the SLA chain.** `ChainAsync` keeps working on the client's
  TAT agreement; wiring an office's week and window into it changes every turnaround calculation and needs
  its own change with its own tests.
- **Department access is stored, not enforced.** The BRD's "a user only sees its department's data" needs a
  `DepartmentAccess` matrix and a filter on every list; only the shape (department derived from the office)
  landed, so no endpoint narrows on it yet.
- **InsertUpdate is a route, not a convention.** `POST /api/v1/core/org-units` takes `id`-or-not as the
  master-data grid expects, and users/roles keep their verb-per-operation routes. The other masters
  (clients, packages, checks, lookups) are unchanged: adding `InsertUpdate` to them is mechanical but
  touches every chapter's contract, so it is sequenced separately.
- **`CityName` is free text.** There is no city master, so a typo in "Dubai" is a new city; the column is
  100 characters and the UI should offer a suggestion list built from the offices already in use.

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
`case.activated` to finalisation, with the HTTP activities calling the services back over the
internal key, and the timeline delays proven against the working-day calendar.

**This is also the gate on 5b.** The client configuration module stores, validates and versions each
client's workflow JSON (5a, shipped — see [OptimumCore](13-OptimumCore#client-master-and-configuration)),
but nothing materialises that JSON into an Elsa definition. Building the importer, the per-tenant
materialisation, the fingerprint reconciliation and the snapshot fallback (5b) before the engine has been
proven to run anything code-first would stack an unverified consumer on an unverified executor. Prove
this item, then 5b; until then the JSON is an authoritative *record* and the code-first lifecycle is the
executor.


## 3. Channel adapters are seams

| Seam | Current behaviour | Needed |
|---|---|---|
| `INotificationSender` (one per channel) | `SimulatedNotificationSender` logs the message and returns a `sim-…` id. Email, SMS and WhatsApp (`NotificationChannel.WhatsApp`) all have templates and are exercised by the follow-up plan | SMTP or Microsoft Graph for email, a gateway for SMS and WhatsApp |
| OptimaWH push | Three event constants (`integration.optimawh-push-requested` / `-pushed` / `-failed`), no publisher, no adapter, no retry, no delivery ledger | `OptimaQB`'s webhook egress (R14): endpoint contract and authentication (Q17), idempotency key, retry/DLQ, `WebhookDeliveries` ledger and replay |
| `IFollowUpEvidenceStore` | Files written under `Insufficiency:EvidencePath` on the local disk | Object storage shared by every replica, with retention and malware scanning |

**Done when:** a notification is delivered by a real provider, and a client-facing status change
reaches `OptimaWH` as a signed webhook with a recorded delivery row (R14).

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
finalised case, its closed SLA clock, the notification rows and the published outbox events, and the
same scenario runs in CI.

## 5. Container images

**Now:** only infrastructure is containerised; `.dockerignore` exists but there is no `Dockerfile`.

**Done when:** each host has a multi-stage image, `docker-compose.yml` gains a profile for the
services, and `/health/ready` is the compose health check.

## 6. Observability

**Now:** structured console logs, correlation ids and health probes.

**Done when:** OpenTelemetry traces span HTTP → outbox → Kafka → consumer with the same correlation
id, plus metrics for outbox lag, DLQ depth and SLA breaches.

## 7. First-run credentials

**Now:** `OptimumCore:Bootstrap` seeds `EMP-1001` as an administrator so the roster can be created at
all, with a sign-in credential from `SeedPassword`; development keys are committed in `appsettings.json`.

**Done when:** a deployment seeds the first administrator from a secret store, `OptimumCore:Bootstrap`
(and its `SeedPassword`) is disabled, and every key in `appsettings.json` is a placeholder overridden by
configuration.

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
`OptimaFY_Analytics` on a schedule, and the Package Engine assembles the document bundle a finalised case hands over —
all without a second write path.

## 10. Closed: the client TAT is configuration, and every clock reads it

**Was:** the two case clocks classified with compile-time bands (`SlaThresholds.For(kind)`), the case clock
closed on sufficiency instead of resuming, `MaxAttempts = 7` and the offsets `1,3,3,3,3,1,1` were constants,
the attempt plan was never reconciled with the window (a 10-day window silently stranded attempts 5–7), the
insufficiency TAT was computed twice from two different rule sets (static bands in CaseSlaEngine, the customer
profile in InsuffEngine), and the whole subject sat outside the client configuration lifecycle — no version
bump, no audit line, no publication snapshot, no permission, and no route through the gateway for the profile
surface.

**Now:**

| Gap | Fix |
|---|---|
| The KAM could not define a TAT | `PUT /api/v1/core/clients/{id}/tat` under the new `clients.tat` grant (held by the KAM bundle); stored in `CoreClientTatAgreements` |
| Only one clock was configurable | one document (`TatAgreement`) carries **both** clocks and is snapshotted onto each timer / insufficiency as it starts |
| Working hours/days were hard-coded per kind | `TatUnit` — working or calendar, hours or days — travels with the agreement |
| The working week was a deployment setting | `WorkingWeek` is per agreement (CSV; `sun-thu`/`mon-fri`/`all` accepted) |
| Pausing was wired to event names | `TatClockRule.PauseStages` — `POST /api/sla/{caseId}/stage/{stage}` applies the clock's own rule; any pair of stages is a config change |
| Sufficiency **closed** the case clock | `case.corrections-accepted` closes the insufficiency clock only; the case clock keeps running |
| A second round found a closed row | `SlaTimer.Reopen` / `POST /api/sla/{caseId}/reopen/{kind}` resume with the consumed remainder |
| Attempt count was the constant 7 | `InsufficiencyAttempts` (1–20) + `AttemptDelaysDays`, snapshotted per insufficiency |
| Plan vs window was never reconciled | `Validate()` refuses a plan that outlives the window, with the arithmetic in the message |
| The same insufficiency had two colours | both engines resolve the same document (`GET /api/v1/core/tat-agreements/{clientCode}`, cached, house-baseline fallback) |
| TAT was outside the lifecycle | writing it bumps `ConfigurationVersion` (a submitted/published client returns to `Draft`), writes `tat.updated` to the client audit, and the publication snapshot carries the document + fingerprint |
| The profile surface was unreachable through the gateway | `ReverseProxy:Routes.insufficiency-sla-profiles` → `insuff-engine` |

**Still open (10a):** the Elsa escalation workflow still derives its delays from the BRD plan
(`WorkflowTimeline`) rather than from the insufficiency's `NextAttemptDueAt`, so a customer on a 4-attempt
plan still gets 7-shaped workflow reminders. Done when the workflow reads `NextAttemptDueAt`/`AttemptLimit`
from the payload it already receives.

**Still open (10b):** a client with **no** TAT is not blocked from publication. It runs the house baseline
(12 working hours / 21 working days) by design, so "publishable but unbudgeted" is a reporting question
(`ClientReports`), not a blocker — the BRD's own default is a valid contract.

## 11. Revocation reaches the refresh chain, but not the token in flight

**Now:** `POST /api/v1/core/auth/login` (and `verify-otp`) opens a **session**: one `CoreUserSessions` row
holding only the SHA-256 of the refresh token, plus `POST /api/v1/core/auth/refresh`, which rotates the pair
and revokes every live session of that principal when a spent token comes back. `logout` revokes the session
and denylists the `jti`, and the shared validation in `OptimaFY.Core/Security` consults `CoreTokenDenylist`,
so a signed-out token answers **401 `token_revoked`** on every engine. An administrator password reset,
deactivation and a role change revoke the subject's sessions, so the *refresh* chain dies with them.

**Still open: the token already in flight.** A deactivated user or a reset password ends the refresh chain,
but the access token they are holding keeps working until `exp`, because the denylist is keyed on the `jti`
of a token somebody explicitly signed out and a session row does not record the jtis minted under it. Closing
it means either recording the `jti` per session (and denylisting the set on revoke-all) or a per-subject
"revoked before" mark the shared validation compares against `iat` — the second is cheaper and works for
every host. Until then the honest statement is *"revocation lands on the next refresh, not on the next
request."*

**Also open:** the self-service `first-login` and `change-password` routes are contract-only; when they land
they revoke through the same `RevokeAllAsync` (the `password-reset` reason is already used by the admin
reset).

## 12. The second factor is issued but not required, and nothing delivers it

**Now:** `isDev: 1` on a dev host returns a real single-use code and `POST /api/v1/core/auth/verify-otp`
redeems it for a second token — but the password step has *already* returned a usable token, so a client
that ignores `data.otp` signs in anyway. There is no SMS or email template for a sign-in code, and `Pro`
sign-in answers **501 `not_implemented`**.

**Why it was left:** making the code a gate changes the sign-in contract the SPA is being built against
(step 1 returns a challenge, not a token), and that needs a delivery channel first — a code the user
cannot receive is worse than no second factor.

**Done when:** step 1 answers `{ challengeId, expiresInSeconds, deliveryHint }` and no token, a
NotificationEngine template delivers the code on the user's channel, step 2 returns the token, `Pro` and
`Applicant` sign in through the same two steps off a `Pros` projection, and `AllowDevOtpResponse` is off
everywhere except a throwaway demo.

## 13. The check-package pipeline owes three follow-ups

**Now:** the 1..N pipeline is built — packages, optional members with their own prices, client-scoped
keywords, `POST /internal/intake/resolve` and `POST /api/cases/intake` — and it is documented end to end in
[Packages and check intake](15-Packages-and-Check-Intake). Three deliberate follow-ups remain, each recorded
with what closes it:

| Follow-up | Now | Closes when |
|---|---|---|
| Intake document **bytes** are not persisted | validated, size-capped, hashed (`CaseDocuments.Sha256`) and discarded; `CaseCheckSubmissions` keeps the normalised values | an object-store writer stores the decoded bytes and `CaseDocuments` gains a `StoredUri` |
| `ClientReadiness` does not require a package | a client with a workflow and checks is `ready` even with no package, so pre-package clients keep running | every active client is migrated onto a package, then readiness requires one |
| A case can still be submitted with no client (`POST /api/cases/`) | it runs `PlatformCheckCatalog.Defaults`, the three legacy checks | submission refuses a case with no `customerId`, so every case is pinned to a package |

**Why they were left:** each one changes behaviour for data that already exists (an object store the portal
does not have, clients configured before packages, and a legacy submit route with consumers). Shipping the
pipeline first means the follow-ups can be measured rather than guessed at.

## 14. Client onboarding owes two follow-ups

**Now:** the Stage 1 ladder is built — `Draft → Submitted → Approved|Rejected → Published`, the reviewer's
screen, per-currency prices, personal-data fields, the client audit trail and the country/currency masters —
and it is documented end to end in [Client onboarding](16-Client-Onboarding) and, for the SPA, in
[11 · Client Onboarding](14-Implementation-Guide/11-Client-Onboarding). Two follow-ups matter more than the
rest, because each one blocks a flow a user can walk into:

| Follow-up | Now | Closes when |
|---|---|---|
| ~~A client's **country** cannot be set through the API~~ | **closed:** `PUT /api/v1/core/clients/{id}/country` ships, and it freezes what the master said onto the client — see [12 · Reference & Master Data](14-Implementation-Guide/12-Reference-Data-and-Lookups) | — |
| Publication does not gate the intake | `publish` is the last rung and `client_not_published` exists, but `ClientReadiness` (`client-inactive` / `caseflow` / `checks`) never consults the release, so a case can start for an unpublished-but-ready client | every active client has been published once, then readiness gains a `published` term |

Also outstanding, and smaller: **a decision notifies nobody** (the history row is written, the message is
not), and a KAM cannot adopt a check or maintain keywords (`POST /clients/{id}/checks` and the keyword routes
are gated on `checks.write`, which the KAM role does not hold) — so a KAM can only build a package from checks
an administrator or team leader adopted first.

## 15. Reference and master data shipped; two snapshots remain

**Now:** the admin-managed module is built — six sets behind one contract, the usage register that makes delete
and deactivate safe, the append-only currency-rate history, `optionsFrom` resolved and frozen at publish, the
checks a client authors for itself, and a client's country frozen on use. It is documented for the SPA in
[12 · Reference & Master Data](14-Implementation-Guide/12-Reference-Data-and-Lookups) and for the service in
[13 · OptimumCore](13-OptimumCore). Two rows still read their master live instead of carrying a snapshot:

| Follow-up | Now | Closes when |
|---|---|---|
| A package **price** carries the currency code, not the rate it was quoted at | `ClientPackagePrice.CurrencyCode` + `Amount`; `CurrencyRateAdmin.SnapshotAsync` exists and is exercised by tests, but no column stores its result | `ClientPackagePrice` gains the snapshot columns (label, precision, base, rate, effective-from) in a follow-up migration, written inside the same save as the amount |
| A **personal-data field** offering a list carries the options inline, not the set they came from | `ClientPersonalDataField` stores its own options; `optionsFrom` is honoured in check bodies only | the field gains `OptionsJson` frozen from the reference data at save time, the same way a check body does |

Both are the same shape of change and neither is blocked on anything else: the service that takes the snapshot
(`CurrencyRateAdmin.SnapshotAsync`, `ICheckOptionSource`) already exists, so the work is a column, a migration and
one call each.

Also outstanding here: the reference-data **screens** are documented, not built — the SPA chapter describes the
six routes a set editor needs, but no React page consumes them yet.

## 16. Applicant self-service shipped; three follow-ups remain

**Now:** applicants sign up against a published client (`POST /api/v1/core/applicant/register`), sign in in
two steps (password → code → token + dashboard), change or reset a password through a one-time code, edit their
profile while no case is in flight, upload identity documents and follow their cases on the dashboard. The
anonymous `POST /api/auth/applicant-token` is off by default (`AllowApplicantExternalIdTokens: false`).
See [API reference](04-API-Reference#v1-applicant-self-service--apiv1coreapplicant) and
[Security model](07-Security-Model#applicant-sign-in).

| Follow-up | Now | Closes when |
|---|---|---|
| MRZ OCR | `POST /identity-documents/scan` parses `text/*` or `mrzText` (ICAO 9303 TD1/TD2/TD3 with every check digit) and refuses images with `503 mrz_ocr_unavailable` | a host registers an OCR-backed `IMrzReader` (Tesseract or a document service) — the seam is a DI registration, not a route change |
| Email delivery | the four `auth.*` templates are seeded and dispatch goes through the same `SimulatedNotificationSender` as every other channel; a real applicant cannot receive a code until an SMTP sender lands | the notification engine's channel adapter (roadmap item 3) is wired |
| Rate limiting | sign-in has the lockout ladder and one-time codes have `OtpMaxAttempts`, but no route in the solution is rate limited — sign-up and forgot-password are open to a scripted flood | a rate limiter is added at the gateway or per host |
| No durable case history | the dashboard prints the **current** status of each case (G14) | CaseEngine records stage transitions as history rows |

Two earlier gaps closed on the way: `UserAuditEntry.Summary` is clamped to the 1000-character column in the
entity (G12), and `UserAuditLog.RecordFor` finally has call sites — every applicant flow writes its audit row
with the applicant as the actor.

## 17. Closed: applicant case creation and case access shipped

The applicant portal now covers package/check discovery, per-check document upload with server-side OCR
(`IDocumentOcrEngine`; deterministic stub + configurable HTTP provider), draft auto-save and reminders,
validation → acknowledgment → LOA HTML → signature → signed LOA PDF (`SimpleLoaPdfRenderer`), payment
capture/validation for `B2C` clients (`PaymentType` per client, default `B2B`), case creation through
CaseEngine's internal intake (`MMYYYY-{SHORT}-{000001}` references from a yearly counter), case view,
insufficiency document upload, notification history with mapped delivery states, and the append-only ALCOA+
activity log (`ApplicantActivities`, hash-chained). The API surface for checks now lives under `/api/checks`
with `/api/spokes/**` kept as deprecated aliases. Remaining gaps: a live OCR provider integration test, a
real payment-gateway receipt check, and a background job host for the draft reminder sweep in environments
where the OptimumCore process is not long-lived.

## 18. Client management surface: profile, counters and contracts

**Now:** the client master and its configuration are built and tested — client CRUD with the four
service-configuration fields, the per-client workflow binding, check adoption, packages, the TAT
agreement and the onboarding ladder (items 10, 11, 14). The IMS client screens (Add/Edit Client, Client
detail, Portal Features) collect and display more than the API carries, so a screen either hides what the
design shows or cannot save it. The audit against the four screens found:

| Screen block | Fields the screen expects | Backend today |
|---|---|---|
| Identity | Alias Name, URL Name (the `(SCE-B2B)` label beside the client name is the URL name, not a second client) | — |
| Service configuration | Service provider, service type, payment gateway, SMS gateway, authentication method | — (none of the five was on the client row; all five added in slice 1 below) |
| Portal features | Enable business partners (PRO), auto-approve business partners, reference-based registration, feedback | — |
| Description | Description (EN), Description (AR) | — |
| Branding and links | Base URL, home page, support URL, about us URL, privacy policy URL, terms of use URL, pricing URL, YouTube URL | — |
| Logo | Upload / replace / remove; the list shows the logo | — (no object store; item 3 covers evidence storage) |
| Counters | Forms (= checks adopted by the client), applications, applications in progress, business partners, client users, reference codes, feedback, last reference code used at | built in slice 3 below (all eight, one read) |
| List | Filter on the five service-configuration fields and the four portal flags; sort on client code, name, created, updated, service provider, payment gateway; export | built in slice 2 below (filters, six sorts, CSV export) |

The Jira columns on the screen (`jiraIsDefault`, `jiraProjectKey`, `jiraId`) are dead: the solution has
no Jira integration and the backend does not carry them. They are dropped from the contract, not
modelled.

**Built so far (first slice, migration `AddCorporateClientBinding`):** the *Portal features* block's two
business-partner switches — `EnableBusinessPartners` / `AutoApproveBusinessPartners` on the client master,
written through `PUT /api/v1/core/clients/{clientId}/portal-features` (`clients.write`; an omitted switch
keeps its value, and turning registration off turns auto-approval off with it) and printed on the client
read model — with their consumer in the corporate portal (item 19): the anonymous picker
`GET /api/v1/core/corporate/clients` and a `clientCode` gate on `POST /api/v1/core/corporate/register`
(`403 corporate_registration_closed` when the client is inactive, unpublished or switched off;
auto-approval lands the corporate `Active` instead of `Pending`), the corporate's client binding with the
IMS `clientCode` filter and rebind, and the corporate profile fields (trade name, business activity,
website, countries of registration and operation, city).

**Built since (item 18, slice 1, migration `AddClientProfileFields`):** the *Identity* block
(`AliasName`, `UrlName`), the *Service configuration* block in full (`ServiceProvider`, `ServiceType`,
`PaymentGateway`, `SmsGateway`, `AuthenticationMethod` — none of the five was on the client row; the audit
above over-read "service provider/type/payment gateway exist"), the two remaining *Portal features* switches
(`EnableReferenceBasedRegistration`, `EnableFeedback`), the *Description* block (`DescriptionEn`,
`DescriptionAr`) and the eight *Branding and links* URLs (`BaseUrl`, `HomePageUrl`, `SupportUrl`,
`AboutUsUrl`, `PrivacyPolicyUrl`, `TermsOfUseUrl`, `PricingUrl`, `YouTubeUrl`) — nineteen columns on
`Clients`, written through `PUT /api/v1/core/clients/{clientId}/profile` (`clients.write`; omitted keeps,
empty string clears, a link must be an absolute http(s) URL, field-keyed `validation_failed` before anything
is stored, `client.updated` audit + timeline row) and printed on the client read model.

**Built since (item 18, slice 2):** the *List* block — `GET /api/v1/core/clients` now filters on the five
service-configuration fields (`serviceProvider`, `serviceType`, `paymentGateway`, `smsGateway`,
`authenticationMethod`, matched case-insensitively) and the four portal switches
(`enableBusinessPartners`, `autoApproveBusinessPartners`, `enableReferenceBasedRegistration`,
`enableFeedback`), sorts on `clientCode` / `clientName` / `createdAt` / `updatedAt` / `serviceProvider` /
`paymentGateway` in `asc` / `desc` (an unknown key falls back to `clientCode`; every ordering ends on the
client code so paging is stable), and `GET /api/v1/core/clients/export` (`clients.read`) downloads the same
filtered, sorted rows unpaged as RFC 4180 CSV (`ClientListExport`, 20 columns).

**Built since (item 18, slice 3, migration `AddClientReferenceCodesAndFeedback`):** the *Counters* block in
full, the reference-code store and the feedback table.

- **Reference codes** — `CoreClientReferenceCodes` (`ClientReferenceCode`): the codes a client hands its
  business partners for reference-based registration. `GET /api/v1/core/clients/{clientId}/reference-codes`
  (`clients.read`) lists them active-first then newest-first;
  `POST /api/v1/core/clients/{clientId}/reference-codes` (`clients.write`) issues one, generating
  `REF-XXXXXXXX` when the caller sends no code, canonicalising a sent code (trimmed, upper case,
  4–40 letters / digits / `-` / `_`), refusing a duplicate platform-wide as `409 reference_code_exists`,
  and auditing `client.reference-code-issued`; `POST …/reference-codes/{codeId}/revoke` (`clients.write`)
  flips `IsActive` with `RevokedAt` and audits `client.reference-code-revoked`. A revoked code is kept, not
  deleted, so its redemptions stay explainable; revoking twice answers the unchanged row.
  `POST /api/v1/core/corporate/register` now also accepts `referenceCode` — the code selects the client in
  place of `clientCode` (an unknown or revoked code is `400 reference_code_invalid` **before** the client's
  switches are read, so a caller cannot probe which clients exist), the client must have
  `enableReferenceBasedRegistration` on (`403 corporate_registration_closed` otherwise), a `clientCode` sent
  alongside it must name the same client (`validation_failed` on `referenceCode`), and the redemption
  (`UseCount` / `LastUsedAt`) rides the same save as the corporate it admits, so a refused registration
  never burns one.
- **Feedback** — `CoreClientFeedback` (`ClientFeedback`): `POST /api/v1/core/corporate/feedback` (corporate
  portal) stores a 1–5 rating plus an optional ≤1000-character comment against **the client its corporate is
  bound to** (never a client from the body), gated by `CorporateGate.RequireActiveAsync` and then the
  client's `enableFeedback` switch (`403 corporate_feedback_closed` until the client turns it on), auditing
  `corporate.feedback-submitted`.
- **Counters** — `GET /api/v1/core/clients/{clientId}/counters` (`clients.read`) answers the eight figures as a
  standalone read beside the client (not inside the client row): `forms` (the client's active adopted checks),
  `applications` / `applicationsInProgress` (CaseEngine's new `GET /internal/cases/counts?clientCode=`,
  which shares the `in-flight` terminal-stage guard so the two can never disagree; an unreachable engine reads
  0 + a warning rather than failing the row), `businessPartners` (`Corporate.ClientId`),
  `clientUsers` (the `Pro` rows of those corporates — the only client-side users the solution has),
  `referenceCodes` (**live** codes only), `feedback` (rows) and `lastReferenceCodeUsedAt` (the newest
  `LastUsedAt` across **all** the client's codes, revoked included).

**Still open from the table above:** the logo only — blocked on item 3 / R12 (no object store). The eight
counters, reference codes and feedback are built; the *Client users* counter deliberately counts the
corporate-portal users rather than a staff-user→client link, which does not exist.

**Done when:** every block above is readable and writable through the client API, IMS `/clients` shows
it, the eight counters are derived from rows that already exist plus the stores this item adds (reference
codes, feedback), and the list filters, sorts and export are covered by tests.

## 19. PRO / corporate portal: registration, review, B2B submission and wallet

**Before slice 1:** nothing of this existed. The `Pro` register (`Domain/Pro.cs`, permissions `pros.read` /
`pros.write`) was an individual partner officer who signed in with a `ProCode`; it was not a corporate
organisation. There was no corporate entity, no public registration, no review step, no finance role, and no
wallet or credit ledger.

The flow the business described:

1. The corporate registers on the public portal — company and contact details, password.
2. It lands in **Pending** and is reviewed by a key account manager (profile) and Finance (payment
   method and remarks). Setting **review status** and **payment method** and saving *is* the approval.
3. An **Active** corporate submits cases on behalf of applicants (B2B), paying by one of three methods:
   **Wallet Top-Up (Bundle)** — prepaid credit drawn down per submission; **Pay by monthly invoice** —
   each submission is recorded and invoiced at month end; **Pay on submit** — the submission is held
   until a payment reference is supplied.
4. The wallet shows Topped Up Amount, Used Amount and Balance; the corporate's users are listed and
   managed under the corporate; the profile mirrors the entity: Corporate Name, Name / Email / Mobile
   No, Corporate ID / Type, Sponsor, Corporate Logo, Contact Type, Address, Payment Method, Review
   Status, Remarks.

IMS screens that must be served: **List Corporate** (counters *Total No. of Corporate Users*, *Total
Wallet Balance*, *Total No. of Demo Requests*; filters on status, corporate type, payment method, e-mail
and phone; *Filter by Services* with Form Type / Service Type / Corporate Type; the demo-request list)
and **CorpPro Users List** (the corporate's own users with add / edit / delete / resend invite).

**Not in scope:** collecting card payments (the solution has no payment gateway — Q22), invoice
documents, and a KAM-assignment workflow.

**Built so far (slice 1, migration `AddCorporates`):** `Corporates`, `CorporateWalletEntries`,
`CorporateDemoRequests`; `Pro.CorporateId` / `IsPrimaryOwner` (Q20); the `finance` role and the
`corporates.read`, `corporates.write`, `corporates.review`, `corporates.wallet` permissions (Q21); public
registration, the two-step sign-in and the refresh on the shared route (`/api/v1/core/corporate`); the
profile and wallet reads; and the IMS surface (List Corporate with its summary counters and filters, the
profile edit, the review, the corporate's users with invitation, the wallet ledger and top-up, the
demo requests) — see
[Corporate & PRO Portal](14-Implementation-Guide/15-Corporate-and-PRO-Portal).

**Built since (slice 2):** corporate password change and reset through a one-time code
(`/api/v1/core/corporate/password/change/request|confirm`, `/password/forgot`), which is also how an invited
user sets a first password; `corporate_user_not_found`; the `corporate.password-changed` audit action and the
`auth.password-changed` email.

**Built since (slice 3, migration `AddCorporateClientBinding`):** the client gate from the item-18 switches
(Q24) — a registration names the client it registers against (`clientCode`), the anonymous
`GET /api/v1/core/corporate/clients` picker lists the active, published clients that accept business
partners, `403 corporate_registration_closed` refuses the rest, and a client with auto-approval on lands the
corporate `Active` instead of `Pending`; the corporate's client binding (printed on the profile as
`clientId` / `clientCode` / `clientName`, IMS filter `clientCode`, IMS rebind through
`PUT /api/v1/core/corporates/{corporateId}`); the reviewer's name (`reviewedByName`) on the profile; and the
extra profile fields (trade name, business activity, website, countries of registration and operation,
city).

**Built since (slice 4, migration `AddCorporatePermissions`):** the corporate permission flags
(`create_case`, `view_billing`, `view_all_cases`, `manage_users`) on `Pro` - any combination, the primary owner
holding all four implicitly and unable to be demoted or removed, a new invited user holding none; the
`corporate_permission` claim per code on the `pro` token (also on refresh, re-read from the row) while the role
stays `pro`; `403 corporate_permission_denied`; the trade gate `CorporateGate` that refuses a pending
corporate (`corporate_not_active`), a missing permission and a deactivated account; the shared
`CorporateMembers` service behind both the IMS CorpPro Users List and the portal's `/corporate/users` routes
(list, invite, edit, remove, resend — gated on `manage_users`); and `permissions` on the member request and
response.

**Built since (slice 5, CaseEngine migration `AddCaseSubmitter`):** the B2B submission — a corporate user
with `create_case` submits on behalf of an applicant, the applicant row is created once per client and
mailbox (`{CLIENTCODE}:{email}`, so the person keeps the case and can be given a password later), and the
intake carries `SubmittedByCorporateId` / `SubmittedByUserId` / `SubmittedByUserName` onto the case
(`CaseFile` columns, `CaseResponse`, `CaseListItem`, `ApplicantCaseItem`); CaseEngine's internal
`GET /internal/cases/by-corporate/{corporateId}` and `.../by-reference/{reference}` (a reference another
corporate submitted answers 404); the portal's `GET /corporate/packages[/{packageCode}]` (the corporate's
client catalogue), `POST /corporate/cases`, `GET /corporate/cases` (cards: total / pending / in progress /
closed; filters: status, keyword, date window; paging; rows print client, applicant, package, submitted by;
only own rows without `view_all_cases`) and `GET /corporate/cases/{referenceNumber}`; the IMS corporate
Applications tab (`GET /corporates/{id}/applications` and `/applications/summary`); `corporate_client_missing`
(409) for a corporate with no client; and the `corporate.case-submitted` audit action.

**Built since (slice 6, migration `AddCorporateCharges`):** `CorporateCharge` (paid_wallet / paid_on_submit /
unbilled / awaiting_payment / invoiced / void) and `CorporatePendingSubmission`; the three payment methods'
draw-down at submission — `wallet_top_up` debits the wallet with a `Usage` ledger entry (insufficient balance
answers `corporate_wallet_insufficient`, another currency `corporate_wallet_currency_mismatch`),
`monthly_invoice` records an `Unbilled` charge, and `pay_on_submit` holds the submission
(`POST /corporate/submissions/{submissionId}/payment { paymentReference, paidAt?, amount? }` releases it once
the reference is present and unused and the amount covers the price; nothing reaches CaseEngine while it is
held, and the original submitter stays stamped on the case); `corporate_payment_method_required` (409) for an
Active corporate with no method, `corporate_pending_submission_not_found` (404),
`corporate_payment_reference_invalid` (400).

**Built since (slice 7, migration `AddCorporateInvoices`):** `CorporateInvoice` (issued / paid / overdue / void,
numbered `INV-MMYYYY-000001` from a month-scoped counter), `CorporateInvoiceLine` and the counter; invoice
generation collecting a period's `Unbilled` charges (a second run finds nothing left to bill, the charges turn
`Invoiced`); Finance marking an invoice paid with its reference (audited `corporate.invoice-issued` /
`corporate.invoice-paid`); the portal's Finance dashboard (`GET /corporate/billing/summary`: wallet, outstanding
total and count, month-to-date spend), `GET /corporate/invoices` (status filter, paged) and
`GET /corporate/invoices/{invoiceId}` (with lines) — all gated on `view_billing`; the IMS invoice endpoints
(`GET /corporates/{id}/invoices[/{invoiceId}]`, `POST .../invoices/generate`, `POST .../invoices/{invoiceId}/pay`
on `corporates.wallet`). Generation was IMS-only until slice 11 added the monthly sweep.

**Built since (slice 8):** the List Corporate rows carry `applicationsCount` (read from CaseEngine per row,
failing soft to 0), the list gained the `corporateName` filter beside `clientCode` / `status` / `paymentMethod`
and the summary now counts `activeCorporates` and `suspendedCorporates` beside the pending, users, wallet and
demo-request counters. The detail tabs read the slice 5-7 endpoints (Applications, Users with permissions,
Billing). There is no list export: the client list has no export convention to mirror.

**Built since (slice 9, email wording):** two corporate templates in the notification catalogue —
`corporate.auth.otp` and `corporate.auth.password-changed` — and `CorporateNotifications` now queues them, so
a PRO is never addressed as an applicant.

**Built since (slice 10, insufficiency upload + notification log):** `POST
/corporate/cases/{referenceNumber}/insufficiencies/{checkCode}/documents` (gate `create_case`) attaches a
document to an open insufficiency on the applicant's behalf through the same `ApplicantCaseDocuments` storage
the applicant portal uses — the corporate must own the case and the user must see it (404 otherwise), the
insufficiency must be open (`insufficiency_not_found`), the check must be one the case runs
(`intake_check_unresolved`) and the applicant row must be the corporate's client's (`applicant_not_found`) —
with the `corporate.insufficiency-document-uploaded` audit row and the new catalogue template
`corporate.case.insufficiency-document-uploaded` queued **to the uploading PRO**, never to the applicant;
`GET /corporate/notifications` mirrors the applicant portal's notification history for the token's mailbox
through the same gateway; `CorporateCases` now shares one `GetScopedCaseAsync` between the case view and the
upload.

**Built since (slice 11, monthly invoice sweep):** `CorporateInvoiceSchedulerJob` and its hosted service (the
draft reminder sweep's `PeriodicTimer` shape) bill the previous UTC month for every Active `monthly_invoice`
corporate with `Unbilled` charges once the day reaches `CorporateInvoices:IssueDay` (default 1), calling the
same `CorporateBilling.GenerateAsync` the IMS call uses — numbering, audit row and due date unchanged, a
repeated tick bills nothing; options `CorporateInvoices` (`Enabled`, `IntervalMinutes`, `IssueDay`).

**Still open:** logo upload (blocked on item 3 / R12 — there is no object store), and the *Filter by Services*
filters (the corporate is bound to a client, but not to a service or a form type, so those two filters have
nothing to read).

**Slice plan (agreed 2026-12-17, decisions recorded):** the four open questions were settled as follows —
a corporate-submitted case is **for a person the corporate user submits on behalf of** (an `Applicant` row
under the corporate's client, so that person can sign in later); roles are **free combinations of
permission flags** (`create_case`, `view_billing`, `view_all_cases`, `manage_users`); a corporate
auto-approved without a payment method **signs in but is refused at submission** with
`corporate_payment_method_required` until Finance picks one; invoices are **records only** (no PDF).

| Slice | Scope | Status |
|---|---|---|
| 3 | Client binding + the item-18 gate (above) | **built** |
| 4 | Corporate permission flags on `Pro`, a `corporate_permission` claim, `corporate_permission_denied`, the `corporate_not_active` trade gate, and portal user management shared with IMS | **built** |
| 5 | B2B case submission: submitter fields on `CaseFile` (`SubmittedByCorporateId` / `SubmittedByUserId` / `SubmittedByUserName`), `by-corporate` internal route, portal `/corporate/packages` and `/corporate/cases` (cards, filters, rows, insufficiencies, notifications), IMS corporate Applications tab | **built** (insufficiency upload / notification log added in slice 10) |
| 6 | `CorporateCharge` and the three payment methods' draw-down (`wallet_top_up`, `monthly_invoice`, `pay_on_submit` held in `CorporatePendingSubmission` until the payment reference is validated) | **built** |
| 7 | `CorporateInvoice` / `CorporateInvoiceLine`, monthly generation, the portal billing summary and invoices (gate `view_billing`), IMS invoice endpoints | **built** (scheduler added in slice 11) |
| 8 | IMS List Corporate and detail tabs catch-up (KPIs, filters, counters, Applications/Users/Billing tabs, export if the client list has one) | **built** (no export: the client list has none to mirror) |
| 9 | Polish: corporate email wording, *Filter by Services* via the client binding; logo upload stays blocked on item 3 / R12 | **partial** (email wording built; *Filter by Services* and logo still blocked) |
| 10 | Corporate-side insufficiency document upload and the notification log, with their own template | **built** |
| 11 | Monthly invoice background sweep (previous UTC month, on or after the configured issue day) | **built** |

Each slice is one migration (where needed), service + endpoints + tests, and this wiki updated in the same
commit, so the Azure DevOps code wiki shows exactly how far the build has got if work resumes later.

**Done when:** a corporate can register, be approved, sign in, top up, submit a B2B case under one of
the three payment methods, and an IMS user can see the corporate, its users, its wallet and the demo
requests — each covered by tests.

## Priority order

The order that matters is the phased roadmap in
[Target architecture and gap analysis](12-Target-Architecture-and-Gap-Analysis#d-implementation-roadmap);
this list only maps today's items onto it:

| Here | Phase there |
|---|---|
| 1. EF migrations | **R1** — first, because it blocks any real deployment |
| 4. End-to-end automation | **R2** — the pipeline and the integration test project |
| 7. First-run credentials, 8. Gateway hardening | **R3** |
| 11. Revocation reaches the refresh chain | **R3** — sessions, rotation and the `jti` denylist shipped; revoking the in-flight token is the remainder |
| 12. The second factor | **R3** for the contract, then **R5** for the code's delivery channel |
| 6. Observability | **R4** |
| 3. Channel adapters (email, evidence storage) | **R5** (contracts) then **R12** (evidence object storage) |
| 2. Elsa runtime, 3a. QA handover consumer | **R7** |
| 2 (5b). Materialise a client's workflow JSON | **after R7** — the importer and fingerprint reconciliation are gated on item 2 passing |
| 9. Read model, reporting and packaging | **R8**, **R9**, **R10** |
| 13. Check-package pipeline follow-ups | **R12** for the document object store; the other two are small and standalone |
| 10a. Elsa escalation delays from `NextAttemptDueAt` | after **R7** — the runtime has to be live before the delays matter |
| 5. Container images | not on the critical path — **ADR-006** prefers VMs until replica counts demand otherwise |
| 18. Client management surface | product workstream, not an R phase — schema changes ride on **R1**; logo storage rides on item 3 (**R12**) |
| 19. PRO / corporate portal | product workstream, not an R phase — needs **R1** for schema; partner invites follow item 3 (**R5**); the payment channel is **Q22** |
