# 13 — OptimumCore

OptimumCore (`:5087`, `OptimaFY_OptimumCore`) is the platform service that replaced
`OptimaFY.IdentityEngine`. It owns the staff roster, the role and permission catalogue, the
organisation hierarchy, the caseload ledger and the audit trail; it also owns the **client master**,
the **client configuration** (which workflow and which checks a client runs) and the **global design
catalogues** those configuration rows are copied from. It still issues the access tokens every other
host validates.

It is **configuration only**: no case data, no workflow state, no cross-service navigation
properties, and **no reference to Elsa**. One database per service still holds.

| Concern | Table(s) | Notes |
|---|---|---|
| Staff roster | `Agents`, `UserRoles` | `Agents.RolesCsv` is a denormalised cache kept in step with `UserRoles`, so existing token and assignment queries keep working |
| Sign-in credential | `CoreCredentials` | One PBKDF2 row per principal, unique on `{UserType, Identifier}` and on `{UserType, SubjectId}`, with its failure counter, lockout window and last sign-in. `Agents.Gender` is the one roster column the v1 create form needed |
| One-time codes | `CoreOtpChallenges` | Salted hashes only, single use, superseded on re-issue ([Security](07-Security-Model#one-time-codes)) |
| Role catalogue | `Roles`, `Permissions`, `RolePermissions` | seeded with `HasData`, so the vocabulary ships with the migration |
| Organisation | `OrgUnits`, `AgentTeamMemberships` | four levels, materialised `Path`, per-office calendar, team memberships |
| Caseload | `CaseloadEntries` | one row per case; open rows are the caseload |
| Audit | `UserAudit` | append-only |
| Applicants | `Applicants` | IMS projection, unchanged |
| Client master | `CoreClients` | code 2-10 chars, `KamAgentId`, `Status`; unique on the case-folded code |
| Client configuration | `CoreClientCaseflows`, `CoreClientCheckDefinitions` | **frozen copies** of published global versions - the isolation mechanism (§ below) |
| Configuration history | `CoreClientConfigurationHistory` | append-only, carries the JSON that was in force |
| Reference codes | `CoreClientReferenceCodes` | codes a client hands its partners; unique on the canonical upper-case `Code` platform-wide, revoked rows kept |
| Client feedback | `CoreClientFeedback` | one row per portal feedback: the client, the corporate, the submitting `Pro`, 1-5 rating, optional comment |
| Global design catalogues | `CoreWorkflowDefinitions` / `…Versions`, `CoreCheckDefinitions` / `…Versions` | the documents; `(Id, Version)` is the key and a version is never updated |
| Messaging | `OutboxMessages`, `InboxMessages` | from `ServiceDbContext` |


## Sign-in

`POST /api/v1/core/auth/login` is the only route that mints a staff token: `{ userType, identifier,
password }` in, `{ accessToken, tokenType, expiresAt, user }` inside the v1 envelope. The credential is a
PBKDF2 hash in `CoreCredentials`, the policy lives in `AuthOptions` (`OptimumCore:Auth`), and the rules —
one indistinguishable `invalid_credentials`, lockout before hashing, rehash on success — are on
[Security](07-Security-Model#credentials-and-sign-in). The two other routes on the same prefix are
`verify-otp` (redeem a challenge) and `password-policy` (advertise the minimum length).

A `Pro` or `Applicant` body answers **501 `not_implemented`** until the OTP challenge lands for those user
types, and it answers that *before* the `isDev` gate — a caller who cannot sign in at all is told the real
reason, not that a host setting is off.

## Roles and permissions

Roles are data. A role's permission bundle is a row set in `RolePermissions`, and **a token carries one
`permission` claim per grant**. Services authorize on the permission, not the slug:

```csharp
endpoints.MapGet("/", handler).RequirePermission(Permissions.UsersRead);
```

`Policies.Permission(code)` is registered for every code in `Permissions.All`, so a new permission is
one constant plus a migration. The `admin` role passes every permission check, which keeps a
mis-seeded grant from locking the platform out of its own configuration.

| Role | Seeded bundle |
|---|---|
| `admin` | every permission (fixed) |
| `team_leader` | staff `users.read`, `users.write`, `roles.read`, `audit.read`; org `org.read`, `org.write`, `org.calendar`, `teams.read`, `teams.write`; supervision `clients.read`, `clients.review`, `clients.reports.read`, `clientaudit.read`, `workflows.read`, `checks.read`, `lookups.read` |
| `validation_agent` | `users.read`, `org.read`, `lookups.read`, `clients.read` |
| `imt_agent` | `users.read`, `org.read`, `lookups.read`, `clients.read` |
| `key_account_manager` | the client author: `clients.read`, `clients.write`, `clients.caseflow`, `clients.tat`, `clients.onboarding.submit`, `clients.review`, `clients.publish`, `packages.write`, `prices.write`, `personaldata.write`, `workflows.read`, `checks.read`, `lookups.read`, `clients.reports.read`, `clientaudit.read` — **not** `clients.deactivate`, `clients.kam`, `workflows.write` or `checks.write` |
| `applicant`, `integration`, `internal` | none |

Permissions today (31): the staff set — `users.read`, `users.write`, `users.deactivate`, `roles.read`,
`roles.write`, `org.read`, `org.write`, `org.calendar`, `teams.read`, `teams.write`, `audit.read` — plus the
client set (`clients.*`, `packages.write`, `prices.write`, `personaldata.write`), the design catalogues
(`workflows.*`, `checks.*`), the lookups (`lookups.read`, `lookups.write`) and the reporting pair
(`clients.reports.read`, `clientaudit.read`).

`integration` and `internal` are machine credentials and can never be attached to a person; registration
rejects them.

The client grants are split so a single operator does not need blanket authority: binding a published
workflow to a client (`clients.caseflow`) is a different grant from publishing a new one
(`workflows.write`), and moving a client to another owner (`clients.kam`) is different again from
editing its address (`clients.write`).

`PUT /api/core/roles/{code}` replaces a bundle. `admin` and `internal` are immutable (`role_immutable`).

### `key_account_manager` and the `CaseActor` fallback

`CaseActorRoles.ToActor` returns the **highest-privilege** actor a token's roles can justify, and its
final statement is `return CaseActor.System`. That fallback is correct for `internal` and dangerous for
anything else: `CaseActor.System` outranks every desk actor in the transition matrix. A role slug with
no mapping branch therefore silently becomes the most powerful caller in the platform.

The key account manager is the first human role that is *not* a desk role, so it is the first one that
would have hit that path. It is mapped explicitly (`CaseActor.KeyAccountManager = 8`), it is deliberately
absent from `IsStaff`, and `CaseActorRolesTests` asserts two invariants:

- `ToActor(["key_account_manager"]) != CaseActor.System`;
- every slug in `Roles.All` **except `internal`** resolves to a real actor, so the same mistake cannot be
  made again by a future role.

It drives no case transition at all, exactly like `integration`; its visibility comes from scoping
(below), not from the matrix.


## Organisation hierarchy

Four fixed levels; the names are the PSV reading of the BRD and only the depth is contractual. The tree
says **where a person sits**; team membership (below) says **which teams they work in**.

| Level | Name | What it is | Carries | Parent |
|---|---|---|---|---|
| 1 | `Organization` | The company | — | — (exactly one, created by the bootstrap) |
| 2 | `Department` | A business function: Operations, Finance, IT | — | level 1 |
| 3 | `Unit` | An office: India, UAE, KSA | **the work calendar** | level 2 |
| 4 | `Team` | A working group: Data Entry, Validation, Verification, KAM | memberships | level 3 |

`Path` is a materialised list of codes (`/HQ/OPS/IND/`), so "everything under this branch" is a prefix
query instead of a recursive walk. The invariants are enforced by `OrgUnitService` / `TeamAdmin` and
covered by `OrgUnitHierarchyTests`, `OrgUnitLifecycleTests`, `OrgCalendarTests` and
`TeamMembershipTests`:

| # | Invariant |
|---|---|
| H1 | Exactly four levels; a `Team` has no children |
| H2 | Exactly one root; a second root is rejected |
| H3 | A child's parent is exactly one level above it |
| H4 | Level is derived from the parent and never changes; a move keeps the level |
| H5 | `Code` is globally unique (case-insensitive) and immutable — it is part of the path |
| H6 | A unit cannot move under itself or a descendant (no cycles) |
| H7 | `Path` always equals `parent.Path + Code + "/"`; the root's path is `/CODE/` |
| H8 | Moving a unit rewrites every descendant's path in the same transaction |
| H9 | Deactivation requires no active children and no active members |
| H10 | Creation and moves require an active parent; reactivation requires an active parent |
| H11 | A leader must be an active member of the node they lead |
| H12 | A user is **seated** in at most one node, and a leader cannot be deactivated or moved away until the node is handed over |
| H13 | Units are never deleted; deactivation is audit-trailed |
| H14 | A staff member belongs to **1..N teams**; membership is replace-all |
| H15 | Each membership carries a hierarchy role (`manager`, `team_lead`, `senior_agent`, `agent`) and one reporting edge inside that team |
| H16 | A team with members cannot be deactivated; a reporting line must point at a colleague in the same team and may never be cyclic |

### Two axes, never one

| Axis | Where it lives | Cardinality | Enforced by |
|---|---|---|---|
| **Seat** — the office, and therefore the calendar | `Agent.OrgUnitId` → a `Unit` or a `Team` | exactly one | `OrgUnitService.IsSeat`, `UserAdmin` |
| **Membership** — the working groups | `AgentTeamMemberships` rows | 1..N | `TeamAdmin` |
| **Permissions** — what an endpoint allows | `UserRoles.RoleCode` → `Roles.All` | 0..N | `RoleCatalogService` |

Department is **derived, never stored**: it is the parent of the office the person sits in. That is why
`GET /api/v1/core/users` returns a resolved `seat` block (department, office, country, city, calendar)
next to the raw `orgUnitId` binding.

> **A hierarchy role is not a permission.** `manager` / `team_lead` / `senior_agent` / `agent` live in
> `TeamRoles`, never in `Roles.All` or `RoleCode`. `CaseActorRoles.ToActor` falls back to
> `CaseActor.System` for an unmapped slug, so a hierarchy role that leaked into the token's role claim
> would promote its holder to the most powerful actor in the platform.

### The office calendar (U1-U4)

Only a `Unit` carries a calendar, and it must: a working week that is not anchored to an office cannot
answer "is the UAE desk open at 18:00 on Thursday".

| Column | Type | Meaning |
|---|---|---|
| `CountryCode` | `char(2)` FK → `CoreCountries` | the market the office serves |
| `CityName` | `nvarchar(100)` | free text (a city master is not modelled yet) |
| `WorkingDaysCsv` | `nvarchar(100)` | canonical week, Sunday..Saturday order (`WorkingWeek.ToCsv()`) |
| `WorkdayStartTime` / `WorkdayEndTime` | `time` | the office's local window; end must be after start |
| `GmtOffsetMinutes` | `int` | `180` is GMT+3, `330` is GMT+5:30; −720..840 |

The API echoes the window twice — local and UTC — because the TAT clock compares against UTC while an
operator thinks in local time. `OrgUnit.ToUtc` wraps the day instead of overflowing: 08:00-16:00 at
GMT+10 reads 22:00-06:00 UTC.

All six columns are nullable: a tree that predates the calendar migrates without a backfill, and
`OrgUnitService` refuses to create or keep a `Unit` without one. The columns are deliberately **not** yet
wired into `ChainAsync`'s SLA computation — that is a follow-up, and the current chain keeps working.

### Who seeds the tree

`OrgStructureSeeder` runs after `AccessBootstrap` (it hangs off the root) and after `LookupSeeder` (a
calendar points at a country), and is insert-only exactly like the lookup seeders:

```
HQ
├── OPS  Operations
│   ├── OPS-IN  India — Chennai     Mon-Fri 09:00-18:00 GMT+05:30
│   │   ├── DATA-IN / VAL-IN / VER-IN / KAM-IN
│   ├── OPS-AE  UAE — Dubai         Mon-Fri 09:00-18:00 GMT+04:00
│   │   └── DATA-AE / VAL-AE / VER-AE / KAM-AE
│   └── OPS-SA  KSA — Riyadh        Sun-Thu 08:00-17:00 GMT+03:00
│       └── DATA-SA / VAL-SA / VER-SA / KAM-SA
├── FIN  Finance          (three offices, no teams: an operator adds its own)
└── IT   Information Technology
```

An existing node is never touched, so an operator's rename, a moved branch or a hand-edited calendar
survives a restart. A missing country row skips that office rather than failing the start.

## Caseload

`CaseloadEntries` is fed from `fy.case.events` (consumer group `fy-core`): `case.assigned` opens a
case, `case.reassigned` moves it, `case.finalised` closes it. `Agents.OpenCaseload` is **recomputed**
from the open rows after every change, so a re-delivery or a repair converges instead of drifting.
`GET /api/agents/next?role=` reads that counter, which is what makes least-loaded assignment real.

## Client master and configuration

### Who owns what

The module is split at one line, and the line matters:

| Side | Owner | What it does |
|---|---|---|
| **Authoring** | OptimumCore | stores, validates, versions and serves the workflow JSON and the check JSON |
| **Materialisation** | CaseEngine + Elsa | turns a client's copy into a running workflow instance |

OptimumCore **never** references Elsa and never writes a tenant's `WorkflowDefinitions` row. The Elsa
rows are a *rebuildable projection* of the document OptimumCore owns: never hand-edited, and the
fingerprint stamped on every published version is what lets a boot-time check prove the two agree.
A fingerprint mismatch is a health-check failure, not a repair instruction.

This is what keeps the execution path unchanged. `AddWorkflowsFrom(assembly)` still registers the
code-first lifecycle, `management.UseCache(_ => {})` still pins the topology, and
[`WorkflowCachingTests`](09-Testing) still fails the build on regression. Adding the client module
cost the running system **nothing**.

### Reaching the executor is deferred behind a gate (5a / 5b)

| Stage | Scope | Status |
|---|---|---|
| **5a** (this build) | OptimumCore stores, validates, versions and serves JSON; every adopter gets a frozen copy; the internal read routes exist | shipped |
| **5b** | a JSON importer, per-tenant materialisation, fingerprint reconciliation at boot, snapshot fallback | **gated on R7**: prove Elsa runs a case at all, code-first, on a real instance |

5a is useful on its own and costs nothing: the document, the version history, the per-client copy, the
validation and the fingerprint are all real, and the executor is untouched. 5b adds a consumer of data
that already exists, so adopting it later is additive work, not a rewrite.

The fallback if 5b never happens, recorded here so the ADR has an exit: **JSON is the authoritative
record, code-first stays the executor, fingerprints are drift-checked at boot.** Still zero runtime
cost, still no schema change.

### Entity model

```
CoreWorkflowDefinitions (DefinitionId)          CoreCheckDefinitions (Id)
  WorkflowName, Status, CurrentVersion            CheckCode, Family, Status, CurrentVersion
        | 1..n                                          | 1..n
        v                                               v
CoreWorkflowDefinitionVersions                   CoreCheckDefinitionVersions
  (DefinitionId, Version)  <- immutable             (CheckDefinitionId, Version)  <- immutable
  WorkflowJson, Fingerprint, ActivityCount          DefinitionJson, Fingerprint, FieldCount, Family

CoreCheckPackages (Id)                           <- the sold unit (1..N checks, priced)
  PackageCode, CurrentPrice, CurrentCurrency, CurrentVersion
        | 1..n
        v
CoreCheckPackageVersions
  (PackageDefinitionId, Version)  <- immutable
  DefinitionJson, Fingerprint, CheckCount, Price, Currency

CoreClients (Id)
  ClientCode / ClientCodeNormalized, KamAgentId -> Agents, Status
        | 1..n (one Active)
        +-- CoreClientCaseflows          SourceDefinitionId, SourceVersion, WorkflowJson (frozen)
        +-- CoreClientCheckDefinitions   CheckCode (unique per client), Family, DefinitionJson (frozen)
        +-- CoreClientCheckPackages      PackageCode (one Active), Price (frozen), DefinitionJson (frozen)
        +-- CoreClientCheckKeywords      Keyword (unique per client), CheckCode, Language
        +-- CoreClientConfigurationHistory  FromVersion -> ToVersion, ChangeType, SnapshotJson
        +-- CoreClientTatAgreements (one per client)  AgreementJson (TatAgreement), Fingerprint, ConfigurationVersion, UpdatedBy
```

`CoreClientTatAgreements` is the client's **TAT agreement** — the case clock and the insufficiency clock,
their units (working or calendar hours/days), the working week, the traffic-light bands, the stages each clock
pauses on and the follow-up plan (attempt count, offsets, channels). It is authored here, by the key account
manager (`clients.tat`), because it is a commercial promise about the client and not a property of the engine
that measures it. Because it is part of the configuration it takes part in the lifecycle: a write bumps
`ConfigurationVersion`, writes `tat.updated` to the client audit, and the publication snapshot captures the
document and its fingerprint. The clocks read it over
`GET /api/v1/core/tat-agreements/{clientCode}` and snapshot it onto the row they start, so editing the
agreement never rewrites a deadline an applicant has already been told about. The mechanics are in
[07 · Timers & SLA](14-Implementation-Guide/07-Timers-and-SLA).

Uniqueness, enforced where the platform can enforce it:

| Constraint | Where |
|---|---|
| `CoreClients.ClientCodeNormalized` unique | real index; the column exists because SQL Server is case-insensitive and the InMemory test provider is not |
| one **active** case flow per client | filtered unique index `WHERE Status = 2`, plus a service check (InMemory ignores filters) |
| one **active** copy per `(ClientId, CheckCode)` | filtered unique index, plus a service check |
| one **active** package per client | filtered unique index `IX_CoreClientCheckPackages_OneActivePerClient`, plus a service check |
| one keyword per client, normalised | unique index on `(ClientId, KeywordNormalized)` — client-scoped by design (D5) |
| `(DefinitionId, Version)` / `(CheckDefinitionId, Version)` / `(PackageDefinitionId, Version)` | primary key; there is no update path |

### The copy is the isolation mechanism

Adopting a definition **copies** its published JSON into a client-owned row. Two clients on the same
source version are two independent rows with identical bytes. That buys three things at once:

1. publishing v2 tomorrow cannot change what a client runs today — the copy is not a pointer;
2. two clients can sit on different versions of the same definition without a schema per tenant;
3. every configuration a client ever ran is still on disk, next to a history row naming the JSON.

The copy is never edited. The only mutation is **replace**: retire the current row, insert a fresh copy of
the chosen version. That is what makes "no client-side editing of copies" a property of the code rather
than a convention in the UI.

`updateAvailable` is **derived on every read** by comparing the copy's `SourceVersion` with the
catalogue's `CurrentVersion`. Storing it would let it go stale; deriving it means a publish is visible on
the next request.

`ClientConfigurationChangeType` records why the configuration moved: `Adopted` (0 → N), `Migrated`
(N → M), `Retired` (N → 0). The history carries `SnapshotJson`, so the timeline can be replayed even if
the copies are purged.

### What a body has to pass

Workflow JSON (`WorkflowDefinitionRules`):

- an object with a non-empty `activities` array, at most 200 entries, at most 256 KiB;
- every activity carries a `type`, and the **simple type name** must be in the pinned vocabulary:
  `Sequence`, `Flowchart`, `If`, `Switch`, `ForEach`, `While`, `Parallel`, `Fork`, `Join`, `Delay`,
  `WriteLine`, `CallOptimaFyEndpointActivity`, `SendAttemptNotificationActivity`. Scripts, timers and
  arbitrary HTTP calls are not in it;
- activity ids, when present, are unique.

Check JSON (`CheckDefinitionValidator`):

- `{ code, title, titleAr, fields[] }`, 1-200 fields, at most 64 KiB; `code` must equal the
  definition's code;
- **bilingual by rule**: `titleAr` and every field's `labelAr` are required when publishing, at most 200
  characters, and may not contain bidirectional override characters (U+202A-U+202E, U+2066-U+2069), which
  can make a stored label read on screen as something it is not. What an inspector in the field reads is
  the Arabic label, so an English-only check is not publishable;
- exactly **seven** data types: `text`, `number`, `date`, `boolean`, `email`, `dropdown`, `multiselect`;
- `dropdown`/`multiselect` need 1-100 options, unique by **value** (case-insensitively). An option is
  either a bare string (`"A"`) when its label is its value, or
  `{ "value": "A", "labelEn": "Grade A", "labelAr": "الفئة أ" }`; the labels are presentation only, and
  submitted data is always matched on `value`. Text bounds and numeric ranges are validated per type and
  rejected where they do not apply;
- `pattern` is allowed on `text`/`email` only, compiled with `RegexOptions.NonBacktracking` and a 200 ms
  timeout. Lookarounds, backreferences and atomic groups throw under that mode and are rejected, which
  removes the catastrophic-backtracking vector from a user-supplied regex.

The two entry points differ on purpose: `ParseForPublish` enforces today's rules and
`ParseStored` does not - **writers enforce the current contract, readers accept every document ever
written**. A version published before the Arabic rule existed keeps validating forever, with `labelAr`
absent and the UI falling back to `label`.

There is no JSON-schema library in the solution, so both validators are hand-written and both are
covered by tests. The canonical form is stored (compact, null-free, Arabic written as Arabic), so
re-publishing an unchanged schema yields the same fingerprint.

Submitted **check data** is validated at runtime against the *client's own frozen copy*
(`CheckDataValidator`), never against the catalogue: a check the client has not adopted answers
`check_not_configured_for_client` (409), so adopting is what grants the right to submit.

### Fingerprints and the manifest

Every published version carries `Fingerprint` = lower-case hex SHA-256 of the stored text. Three read
surfaces use it:

| Route | Content |
|---|---|
| `GET /internal/clients/{id}/caseflow` · `/internal/clients/by-code/{code}/caseflow` | the client's frozen body **and** its fingerprint |
| `GET /internal/workflow-definitions/{id}/{version}` | the published body and its fingerprint |
| `GET /internal/workflow-manifest` · `/internal/check-manifest` | `[{ …, version, fingerprint }]` — **no bodies** |

A consumer that fetches a body can prove what it loaded; a boot-time check can compare projections
without dragging every document over the wire. The manifest is the cheap half on purpose.

### A key account manager sees its own clients' cases, and nothing else

The mapping lives in `CoreClients.KamAgentId`, so it is read, not duplicated:

```http
GET /internal/clients/kam/{agentId}/codes   ->   ["ACME","BETA"]
```

CaseEngine resolves the scope per request in `CaseAccessScope`:

| Caller | Result |
|---|---|
| any desk role (`admin`, `validation_agent`, `imt_agent`, `team_leader`, `integration`) | unrestricted, **zero** lookups |
| KAM that also holds a desk role | unrestricted — highest privilege wins, mirroring `ToActor` |
| KAM only | restricted to its client codes |
| KAM whose directory call fails | restricted to **nothing** (fails closed) |

`GET /api/cases` filters on `CaseFile.CustomerId ∈ codes`; `GET /api/cases/{id}` and
`/by-reference/{ref}` answer **404**, not 403, so a KAM cannot learn that a case outside its clients
exists. An empty code set matches nothing — "see nothing", never "see everything".

## API

The routes below are the v0 surface (paths under `/api/core`, `/api/auth`, `/api/agents`). The v1 surface
the SPA is built against lives on `/api/v1/core/...` and answers in the
`{ success, message, data | errors }` envelope — see the table after this one.

| Method | Path | Permission | Purpose |
|---|---|---|---|
| POST | `/api/core/users` | `users.write` | Register or upsert a user (`employeeCode` is the key) |
| GET | `/api/core/users` | `users.read` | Paged (`?search=&role=&orgUnitId=&includeInactive=&page=&pageSize=`) |
| GET | `/api/core/users/{id}` | `users.read` | One user |
| POST | `/api/core/users/{id}/deactivate` | `users.deactivate` | Deactivate (blocked while leading a unit) |
| PUT | `/api/core/users/{id}/org-unit` | `users.write` | Set or clear the membership |
| GET | `/api/core/roles` | `roles.read` | Roles with their bundles |
| PUT | `/api/core/roles/{code}` | `roles.write` | Create or replace a role |
| GET | `/api/core/permissions` | `roles.read` | Permission vocabulary |
| GET | `/api/core/org-units` | `org.read` | Paged (`?parentId=&level=&search=&includeInactive=`) |
| GET | `/api/core/org-units/{id}` | `org.read` | One unit, with member and child counts |
| POST | `/api/core/org-units` | `org.write` | Create a child |
| PUT | `/api/core/org-units/{id}` | `org.write` | Rename and/or set the leader |
| POST | `/api/core/org-units/{id}/move` | `org.write` | Re-parent (subtree paths follow) |
| POST | `/api/core/org-units/{id}/deactivate` · `/activate` | `org.write` | Lifecycle |
| GET | `/api/core/audit` | `audit.read` | Paged (`?entityType=&entityId=&action=`) |

### v1 — the surface the SPA calls

Anonymous (a sign-in cannot need a token):

| Method | Path | Purpose |
|---|---|---|
| POST | `/api/v1/core/auth/login` | `{ userType, identifier, password }` → token (+ `otp` only on `isDev: 1`) |
| POST | `/api/v1/core/auth/verify-otp` | `{ challengeId, otp }` → token |
| GET | `/api/v1/core/auth/password-policy` | `{ minLength }` |

Permission-checked, one claim lookup each:

| Method | Path | Permission |
|---|---|---|
| GET | `/api/v1/core/users` | `users.read` |
| POST | `/api/v1/core/users` | `users.write` |
| GET · PUT | `/api/v1/core/users/{userId}` | `users.read` · `users.write` |
| PUT | `/api/v1/core/users/{userId}/roles` | `users.write` |
| PUT | `/api/v1/core/users/{userId}/password` | `users.write` |
| PUT | `/api/v1/core/users/{userId}/org-unit` | `users.write` |
| PATCH | `/api/v1/core/users/{userId}/activate` · `/deactivate` | `users.deactivate` |
| GET | `/api/v1/core/roles` | `roles.read` |
| PUT | `/api/v1/core/roles/{code}` | `roles.write` |
| GET | `/api/v1/core/permissions` | `roles.read` |
| GET | `/api/v1/core/audit` | `audit.read` |

Organisation: the tree, the office calendar and team membership.

| Method | Path | Permission |
|---|---|---|
| GET | `/api/v1/core/org-units` | `org.read` |
| GET | `/api/v1/core/org-units/lookup` | `org.read` |
| GET | `/api/v1/core/org-units/{unitId}` | `org.read` |
| GET | `/api/v1/core/org-units/{unitId}/audit` | `audit.read` |
| POST | `/api/v1/core/org-units` (InsertUpdate: `id` absent creates) | `org.write` |
| PUT | `/api/v1/core/org-units/{unitId}` | `org.write` |
| PUT | `/api/v1/core/org-units/{unitId}/calendar` | `org.calendar` |
| PUT | `/api/v1/core/org-units/{unitId}/parent` | `org.write` |
| PATCH | `/api/v1/core/org-units/{unitId}/activate` · `/deactivate` | `org.write` |
| GET | `/api/v1/core/departments` | `org.read` |
| GET | `/api/v1/core/units` | `org.read` |
| GET | `/api/v1/core/teams` | `teams.read` |
| GET | `/api/v1/core/teams/roles` | `teams.read` |
| GET | `/api/v1/core/teams/{teamId}/members` | `teams.read` |
| GET · PUT | `/api/v1/core/users/{userId}/teams` | `teams.read` · `teams.write` |

`/departments` and `/units` are level-filtered aliases over the same service, so a screen that filters by
level never has to know the enum's names. `POST /org-units` is the master-data grid's InsertUpdate: an
`id` in the body updates, its absence creates. `PUT /{id}/calendar` carries the `org.calendar` grant on its
own, so a rota editor can keep an office current without being able to move the tree.

| GET · POST | `/api/v1/core/clients` | `clients.read` · `clients.write` |
| GET | `/api/v1/core/clients/export` | `clients.read` (CSV of the filtered, sorted list — item 18) |
| GET · PUT | `/api/v1/core/clients/{clientId}` | `clients.read` · `clients.write` |
| PUT | `/api/v1/core/clients/{clientId}/profile` | `clients.write` (identity, service configuration, portal switches, descriptions, branding links — item 18) |
| PATCH | `/api/v1/core/clients/{clientId}/activate` · `/deactivate` | `clients.deactivate` |
| PUT | `/api/v1/core/clients/{clientId}/key-account-manager` | `clients.kam` |
| GET | `/api/v1/core/key-account-managers` | `clients.kam` |
| GET | `/api/v1/core/clients/{clientId}/configuration` | `clients.read` |
| PUT | `/api/v1/core/clients/{clientId}/caseflow` | `clients.caseflow` |
| POST · DELETE | `/api/v1/core/clients/{clientId}/checks` · `/checks/{checkCode}` | `checks.write` |
| POST | `/api/v1/core/clients/{clientId}/checks/{checkCode}/validate` | `checks.write` |
| POST | `/api/v1/core/clients/{clientId}/packages` | `checks.write` |
| POST | `/api/v1/core/clients/{clientId}/packages/quote` | `clients.read` |
| DELETE | `/api/v1/core/clients/{clientId}/packages` | `checks.write` |
| GET · POST | `/api/v1/core/clients/{clientId}/check-keywords` | `clients.read` · `checks.write` |
| DELETE | `/api/v1/core/clients/{clientId}/check-keywords/{keyword}` | `checks.write` |
| GET · POST | `/api/v1/core/workflow-definitions` | `workflows.read` · `workflows.write` |
| GET | `/api/v1/core/workflow-definitions/{definitionId}` · `.../versions/{version}` | `workflows.read` |
| POST | `/api/v1/core/workflow-definitions/{definitionId}/versions` | `workflows.write` |
| GET · POST | `/api/v1/core/check-definitions` | `checks.read` · `checks.write` |
| GET | `/api/v1/core/check-definitions/{id}` · `.../versions/{version}` | `checks.read` |
| POST | `/api/v1/core/check-definitions/{id}/versions` | `checks.write` |
| GET · POST | `/api/v1/core/check-packages` | `checks.read` · `checks.write` |
| GET | `/api/v1/core/check-packages/{id}` · `.../versions/{version}` | `checks.read` |
| POST | `/api/v1/core/check-packages/{id}/versions` | `checks.write` |
| POST | `/api/v1/core/workflow-definitions/{definitionId}/retire` | `workflows.write` |
| POST | `/api/v1/core/check-definitions/{id}/retire` | `checks.write` |
| POST | `/api/v1/core/check-packages/{id}/retire` | `checks.write` |

### Packages and keywords

`CheckPackageCatalog` is the third append-only catalogue: a package is `code + title(Ar) + price + currency +
1..N members`, each member either required or optional with its own unit cost (D4). Publishing validates the
members against the check catalogue, so a package can never sell a check nobody has published
(`check_not_published`, `check_package_invalid`); retiring answers `check_package_in_use` while a case is
still running one of its checks.

`ClientConfigurationAdmin.AdoptPackageAsync` is the copy-on-adopt step: it freezes the package body **and**
adopts every member check at its current published version, writing one history row per check plus one for
the package. `QuoteAsync` is pure arithmetic: `price + Σ(selected optional unitCost)`.

`CheckKeywordAdmin` is the client's vocabulary (D5): adding a keyword proves the client runs that check, and
`ResolveAsync` turns an applicant's free text into check codes — longest keyword first, one match per check.

`ClientReferenceCodeAdmin` owns the codes a client issues to its business partners (item 18): `ListAsync`
(active first, newest first), `IssueAsync` (canonicalises or generates `REF-XXXXXXXX`, unique platform-wide,
`reference_code_exists` on a clash, `client.reference-code-issued` audit) and `RevokeAsync` (keeps the row so
the counters can still explain it, `client.reference-code-revoked` audit). `CorporateRegistration` redeems
the code on the same save that creates the corporate, so a refused registration never bumps `UseCount` /
`LastUsedAt`.

`ClientCounters` is the one read behind the eight List-client counters: the client's active adopted checks,
CaseEngine's `total` / `inFlight` pair (through `IInFlightCaseGateway.CountAsync`, fail-soft to 0 + a warning
when the engine is unreachable), the corporates bound to the client, their `Pro` rows, the client's **live**
reference codes, the feedback rows and the newest `LastUsedAt` across **all** its codes.

`CorporateFeedback` is the partner portal's form: active corporate (through `CorporateGate`), then the
client's `EnableFeedback` switch (`corporate_feedback_closed`), then a 1-5 rating and an optional 1000-character
comment; the client comes from the corporate's binding, never from the request.

### Reference and master data

`ReferenceDataAdmin` is the one door onto the six sets the platform runs on. Two storage shapes sit behind it and
one contract in front of it:

| Set | Storage | Rules of its own |
|---|---|---|
| `countries`, `currencies` | `CoreCountries`, `CoreCurrencies` (typed masters) | ISO shape, decimal precision, dialling code |
| `document-types`, `genders`, `marital-statuses`, `languages` | `CoreReferenceDataItems`, keyed `(setCode, code)` | order, labels, optional `attributesJson` |

`ReferenceDataUsageLog` is the register of **what holds what**: a row is written in the same unit of work as the
thing that took the value (the caller saves, the log only stages), and the admin service reads it before it
deletes or deactivates anything. That is what turns a delete into `lookup_in_use` with holder labels instead of a
hole in an audit. `lookup_delete_not_supported` covers the typed masters, which are deactivated, never deleted.

`CurrencyRateAdmin` keeps the exchange-rate history **append-only**, and resolves "the rate in force" as the
newest row effective on or before a date — never the newest row typed. `SnapshotAsync` freezes a currency and its
rate for the row that is about to quote it, and tolerates a missing rate: the price is still a price, it simply
carries no conversion figure.

`ReferenceDataSource` implements `ICheckOptionSource`: the publish path (catalogue and client-authored alike) asks
it once per set named by a field's `optionsFrom`, and the resolved options are frozen into the stored body, with
the set key kept as provenance. `CheckDefinitionValidator.ParseStored` therefore accepts a body that carries both
(the frozen form), while `ParseForPublish` refuses it — readers accept every document ever written, writers
enforce today's rules.

`ClientCheckAdmin` adds the second way a check reaches a client: authored for that client alone (`Origin =
Authored`), revised in place with every previous body kept in `CoreClientCheckDefinitionVersions`, and retired
rather than deleted. A catalogue copy has no revision path here (`client_check_not_authored`); it moves by
re-adopting a published version.

Both seeders (`LookupSeeder`, `ReferenceDataSeeder`) insert **only what is missing**, so an administrator's
rename, reordering or deactivation survives a restart — and neither stops the host when it fails, because these
are data, not schema.

### Service-to-service reads

These carry the DTO directly (no `ApiResponse` envelope) and require the `internal` scheme
(`X-Internal-Api-Key` **and** the `internal` role claim). They are the 5a consumption surface plus the
KAM scoping answer.

| Method | Path | Purpose |
|---|---|---|
| GET | `/internal/clients/{clientId}/caseflow` | the client's frozen workflow + fingerprint |
| GET | `/internal/clients/by-code/{clientCode}/caseflow` | the same, keyed by `CaseFile.CustomerId` |
| GET | `/internal/clients/by-code/{clientCode}/configuration` | readiness + the workflow/package/checks a case must pin |
| GET | `/internal/clients/kam/{agentId}/codes` | the client codes this KAM owns (empty = see nothing) |
| GET | `/api/v1/core/tat-agreements/{clientCode}` | the client's TAT agreement the clocks measure against (house baseline when none is authored) |
| GET | `/internal/workflow-definitions/{definitionId}/{version}` | a published body + fingerprint |
| GET | `/internal/workflow-manifest` | `[{ definitionId, version, fingerprint }]`, no bodies |
| GET | `/internal/check-manifest` | `[{ checkCode, version, fingerprint }]`, no bodies |
| GET | `/internal/check-package-manifest` | `[{ packageCode, version, fingerprint }]`, no bodies |
| POST | `/internal/intake/resolve` | which checks a client would run (with schemas) and the quote |

#### The three lifecycle guards (and why they call CaseEngine)

The client master cannot answer three questions on its own, because the cases live in CaseEngine: *may
this definition be retired?*, *may this client be left without its key account manager?* and *what happens
to a client's cases when the client is deactivated?* `IInFlightCaseGateway` asks over the internal API key
and **fails closed** — an unreachable case engine refuses the operation instead of guessing.

| OptimumCore calls | When | Refusal |
|---|---|---|
| `GET /internal/cases/in-flight?definitionId=&checkCode=` | before retiring a global definition | `definition_in_use` (409) |
| `GET /internal/cases/in-flight?clientCode=` | before clearing a client's KAM | `client_has_open_cases` (409) |
| `POST /internal/cases/clients/{clientCode}/deactivate` | before deactivating a client | `dependency_unavailable` (503), client left active |

This is the one place the call direction runs OptimumCore → CaseEngine. It is deliberate: a projection of
case state inside the client master would be seconds stale, and all three callers are guards that must not
be wrong. CaseEngine's answer is taken from its own aggregate, and its "in flight" definition is the case
state machine's (`Finalised`, `HandedToQa` and `Cancelled` are terminal; everything else is in flight). A
case that was never pinned to a configuration counts as in flight *for every definition*, because it cannot
prove which one it runs.

Two behaviours belong to the v1 layer rather than the services underneath it, because they are about the
*caller* and not the record: `POST /users` is **create-only** (a replayed HR feed gets 409, never a silent
password reset), and `PATCH /deactivate` refuses the caller themselves (`cannot_deactivate_self`) and the
last active administrator (`last_super_admin`). Mapping lives in `Application/V1/UserDirectory.cs`, so the
projection is unit-tested without an HTTP host.

The pre-existing `/api/auth/*` and `/api/agents*` contracts are unchanged, including the bare array from
`GET /api/agents`; the richer records live under `/api/core`. Full request and response samples:
[API reference](04-API-Reference#v1-user-management).

## Applicant self-service

OptimumCore owns the applicant's own account: `Applicants` grew from an IMS projection into a full record
(`CustomerId`, names, father name, date of birth, gender, nationality, identity-document type/number/expiry,
`MrzText`, `IsActive`), and a new `ApplicantDocuments` table stores the uploaded bytes (`varbinary(max)`, ≤5 MB)
with their SHA-256 — CaseEngine is metadata-only by design, so the bytes need a home of their own.

**Case creation portal.** The same applicant vertical also owns the journey from a published package to a case:

- `ApplicantPackageCatalog` — published packages and frozen check schemas for the applicant's own client.
- `ApplicantCaseDocuments` — per-check document bytes keyed by applicant + application number + check
  reference, with OCR via `IDocumentOcrEngine` (`StubDocumentOcrEngine` by default; `HttpDocumentOcrEngine`
  when `Ocr:Provider=Http`). Detected types are checked against the definition's `ocrExtract.documentTypes`
  (`CheckOcrHints`, MRZ-capable defaults) and flagged when they differ.
- `ApplicantDrafts` — auto-save (`DRF-MMYYYY-{SHORT}-NNNNNN` from `ApplicantDraftCounters`), resume,
  validation against the frozen schema, acknowledgment, LOA HTML, signature (JPEG or typed name) and a
  dependency-free signed LOA PDF (`SimpleLoaPdfRenderer`, `%PDF-1.4`).
- `ApplicantPayments` — validates and records a frontend-completed payment for `B2C` clients against the
  resolved quote (unique reference, 7-day capture window, no gateway call); `B2B` clients skip payment. The
  client's `PaymentType` (default `B2B`) is configurable through `PUT /api/v1/core/clients/{id}/payment-type`.
- `ApplicantCaseSubmission` — assembles the validated, signed draft into CaseEngine's internal intake
  (`POST /internal/cases/intake`), attaches documents/payment to the created case reference, marks the draft
  submitted, and rejects the payment row if CaseEngine refuses so the same reference can be retried.
- `ApplicantCaseService` — case view, insufficiency document upload, notification history (delivery mapped
  `Sent → Delivered`, `Failed/Abandoned → Failed`) and the ALCOA+ activity log.
- `ApplicantActivities` — append-only `ApplicantActivities` rows (actor, server UTC timestamp, correlation id,
  per-applicant sequence, previous hash + SHA-256 hash chain).
- `ApplicantDraftReminders` — options + hosted sweep that emails `case.draft-reminder` with a deep link.

New tables (migration `AddApplicantCasePortal`): `ApplicantDrafts`, `ApplicantCaseDocuments`,
`ApplicantPayments`, `ApplicantActivities`, `ApplicantDraftCounters`, plus `CoreClients.PaymentType`.
CaseEngine migration `AddCaseReferenceCounter` adds the year-scoped reference counter behind
`MMYYYY-{SHORT}-{000001}`.

| Route group | Service (`Application/Applicants`) | What it owns |
|---|---|---|
| `/clients`, `/identity-document-types` | `ApplicantDirectory` | The pickers: active `Published` clients and the seeded `identity-document-types` set |
| `/identity-documents/scan` | `ApplicantDirectory` + `IMrzReader` | `PassportMrz.Parse` (ICAO 9303 TD1/TD2/TD3, every check digit) |
| `/register` | `ApplicantRegistration` | The published-client guard, uniqueness per client, the policy, the temporary password, welcome email |
| `/sign-in`, `/verify-otp` | `ApplicantAuthentication` | Two-step sign-in; the token + dashboard only after the code |
| `/password/change/*`, `/password/forgot` | `ApplicantPasswords` | `PasswordReset` one-time codes; confirm revokes every session |
| `/profile`, `/dashboard` | `ApplicantProfiles` | The case-in-progress lock and the dashboard composition |
| `/identity-documents` | `ApplicantDocuments` | Base64 upload, MIME allow-list, 5 MB cap, SHA-256 |

Supporting pieces: `ApplicantCredentials` (the composite identifier, password policy rules, the temporary
password generator), `ApplicantNotifications` (the four `auth.*` commands on the notification outbox),
`IApplicantCaseGateway` / `CaseEngineApplicantCases` (the HTTP client onto
`GET /internal/cases/by-applicant/{applicantId}`), and the `OptimumCore:Auth` switch
`AllowApplicantExternalIdTokens`, now `false`.

Reference data gained one set: `identity-document-types` (`PASSPORT`, `NATIONAL_ID`, `RESIDENCE_PERMIT`),
seeded insert-if-missing like the other flat sets. The migration is `AddApplicantSignUp`; it also carries the
C9 tables (`CoreUserSessions`, `CoreTokenDenylist`, `Pros`) the snapshot had not picked up yet. The audit
trail gained `applicant.registered`, `applicant.profile-updated`, `applicant.password-changed` and
`applicant.document-uploaded`, all written through `UserAuditLog.RecordFor` with the applicant as the actor;
`UserAuditEntry.Summary` is clamped at 1000 characters in the entity, so a long name cannot fail an insert
(G12 closed).

## Schema and migrations

OptimumCore is the first service with **real EF migrations** and no `EnsureCreated`:

```json
"Database": { "EnsureCreated": false, "Migrate": true }
```

`DatabaseOptions.Migrate` runs `MigrateAsync` on start-up (and takes precedence over `EnsureCreated`);
both flags are now bound from configuration, which they were not before — the section previously fell
back to its defaults. The schema initializer is also registered before the outbox dispatcher, so a
missing database no longer produces a burst of retry noise on first start.

The local tool manifest pins the CLI, so no global install is needed:

```bash
dotnet tool restore
dotnet tool run dotnet-ef migrations add <Name> --project src/OptimaFY.OptimumCore --output-dir Migrations
```

A database created by an earlier `EnsureCreated` release has no `__EFMigrationsHistory`, so drop it once
before the first migrated start. Seeded catalogue rows (`Roles`, `Permissions`, `RolePermissions`) live
in `HasData`; changing a bundle is a migration, which is the review gate we want.

## Tests

`tests/OptimaFY.Tests/OptimumCore` covers the catalogue, the hierarchy invariants, the roster (paging,
search, deactivation, membership), password sign-in and its failure ladder, the one-time code store and
its `isDev` gating, the v1 roster projection, the caseload ledger, the audit trail, the token claims, the
office calendar (`OrgCalendarTests`: mandatory on a Unit only, validated against the country master and
the working-week vocabulary, echoed local + UTC, day-wrapping offsets, audited edits), team membership
(`TeamMembershipTests`: replace-all, 1..N teams, a role per membership, the reporting edge — same team,
no self, no cycle — and the deactivation guard), the seeder (`OrgStructureSeederTests`: the standard tree
is laid down once and a second run adds nothing), the
client master (code conformance, case-insensitive uniqueness, KAM eligibility, audited moves), the
copy-on-adopt/migrate lifecycle with its `updateAvailable` derivation, the check schema validator (the
seven types, the required bilingual labels, the bidi guard, the two option shapes) and the runtime data
validator, the reference-data module (`ReferenceDataAdminTests`: one shape for both houses, the
delete/deactivate rules, insert-if-missing seeding, the usage register), the currency-rate history
(`CurrencyRateTests`: as-of resolution, append-only duplicates, snapshots that tolerate a missing rate), the
client country snapshot (`ClientCountrySnapshotTests`: a rename in the master leaves the client alone) and
client-authored checks (`ClientCheckAdminTests`: frozen `optionsFrom` options, revision log, catalogue copies
refused). `tests/OptimaFY.Tests/Security` adds
`CaseActorRolesTests`, which pins the KAM → `CaseActor` mapping and the "no slug silently becomes
`System`" invariant.
