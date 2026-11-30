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

`POST /api/auth/applicant-token`

```json
{ "externalId": "APL-1", "email": "noor@example.com", "fullName": "Noor Al-Harbi" }
```

Response: the same `TokenResponse`, with `roles: ["applicant"]`. The token carries **no** `permission`
claim, so every `/api/core/*` route answers 403 — that is by design, not a bug.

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

Same object, inside the envelope (`{"success":true,…,"value":{…}}`). **404 `user_not_found`** if the id
does not exist (deactivated users are still returned — the flag says so).

### `POST /api/core/users` — register or update

An **upsert on `employeeCode`**: the HR feed and the admin screen both call it with the full desired
state, and the row is created or reconciled. It answers **201** in both cases.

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

Response: the `UserResponse` of the stored row (201, envelope). Re-posting with a different `roles` array
**replaces** the set — it is not additive. Two behaviours worth knowing:

- On an existing user, `orgUnitId` is applied only when it is supplied and different. Sending `null` does
  **not** clear the membership — use `PUT /api/core/users/{id}/org-unit` for that.
- The upsert does **not** reactivate a deactivated user; reactivation is not exposed in this phase, so a
  deactivated employee code stays deactivated while keeping its history.

The change is audited as `user.registered` (new) or `user.updated` (+ `user.org-unit-changed` when the
unit moved), and the user's open caseload is untouched — cases stay where they are.

### `POST /api/core/users/{userId}/deactivate`

No body. Envelope with the updated user.

| Outcome | Body |
|---|---|
| 200 | `{"success":true,"status":{"code":200,"description":"OK"},"value":{ …user, "isActive": false … }}` |
| 404 | `user_not_found` |
| 409 | `conflict` — already deactivated |
| 409 | `user_leads_org_unit` — the user is the leader of an org unit; reassign the leader first |

A deactivated user can still be read and re-registered (the upsert reactivates only if you say so —
there is no `isActive` field in the request, so reactivation is a roster decision, not an upsert side
effect).

### `PUT /api/core/users/{userId}/org-unit`

```json
{ "orgUnitId": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11" }
```

`{"orgUnitId": null}` removes the membership. Errors: 404 `user_not_found` / `org_unit_not_found`, 409
`org_unit_inactive`. Audited as `user.org-unit-changed`.


## Roles and permissions

### `GET /api/core/roles` — the catalogue (permission `roles.read`)

Returns an **array** (no envelope, no paging — the catalogue is small):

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

```json
{
  "name": "Team Leader",
  "description": "Runs a team: manages its members, org data and audit.",
  "permissions": ["users.read", "users.write", "roles.read", "org.read", "org.write", "audit.read"]
}
```

Any of the three may be omitted to keep the stored value. Response: the `RoleResponse` after the change.

| Outcome | Meaning |
|---|---|
| 200 | Stored; audited as `role.updated` |
| 404 `role_not_found` | Unknown code — the catalogue is seeded, so this is usually a typo |
| 409 `role_immutable` | `admin` / `internal`: their grants are code, not data |
| 400 `validation_failed` | A permission code that is not in the vocabulary (field `Permissions`) |

**Effect timing:** tokens already issued keep their old `permission` claims. After a change, ask the
affected people to sign in again; the server's own check reads the claim, not the database.

### `GET /api/core/permissions` — the vocabulary

```json
[
  { "code": "users.read", "area": "users", "description": "Read the staff roster" },
  { "code": "users.write", "area": "users", "description": "Register and update staff" },
  { "code": "users.deactivate", "area": "users", "description": "Deactivate a staff member" },
  { "code": "roles.read", "area": "roles", "description": "Read roles and permissions" },
  { "code": "roles.write", "area": "roles", "description": "Change a role's grants" },
  { "code": "org.read", "area": "organisation", "description": "Read the organisation hierarchy" },
  { "code": "org.write", "area": "organisation", "description": "Create, move and deactivate org units" },
  { "code": "audit.read", "area": "audit", "description": "Read the user audit trail" }
]
```

Use it to build the permission picker instead of hard-coding the eight codes in the SPA.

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

### `POST /api/core/org-units` (permission `org.write`)

```json
{ "code": "VAL", "name": "Validation", "parentId": "8f0a1f4b-6c3d-4e2a-9b7c-5d4e3f2a1b0c" }
```

`parentId: null` creates the single root (`Organization`, code `HQ`). Response 201 with the
`OrgUnitResponse`.

| Outcome | Meaning |
|---|---|
| 409 `org_unit_code_exists` | Codes are unique and immutable |
| 404 `org_unit_not_found` | Parent does not exist |
| 409 `org_unit_inactive` | Parent is deactivated |
| 400 `org_unit_level_invalid` | Creating a sixth level |

### `PUT /api/core/org-units/{unitId}` — rename, set the leader

```json
{ "name": "Validation & Assurance", "leaderAgentId": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21" }
```

`leaderAgentId` must be an **active member** of the unit (409 `org_unit_leader_not_member`); `null` clears
the leader. The code is not editable.

### `POST /api/core/org-units/{unitId}/move`

```json
{ "parentId": "0d9e8f7a-1b2c-4d3e-9f8a-7b6c5d4e3f2a" }
```

Re-parents the unit **and rewrites `path` for the whole subtree** in one transaction. 409 `org_unit_cycle`
if the target is inside the moved subtree; 400 `org_unit_level_invalid` if the move would break the level
sequence.

### `POST /api/core/org-units/{unitId}/deactivate` and `/activate`

No body. Deactivation is refused while the unit has active members (`org_unit_has_members`) or active
children (`org_unit_has_children`) — the UI should offer "move members first" rather than retrying.
There is **no delete route**: units are deactivated and audited, never removed.


## Audit trail

### `GET /api/core/audit` (permission `audit.read`)

| Parameter | Type | Effect |
|---|---|---|
| `entityType` | string | `user`, `role`, `org-unit` |
| `entityId` | GUID | One entity's history |
| `action` | string | Exact action, e.g. `user.deactivated` |
| `page`, `pageSize` | int | Default `1` / `25` |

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

## Error cases for this engine

| HTTP | Code | When |
|---|---|---|
| 400 | `validation_failed` | A field failed: `validationErrors[]` names it (`EmployeeCode`, `Email`, `Roles`, `Permissions`, …) |
| 404 | `user_not_found` | Unknown user id |
| 404 | `not_found` | An employee code that never existed (sign-in), or an unknown agent id |
| 403 | `forbidden` | Signing in with a deactivated employee code |
| 404 | `role_not_found`, `org_unit_not_found` | Unknown code / id |
| 409 | `conflict` | Duplicate email, or deactivating twice |
| 409 | `user_leads_org_unit` | Deactivation blocked: the user leads a unit |
| 409 | `role_immutable`, `role_in_use` | Editing `admin`/`internal`, or removing a role someone still holds |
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

