# Authentication and user admin (OptimumCore)

> **Engine:** `OptimaFY.OptimumCore` · **Gateway prefix:** `/api/auth`, `/api/agents`, `/api/core/*` ·
> **Direct host (internal):** `http://127.0.0.1:5087` ·
> **Swagger:** `/swagger` on the host, `/swagger` through the gateway only for `OptimumCore`'s own routes
>
> This page covers the sign-in, the staff roster, the role catalogue, the organisation tree and the audit
> trail. It is the only engine a front-end calls on the sign-in screen, so start here.

## Who may call what

| Route group | Policy | Meaning for the UI |
|---|---|---|
| `POST /api/auth/agent-token`, `/applicant-token` | anonymous | Sign-in screen, no header |
| `GET /api/agents`, `GET /api/core/users`, `GET /api/core/roles`, `GET /api/core/permissions`, `GET /api/core/org-units`, `GET /api/core/audit` | permission (`users.read`, `roles.read`, `org.read`, `audit.read`) | Show the screen only if the token carries the permission |
| `POST /api/core/users`, `PUT /api/core/users/{id}/org-unit`, `POST /api/core/org-units*`, `PUT /api/core/roles/{code}` | permission (`users.write`, `org.write`, `roles.write`) | Hide the edit affordances otherwise |
| `POST /api/core/users/{id}/deactivate` | `users.deactivate` | Administrator-only in the seeded catalogue |
| `POST /api/agents` (legacy) | `admin` role | Legacy path, kept for the old portal |

The eight permission codes are the whole vocabulary: `users.read`, `users.write`, `users.deactivate`,
`roles.read`, `roles.write`, `org.read`, `org.write`, `audit.read`. Seeded bundles:

| Role | Seeded permissions |
|---|---|
| `admin` | all eight (and it is immutable) |
| `team_leader` | `users.read`, `users.write`, `roles.read`, `org.read`, `org.write`, `audit.read` |
| `validation_agent` | `users.read`, `org.read` |
| `imt_agent` | `users.read`, `org.read` |
| `applicant`, `integration`, `internal` | none — they exist so a user can be recognised, not to administer |

## Sign in

### Staff: employee code

`POST /api/auth/agent-token` — no header needed.

```json
{ "employeeCode": "EMP-1001" }
```

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiI3Zj...",
    "tokenType": "Bearer",
    "expiresAt": "2026-11-30T12:15:00+00:00",
    "subject": "EMP-1001",
    "roles": ["admin"]
  }
}
```

- An unknown employee code is a **404 `not_found`** ("Agent 'EMP-9999' does not exist.") and a deactivated
  one is a **403 `forbidden`** ("Agent 'EMP-3001' is deactivated.") — two different messages on purpose:
  the first is a typo, the second is an HR action. Neither is a password failure; there is no password in
  this release, identity is the code the HR feed reconciles against.
- The seeded administrator (`EMP-1001`) exists only while the roster is empty; once real users are
  registered it is deactivated and the code answers 403.

### Applicant: external id

```http
POST /api/auth/applicant-token
Content-Type: application/json
```

```json
{ "externalId": "APL-1", "email": "noor@example.com", "fullName": "Noor Al-Harbi" }
```

Response: the same `TokenResponse`, with `roles: ["applicant"]` and `subject` = the internal applicant id.
The token carries **no** `permission` claim, so every `/api/core/*` route answers 403 — that is by design,
not a bug. The applicant row is created on first call (IMS stays the system of record); `fullName` is
optional and falls back to the email. A missing `externalId` or `email` is **400**:

```json
{
  "success": false,
  "status": { "code": 400, "description": "validation_failed: One or more validation errors occurred." },
  "validationErrors": [
    { "field": "ExternalId", "message": "An external id and an email are required." }
  ]
}
```

### Token lifetime

| Property | Value |
|---|---|
| Lifetime | 480 minutes (8 h) — `Jwt:ExpiryMinutes`, same value on every host |
| Refresh | none — call the same endpoint again |
| Clock skew tolerated by the server | 30 seconds |
| Storage | `sessionStorage` (or memory) is enough; the token is a bearer credential, so avoid `localStorage` if XSS is a concern |

Expiry is readable client-side: `expiresAt`, or `exp` inside the token. When the API answers **401**,
re-issue a token with the stored employee code and retry once; if that fails, sign the user out.

## Users

The user is the staff record: one row per employee code, with its roles and its organisation unit. The
same data is also served by the legacy `/api/agents` routes (`AgentResponse` is `UserResponse` minus the
org/audit fields) — build new screens against `/api/core/users`.

### `GET /api/core/users` — the roster screen

Query parameters (all optional):

| Parameter | Type | Effect |
|---|---|---|
| `search` | string | Case-insensitive contains over employee code, email and full name |
| `role` | string | Exact role code, e.g. `validation_agent` |
| `orgUnitId` | GUID | Members of that unit only (not the subtree) |
| `includeInactive` | bool | Default `false` — deactivated users are hidden |
| `page`, `pageSize` | int | Default `1` / `25`, `pageSize` clamped to 200 |

```http
GET /api/core/users?search=noor&role=validation_agent&page=1&pageSize=25
Authorization: Bearer eyJ...
```

```json
{
  "items": [
    {
      "id": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21",
      "employeeCode": "EMP-3001",
      "email": "noor.alharbi@optimafy.local",
      "fullName": "Noor Al-Harbi",
      "branch": "HQ",
      "roles": ["validation_agent"],
      "orgUnitId": null,
      "isActive": true,
      "openCaseload": 2,
      "createdAt": "2026-11-30T07:42:11+00:00",
      "deactivatedAt": null
    }
  ],
  "page": 1,
  "pageSize": 25,
  "totalCount": 1,
  "totalPages": 1,
  "hasNext": false
}
```

`openCaseload` is derived from the caseload ledger (one open entry per assigned case), not a counter the
UI maintains. It is the number the assignment rule uses to pick the next agent, so show it in the roster
and on the "assign" dialog.

### `GET /api/core/users/{userId}` — one user

```http
GET /api/core/users/0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21
Authorization: Bearer eyJ...
```

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "id": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21",
    "employeeCode": "EMP-3001",
    "email": "noor.alharbi@optimafy.local",
    "fullName": "Noor Al-Harbi",
    "branch": "HQ",
    "roles": ["validation_agent"],
    "orgUnitId": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11",
    "isActive": true,
    "openCaseload": 2,
    "createdAt": "2026-11-30T07:42:11+00:00",
    "deactivatedAt": null
  }
}
```

Unknown id — **404**:

```json
{
  "success": false,
  "status": { "code": 404, "description": "user_not_found: User 0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21 does not exist." }
}
```

Deactivated users are still returned — `isActive: false` plus `deactivatedAt` say so.

### `POST /api/core/users` — register or update

An **upsert on `employeeCode`**: the HR feed and the admin screen both call it with the full desired
state, and the row is created or reconciled. It answers **201** in both cases.

```http
POST /api/core/users/
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{
  "employeeCode": "EMP-3001",
  "email": "noor.alharbi@optimafy.local",
  "fullName": "Noor Al-Harbi",
  "branch": "HQ",
  "roles": ["validation_agent"],
  "orgUnitId": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11"
}
```

| Field | Rules |
|---|---|
| `employeeCode` | Required, unique. The identity everything else hangs off |
| `email` | Required, valid address, unique across users (a second code reusing it is **409**) |
| `fullName` | Required |
| `branch` | Required, free text (the branch the person works in) |
| `roles` | Required, one or more **role codes from the catalogue**. Unknown codes and machine roles (`integration`, `internal`) are rejected with **400 `validation_failed`**, field `Roles` |
| `orgUnitId` | Optional; must exist and be active (**409 `org_unit_inactive`** otherwise) |

Response — **201**, the `UserResponse` of the stored row:

```json
{
  "success": true,
  "status": { "code": 201, "description": "OK" },
  "value": {
    "id": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21",
    "employeeCode": "EMP-3001",
    "email": "noor.alharbi@optimafy.local",
    "fullName": "Noor Al-Harbi",
    "branch": "HQ",
    "roles": ["validation_agent"],
    "orgUnitId": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11",
    "isActive": true,
    "openCaseload": 0,
    "createdAt": "2026-11-30T09:41:02+00:00",
    "deactivatedAt": null
  }
}
```

Rejections carry the field the server blamed:

```json
{
  "success": false,
  "status": { "code": 400, "description": "validation_failed: One or more validation errors occurred." },
  "validationErrors": [
    { "field": "Roles", "message": "Unknown role(s): super_user." }
  ]
}
```

```json
{
  "success": false,
  "status": { "code": 409, "description": "conflict: Email 'noor.alharbi@optimafy.local' already belongs to 'EMP-1001'." }
}
```

Re-posting with a different `roles` array
**replaces** the set — it is not additive. Two behaviours worth knowing:

- On an existing user, `orgUnitId` is applied only when it is supplied and different. Sending `null` does
  **not** clear the membership — use `PUT /api/core/users/{id}/org-unit` for that.
- The upsert does **not** reactivate a deactivated user; reactivation is not exposed in this phase, so a
  deactivated employee code stays deactivated while keeping its history.

The change is audited as `user.registered` (new) or `user.updated` (+ `user.org-unit-changed` when the
unit moved), and the user's open caseload is untouched — cases stay where they are.

### `POST /api/core/users/{userId}/deactivate`

No body.

```http
POST /api/core/users/0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21/deactivate
Authorization: Bearer eyJ...
```

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "id": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21",
    "employeeCode": "EMP-3001",
    "email": "noor.alharbi@optimafy.local",
    "fullName": "Noor Al-Harbi",
    "branch": "HQ",
    "roles": ["validation_agent"],
    "orgUnitId": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11",
    "isActive": false,
    "openCaseload": 2,
    "createdAt": "2026-11-30T07:42:11+00:00",
    "deactivatedAt": "2026-11-30T10:02:55+00:00"
  }
}
```

| HTTP | `status.description` |
|---|---|
| 404 | `user_not_found: User {userId} does not exist.` |
| 409 | `conflict: User 'EMP-3001' is already deactivated.` |
| 409 | `user_leads_org_unit: 'EMP-3001' leads an active organisation unit; hand the unit over first.` |

A deactivated user can still be read, and `POST /api/core/users/` still upserts the row — but the upsert
has **no `isActive` field**, so it does **not** reactivate anyone. The record keeps its history; deactivation
is one-way through this API.

### `PUT /api/core/users/{userId}/org-unit`

```http
PUT /api/core/users/0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21/org-unit
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{ "orgUnitId": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11" }
```

`{"orgUnitId": null}` removes the membership. Response is the updated `UserResponse` in the envelope
(200, same shape as `GET /api/core/users/{userId}`) with the new `orgUnitId`.

| HTTP | `status.description` |
|---|---|
| 404 | `user_not_found: User {userId} does not exist.` |
| 404 | `org_unit_not_found: Organisation unit {orgUnitId} does not exist.` |
| 409 | `org_unit_inactive: Organisation unit 'VAL' is deactivated.` |
| 409 | `user_leads_org_unit: 'EMP-3001' leads an organisation unit; hand it over before moving them.` |

Audited as `user.org-unit-changed`.


## Roles and permissions

### `GET /api/core/roles` — the catalogue (permission `roles.read`)

Returns an **array** (no envelope, no paging — the catalogue is small):

```http
GET /api/core/roles/
Authorization: Bearer eyJ...
```

```json
[
  {
    "code": "team_leader",
    "name": "Team Leader",
    "description": "Runs a team: manages its members and org data.",
    "isSystem": true,
    "permissions": ["audit.read", "org.read", "org.write", "roles.read", "users.read", "users.write"]
  },
  {
    "code": "validation_agent",
    "name": "Validation Agent",
    "description": "Validates and finalises assigned cases.",
    "isSystem": true,
    "permissions": ["org.read", "users.read"]
  }
]
```

`isSystem: true` means the row was seeded; `admin` and `internal` are additionally **immutable**.

### `PUT /api/core/roles/{code}` — change a bundle (permission `roles.write`)

```http
PUT /api/core/roles/team_leader
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{
  "name": "Team Leader",
  "description": "Runs a team: manages its members, org data and audit.",
  "permissions": ["users.read", "users.write", "roles.read", "org.read", "org.write", "audit.read"]
}
```

Any of the three may be omitted to keep the stored value. The route is an **upsert**: a `code` the
catalogue does not know is **created** (audited as `role.created`, `isSystem: false`), so a typo produces a
new role rather than a 404 — check `GET /api/core/roles` before inventing a code.

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "code": "team_leader",
    "name": "Team Leader",
    "description": "Runs a team: manages its members, org data and audit.",
    "isSystem": true,
    "permissions": ["audit.read", "org.read", "org.write", "roles.read", "users.read", "users.write"]
  }
}
```

| HTTP | `status.description` |
|---|---|
| 409 | `role_immutable: 'admin' is a system role whose permissions are fixed.` (same for `internal`) |
| 400 | `validation_failed` with field `Permissions` — `Unknown permission(s): cases.delete.` |
| 400 | `validation_failed` with field `code` — `A role code of 1-50 characters is required.` |

**Effect timing:** tokens already issued keep their old `permission` claims. After a change, ask the
affected people to sign in again; the server's own check reads the claim, not the database.

### `GET /api/core/permissions` — the vocabulary

```http
GET /api/core/permissions/
Authorization: Bearer eyJ...
```

Bare array (no envelope), ordered by code:

```json
[
  { "code": "audit.read", "area": "audit", "description": "Read the user, role and organisation audit trail." },
  { "code": "org.read", "area": "org", "description": "Read the organisation hierarchy." },
  { "code": "org.write", "area": "org", "description": "Create, rename, move, (de)activate organisation units and set leaders." },
  { "code": "roles.read", "area": "roles", "description": "Read roles and their permission bundles." },
  { "code": "roles.write", "area": "roles", "description": "Create roles and change permission bundles." },
  { "code": "users.deactivate", "area": "users", "description": "Deactivate a staff member." },
  { "code": "users.read", "area": "users", "description": "Read the staff roster, its memberships and its audit trail." },
  { "code": "users.write", "area": "users", "description": "Register and update staff members and their memberships." }
]
```

`area` is one of `audit`, `org`, `roles`, `users` — group the picker by it. Use this call to build the
permission picker instead of hard-coding the eight codes in the SPA.

## Organisation units

Five fixed levels, top-down: `Organization` → `Region` → `Department` → `Section` → `Team`. A unit's
level is **derived from its parent**, so the create call never sends it.

### `GET /api/core/org-units` — tree and pickers (permission `org.read`)

| Parameter | Type | Effect |
|---|---|---|
| `parentId` | GUID | Direct children of a unit |
| `level` | string | `Organization`, `Region`, `Department`, `Section`, `Team` (case-insensitive) |
| `search` | string | Contains over code and name |
| `includeInactive` | bool | Default `false` |
| `page`, `pageSize` | int | Same rules as the roster |

```http
GET /api/core/org-units?level=Department&includeInactive=false&page=1&pageSize=25
Authorization: Bearer eyJ...
```

Bare `PagedResponse`, no envelope:

```json
{
  "items": [
    {
      "id": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11",
      "code": "VAL",
      "name": "Validation",
      "level": "Department",
      "parentId": "8f0a1f4b-6c3d-4e2a-9b7c-5d4e3f2a1b0c",
      "path": "/HQ/RYD/VAL/",
      "isActive": true,
      "leaderAgentId": null,
      "memberCount": 12,
      "childCount": 3
    }
  ],
  "page": 1,
  "pageSize": 25,
  "totalCount": 1,
  "totalPages": 1,
  "hasNext": false
}
```

`path` is the materialised code path (`/HQ/RYD/VAL/`) — perfect for breadcrumbs and for a client-side
"is descendant of" test without a tree walk. `memberCount` and `childCount` save the tree view two calls
per node.

An unparseable `level` is a **400** from the handler, not the binder:

```json
{
  "success": false,
  "status": { "code": 400, "description": "validation_failed: One or more validation errors occurred." },
  "validationErrors": [
    { "field": "level", "message": "Unknown level 'Branch'. Use Organization, Region, Department, Section or Team." }
  ]
}
```

### `GET /api/core/org-units/{unitId}` — one unit

```http
GET /api/core/org-units/2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11
Authorization: Bearer eyJ...
```

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "id": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11",
    "code": "VAL",
    "name": "Validation",
    "level": "Department",
    "parentId": "8f0a1f4b-6c3d-4e2a-9b7c-5d4e3f2a1b0c",
    "path": "/HQ/RYD/VAL/",
    "isActive": true,
    "leaderAgentId": null,
    "memberCount": 12,
    "childCount": 3
  }
}
```

Unknown id — **404** `org_unit_not_found: Organisation unit {unitId} does not exist.`

### `POST /api/core/org-units` (permission `org.write`)

```http
POST /api/core/org-units/
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{ "code": "VAL", "name": "Validation", "parentId": "8f0a1f4b-6c3d-4e2a-9b7c-5d4e3f2a1b0c" }
```

`parentId` is **required here**: `null` is rejected with `org_unit_level_invalid` because the single root
(`Organization`, `AccessBootstrap:RootCode`, default `HQ`) is created by the bootstrap, not by this route.
`level` is never sent — it is the parent's level + 1.

Response — **201**, the `OrgUnitResponse`:

```json
{
  "success": true,
  "status": { "code": 201, "description": "OK" },
  "value": {
    "id": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11",
    "code": "VAL",
    "name": "Validation",
    "level": "Department",
    "parentId": "8f0a1f4b-6c3d-4e2a-9b7c-5d4e3f2a1b0c",
    "path": "/HQ/RYD/VAL/",
    "isActive": true,
    "leaderAgentId": null,
    "memberCount": 0,
    "childCount": 0
  }
}
```

| HTTP | `status.description` |
|---|---|
| 409 | `org_unit_code_exists: An organisation unit with code 'VAL' already exists.` |
| 404 | `org_unit_not_found: Organisation unit {parentId} does not exist.` |
| 409 | `org_unit_inactive: Parent unit 'RYD' is deactivated.` |
| 400 | `org_unit_level_invalid: A parent unit is required; only the bootstrap creates the root.` |
| 400 | `org_unit_level_invalid: 'T01' is level 5; the hierarchy is 5 levels deep.` |
| 400 | `validation_failed` with field `Code` — `A code of 1-50 letters, digits, dashes or underscores is required.` |

The code is normalised (upper-cased) and is immutable afterwards.

### `PUT /api/core/org-units/{unitId}` — rename, set the leader

```http
PUT /api/core/org-units/2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{ "name": "Validation & Assurance", "leaderAgentId": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21" }
```

Both fields are optional; omitting one keeps the stored value. Response is the updated `OrgUnitResponse` in
the envelope (same shape as the single-unit read).

| HTTP | `status.description` |
|---|---|
| 404 | `org_unit_not_found: Organisation unit {unitId} does not exist.` |
| 409 | `org_unit_leader_not_member: 'EMP-3001' is not a member of 'VAL'.` |
| 409 | `org_unit_leader_not_member: User {leaderAgentId} does not exist or is deactivated.` |

`leaderAgentId` must be an **active member** of that unit; `null` clears the leader. The code is not
editable, and the rename is audited as `org-unit.renamed`, the handover as `org-unit.leader-changed`.

### `POST /api/core/org-units/{unitId}/move`

```http
POST /api/core/org-units/2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11/move
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{ "parentId": "0d9e8f7a-1b2c-4d3e-9f8a-7b6c5d4e3f2a" }
```

Re-parents the unit **and rewrites `path` for the whole subtree** in one transaction; the response is the
moved unit's `OrgUnitResponse` (envelope) and the descendants are not returned. Sending the current parent
again is a no-op that still answers 200.

| HTTP | `status.description` |
|---|---|
| 409 | `org_unit_cycle: 'VAL' cannot move under 'SEC1': that would make the hierarchy cyclic.` |
| 400 | `org_unit_level_invalid: 'VAL' is level 3; its parent must be level 2.` |
| 400 | `org_unit_level_invalid: The root unit cannot be moved.` |
| 400 | `org_unit_level_invalid: A destination parent is required; units cannot become roots.` |
| 404 | `org_unit_not_found` — the unit or the destination does not exist |
| 409 | `org_unit_inactive: Parent unit 'RYD' is deactivated.` |

Audited as `org-unit.moved`, with the number of re-pathed descendants in the summary.

### `POST /api/core/org-units/{unitId}/deactivate` and `/activate`

No body; both answer 200 with the unit's `OrgUnitResponse` in the envelope.

```http
POST /api/core/org-units/2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11/deactivate
Authorization: Bearer eyJ...
```

```http
POST /api/core/org-units/2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11/activate
Authorization: Bearer eyJ...
```

```json
{
  "success": false,
  "status": { "code": 409, "description": "org_unit_has_members: 'VAL' still has active members; move them first." }
}
```

| HTTP | `status.description` |
|---|---|
| 409 | `org_unit_has_members: 'VAL' still has active members; move them first.` |
| 409 | `org_unit_has_children: 'RYD' still has active child units; deactivate them first.` |
| 409 | `org_unit_inactive: 'VAL' cannot be reactivated while its parent is deactivated.` |

Deactivation also clears the leader. There is **no delete route**: units are deactivated and audited
(`org-unit.deactivated` / `org-unit.activated`), never removed. Deactivating an already inactive unit answers
200 unchanged.


## Audit trail

### `GET /api/core/audit` (permission `audit.read`)

| Parameter | Type | Effect |
|---|---|---|
| `entityType` | string | `user`, `role`, `org-unit` |
| `entityId` | GUID | One entity's history |
| `action` | string | Exact action, e.g. `user.deactivated` |
| `page`, `pageSize` | int | Default `1` / `25` |

```http
GET /api/core/audit?entityType=user&entityId=0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21&page=1&pageSize=25
Authorization: Bearer eyJ...
```

Bare `PagedResponse<AuditEntryResponse>`, newest first, no envelope:

```json
{
  "items": [
    {
      "id": "c4d3e2f1-0a9b-4c8d-9e7f-6a5b4c3d2e1f",
      "occurredAt": "2026-11-30T09:12:44+00:00",
      "actorId": "7f2c1d4e-5a6b-4c8d-9e0f-1a2b3c4d5e6f",
      "actorName": "EMP-1001",
      "action": "user.org-unit-changed",
      "entityType": "user",
      "entityId": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21",
      "summary": "EMP-3001 moved to organisation unit 2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11."
    }
  ],
  "page": 1,
  "pageSize": 25,
  "totalCount": 9,
  "totalPages": 1,
  "hasNext": false
}
```

The trail is append-only: the API has no route that edits or deletes a row, and the newest entry is
first. Action names to expect:

`user.registered` · `user.updated` · `user.deactivated` · `user.org-unit-changed` · `role.created` ·
`role.updated` · `org-unit.created` · `org-unit.renamed` · `org-unit.moved` · `org-unit.leader-changed` ·
`org-unit.deactivated` · `org-unit.activated`

## Legacy `/api/agents` routes

Four routes that predate the user module. Same `Agents` rows, narrower payload (`AgentResponse` is
`UserResponse` without `orgUnitId`, `createdAt` and `deactivatedAt`), and **role policies** rather than
permissions. CaseEngine's assignment client uses the last one; build new screens on `/api/core/users`.

### `GET /api/agents` — roster for the assign dialog (policy `BusinessUser`)

```http
GET /api/agents?role=validation_agent&includeInactive=false
Authorization: Bearer eyJ...
```

Bare array, ordered by `openCaseload` ascending — that is the order the dialog should present:

```json
[
  {
    "id": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21",
    "employeeCode": "EMP-3001",
    "email": "noor.alharbi@optimafy.local",
    "fullName": "Noor Al-Harbi",
    "branch": "HQ",
    "roles": ["validation_agent"],
    "isActive": true,
    "openCaseload": 2
  }
]
```

An applicant token answers **403** with no body.

### `POST /api/agents` — register (policy `Administrator`)

```http
POST /api/agents/
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{
  "employeeCode": "EMP-3001",
  "email": "noor.alharbi@optimafy.local",
  "fullName": "Noor Al-Harbi",
  "branch": "HQ",
  "roles": ["validation_agent"]
}
```

**201** with the `AgentResponse` in the envelope. It delegates to the same upsert as
`POST /api/core/users/` (no `orgUnitId` field), so every validation message is identical, and it publishes
`identity.agent.upserted` so CaseEngine's projection stays current.

### `POST /api/agents/{agentId}/deactivate` — (policy `Administrator`)

No body; 200 with the `AgentResponse` in the envelope. Same rules and same codes as
`POST /api/core/users/{userId}/deactivate` (`user_not_found` 404, `conflict` 409, `user_leads_org_unit` 409),
plus the `identity.agent.deactivated` event.

### `GET /api/agents/next?role=validation_agent` — auto-assignment (policy `InternalService`)

```http
GET /api/agents/next?role=validation_agent
X-Internal-Api-Key: <InternalAuth:ApiKey>
```

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "id": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21",
    "employeeCode": "EMP-3001",
    "email": "noor.alharbi@optimafy.local",
    "fullName": "Noor Al-Harbi",
    "branch": "HQ",
    "roles": ["validation_agent"],
    "isActive": true,
    "openCaseload": 2
  }
}
```

Nobody free — **503**:

```json
{
  "success": false,
  "status": { "code": 503, "description": "no_agent_available: No active 'validation_agent' agent is available for assignment." }
}
```

This is the server-side implementation of the BRD auto-assignment rule (lowest open caseload, oldest
record breaks the tie). The SPA never calls it with a bearer token — it is service-to-service only.

## Error cases for this engine

| HTTP | Code | When |
|---|---|---|
| 400 | `validation_failed` | A field failed: `validationErrors[]` names it (`EmployeeCode`, `Email`, `Roles`, `Permissions`, …) |
| 404 | `user_not_found` | Unknown user id |
| 404 | `not_found` | An employee code that never existed (sign-in), or an unknown agent id |
| 403 | `forbidden` | Signing in with a deactivated employee code |
| 404 | `role_not_found`, `org_unit_not_found` | Unknown user role / org unit id (role editing is an upsert, so it does not raise `role_not_found`) |
| 409 | `conflict` | Duplicate email, or deactivating twice |
| 409 | `user_leads_org_unit` | Deactivation blocked: the user leads a unit |
| 409 | `role_immutable` | Editing `admin` / `internal` — their grants are code, not data |
| 409 | `org_unit_code_exists`, `org_unit_cycle`, `org_unit_has_children`, `org_unit_has_members`, `org_unit_inactive`, `org_unit_leader_not_member`, `org_unit_root_exists` | The hierarchy rules (H1–H13) refusing the change |
| 403 | *(no body)* | The token lacks the permission, or it is an applicant token |

## React notes

1. **One screen, three permissions.** The user admin page is driven by `users.read` (open it),
   `users.write` (the register form) and `users.deactivate` (the deactivate button). Read them from the
   token claims, not from `roles` — a `team_leader` has `users.write` but not `users.deactivate`.
2. **Register doubles as edit.** The same form posts to `POST /api/core/users`; there is no
   `PUT /api/core/users/{id}`. Keep `employeeCode` read-only when editing an existing row.
3. **Org tree:** load roots with `?level=Organization`, then children with `?parentId=…` lazily. Use
   `path` for breadcrumbs and to decide whether a node is inside the selected subtree; do not walk
   `parentId` chains in the browser.
4. **Roles picker:** build it from `GET /api/core/roles`, and filter out `integration` and `internal`
   (the server rejects them anyway) so the user does not hit a 400.
5. **After a role edit**, show a banner: "Permissions change at the next sign-in" — that is the honest
   behaviour of a claim-based check.

