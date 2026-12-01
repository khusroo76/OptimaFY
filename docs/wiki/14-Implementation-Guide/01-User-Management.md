# 01 · User Management — sign-in, staff, PROs, roles, organisation, audit

> **Engine:** `OptimaFY.OptimumCore` · **Gateway prefixes:** `/api/auth`, `/api/agents`, `/api/core/*`
> (and the planned `/api/v1/core/*`) · **Direct host (internal):** `http://127.0.0.1:5087` ·
> **Swagger:** `/swagger` on the host
>
> This chapter is the identity half of the system: who signs in, what a token carries, the staff roster,
> the external PRO register, the role catalogue, the organisation tree and the audit trail. It is the only
> engine the sign-in screen talks to, so start here.
>
> **Two contracts on this page.**
>
> - **Implemented** fences are what the running build answers today — `/api/auth/*`, `/api/agents/*`,
>   `/api/core/*`. They were checked against `src/` and they are what you can call right now.
> - **Target contract v1 — Planned** blocks are the agreed shape of the same capability once the identity
>   work lands: `/api/v1/core/*`, password sign-in, OTP for external parties, sessions and revocation,
>   PROs. **Nothing in a Planned block resolves today.** Through the gateway those paths answer **404 from
>   YARP** (the router has no `/api/v1` entry yet); on the OptimumCore host they answer 404 as well.
>
> Read a Planned block as a commitment with a date missing, not as documentation of the build.

## Who the users are

Three kinds of principal, one issuer. **"Agent" is an internal role word in this system**
(`validation_agent`, `imt_agent`, `team_leader` — all staff). The external human party is a **PRO**, and it
carries a `proCode` instead of an employee code.

| Kind | `userType` (v1) | Identifier | Backing row | Second factor (v1) |
|---|---|---|---|---|
| **Staff** — every internal role, including the "agent" roles | `Internal` | `employeeCode` | `Agents` | none |
| **Super Admin** — a staff member who holds `admin` | `Internal` + `isSuperAdmin` | `employeeCode` | `Agents` | **OTP** |
| **PRO** — external officer, no employee code | `Pro` | `proCode` | `Pros` *(planned)* | **OTP** |
| **Applicant** — IMS projection, portal user | `Applicant` | `externalId` | `Applicants` | **OTP** |

`isSuperAdmin` is derived server-side from the role bundle — a client never sends it. The rule this page
keeps returning to:

> **OTP is required when `userType` is `Pro` or `Applicant`, or when a staff member holds the `admin`
> role. Internal staff never see an OTP screen.**

There is no `reportingToUserId` anywhere, and no manager column. The reporting line **is** the
organisation tree: a user's manager is the `leaderAgentId` of the unit the user belongs to. Read it from
`GET /api/core/org-units`, and set it with `PUT /api/core/org-units/{unitId}` — see
[Organisation units](#organisation-units).

### Field map — today → target v1

| Concept | Today (`/api/core/users`) | Target v1 (`/api/v1/core/users`) |
|---|---|---|
| Display name | `fullName` | `employeeName` |
| Roles | `roles: ["validation_agent"]` — array, required | `roleCode: "validation_agent"` — one at create; `PUT …/roles` replaces the set |
| Organisation unit | `orgUnitId` — optional | `orgUnitId` — **required at create**, it is the reporting line |
| Status | `isActive: true \| false` | `status: "Active" \| "Inactive"` |
| Branch | `branch` — free text, required | dropped: the unit's `path` says where the person sits |
| Gender | — | `gender: "M" \| "F"` (new) |
| First sign-in | — | `firstLoginRequired: true` (new) |
| Password / OTP | — | never in a payload; issued and reset through `/api/v1/core/auth/*` |
| Reporting manager | — | **not a field** — the unit's `leaderAgentId` |
| External party | — | `POST /api/v1/core/pros` (`proCode`, no `employeeCode`, no `orgUnitId`) |

## Who may call what

| Route group | Policy | Meaning for the UI |
|---|---|---|
| `POST /api/auth/agent-token`, `/applicant-token` | anonymous | Sign-in screen, no header |
| `GET /api/agents`, `GET /api/core/users`, `GET /api/core/roles`, `GET /api/core/permissions`, `GET /api/core/org-units`, `GET /api/core/audit` | permission (`users.read`, `roles.read`, `org.read`, `audit.read`) | Show the screen only if the token carries the permission |
| `POST /api/core/users`, `PUT /api/core/users/{id}/org-unit`, `POST /api/core/org-units*`, `PUT /api/core/roles/{code}` | permission (`users.write`, `org.write`, `roles.write`) | Hide the edit affordances otherwise |
| `POST /api/core/users/{id}/deactivate` | `users.deactivate` | Administrator-only in the seeded catalogue |
| `GET`, `POST /api/v1/core/pros` *(planned)* | permission (`pros.read`, `pros.write`) | The external register; neither code exists in the catalogue yet |
| `POST /api/agents` (legacy) | `admin` role | Legacy path, kept for the old portal |

The eight permission codes are the whole vocabulary **today**: `users.read`, `users.write`,
`users.deactivate`, `roles.read`, `roles.write`, `org.read`, `org.write`, `audit.read`. The planned v1 adds
`pros.read` and `pros.write` (area `pros`) to `Permissions.All` and to the `admin` / `team_leader` bundles —
until that migration runs, no token can carry them, so gate the PRO screens on `users.read` if you must
build them early. Seeded bundles:

| Role | Seeded permissions |
|---|---|
| `admin` | all eight (and it is immutable) |
| `team_leader` | `users.read`, `users.write`, `roles.read`, `org.read`, `org.write`, `audit.read` |
| `validation_agent` | `users.read`, `org.read` |
| `imt_agent` | `users.read`, `org.read` |
| `applicant`, `integration`, `internal` | none — they exist so a user can be recognised, not to administer |

## Sign in — implemented (v0)

> **No password in this build.** The employee code (staff) or the external id (applicant) *is* the
> credential. The target contract further down replaces both routes with password sign-in plus OTP; until
> that lands, do not render a password field against these two endpoints — it would be collected and
> ignored.

### Staff: employee code

`POST /api/auth/agent-token` — no header needed. Every internal role uses it: `validation_agent`,
`imt_agent`, `team_leader`, `admin`, `internal`, `integration`.

```json
{ "employeeCode": "EMP-1001" }
```

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiI3ZjJjMWQ0ZSJ9.c2lnbmF0dXJl",
    "tokenType": "Bearer",
    "expiresAt": "2026-11-30T12:15:00+00:00",
    "subject": "7f2c1d4e-5a6b-4c8d-9e0f-1a2b3c4d5e6f",
    "roles": ["admin"]
  }
}
```

- **`subject` is the user's GUID, not the employee code** — it is `sub` from the token (`TokenService`
  issues `sub = agent.Id`, and `name` carries the display name). The response never echoes the employee
  code, so keep it in memory or `sessionStorage` if you want to re-issue a token without a form. Building
  "my cases" links from `subject` is correct; filtering on `EMP-1001` would silently return nothing.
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
re-issue a token with the stored employee code and retry once; if that fails, sign the user out. There is
nothing to revoke in v0: a token stays valid until it expires, which is exactly what the target contract
fixes.

## Target contract v1 — sign-in — Planned — not implemented

> **Planned — not implemented.** `/api/v1` is mapped in neither `Program.cs` nor `ReverseProxy:Routes`.
> A probe returns 404 today. Everything below is the agreed contract, not the build.

Four stores have to exist first, and all four are new:

| Store | Holds |
|---|---|
| `CoreCredentials` | one row per principal, keyed `{ userType, subjectId }`, with `identifier` and a password hash |
| `CoreOtpChallenges` | code hash + per-challenge salt, expiry, attempt counter, consumed-at |
| `CoreUserSessions` | one row per sign-in: refresh token hash, `createdAt`, `revokedAtUtc`, `jti` |
| `CoreTokenDenylist` | one row per revoked `jti`, with its `exp` so the table can be swept |

`TokenService` stays the only issuer — the new work happens in front of it, not inside it.

### The v1 envelope — success, failure, and one code vocabulary

`/api/v1/*` answers a different wrapper from the rest of the platform, so keep the two decoders apart:

```json
{
  "success": false,
  "message": "User validation failed.",
  "errors": [
    { "field": "employeeCode", "code": "duplicate_employee_code", "message": "Employee code already exists." }
  ]
}
```

| | v0 — `/api/*` (every other chapter) | v1 — `/api/v1/core/*` |
|---|---|---|
| Success | `{ success, status{code,description}, value }` | `{ success, message, data }` |
| Failure | `{ success:false, status{code,description}, validationErrors[] }` | `{ success:false, message, errors[] }` |
| Field errors | `validationErrors[{ field, message }]` — `field` is the **C# name** (`EmployeeCode`) | `errors[{ field, code, message }]` — `field` is the **JSON name** (`employeeCode`) |
| Paging | bare `{ items, page, pageSize, totalCount, totalPages, hasNext }` | `{ success, data: { items, pagination{ pageNumber, pageSize, totalRecords, totalPages } } }` |

The **code vocabulary does not change style**: snake_case, `validation_failed` to start, the existing
hierarchy codes carried across unchanged (`org_unit_not_found`, `org_unit_inactive`,
`user_leads_org_unit`). What v1 does add is specificity where v0 overloads `conflict`: a duplicate email
becomes `duplicate_email`, a duplicate code `duplicate_employee_code`, because the form needs to know which
field to red-line. Treat `errors[].code` as the branch key and `message` as prose.

### `POST /api/v1/core/auth/login` — one route, four audiences

`userType` is explicit because three identifier namespaces live side by side (`employeeCode`, `proCode`,
`externalId`) and the server must not guess from the shape of the body. `isSuperAdmin` is **never** sent by
a client; it is read from the staff member's role bundle.

| Body | Who | Answer |
|---|---|---|
| `{ "userType": "Internal", "identifier": "EMP-3001", "password": "…" }` | staff | **token** |
| `{ "userType": "Internal", "identifier": "ADMIN001", "password": "…" }` | super admin | **OTP challenge** |
| `{ "userType": "Pro", "identifier": "PRO-1001", "password": "…" }` | PRO | **OTP challenge** |
| `{ "userType": "Applicant", "identifier": "APL-1", "password": "…" }` | applicant | **OTP challenge** |

```http
POST /api/v1/core/auth/login
Content-Type: application/json

{ "userType": "Internal", "identifier": "EMP-3001", "password": "Str0ng!Passphrase" }
```

Staff answer — 200:

```json
{
  "success": true,
  "message": "Authentication successful.",
  "data": {
    "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiI0YTdmOWMxZSJ9.c2lnbmF0dXJl",
    "tokenType": "Bearer",
    "expiresAt": "2026-12-01T11:00:00Z",
    "refreshToken": "rt_9c1f7a3e5b2d4c68",
    "user": {
      "userId": "4a7f9c1e-8b2d-4e63-9a10-5c3f7d8e9b21",
      "userType": "Internal",
      "isSuperAdmin": false,
      "employeeCode": "EMP-3001",
      "employeeName": "Noor Al-Harbi",
      "roleCodes": ["validation_agent"],
      "permissions": ["org.read", "users.read"],
      "orgUnitId": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11"
    }
  }
}
```

Super admin, PRO or applicant answer — 200 with a challenge instead of a token:

```json
{
  "success": true,
  "message": "OTP sent to the registered email address.",
  "data": {
    "otpRequired": true,
    "challengeId": "otp_5f3a91c2",
    "channel": "Email",
    "expiresInSeconds": 300,
    "resendAvailableInSeconds": 60
  }
}
```

A wrong identifier and a wrong password answer **identically**, on purpose:

```json
{
  "success": false,
  "message": "Invalid credentials.",
  "errors": [
    { "field": "password", "code": "invalid_credentials", "message": "The employee code or password is incorrect." }
  ]
}
```

Message and code stay the same whether the code exists or not, so the sign-in form cannot be used to
enumerate staff. **403 `account_inactive`** is only reached *after* a correct password, which is why it is
allowed to be specific. A body that omits `userType` is **400 `validation_failed`** with field `userType`.

### `POST /api/v1/core/auth/verify-otp` — the second factor

```http
POST /api/v1/core/auth/verify-otp
Content-Type: application/json

{ "challengeId": "otp_5f3a91c2", "otp": "123456" }
```

On success the answer is the **same token envelope** as a staff sign-in — `data.user.userType` tells the
SPA which portal the caller belongs to (`Pro`, `Applicant`) and `isSuperAdmin: true` marks an
administrator. `data.user.permissions` is empty for a PRO or an applicant, as it is for every non-staff
token today.

| HTTP | Code | Meaning |
|---|---|---|
| 400 | `otp_invalid` | Wrong digits; the attempt counter drops by one |
| 400 | `otp_expired` | Past `expiresInSeconds` — sign in again to get a fresh challenge |
| 400 | `otp_already_used` | The challenge was consumed; a second verify never mints a token |
| 429 | `otp_attempts_exceeded` | Five failures lock the challenge; the password must be re-entered |
| 429 | `otp_resend_too_soon` | Resend requested inside the 60-second window |
| 429 | `sign_in_rate_limited` | Per-identifier throttle (`Auth:Login:MaxAttemptsPerMinute`, default 10) |

| OTP rule | Value |
|---|---|
| Generation | 6 digits from `RandomNumberGenerator`, never `Random` |
| Lifetime | 300 s (`Auth:Otp:ExpirySeconds`) |
| Single use | consumed at first successful verify |
| Attempts | 5, then the challenge is locked (`Auth:Otp:MaxAttempts`) |
| Resend | once per 60 s, at most 3 per challenge |
| Storage | SHA-256 over code + per-challenge salt; never logged, never in an event payload |
| Delivery | `notification.requested` on `fy.notification.commands`, template key `auth.otp`, channel `Email` |

### Passwords — set, change, and what "policy" means

`POST /api/v1/core/auth/first-login` establishes the first password. Proof is **either** the activation
token from the welcome message **or** a verified `challengeId` — which is how a PRO or an applicant sets a
password on their first visit, having proved control of the mailbox with the OTP itself.

```json
{ "challengeId": "otp_5f3a91c2", "newPassword": "Str0ng!Passphrase", "confirmPassword": "Str0ng!Passphrase" }
```

```json
{
  "success": true,
  "message": "Password set. Sign in to continue.",
  "data": { "passwordSet": true }
}
```

`POST /api/v1/core/auth/change-password` (bearer) takes `{currentPassword, newPassword, confirmPassword}`
and answers:

```json
{
  "success": true,
  "message": "Password changed.",
  "data": { "passwordChanged": true, "sessionsRevoked": 2, "reauthenticateRequired": true }
}
```

`GET /api/v1/core/auth/password-policy` exists so the form can show the rules **before** the user submits:

```json
{
  "success": true,
  "data": {
    "minLength": 10,
    "maxLength": 128,
    "requireUpper": true,
    "requireLower": true,
    "requireDigit": true,
    "requireSpecial": true,
    "historyDepth": 5,
    "forbidCommonPasswords": true
  }
}
```

| Rule | Config key | Default |
|---|---|---|
| Length | `Auth:Password:MinLength` / `MaxLength` | 10 / 128 |
| Character classes | `Auth:Password:RequireUpper/Lower/Digit/Special` | all `true` |
| Reuse | `Auth:Password:HistoryDepth` | last 5 hashes refused |
| Common passwords | `Auth:Password:ForbidCommon` | `true` (top-10k list, in-process) |
| Hashing | algorithm pin (`Pbkdf2`, 210 000 iterations, 16-byte salt) — never stored differently per row |  |

A rejected password is one `errors[]` entry **per unmet rule**, never a single "invalid password":

```json
{
  "success": false,
  "message": "Password policy violation.",
  "errors": [
    { "field": "newPassword", "code": "password_too_short", "message": "At least 10 characters are required." },
    { "field": "newPassword", "code": "password_needs_digit", "message": "At least one digit is required." }
  ]
}
```

### `POST /api/v1/core/auth/logout` and `POST /api/v1/core/auth/refresh`

```json
{ "refreshToken": "rt_9c1f7a3e5b2d4c68" }
```

```json
{
  "success": true,
  "message": "Signed out.",
  "data": { "revokedSessionId": "sess_01H9F3", "accessTokenExpiresAt": "2026-12-01T11:00:00Z" }
}
```

Logout writes `CoreUserSessions.revokedAtUtc`, denylists the access token's `jti` until its `exp`, and
returns. `refresh` takes the same body and rotates the pair: the presented refresh token is revoked and a
new one issued, so a stolen token is usable at most once. A revoked `jti` answers **401 `token_revoked`**
from the shared JWT validation in `OptimaFY.Core/Security` — which is the piece that makes logout mean
something on **every** engine, not just this one.

| Property | v0 — today | v1 — planned |
|---|---|---|
| Access token | 480 min (`Jwt:ExpiryMinutes`) | **60 min** (`Jwt:AccessTokenMinutes`) |
| Refresh token | none | 480 min, rotated on every use |
| Revocation | none | `logout`, `change-password` and `deactivate` denylist the `jti` |
| Re-issue | post the employee code again | `POST /api/v1/core/auth/refresh` |
| Login audit | `user.registered` / `user.deactivated` only | `user.created` · `login.success` · `login.failure` · `logout` · `otp.requested` · `otp.verified` · `otp.failed` · `password.set` · `password.changed` |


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

### Target contract v1 — users — Planned — not implemented

> **Planned — not implemented.** `/api/v1/core/users*` is not mapped. The v0 routes above stay live
> unchanged while the SPA migrates, so both surfaces will coexist for one release.

#### `POST /api/v1/core/users` — create a staff member (permission `users.write`)

A **create**, not an upsert: re-posting the same `employeeCode` answers **409 `duplicate_employee_code`**.
The upsert semantics the HR feed relies on stay on `POST /api/core/users` until a dedicated
`PUT /api/v1/core/users/{userId}` exists.

```http
POST /api/v1/core/users
Authorization: Bearer eyJ...
Content-Type: application/json

{
  "employeeCode": "EMP-3001",
  "email": "noor.alharbi@optimafy.local",
  "employeeName": "Noor Al-Harbi",
  "gender": "F",
  "roleCode": "validation_agent",
  "orgUnitId": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11"
}
```

```json
{
  "success": true,
  "message": "User created successfully.",
  "data": {
    "userId": "4a7f9c1e-8b2d-4e63-9a10-5c3f7d8e9b21",
    "employeeCode": "EMP-3001",
    "employeeName": "Noor Al-Harbi",
    "email": "noor.alharbi@optimafy.local",
    "gender": "F",
    "roleCode": "validation_agent",
    "orgUnitId": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11",
    "status": "Active",
    "firstLoginRequired": true,
    "createdAt": "2026-12-01T08:00:03Z"
  }
}
```

| Field | Rules |
|---|---|
| `employeeCode` | Required, 1–15 chars, unique (case-insensitive), immutable afterwards |
| `email` | Required, valid address, ≤100 chars, unique across **all** users (case-insensitive) |
| `employeeName` | Required, 1–255 chars |
| `gender` | Required, `M` or `F` |
| `roleCode` | Required, must exist in `GET /api/v1/core/roles` (see [Roles](#roles-and-permissions)); machine roles `integration` / `internal` are rejected |
| `orgUnitId` | **Required at create** — it is the reporting line. Must exist and be active |
| `createdBy` | not a field: it is `sub` from the token |

Every failure is returned together, so one round trip red-lines the whole form:

```json
{
  "success": false,
  "message": "User validation failed.",
  "errors": [
    { "field": "employeeCode", "code": "duplicate_employee_code", "message": "Employee code already exists." },
    { "field": "email", "code": "invalid_email", "message": "A valid email address is required." },
    { "field": "roleCode", "code": "invalid_role", "message": "The supplied role does not exist or is inactive." },
    { "field": "orgUnitId", "code": "org_unit_inactive", "message": "The selected organisation unit is deactivated." }
  ]
}
```

| HTTP | Code | When |
|---|---|---|
| 400 | `validation_failed` | A field is missing or malformed; `field` names it |
| 409 | `duplicate_employee_code` | The code exists |
| 409 | `duplicate_email` | The address belongs to another user — `message` names the owner, and it is emitted **without** disclosing the other record's id |
| 400 | `org_unit_not_found` | The unit id does not exist — returned as a field error so the picker can refresh itself |
| 403 | *(no body)* | The token lacks `users.write` |

**The manager is not set here.** Reporting runs through the organisation tree, so the two prerequisites of
this screen are the two org-unit calls that already exist:

1. `POST /api/core/org-units` — create the unit the person sits in (the root is owned by the bootstrap; see
   [Organisation units](#organisation-units)).
2. `PUT /api/core/org-units/{unitId}` with `leaderAgentId` — appoint the unit's leader. That appointment
   **is** the manager link, and it is audited as `org-unit.leader-changed`.

No secrets appear in the create response. The invitation is a notification, not a password field:
`user.created` goes out on `fy.notification.commands`, NotificationEngine renders the `user.welcome`
template, and `firstLoginRequired: true` tells the SPA to open the password-setting screen on the user's
first sign-in.

#### `PATCH /api/v1/core/users/{userId}/activate` and `/deactivate` (permission `users.deactivate`)

```http
PATCH /api/v1/core/users/4a7f9c1e-8b2d-4e63-9a10-5c3f7d8e9b21/deactivate
Authorization: Bearer eyJ...
Content-Type: application/json

{ "reason": "Resigned; last working day 2026-12-31" }
```

`reason` is optional but lands in the audit summary, so ask for it in the dialog. Response:

```json
{
  "success": true,
  "message": "User deactivated.",
  "data": {
    "userId": "4a7f9c1e-8b2d-4e63-9a10-5c3f7d8e9b21",
    "employeeCode": "EMP-3001",
    "status": "Inactive",
    "deactivatedAtUtc": "2026-12-01T09:12:44Z",
    "sessionsRevoked": 2,
    "openCaseload": 2
  }
}
```

Deactivation **revokes every live session** (the denylist is what makes it immediate) — that is the one
behaviour v0 cannot offer, because v0 has no session at all.

| HTTP | Code | When |
|---|---|---|
| 404 | `user_not_found` | Unknown id |
| 409 | `conflict` | Already in the requested state — refresh the row and stop |
| 409 | `user_leads_org_unit` | The user leads an active unit; hand the unit over first |
| 409 | `cannot_deactivate_self` | The caller is the target — a super admin cannot lock the last key |
| 409 | `last_super_admin` | The target is the only remaining `admin` holder |

`openCaseload` is returned on purpose: deactivation does **not** reassign cases, so the UI must prompt
"EMP-3001 still owns 2 open cases — reassign before the handover" rather than pretend the work moved.

#### `GET /api/v1/core/users` — the paged roster

| Parameter | Type | Default | Effect |
|---|---|---|---|
| `search` | string | — | contains over `employeeCode`, `employeeName`, `email` |
| `roleCode` | string | — | exact role code |
| `orgUnitId` | GUID | — | members of that unit only (not the subtree) |
| `status` | string | `Active` | `Active`, `Inactive`, `All` |
| `pageNumber`, `pageSize` | int | `1` / `25` | `pageSize` clamped to 200, as everywhere else |
| `sortBy`, `sortDirection` | string | `createdAt` / `desc` | `employeeCode`, `employeeName`, `createdAt` |

```json
{
  "success": true,
  "data": {
    "items": [
      {
        "userId": "4a7f9c1e-8b2d-4e63-9a10-5c3f7d8e9b21",
        "employeeCode": "EMP-3001",
        "employeeName": "Noor Al-Harbi",
        "email": "noor.alharbi@optimafy.local",
        "gender": "F",
        "roleCode": "validation_agent",
        "orgUnitId": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11",
        "orgUnitPath": "/HQ/RYD/VAL/",
        "leaderAgentId": "8b1e4c2a-6f3d-4b19-8e7c-2d5a9b0c1e3f",
        "status": "Active",
        "openCaseload": 2,
        "createdAt": "2026-11-30T07:42:11Z"
      }
    ],
    "pagination": { "pageNumber": 1, "pageSize": 25, "totalRecords": 137, "totalPages": 6 }
  }
}
```

`orgUnitPath` saves the roster screen one call per row for its "team / department" column, and
`leaderAgentId` is the manager the org tree says this person reports to.


## PROs — the external party — Planned — not implemented

> **Planned — not implemented.** There is no `Pros` table and no `/api/v1/core/pros` route in this build. A
> PRO has no row anywhere today; the only external principal the system knows is the applicant.

A **PRO** is the external human party. It is *not* an internal role and *not* an agent: it holds no
employee code, sits in no organisation unit, carries no permission claims and owns no caseload. It signs in
with a `proCode`, a password and an OTP — the same OTP path as an applicant.

| Column | Type | Notes |
|---|---|---|
| `Id` | GUID | becomes `sub` of the token |
| `ProCode` | string(20) | **the sign-in identifier**, unique case-insensitively, immutable |
| `FullName` | string(255) | |
| `Email` | string(100) | unique across `Pros` **and** `Agents` — one mailbox, one principal |
| `PhoneNumber` | string(20) | optional; the second OTP channel when `Auth:Otp:Channels` includes `Sms` |
| `Gender` | char(1) | `M` / `F`, the same vocabulary as staff |
| `IsActive`, `CreatedAt`, `DeactivatedAtUtc`, `CreatedBy` | | `CreatedBy` is the staff `sub` |

There is deliberately **no** `OrgUnitId`, no `LeaderAgentId` and no password column: the tree is internal
structure, and the credential lives in `CoreCredentials` keyed `{ userType: "Pro", subjectId }`.

### `POST /api/v1/core/pros` (permission `pros.write`)

```http
POST /api/v1/core/pros
Authorization: Bearer eyJ...
Content-Type: application/json

{
  "proCode": "PRO-1001",
  "fullName": "Sara Al-Dosari",
  "email": "sara@partner.example",
  "phoneNumber": "+966500000000",
  "gender": "F"
}
```

```json
{
  "success": true,
  "message": "PRO created successfully.",
  "data": {
    "proId": "c1d2e3f4-5a6b-4c7d-8e9f-0a1b2c3d4e5f",
    "proCode": "PRO-1001",
    "fullName": "Sara Al-Dosari",
    "email": "sara@partner.example",
    "phoneNumber": "+966500000000",
    "gender": "F",
    "status": "Active",
    "firstLoginRequired": true,
    "otpRequired": true,
    "createdAt": "2026-12-01T08:30:00Z"
  }
}
```

| HTTP | Code | When |
|---|---|---|
| 400 | `validation_failed` | A field is missing or malformed |
| 409 | `duplicate_pro_code` | The code exists |
| 409 | `duplicate_email` | The address already belongs to a PRO **or** to a staff member — the message says which kind, never which id |
| 403 | *(no body)* | The token lacks `pros.write` |

Creation sends `user.created` for staff and `pro.created` for a PRO on `fy.notification.commands`; the
welcome template (`user.welcome` / `pro.welcome`) carries the first-login link. **No password is ever in
that payload** — the user sets it themselves through `POST /api/v1/core/auth/first-login`.

### `GET /api/v1/core/pros` (permission `pros.read`)

`search` (over `proCode`, `fullName`, `email`), `status` (`Active` / `Inactive` / `All`), `pageNumber`,
`pageSize` — and the same `pagination` object as the staff roster:

```json
{
  "success": true,
  "data": {
    "items": [
      {
        "proId": "c1d2e3f4-5a6b-4c7d-8e9f-0a1b2c3d4e5f",
        "proCode": "PRO-1001",
        "fullName": "Sara Al-Dosari",
        "email": "sara@partner.example",
        "phoneNumber": "+966500000000",
        "status": "Active",
        "firstLoginRequired": false,
        "createdAt": "2026-12-01T08:30:00Z"
      }
    ],
    "pagination": { "pageNumber": 1, "pageSize": 25, "totalRecords": 1, "totalPages": 1 }
  }
}
```

### `PATCH /api/v1/core/pros/{proId}/activate` and `/deactivate` (permission `pros.write`)

Body `{ "reason": "contract ended" }`, optional. Deactivation revokes the PRO's sessions and answers
`sessionsRevoked`, exactly like a staff deactivation — and it is **allowed with no caseload check**, because
a PRO never owns a case. Audited as `pro.activated` / `pro.deactivated`.

### What a PRO token carries

| Claim | Value |
|---|---|
| `sub` | the `Pros.Id` GUID |
| `role` | `["pro"]` |
| `permission` | **none** — so every `/api/core/*` and `/api/v1/core/users*` route answers 403 |
| `userType` | `"Pro"` (new claim, see below) |
| `name` | `FullName` |
| `actor` | `Pro` |

Two pieces of plumbing must land **before** a PRO token is ever minted, or the token will be silently
misread:

- `Roles.Pro = "pro"` in `src/OptimaFY.Core/Security/SecurityOptions.cs`, added to `Roles.All`.
- `CaseActor.Pro = 8` plus a `CaseActorRoles.ToActor` branch. Without the branch, `ToActor` falls through to
  `CaseActor.System` for an unknown role — a PRO would be read as the **system** actor, which is the worst
  possible default. `CaseActor.Pro` is granted **no** case transition, exactly like `Integration`: the enum
  member exists so tokens validate, not so a PRO can move a case.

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

### Target contract v1 — roles — Planned — not implemented

`GET /api/v1/core/roles` returns the same catalogue in the v1 envelope, with two additions: `isActive`, so a
role can be retired without deleting the historical assignments, and a `pro` entry.

```json
{
  "success": true,
  "data": [
    { "roleCode": "validation_agent", "roleName": "Validation Agent", "isSystem": true, "isActive": true, "permissions": ["org.read", "users.read"] },
    { "roleCode": "team_leader", "roleName": "Team Leader", "isSystem": true, "isActive": true, "permissions": ["audit.read", "org.read", "org.write", "pros.read", "pros.write", "roles.read", "users.read", "users.write"] },
    { "roleCode": "pro", "roleName": "PRO", "isSystem": true, "isActive": true, "permissions": [] }
  ]
}
```

The `UserRoles` table stays many-to-many, so a person *can* hold two roles — but
`POST /api/v1/core/users` accepts a single `roleCode`, and `POST /api/v1/core/pros` accepts none (a PRO is
`pro` by definition). Two things are deliberately **not** decided by this page:

- whether `PUT /api/v1/core/users/{userId}/roles` (replace the whole set) ships in the same slice as create,
  or one release later. Until it does, the only way to change a multi-role user is the v0 upsert on
  `POST /api/core/users`;
- whether the seeded `team_leader` bundle gains `pros.read` / `pros.write` in that same migration, or only
  `admin` does at first.

Both are recorded in [What is still open](#what-is-still-open) rather than answered here.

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


## Notifications on identity changes — Planned — not implemented

> **Planned — not implemented.** OptimumCore enqueues **two** identity events today and nothing consumes
> them: NotificationEngine subscribes to exactly one topic, `fy.notification.commands`, so an event on
> `fy.identity.events` reaches nobody. There is no welcome mail, and `POST /api/core/users` publishes
> nothing at all.

What exists today, so you know what not to rely on: `POST /api/agents` and
`POST /api/agents/{agentId}/deactivate` write through `ServiceDbContext.Enqueue` into `OutboxMessages`
(dispatched by `OutboxDispatcher<OptimumCoreDbContext>`) as `identity.agent-upserted` and
`identity.agent-deactivated` on `fy.identity.events`. The user-admin routes (`/api/core/users*`) write the
audit row **only** — no event — so a person registered on the new screen never reaches CaseEngine's
projection.

The v1 target closes that with three changes: every write on `/api/v1/core/users*` and
`/api/v1/core/pros*` enqueues its event in the **same transaction** as the row; the message becomes a command
— the caller names the template, the engine owns the wording; and delivery needs either

- a new `fy.identity.events` subscriber in NotificationEngine (consumer group `fy-identity-notification`),
  which keeps identity events meaningful for other consumers too, or
- nothing at all: OptimumCore enqueues `notification.requested` on `fy.notification.commands` directly, the
  way the case and insuff engines already do. One producer, no new consumer, one less moving part.

Either is defensible; the second is smaller and the templates are the same.

```json
{
  "eventId": "6f1a2b3c-4d5e-4f60-8a9b-0c1d2e3f4a5b",
  "eventType": "user.created",
  "version": 1,
  "occurredAt": "2026-12-01T08:00:03Z",
  "correlationId": "3f9c1a7e-2b4d-4e88-9a10-6c5d4b3a2e1f",
  "actorId": "7f2c1d4e-5a6b-4c8d-9e0f-1a2b3c4d5e6f",
  "actorRole": "admin",
  "payload": {
    "userId": "4a7f9c1e-8b2d-4e63-9a10-5c3f7d8e9b21",
    "employeeCode": "EMP-3001",
    "employeeName": "Noor Al-Harbi",
    "email": "noor.alharbi@optimafy.local",
    "roleCode": "validation_agent",
    "orgUnitId": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11",
    "templateKey": "user.welcome"
  }
}
```

That envelope is the real `EventEnvelope` (`eventId`, `eventType`, `version`, `occurredAt`, `caseId`,
`correlationId`, `causationId`, `actorId`, `actorRole`, `payload`) — identity events carry no `caseId`, and
nulls are omitted.

| Event | Published by | Template | Recipient |
|---|---|---|---|
| `identity.agent-upserted` | `POST /api/agents` — **existing**, unconsumed | — | — |
| `identity.agent-deactivated` | `POST /api/agents/{agentId}/deactivate` — **existing**, unconsumed | — | — |
| `user.created` | `POST /api/v1/core/users` | `user.welcome` | the new user |
| `user.activated`, `user.deactivated` | `PATCH /api/v1/core/users/{userId}/…` | `user.deactivated` | the user |
| `pro.created` | `POST /api/v1/core/pros` | `pro.welcome` | the PRO |
| `auth.otp-requested` | `POST /api/v1/core/auth/login` (OTP branch) | `auth.otp` | the principal |
| `password.changed` | `POST /api/v1/core/auth/change-password` | `password.changed` | the principal |

Two rules keep secrets out of the parts that are queryable:

- **No password ever enters a payload.** Not the template data, not the outbox, not the audit summary. The
  first password is set by the user through `first-login`, never mailed.
- **The OTP code travels as a pre-rendered `Body`**, using the `Subject`/`Body` fields
  `NotificationRequestCommand` already has for this case, so the digits never land in `templateData` — which
  `GET /api/notifications/{id}` will happily return to anyone allowed to read messages. The audit row records
  `otp.requested` with the challenge id only.

Residual risk to keep on the list: `NotificationResponse.body` stores the **rendered** body, so a dispatched
OTP remains readable in the message history. Either mask `body` for the `auth.otp` template or drop the row
once sent — see [What is still open](#what-is-still-open).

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

### Actions v1 adds — Planned — not implemented

| Action | `entityType` | Recorded when | What the summary says |
|---|---|---|---|
| `user.created` | `user` | a staff member is created | who registered whom |
| `user.activated` | `user` | reactivation | the `reason` from the body, when supplied |
| `pro.created`, `pro.activated`, `pro.deactivated` | `pro` | the external register changes | the `proCode` and the reason |
| `login.success`, `login.failure` | `auth` | every sign-in attempt | identifier + source IP; **never** the password |
| `logout` | `auth` | session revoked | the session id |
| `otp.requested`, `otp.verified`, `otp.failed` | `auth` | each OTP step | the challenge id; **never** the code |
| `password.set`, `password.changed` | `user` | first-login or change-password | nothing but the fact |

`GET /api/v1/core/audit` accepts the two new `entityType` values (`pro`, `auth`) beside the existing three,
and every entry grows three fields — `actorRole`, `reason`, `ipAddress`:

```json
{
  "success": true,
  "data": {
    "items": [
      {
        "auditId": "c4d3e2f1-0a9b-4c8d-9e7f-6a5b4c3d2e1f",
        "occurredAtUtc": "2026-12-01T09:12:44Z",
        "actorId": "7f2c1d4e-5a6b-4c8d-9e0f-1a2b3c4d5e6f",
        "actorName": "EMP-1001",
        "actorRole": "admin",
        "action": "user.deactivated",
        "entityType": "user",
        "entityId": "4a7f9c1e-8b2d-4e63-9a10-5c3f7d8e9b21",
        "reason": "Resigned; last working day 2026-12-31",
        "ipAddress": "10.4.2.19",
        "summary": "EMP-3001 deactivated by EMP-1001."
      }
    ],
    "pagination": { "pageNumber": 1, "pageSize": 25, "totalRecords": 42, "totalPages": 2 }
  }
}
```

`login.failure` is the loudest row in the table — one per bad password — so the retention policy matters:
keep authentication rows 90 days and identity rows forever, or the trail becomes unusable by March.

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
`POST /api/core/users/` (no `orgUnitId` field), so every validation message is identical, and it **enqueues**
`identity.agent-upserted` on `fy.identity.events` through the outbox.

Two caveats worth more than the event itself: the type name is dashed — `identity.agent-upserted`, **not**
`identity.agent.upserted` — and **nothing consumes it today**. CaseEngine keeps no agent projection; it asks
`GET /api/agents/next` when it needs an assignee. So treat the event as intent, and do not build a screen
that waits for a projection to catch up.

### `POST /api/agents/{agentId}/deactivate` — (policy `Administrator`)

No body; 200 with the `AgentResponse` in the envelope. Same rules and same codes as
`POST /api/core/users/{userId}/deactivate` (`user_not_found` 404, `conflict` 409, `user_leads_org_unit` 409),
plus the `identity.agent-deactivated` event (also unconsumed).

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

### Codes only the target contract introduces — Planned

| HTTP | Code | When |
|---|---|---|
| 401 | `invalid_credentials` | Wrong identifier **or** wrong password — one message for both, so the form cannot enumerate staff |
| 403 | `account_inactive` | Correct password on a deactivated principal; reached only after the password check |
| 401 | `token_revoked` | The `jti` is in `CoreTokenDenylist` (logout, password change, deactivation) |
| 409 | `duplicate_employee_code`, `duplicate_pro_code` | Uniqueness on the v1 create routes |
| 409 | `duplicate_email` | The address belongs to another principal, staff or PRO |
| 409 | `cannot_deactivate_self`, `last_super_admin` | The deactivation would leave nobody able to administer |
| 400 | `invalid_role` | The picker sent a role code that is unknown or inactive |
| 400 | `password_too_short`, `password_needs_digit`, `password_needs_special`, `password_reused` | One entry per unmet policy rule |
| 400 | `otp_invalid`, `otp_expired`, `otp_already_used` | The second factor did not pass |
| 429 | `otp_attempts_exceeded`, `otp_resend_too_soon`, `sign_in_rate_limited` | Throttles |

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
6. **Two decoders, not one.** v0 commands answer `{ success, status, value }`; v1 answers
   `{ success, message, data }`. Keep the `command()` helper for v0 and write `v1Command()` beside it —
   teaching one function to sniff the shape produces silent `undefined` on whichever surface it guessed
   wrong.
7. **OTP is one route and two screens.** `POST /api/v1/core/auth/login` answers either a token or a
   challenge. Branch on `data.otpRequired`; never on the role or on a separate "is this a PRO" toggle.
8. **Keep the refresh token in memory.** It is the one credential that survives a reload with real value; in
   `localStorage` an XSS reads it. Access token in memory, refresh in memory, both re-derived after reload
   from a silent `refresh` only if you accept that fallback.
9. **Deactivate is not delete.** Show `openCaseload` in the confirm dialog, and render the
   `user_leads_org_unit` 409 as an instruction ("hand the unit over first" with a link to the org screen),
   not as a red toast.
10. **Register is not edit on v1.** `POST /api/v1/core/users` answers 409 on a duplicate code, so an edit
    form must never post to it. Until `PUT /api/v1/core/users/{userId}` lands, editing stays on the v0
    upsert (`POST /api/core/users`) — and `employeeCode` stays read-only in both.
11. **No password field on the v0 sign-in.** If you build against today's `/api/auth/*`, render an employee
    code input only; a password box there is a lie the API silently ignores.

## Build order — what has to land before a v1 screen is real

| # | Work | Why it blocks the next step |
|---|---|---|
| 1 | `CoreCredentials`, `CoreOtpChallenges`, `CoreUserSessions`, `CoreTokenDenylist` tables + migration on `OptimumCoreDbContext` | everything below writes to them |
| 2 | `userType` claim (`OptimaFyClaims.UserType`) on `TokenService.Issue`, plus `Roles.Pro`, `CaseActor.Pro`, `CaseActorRoles.ToActor` branch | a token minted before this is unreadable elsewhere — and silently read as `System` |
| 3 | `Auth:Password:*`, `Auth:Otp:*`, `Jwt:AccessTokenMinutes` in `appsettings.json` | the policy endpoint and the OTP guard read them |
| 4 | password + OTP services in `Application/`, on the existing `Result<T>` / `AppError` idioms | no endpoint before the services |
| 5 | `/api/v1` routes: auth (7), users (4), roles (1), audit (1), with a sibling `V1Envelope<T>` | `ApiResponse<T>` stays untouched for v0 callers |
| 6 | `Pros` table, `/api/v1/core/pros` (4 routes), `pros.read` / `pros.write` in `Permissions.All` and the seed | depends on 1–2 |
| 7 | `v1-core` YARP route (`/api/v1/{**catch-all}` → `optimum-core`) | the SPA cannot reach any of it until this exists |
| 8 | delivery wiring — `notification.requested` enqueued by OptimumCore (smaller) or a `fy.identity.events` subscriber — plus `user.welcome`, `pro.welcome`, `auth.otp`, `user.deactivated` templates | nothing on that feed has a consumer or a producer worth the name today |
| 9 | SPA: `v1Command()`, OTP screen, first-login screen, PRO register | the visible half |

Steps 1–8 are additive: `/api/auth/*`, `/api/agents/*` and `/api/core/*` keep answering exactly as they do
today, and the gateway route is a new entry, not a rewrite of the old one.

## What is still open

| # | Question | Why this page does not decide it |
|---|---|---|
| 1 | 60-minute access token + 480-minute refresh, instead of today's single 480-minute token? | it touches every host's `Jwt` section and every SPA session, and without it `logout` revokes nothing worth revoking |
| 2 | Does `PUT /api/v1/core/users/{userId}/roles` ship in the same slice as create? | it decides whether the v1 screen can edit a multi-role user at all |
| 3 | Does `team_leader` receive `pros.read` / `pros.write` in the same migration as `admin`? | a product decision, not an engineering one |
| 4 | Is an OTP message body masked or dropped after dispatch? | `NotificationResponse.body` keeps the **rendered** text, so a stored OTP stays readable in the message history |
| 5 | Does `POST /api/auth/applicant-token` survive v1? | see below — it is the one genuinely breaking change in this chapter |

### The applicant path is the breaking change

Today `POST /api/auth/applicant-token` mints a token from an `externalId` and an email, with **no credential
of any kind** — the portal's trust in the IMS reference is the whole proof. v1 replaces it with first
contact: identifier + password, then an OTP, then a password of their own.

| Step | Today | Target v1 |
|---|---|---|
| 1 | `POST /api/auth/applicant-token { externalId, email, fullName }` | `POST /api/v1/core/auth/login { userType: "Applicant", identifier, password }` |
| 2 | — | OTP challenge (`data.otpRequired`) |
| 3 | — | `POST /api/v1/core/auth/verify-otp { challengeId, otp }` |
| 4 | — | `POST /api/v1/core/auth/first-login { challengeId, newPassword, confirmPassword }` |
| 5 | — | `POST /api/v1/core/auth/login` again for the real token |

The row in `Applicants` is still created on first contact, because IMS remains the system of record — but it
now hangs off a credential, and `POST /api/auth/applicant-token` must be disabled the day v1 goes live, or it
is a permanent bypass of the OTP.

## Corrections applied to this page

Three statements in the earlier draft were wrong; they are fixed above, and they are the reason to re-read a
screen built against the old text:

1. **`"subject": "EMP-1001"`** — the token response's `subject` is the user's **GUID**, not the employee code.
   `TokenService.Issue` puts `sub = subjectId` and `name` = display name, and the response never echoes the
   code. The sample now carries a GUID.
2. **`identity.agent.upserted`** — the event type is dashed (`identity.agent-upserted`) and **nothing consumes
   it**; CaseEngine keeps no agent projection and asks `GET /api/agents/next` when it needs an assignee.
3. **"so CaseEngine's projection stays current"** — true of `/api/agents` only. `POST /api/core/users`
   publishes **no** event at all, so a user registered through the new screen never reaches the bus.

