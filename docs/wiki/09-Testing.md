# Testing

```bash
dotnet test tests/OptimaFY.Tests          # 489 tests, all green
dotnet test tests/OptimaFY.Tests --filter FullyQualifiedName~CaseServiceTests
```

The suite is plain xUnit with `Microsoft.EntityFrameworkCore.InMemory`. There is no test host, no
containers, no broker: every test is a few milliseconds and can run on every save.

## What is covered

| Area | Files | Assertions worth knowing |
|---|---|---|
| State machine | `StateMachine/CaseStateMachineTests` | Every legal transition; actor, reason and owner refusals; terminal stages accept nothing |
| Aggregation | `StateMachine/CaseAggregationTests`, `Cases/CaseFileAggregationTests` | Any negative spoke ⇒ negative report; `NotRequired` handling; aggregation refused while a check is open |
| Lifecycle | `Cases/CaseFileLifecycleTests` | Stage/status pairings, insufficiency loop, correction rejection keeps the remaining window |
| Application service | `Cases/CaseServiceTests` | Submit, auto-assign, outbox rows, spoke activation (3 checks + 3 commands), aggregation, `ChecksNotTerminal`, `NotFound`, per-day reference sequencing, **pinning** (the configuration at activation, only the adopted checks dispatched, a newer version cannot move a running case, `client_not_ready` / `client_inactive` / `dependency_unavailable` refusals, the unpinned defaults), in-flight counting, and the deactivation cascade |
| Insufficiency plan | `Domain/InsufficiencyPlanTests` | Attempt schedule, follow-up numbering, escalation to unsuccessful |
| Insufficiency clock | `Insufficiencies/InsufficiencyClockTests` | Working-day elapsed/remaining, weekend does not consume time, band per customer thresholds, pause on corrections + resume, expiry, next-attempt scheduling, once-only due notices |
| Insufficiency engine | `Insufficiencies/InsufficiencyServiceTests` | Customer agreement resolved and snapshotted (a later edit does not move a live deadline), default fallback, sweep band changes and auto-expiry to `HandedToQa`, attempt-due published once, planned follow-up dispatched exactly once, provider outcome closing an attempt, telephonic follow-up with evidence, evidence validation (type, size, empty), follow-up log, clock filters and urgency ordering, profile validation/deactivation |
| Insufficiency worklist | `Insufficiencies/InsufficiencyServiceTests` | Filters on status/band/mark/owner/date, sort + paging with `totals` over the whole evaluated set, `MaxWorklistRows` cap reported as `truncated`, `hasMore` on a later page, the 360 payload's `nextAction` + audit head |
| Insufficiency triage and audit | `Insufficiencies/InsufficiencyServiceTests` | Assign / reassign / clear, `owner_unchanged` and `conflict` refusals, mark lifecycle isolated from the eight-status lifecycle, one audit line per change with the caller as actor, audit paging, `action`/`from`/`to` validation, `insufficiency_not_found` |
| Follow-up dispatcher | `Insufficiencies/FollowUpNotificationDispatcherTests` | Raise goes out by email **and** SMS, a plan step uses its own channel (WhatsApp = 4), a call is left to the IMT agent, a missing address is never treated as a contact, rejection reason and window-expiry escalation |
| Notification outcomes | `Messaging/NotificationEventsConsumerTests` | `insufficiency.attempt-N` parsing (1-7 only, case-insensitive), delivered and abandoned close a follow-up, a transient `Failed` is ignored, another engine's message never settles one |
| Service levels | `Insufficiencies/InsufficiencySlaPolicyTests` | BRD defaults, ascending bands, purple ≤ window, window guard rails, customer key normalization |
| Working time | `Time/WorkingDayCalendarTests`, `Time/WorkingTimeClockTests` | Weekends and holidays skipped, business hours respected |
| Workflow timeline | `Workflows/WorkflowTimelineTests` | Padded calendar delays stay inside the BRD working-day window |
| Registration | `Workflows/WorkflowRegistrationTests`, `Messaging/MessageBusRegistrationTests` | Elsa on/off descriptors; in-process bus selection and its startup notice |
| Identity bootstrap | `OptimumCore/AccessBootstrapTests` | One administrator for an empty roster, nothing when the roster is populated, `Enabled=false` respected |
| Role catalogue | `OptimumCore/RoleCatalogTests` | Seeded roles and permissions, admin holds every grant, admin bundle immutable, unknown permission rejected, widened bundle reaches the token |
| Organisation hierarchy | `OptimumCore/OrgUnitHierarchyTests` | One root, levels derived from the parent, `Team` is a leaf, unique codes, active-parent rule, subtree re-pathing on a move, cycle and cross-level moves refused, a staff seat only in `Unit`/`Team` (`org_unit_not_seat`) |
| Organisation lifecycle | `OptimumCore/OrgUnitLifecycleTests` | Deactivation blocked by active children/members (seats **and** team memberships), reactivation needs an active parent, leader must be a member, member and child counts |
| Office calendar | `OptimumCore/OrgCalendarTests` | A `Unit` requires the calendar and other levels refuse it, country must exist and be active, day-range shorthand (`sun-thu`, `all`) normalises to the canonical list, a window that ends before it starts is refused, the UTC pair is derived and wraps past midnight |
| Seeded structure | `OptimumCore/OrgStructureSeederTests` | Three departments, three offices with their real weeks and offsets, four teams per Operations office, insert-only (a rename and a hand-edited calendar survive a second run), a missing country is skipped rather than fatal |
| Teams | `OptimumCore/TeamMembershipTests` | Replace-all set semantics, the four hierarchy roles and nothing else, one primary, a team must sit inside the member's own office, no self-report and no cycle, a deactivated account cannot be seated, a team with members cannot be deactivated, the roster orders manager → team lead → senior → agent, and a hierarchy role never becomes an `AgentRole` |
| Roster | `OptimumCore/UserAdminTests` | `UserRoles` rows beside `RolesCsv`, machine roles refused, paging/search/role/unit filters, duplicate email conflict, leader deactivation blocked, membership audit |
| Caseload | `OptimumCore/CaseloadTrackerTests` | Assignment opens, reassignment moves, finalisation closes, unknown agent ids ignored, full recount repairs counters |
| Permission claims | `OptimumCore/TokenPermissionTests` | Admin token carries every permission, a validation agent only its bundle, a widened bundle reaches the next token |
| Password sign-in | `OptimumCore/PasswordSignInTests` | Wrong password and unknown identifier answer the same code, lockout after five failures and its window, a deactivated user, rehash of a stale hash, the legacy route closed by default |
| One-time codes | `OptimumCore/OtpChallengeTests` | Code is never stored in clear, single use, expiry, the attempt cap, re-issue supersedes the previous challenge, unknown id indistinguishable from a wrong code |
| `isDev` gating | `OptimumCore/DevOtpSignInTests` | Flag off ⇒ 403 `dev_otp_not_enabled`, flag on ⇒ a real challenge, `otp` absent on an ordinary sign-in, `verify-otp` redeems once, a `Pro` body answers 501 before the flag is consulted |
| v1 roster | `OptimumCore/V1UserDirectoryTests` | Paging/search/sort, the joined projection (`orgUnitPath`, the resolved `seat` with its department, `teams[]`, `leaderAgentId`, `passwordSet`, `firstLoginRequired`), create-only conflicts, self-deactivation and last-admin guards |
| Client master | `OptimumCore/ClientAdminTests` | Code conformance (`acme` → `ACME`), case-insensitive uniqueness, malformed codes as `validation_failed` not a crash, KAM must hold the role / exist / be active, audited owner moves, `Active`-only KAM counts, idempotent deactivation |
| Client configuration | `OptimumCore/ClientConfigurationTests` | Adopt freezes the version (`updateAvailable` false), a later publish flips it without touching the copy, migrate retires the old row and writes `Adopted` + `Migrated` history, re-adopt is idempotent, a draft is not assignable, an inactive client cannot bind, two clients own independent copies, the internal read returns the copy **with its fingerprint** |
| Check adoption and data | `OptimumCore/ClientCheckTests` | Adopt binds v1, duplicate check code conflicts (case-insensitive), valid data normalises (trim, invariant number), missing/invalid/unknown fields reported per field, an unadopted check answers `check_not_configured_for_client`, a new version flips `updateAvailable` and changes what validates, retire removes it and writes history |
| Check schema | `OptimumCore/CheckDefinitionTests` | All seven data types accepted, **both labels kept on the title and every field**, an English-only body refused at publish on `titleAr` + `fields[0]` while its stored copy still reads, the canonical form keeps Arabic unescaped and value-only options compact, a bidi override character rejected, duplicate option values rejected case-insensitively, an untranslated option falls back English → value, submitted data matched on the option `value` never its label, an eighth data type rejected, dropdown without options rejected, duplicate field codes rejected case-insensitively, a lookaround pattern rejected, a safe pattern accepted, backwards numeric range rejected, oversized body rejected before parsing |
| In-flight guards | `OptimumCore/ClientInFlightRulesTests` | A client keeps its KAM while a case is in flight (`client_has_open_cases` 409) and can be orphaned once they finish, a move to another KAM is recorded on the timeline as `ClientUpdated`, deactivating a client deactivates its in-flight cases (audited with the count), a client is **left active** when the case engine cannot cancel its cases, an unreachable case engine refuses the orphan, a definition cannot be retired while a case runs it (`definition_in_use` 409) and a retired one can no longer be adopted, `ready`/`missing` on the client projection, and the internal configuration read's versions + fingerprints |
| Families, packages, keywords | `OptimumCore/CheckPackageTests` | Publishing without a family is `check_family_missing` and the family travels into the client copy and its internal snapshot; a package with no checks / a duplicate member / a free optional member / an unknown member is refused with its own code; adopting a package adopts its checks and the quote is `price + selected optionals` (500 → 650); a keyword needs an adopted check and is unique per client (normalised); resolve answers the package members with schemas, families and prices, and refuses an unknown/duplicate check, a wrong package and an unready client; free text adds the check the client learned |
| Intake pipeline | `Cases/CaseIntakeTests` | A full intake validates base64 documents, pins the package snapshot, dispatches one check per resolved check, stores document hashes + normalised values and writes the acknowledgement request; a check without a document / a disallowed content type / a missing field refuses **before** the case row exists (`intake_document_missing`, `document_type_not_allowed`, `validation_failed` with `SALARY.employeeName`); an unavailable (`dependency_unavailable` 503) or refused resolver never creates a case |
| Error catalogue | `Errors/ErrorCatalogTests` | Every `ErrorCodes` constant is catalogued (reflection), the catalogue describes no unknown code, codes are unique with a title and a meaning, and `Describe` never throws for an unknown code |
| Workflow catalogue | `OptimumCore/WorkflowDefinitionCatalogTests` | Unknown activity rejected (`unsupported_activity_type`), empty `activities` rejected, duplicate activity ids rejected, the export form of a type name accepted, the fingerprint is stable and sensitive, publish increments the version, the manifest reports the newest, a published body reads back byte for byte |
| Actor mapping | `Security/CaseActorRolesTests` | **The KAM never resolves to `CaseActor.System`**, every slug but `internal` maps to a real actor, highest privilege wins, `IsStaff` excludes the KAM, the bundle is read-only, the catalogue and the admin grants stay in step |
| KAM scoping | `Cases/CaseAccessScopeTests` | A desk role is unrestricted with **zero** directory calls, a KAM is limited to its codes (case-insensitively), no clients means nothing, an unreachable directory fails closed, a KAM that is also a desk agent keeps the full view |

`CaseServiceTests` deserves a note: it runs the real `CaseDbContext` model on the in-memory provider,
so it doubles as an aggregate-mapping test — owned spoke checks, enum conversions and outbox enqueue
are all exercised, not mocked away.

## What is deliberately not covered

| Gap | Why | Where it is handled |
|---|---|---|
| Elsa runtime execution | Resolving the orchestrator boots the whole engine and needs a BPM database | `WorkflowRegistrationTests` asserts the descriptor only; runtime is an integration concern |
| Kafka round trips | Needs a broker | `InMemoryEventBus` exercises the same `IEventBus` contract |
| HTTP endpoints end to end | Needs hosts and a database | `scripts/smoke.sh` covers the happy path against real SQL Server. The v1 layer is kept thin for this reason: mapping lives in `Application/V1/UserDirectory.cs`, so `V1UserDirectoryTests` asserts the contract without booting a `WebApplicationFactory` |
| SQL Server specific behaviour | Tests use the in-memory provider | Migrations and indexes are verified when the schema is created |
| Email delivery | A seam (`IEmailSender`) | Replaced by a fake in tests; a live provider is a deployment step |

## Conventions

- One behaviour per test, named as a sentence: `Aggregation_is_refused_while_a_spoke_is_open`.
- Arrange helpers at the top of the class (`Create`, `Request`, `Configuration`), `[Fact]` methods
  below — no shared mutable state between tests.
- Fixed clock (`FixedSystemClock`) instead of `DateTimeOffset.UtcNow`; every date-sensitive assertion
  is deterministic.
- A test asserts a business rule, not an implementation detail: if a test has to change when a private
  method is renamed, it is testing the wrong thing.
