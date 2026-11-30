# 13 — OptimumCore

OptimumCore (`:5087`, `OptimaFY_OptimumCore`) is the platform service that replaced
`OptimaFY.IdentityEngine`. It owns the staff roster, the role and permission catalogue, the
organisation hierarchy, the caseload ledger and the audit trail; from Phase 2 it also owns client and
agreement configuration, and from Phase 3 the check catalogue. It still issues the access tokens every
other host validates.

It is **configuration only**: no case data, no workflow state, no cross-service navigation
properties. One database per service still holds.

| Concern | Table(s) | Notes |
|---|---|---|
| Staff roster | `Agents`, `UserRoles` | `Agents.RolesCsv` is a denormalised cache kept in step with `UserRoles`, so existing token and assignment queries keep working |
| Role catalogue | `Roles`, `Permissions`, `RolePermissions` | seeded with `HasData`, so the vocabulary ships with the migration |
| Organisation | `OrgUnits` | five levels, materialised `Path` |
| Caseload | `CaseloadEntries` | one row per case; open rows are the caseload |
| Audit | `UserAudit` | append-only |
| Applicants | `Applicants` | IMS projection, unchanged |
| Messaging | `OutboxMessages`, `InboxMessages` | from `ServiceDbContext` |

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
| `team_leader` | `users.read`, `users.write`, `roles.read`, `org.read`, `org.write`, `audit.read` |
| `validation_agent` | `users.read`, `org.read` |
| `imt_agent` | `users.read`, `org.read` |
| `applicant`, `integration`, `internal` | none |

Permissions today: `users.read`, `users.write`, `users.deactivate`, `roles.read`, `roles.write`,
`org.read`, `org.write`, `audit.read`. `integration` and `internal` are machine credentials and can
never be attached to a person; registration rejects them.

`PUT /api/core/roles/{code}` replaces a bundle. `admin` and `internal` are immutable (`role_immutable`).

## Organisation hierarchy

Five fixed levels; the names are the PSV reading of the BRD and only the depth is contractual.

| Level | Name | Parent |
|---|---|---|
| 1 | `Organization` | — (exactly one, created by the bootstrap) |
| 2 | `Region` | level 1 |
| 3 | `Department` | level 2 |
| 4 | `Section` | level 3 |
| 5 | `Team` | level 4 |

`Path` is a materialised list of codes (`/HQ/RYD/VAL/`), so "everything under this branch" is a prefix
query instead of a recursive walk. The invariants are enforced by `OrgUnitService` and covered by
`OrgUnitHierarchyTests` / `OrgUnitLifecycleTests`:

| # | Invariant |
|---|---|
| H1 | Exactly five levels; a level-5 unit has no children |
| H2 | Exactly one root; a second root is rejected |
| H3 | A child's parent is exactly one level above it |
| H4 | Level is derived from the parent and never changes; a move keeps the level |
| H5 | `Code` is globally unique (case-insensitive) and immutable — it is part of the path |
| H6 | A unit cannot move under itself or a descendant (no cycles) |
| H7 | `Path` always equals `parent.Path + Code + "/"`; the root's path is `/CODE/` |
| H8 | Moving a unit rewrites every descendant's path in the same transaction |
| H9 | Deactivation requires no active children and no active members |
| H10 | Creation and moves require an active parent; reactivation requires an active parent |
| H11 | A leader must be an active member of the unit |
| H12 | A user belongs to at most one unit, and a leader cannot be deactivated or moved away until the unit is handed over |
| H13 | Units are never deleted; deactivation is audit-trailed |

## Caseload

`CaseloadEntries` is fed from `fy.case.events` (consumer group `fy-core`): `case.assigned` opens a
case, `case.reassigned` moves it, `case.finalised` closes it. `Agents.OpenCaseload` is **recomputed**
from the open rows after every change, so a re-delivery or a repair converges instead of drifting.
`GET /api/agents/next?role=` reads that counter, which is what makes least-loaded assignment real.

## API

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

The pre-existing `/api/auth/*` and `/api/agents*` contracts are unchanged, including the bare array from
`GET /api/agents`; the richer records live under `/api/core`.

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
search, deactivation, membership), the caseload ledger, the audit trail and the token claims — 34 of the
suite's 242 tests.
