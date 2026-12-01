# Testing

```bash
dotnet test tests/OptimaFY.Tests          # 295 tests, all green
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
| Application service | `Cases/CaseServiceTests` | Submit, auto-assign, outbox rows, spoke activation (3 checks + 3 commands), aggregation, `ChecksNotTerminal`, `NotFound`, per-day reference sequencing |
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
| Organisation hierarchy | `OptimumCore/OrgUnitHierarchyTests` | One root, levels derived from the parent, level five is a leaf, unique codes, active-parent rule, subtree re-pathing on a move, cycle and cross-level moves refused |
| Organisation lifecycle | `OptimumCore/OrgUnitLifecycleTests` | Deactivation blocked by active children/members, reactivation needs an active parent, leader must be a member, member and child counts |
| Roster | `OptimumCore/UserAdminTests` | `UserRoles` rows beside `RolesCsv`, machine roles refused, paging/search/role/unit filters, duplicate email conflict, leader deactivation blocked, membership audit |
| Caseload | `OptimumCore/CaseloadTrackerTests` | Assignment opens, reassignment moves, finalisation closes, unknown agent ids ignored, full recount repairs counters |
| Permission claims | `OptimumCore/TokenPermissionTests` | Admin token carries every permission, a validation agent only its bundle, a widened bundle reaches the next token |
| Password sign-in | `OptimumCore/PasswordSignInTests` | Wrong password and unknown identifier answer the same code, lockout after five failures and its window, a deactivated user, rehash of a stale hash, the legacy route closed by default |
| One-time codes | `OptimumCore/OtpChallengeTests` | Code is never stored in clear, single use, expiry, the attempt cap, re-issue supersedes the previous challenge, unknown id indistinguishable from a wrong code |
| `isDev` gating | `OptimumCore/DevOtpSignInTests` | Flag off ⇒ 403 `dev_otp_not_enabled`, flag on ⇒ a real challenge, `otp` absent on an ordinary sign-in, `verify-otp` redeems once, a `Pro` body answers 501 before the flag is consulted |
| v1 roster | `OptimumCore/V1UserDirectoryTests` | Paging/search/sort, the joined projection (`orgUnitPath`, `leaderAgentId`, `passwordSet`, `firstLoginRequired`), create-only conflicts, self-deactivation and last-admin guards |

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
