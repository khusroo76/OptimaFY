# 01 · User Management — sign-in, staff, PROs, roles, organisation, audit

**Engine** `OptimaFY.OptimumCore` · **Gateway** `/api/auth`, `/api/agents`, `/api/core/*`, `/api/v1/core/*` ·
**Host** `http://127.0.0.1:5087` · **Swagger** `/swagger`

This chapter is the identity half of the platform: who signs in, what the token carries, the staff roster, the
external PRO register, the role catalogue, the organisation tree, office calendars, teams and the audit trail.
It is the only engine the sign-in screen talks to.

### Where to look

| I am building… | Section |
|---|---|
| my mental model of the actors — what "agent" and "PRO" mean | [Who the users are](#who-the-users-are) |
| the gate on a screen or a button | [Who may call what](#who-may-call-what) · [Roles and permissions](#roles-and-permissions) |
| the sign-in screen and the token | [Sign in](#sign-in--implemented-password) · [v1 sign-in](#implemented-v1-sign-in--staff-only-so-far) |
| the staff roster — list, create, edit, deactivate | [Users](#users) |
| the tree: departments → offices → teams | [Organisation units](#organisation-units) |
| an office's working week and GMT offset | [The office calendar](#the-office-calendar--implemented-v1) |
| who is in which team, and who reports to whom | [Teams](#teams--the-second-axis--implemented-v1) |
| the history panel on any of the above | [Audit trail](#audit-trail) |
| the full refusal list, to map a toast | [Error cases](#error-cases-for-this-engine) |

> **Two contracts, one page.** A block marked **implemented** is what the running build answers. A block
> marked **Planned** is an agreed shape that resolves to **404 today** — a commitment, not documentation.
> Still planned here: `Pro`/`Applicant` sign-in, refresh tokens and revocation, `/api/v1/core/pros`, and the
> first-login password route.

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

> **That is the target rule, not the shipped behaviour.** In this build the code is *issued* on request
> (`isDev: 1`) and redeemable through `verify-otp`, but the password step already returns a working token,
> so the OTP is demonstrable rather than enforced — see
> [roadmap 12](../10-Roadmap-and-Known-Gaps#12-the-second-factor-is-issued-but-not-required-and-nothing-delivers-it).

There is no `reportingToUserId` anywhere, and no manager column. The reporting line **is** the
organisation tree: a user's manager is the `leaderAgentId` of the unit the user belongs to. Read it from
`GET /api/core/org-units`, and set it with `PUT /api/core/org-units/{unitId}` — see
[Organisation units](#organisation-units).

### Field map — v0 → v1 (both live)

| Concept | v0 (`/api/core/users`) | v1 (`/api/v1/core/users`) |
|---|---|---|
| Display name | `fullName` | `employeeName` |
| Roles | `roles: ["validation_agent"]` — array, required | `roleCodes: [...]` in every response; `roleCode` (one) **or** `roleCodes` (many) accepted at create; `PUT …/roles` replaces the set |
| Organisation unit | `orgUnitId` — optional | `orgUnitId` — **required at create**, it is the reporting line |
| Status | `isActive: true \| false` | `status: "Active" \| "Inactive"` |
| Branch | `branch` — free text | `branch` — still a field, defaults to the unit's code |
| Gender | — | `gender: "M" \| "F"` (new column on `Agents`, nullable) |
| First sign-in | — | `firstLoginRequired` / `passwordSet` / `lastSignInAt` (derived from `CoreCredentials`, not stored) |
| Password / OTP | — | never in a read payload; set through `PUT /api/v1/core/users/{id}/password`, verified through `/api/v1/core/auth/*` |
| Reporting manager | — | **not a field** — the unit's `leaderAgentId` |
| External party | — | `POST /api/v1/core/pros` *(planned — no table yet)* |

## Who may call what

Every route below is gated on a **permission claim**, never on a role name (the legacy `/api/agents/*` four are
the exception, and they are marked). Hide a screen when the token lacks the permission; the server re-checks.

| Route group | Permission | For the UI |
|---|---|---|
| `POST /api/v1/core/auth/login`, `/verify-otp`, `/api/auth/applicant-token` | anonymous | Sign-in screen, no header |
| `POST /api/auth/agent-token` | anonymous, **403 by default** | Legacy; answers only when the host sets `OptimumCore:Auth:AllowLegacyEmployeeCodeTokens` |
| `GET` on users, roles, permissions, org-units, audit | `users.read` · `roles.read` · `org.read` · `audit.read` | Show the screen only if the permission is present |
| `POST`/`PUT`/`PATCH` on users, roles, org-units | `users.write` · `roles.write` · `org.write` | Hide the edit affordances otherwise |
| `PUT …/org-units/{id}/calendar` | `org.calendar` | Keeping an office's week current is a grant of its own |
| `POST` a `Unit` with a `calendar` | `org.write` (the calendar rides on the create) | Same form, different gate — say so in the dialog's permission check |
| `GET /api/v1/core/teams…` · `PUT /api/v1/core/users/{id}/teams` | `teams.read` · `teams.write` | The team screens |
| `PATCH /api/v1/core/users/{id}/activate` · `/deactivate` | `users.deactivate` | Administrator-only in the seeded bundle |
| `GET`, `POST /api/v1/core/pros` *(planned)* | `pros.read`, `pros.write` | Neither code exists in the catalogue yet |
| `GET`/`POST /api/agents…` (legacy) | role policies `BusinessUser` / `Administrator` / `InternalService` | Kept for the old portal; see [the legacy routes](#legacy-apiagents-routes) |

The full vocabulary is 31 codes; the eleven this chapter uses are `users.read`, `users.write`,
`users.deactivate`, `roles.read`, `roles.write`, `org.read`, `org.write`, `org.calendar`, `teams.read`,
`teams.write`, `audit.read`. The catalogue and its seeded bundles are in
[Roles and permissions](#roles-and-permissions) — that table is the source of truth, so don't copy it into the
SPA: build the picker from `GET /api/core/permissions`.

## Sign in — implemented (password)

Staff sign in with **three fields**: `userType`, `identifier` and `password`. The contract is
`POST /api/v1/core/auth/login` (full sample, failure codes and the v1 envelope are
[further down](#post-apiv1coreauthlogin--one-route-four-audiences)):

```http
POST /api/v1/core/auth/login
Content-Type: application/json

{ "userType": "Internal", "identifier": "EMP-1001", "password": "OptimaFY#2026" }
```

The employee code alone mints nothing. `POST /api/auth/agent-token` still exists for callers that
predate the change but answers **403 `forbidden`** unless the host sets
`OptimumCore:Auth:AllowLegacyEmployeeCodeTokens: true`; read
[Legacy staff route](#legacy-staff-route--closed-by-default) before turning it back on.
`POST /api/auth/applicant-token` is **closed by default too** (`AllowApplicantExternalIdTokens: false`):
applicants now register and sign in themselves through the two-step flow under `/api/v1/core/applicant`
(see [the applicant path — shipped](#the-applicant-path--shipped)).

Passwords live in `CoreCredentials` (one row per principal, `{ userType, subjectId }`), hashed with
PBKDF2-HMAC-SHA256 at 210 000 iterations, salt per row, and verified in constant time
(`PasswordHasher` in `OptimaFY.Core/Security`). The hash is never returned by any endpoint. Setting a
password is `PUT /api/core/users/{userId}/password` (`users.write`), or the optional `password` field
on `POST /api/core/users` — honoured on create only, so an HR feed cannot silently reset a password.

### Legacy staff route — closed by default

```http
POST /api/auth/agent-token
Content-Type: application/json

{ "employeeCode": "EMP-1001" }
```

Answers **403 `forbidden`** — "POST /api/auth/agent-token is disabled on this host. Sign in with
POST /api/v1/core/auth/login (userType, identifier and password)." — unless
`OptimumCore:Auth:AllowLegacyEmployeeCodeTokens` is set to `true`. Setting it `true` and leaving
`LegacyTokenKey` empty makes the enable flag the only gate; setting `LegacyTokenKey` as well requires
that shared secret in the `X-Legacy-Token-HeaderName` header (`X-Legacy-Token-Key` by default),
compared in constant time. Turn it on for a demo whose clients have not moved yet, never for a host
reachable from outside the workstation.

Once enabled, the legacy answers are the v0 envelope:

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

- **`subject` is the user's GUID, not the employee code** — it is `sub` from the token
  (`TokenService` issues `sub = agent.Id`, and `name` carries the display name).
- An unknown employee code is a **404 `not_found`** and a deactivated one a **403 `forbidden`**;
  neither route now exists as a security boundary, so prefer the password route's single
  `invalid_credentials` answer.

### Applicant: external id (legacy, closed by default)

```http
POST /api/auth/applicant-token
Content-Type: application/json
```

```json
{ "externalId": "APL-1", "email": "noor@example.com", "fullName": "Noor Al-Harbi" }
```

> **Closed by default since applicant self-service shipped.** `AllowApplicantExternalIdTokens` is `false`,
> so this route answers **403 `forbidden`** unless a host explicitly opts in. Applicants sign up and sign in
> under `/api/v1/core/applicant` instead — see [the applicant path — shipped](#the-applicant-path--shipped).

When a host does opt in, the response is the same `TokenResponse`, with `roles: ["applicant"]` and `subject`
= the internal applicant id. The token carries **no** `permission` claim, so every `/api/core/*` route answers
403 — that is by design, not a bug. The applicant row is created on first call (IMS stays the system of
record); `fullName` is optional and falls back to the email. A missing `externalId` or `email` is **400**:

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
| Lifetime | 60 minutes (1 h) — `Jwt:AccessTokenMinutes`, same value on every host |
| Refresh | 480 minutes — `Jwt:RefreshTokenMinutes`; `POST /api/v1/core/auth/refresh` rotates the pair on every use |
| Revocation | `POST /api/v1/core/auth/logout` revokes the session and denylists the bearer's `jti`; the session row dies too, so the refresh chain cannot outlive a reset, a deactivation or a replay |
| Clock skew tolerated by the server | 30 seconds |
| Storage | `sessionStorage` (or memory) is enough; the token is a bearer credential, so avoid `localStorage` if XSS is a concern |

Expiry is readable client-side: `expiresAt`, or `exp` inside the token. When the API answers **401**,
send the user back to the sign-in form — the password, not a stored employee code, is what mints the
next token.

## Implemented v1 sign-in — staff only so far

> **Implemented for `userType: Internal`.** `POST /api/v1/core/auth/login`, `POST /api/v1/core/auth/verify-otp`
> and `GET /api/v1/core/auth/password-policy` are mapped on `OptimaFY.OptimumCore` (port 5087) and routed by
> the gateway (`/api/v1/{**catch-all}` → `optimum-core`). `Pro` and `Applicant` answer **501
> `not_implemented`** — they have no password and no delivery channel yet, and an applicant still signs in
> through `POST /api/auth/applicant-token`.

Of the four stores the target design needs, two exist in this build:

| Store | Holds | Status |
|---|---|---|
| `CoreCredentials` | one row per principal, keyed `{ userType, subjectId }`, with `identifier`, a PBKDF2 hash, the failure counter and the lock window | **exists** — migration `AddCoreCredentials` |
| `CoreOtpChallenges` | `challengeId`, code hash + per-challenge salt, expiry, attempt counter, consumed-at | **exists** — migration `AddCoreOtpChallengesAndUserGender` |
| `CoreUserSessions` | one row per sign-in: refresh token hash, `createdAt`, `revokedAtUtc`, `jti` | planned |
| `CoreTokenDenylist` | one row per revoked `jti`, with its `exp` so the table can be swept | planned |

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

| Body | Who | Answer | Status |
|---|---|---|---|
| `{ "userType": "Internal", "identifier": "EMP-3001", "password": "…" }` | staff | **token** | **implemented** |
| `{ "userType": "Internal", "identifier": "ADMIN001", "password": "…", "isDev": 1 }` | super admin (or any internal principal being wired up) | **token + `data.otp`** | **implemented**, host flag `OptimumCore:Auth:AllowDevOtpResponse` |
| `{ "userType": "Pro", "identifier": "PRO-1001", "password": "…" }` | PRO | **OTP challenge** | 501 `not_implemented` |
| `{ "userType": "Applicant", "identifier": "APL-1", "password": "…" }` | applicant | **OTP challenge** | 501 `not_implemented` |

`isDev` is an int, not a bool: only `1` opts in, and it is a *hint* — the host must also enable
`AllowDevOtpResponse` (true in the shipped `appsettings.json`, false by default in the options class). Send it
with the flag off and the answer is **403 `dev_otp_not_enabled`**, naming the setting, rather than a token with
a field the caller was not supposed to see.

The two refusals have a deliberate order: **501 wins over 403**. A `Pro`/`Applicant` body answers
`not_implemented` even when it also carries `isDev: 1` on a host whose flag is off — a principal who cannot
sign in at all should be told the flow is missing, not that a setting needs flipping. The checks therefore
run: shape → user type → capability → configuration → credential.

```http
POST /api/v1/core/auth/login
Content-Type: application/json

{ "userType": "Internal", "identifier": "EMP-3001", "password": "Str0ng!Passphrase" }
```

Staff answer — 200. Every token arrives with the refresh pair that belongs to it (`sessionId`,
`refreshToken`, `refreshExpiresAt`), because a token nobody could renew or cancel is not a session:

```json
{
  "success": true,
  "message": "Authentication successful.",
  "data": {
    "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiI0YTdmOWMxZSJ9.c2lnbmF0dXJl",
    "tokenType": "Bearer",
    "expiresAt": "2026-12-01T11:00:00Z",
    "sessionId": "sess_8f4c1a9d3b6e2f70",
    "refreshToken": "rt_9c1f7a3e5b2d4c68a1f0e2d3c7b59a84d6e8f01c2b3a4d5e6f708192a3b4c5d",
    "refreshExpiresAt": "2026-12-01T19:00:00Z",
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

Super admin answer with `"isDev": 1` on a host with `AllowDevOtpResponse: true` — 200, the same token plus the
code it just issued:

```json
{
  "success": true,
  "message": "Authentication successful.",
  "data": {
    "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiI0OTJiZTQyZiJ9.c2lnbmF0dXJl",
    "tokenType": "Bearer",
    "expiresAt": "2026-12-01T19:25:20+00:00",
    "sessionId": "sess_5b2e7d10c4a83f96",
    "refreshToken": "rt_3a7f1c9e5d2b8046c1e9f7a3b5d82406e8c1a3f5b7d90246a8c0e2f4b6d8a0c2",
    "refreshExpiresAt": "2026-12-02T03:25:20+00:00",
    "user": {
      "userId": "492be42f-9f2f-4cc5-bbc9-616cbcd3716c",
      "userType": "Internal",
      "isSuperAdmin": true,
      "employeeCode": "EMP-1001",
      "employeeName": "OptimaFY Administrator",
      "roleCodes": ["admin"],
      "permissions": ["audit.read", "org.read", "org.write", "roles.read", "roles.write",
                      "users.deactivate", "users.read", "users.write"],
      "orgUnitId": "0e9e0cf7-79cb-4579-884b-cf572d9ee691"
    },
    "otp": {
      "challengeId": "otp_86ad9a7d",
      "code": "605714",
      "expiresAt": "2026-12-01T11:30:20+00:00",
      "expiresInSeconds": 300
    }
  }
}
```

`data.otp` is omitted — not `null` — on every sign-in that did not ask for it, so a normal token response is
byte-identical to the pre-`isDev` one. The code is not a mock: it is the single-use challenge described under
`verify-otp` below, and it is the *only* place the plaintext ever appears.

A wrong identifier and a wrong password answer **identically**, on purpose:

```json
{
  "success": false,
  "message": "The identifier or password is incorrect.",
  "errors": [
    { "field": "password", "code": "invalid_credentials", "message": "The identifier or password is incorrect." }
  ]
}
```

Message and code stay the same whether the code exists or not, so the sign-in form cannot be used to
enumerate staff. **403 `account_inactive`** is decided *before* the password is compared — the account state
is checked first, so a deactivated principal never reaches the hash — which is why that answer is allowed to
name the state. A body that omits `userType` is **400 `validation_failed`** with field `userType`.

### `POST /api/v1/core/auth/verify-otp` — the second factor (implemented for staff)

```http
POST /api/v1/core/auth/verify-otp
Content-Type: application/json

{ "challengeId": "otp_86ad9a7d", "otp": "605714" }
```

On success the answer is the **same token envelope** as a staff sign-in — including the
`sessionId`/`refreshToken`/`refreshExpiresAt` pair of the session it opens — with `data.otp` absent:

```json
{
  "success": true,
  "message": "Authentication successful.",
  "data": {
    "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiI0OTJiZTQyZiJ9.c2lnbmF0dXJl",
    "tokenType": "Bearer",
    "expiresAt": "2026-12-01T19:25:33+00:00",
    "user": { "userId": "492be42f-9f2f-4cc5-bbc9-616cbcd3716c", "userType": "Internal",
              "isSuperAdmin": true, "employeeCode": "EMP-1001",
              "employeeName": "OptimaFY Administrator", "roleCodes": ["admin"],
              "permissions": ["audit.read", "org.read", "org.write", "roles.read", "roles.write",
                              "users.deactivate", "users.read", "users.write"],
              "orgUnitId": "0e9e0cf7-79cb-4579-884b-cf572d9ee691" }
  }
}
```

| HTTP | Code | Meaning |
|---|---|---|
| 400 | `otp_invalid` | Wrong digits, or an unknown challenge id (one answer for both, so the route cannot be probed) |
| 400 | `otp_expired` | Past `expiresInSeconds` — sign in again to get a fresh challenge |
| 400 | `otp_already_used` | The challenge was consumed; a second verify never mints a token |
| 429 | `otp_attempts_exceeded` | `OtpMaxAttempts` failures burn the challenge; the password must be re-entered |
| 400 | `validation_failed` | `challengeId` or `otp` missing from the body |

| OTP rule | Value |
|---|---|
| Generation | 6 digits from `RandomNumberGenerator`, never `Random` |
| Lifetime | 300 s (`OptimumCore:Auth:OtpExpirySeconds`) |
| Single use | consumed at first successful verify |
| Attempts | 5, then the challenge is burned (`OptimumCore:Auth:OtpMaxAttempts`) |
| Issuing again | supersedes the pending challenge for that principal and purpose |
| Storage | `CoreOtpChallenges`, SHA-256 over `salt:code` with a per-challenge salt; never logged, never in a payload |
| Delivery | none yet — `isDev: 1` is the only way to see a code until the notification template `auth.otp` exists |
| Not built | resend (`otp_resend_too_soon`), per-identifier rate limiting (`sign_in_rate_limited`), PRO/applicant delivery |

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
    "requireSpecial": true
  }
}
```

| Rule | Config key | Default |
|---|---|---|
| Length | `Auth:Password:MinLength` / `MaxLength` | 10 / 128 |
| Character classes | `Auth:Password:RequireUpper/Lower/Digit/Special` | all `true` |
| Hashing | algorithm pin (`Pbkdf2`, 210 000 iterations, 16-byte salt) — never stored differently per row |  |
| Not built | reuse (`Auth:Password:HistoryDepth`) and common-password refusing — neither an option nor a field yet |  |

The payload carries exactly the six rules the check applies, so the form cannot advertise a rule nothing
enforces. `PasswordPolicy.Lengths` also clamps the window before either side sees it: the floor is eight
characters, and a configured `MaxLength` can never land below `MinLength`.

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

Both take the same body, and both are *about the session*, not the token:

```json
{ "refreshToken": "rt_9c1f7a3e5b2d4c68a1f0e2d3c7b59a84d6e8f01c2b3a4d5e6f708192a3b4c5d" }
```

`logout` requires the bearer; `refresh` is anonymous, because the refresh token *is* the credential and
demanding the expired access token beside it would defeat the point.

```json
{
  "success": true,
  "message": "Signed out.",
  "data": { "revokedSessionId": "sess_01H9F3", "accessTokenExpiresAt": "2026-12-01T11:00:00Z" }
}
```

Logout writes `CoreUserSessions.RevokedAt` (+ `RevokedReason = "logout"`), denylists the access token's `jti`
until its `exp`, and returns. Omit the body and the access token still dies — a client that lost its refresh
token must not stay signed in — but no session row is touched, because without the credential there is
nothing to name. A revoked `jti` answers **401 `token_revoked`** from the shared JWT validation in
`OptimaFY.Core/Security`, which is the piece that makes logout mean something on **every** engine, not just
this one. A token that is already past its `exp` is not denylisted: it is dead on its own, and writing a row
for it would only grow the table.

`refresh` rotates the pair — the presented row is revoked (`rotated`) with `ReplacedBySessionId` pointing at
its successor, and the answer is a full sign-in envelope for the new session, so the client swaps both
tokens. Presenting a token that was already spent is treated as theft, not as a retry: every live session of
that subject is revoked (`reuse-detected`) and the answer is **401 `refresh_token_invalid`**. An unknown,
empty or missing token gets that same 401, so the route cannot be used to tell one bad token from another.

The sessions are the record, so the rest of the lifecycle hangs off them: an administrator password reset
(`password-reset`), deactivation (`deactivated`) and a role change (`roles-changed`) each revoke the
subject's live sessions, and a refresh under a revoked session fails even though the presented token still
hashes correctly. Setting the same role set back revokes nothing — a save with no change must not sign
anyone out. The self-service `first-login` and `change-password` routes are still documented-only; when they
land they revoke the same way, which is why the reason list already names them.

| Property | v0 — before sessions | v1 — shipped |
|---|---|---|
| Access token | 480 min (`Jwt:AccessTokenMinutes`) | 60 min (`Jwt:AccessTokenMinutes`) |
| Refresh token | none | 480 min (`Jwt:RefreshTokenMinutes`), rotated on every use, only its SHA-256 stored |
| Revocation | none | `logout`, password set/change, reset, `deactivate` and role change revoke the session and denylist the `jti` |
| Re-issue | post the employee code again | `POST /api/v1/core/auth/refresh` |
| Replay | n/a | a spent refresh token revokes every live session of that subject |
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

### Contract v1 — users — implemented

> **Implemented.** `/api/v1/core/users*` is mapped on `OptimaFY.OptimumCore` and routed by the gateway. The
> v0 routes above stay live unchanged, so both surfaces coexist for one release: v0 is the HR feed's upsert,
> v1 is the console's create-and-edit.

#### `POST /api/v1/core/users` — create a staff member (permission `users.write`)

A **create**, not an upsert: re-posting the same `employeeCode` answers **409 `duplicate_employee_code`**.
The upsert semantics the HR feed relies on stay on `POST /api/core/users`; `PUT /api/v1/core/users/{userId}`
edits an existing member.

```http
POST /api/v1/core/users
Authorization: Bearer eyJ...
Content-Type: application/json

{
  "employeeCode": "EMP-9001",
  "employeeName": "Noura Al-Harbi",
  "email": "noura@optimafy.local",
  "gender": "F",
  "roleCode": "validation_agent",
  "orgUnitId": "0e9e0cf7-79cb-4579-884b-cf572d9ee691",
  "password": "Optima#2026-dev"
}
```

```json
{
  "success": true,
  "message": "User EMP-9001 created.",
  "data": {
    "userId": "793576f2-51a4-424e-a23f-6d7b334a35ac",
    "employeeCode": "EMP-9001",
    "employeeName": "Noura Al-Harbi",
    "email": "noura@optimafy.local",
    "gender": "F",
    "branch": "HQ",
    "roleCodes": ["validation_agent"],
    "orgUnitId": "0e9e0cf7-79cb-4579-884b-cf572d9ee691",
    "orgUnitPath": "/HQ/",
    "status": "Active",
    "openCaseload": 0,
    "passwordSet": true,
    "firstLoginRequired": true,
    "passwordChangedAt": "2026-12-01T11:25:44+00:00",
    "createdAt": "2026-12-01T11:25:44+00:00"
  }
}
```

| Field | Rules |
|---|---|
| `employeeCode` | Required, unique (exact match), immutable afterwards |
| `email` | Required, valid address, unique across **all** users (case-insensitive) |
| `employeeName` | Required |
| `gender` | Optional; `M` or `F` (lower case is normalised), anything else is a field error |
| `roleCode` / `roleCodes` | At least one required; `roleCodes` wins when both are sent; must exist in `GET /api/v1/core/roles`; machine roles `integration` / `internal` are rejected. A role that does not exist is a `validation_failed` on field `roleCodes`, not a separate code |
| `orgUnitId` | **Required at create** — it is the reporting line. Must exist and be active |
| `branch` | Optional; defaults to the organisation unit's code |
| `password` | Optional; honoured on **create only** and held to `OptimumCore:Auth:MinPasswordLength`. Without it the user is created with `passwordSet: false` and `firstLoginRequired: true` |

Failures are returned one at a time — the first field that fails wins, so the form red-lines it and asks again:

```json
{
  "success": false,
  "message": "Employee code 'EMP-9001' is already in use.",
  "errors": [
    { "code": "duplicate_employee_code", "message": "Employee code 'EMP-9001' is already in use." }
  ]
}
```

| HTTP | Code | When |
|---|---|---|
| 400 | `validation_failed` | A field is missing or malformed; `field` names it |
| 409 | `duplicate_employee_code` | The code exists |
| 409 | `duplicate_email` | The address belongs to another user — `message` names the owner, and it is emitted **without** disclosing the other record's id |
| 404 | `org_unit_not_found` | The unit id does not exist |
| 409 | `org_unit_inactive` | The unit is deactivated |
| 403 | *(no body)* | The token lacks `users.write` |

**Authentication is a password, not an invitation.** No notification is published on create today: the
administrator either sets a password in the same call or leaves `firstLoginRequired: true` and sets one later
through `PUT /api/v1/core/users/{userId}/password`.

#### `PATCH /api/v1/core/users/{userId}/activate` and `/deactivate` (permission `users.deactivate`)

```http
PATCH /api/v1/core/users/793576f2-51a4-424e-a23f-6d7b334a35ac/deactivate
Authorization: Bearer eyJ...
```

No body. Response:

```json
{
  "success": true,
  "message": "User deactivated.",
  "data": {
    "userId": "793576f2-51a4-424e-a23f-6d7b334a35ac",
    "employeeCode": "EMP-9001",
    "employeeName": "Noura Al-Harbi",
    "status": "Inactive",
    "openCaseload": 0,
    "passwordSet": true,
    "firstLoginRequired": false,
    "createdAt": "2026-12-01T11:25:44+00:00",
    "deactivatedAt": "2026-12-01T11:26:02+00:00"
  }
}
```

| HTTP | Code | When |
|---|---|---|
| 404 | `user_not_found` | Unknown id |
| 409 | `conflict` | Already in the requested state — refresh the row and stop |
| 409 | `user_leads_org_unit` | The user leads an active unit; hand the unit over first |
| 409 | `cannot_deactivate_self` | The caller is the target — a super admin cannot lock themselves out |
| 409 | `last_super_admin` | The target is the only remaining active `admin` holder |

`openCaseload` is returned on purpose: deactivation does **not** reassign cases, so the UI must prompt
"EMP-9001 still owns 2 open cases — reassign before the handover" rather than pretend the work moved.

Not built yet: a `reason` field (the audit summary is written by the service, not the caller) and session
revocation (`CoreUserSessions` / `CoreTokenDenylist` are still unbuilt, so a token minted before deactivation
stays valid until it expires).

#### `PUT /api/v1/core/users/{userId}` · `/roles` · `/password` · `/org-unit`

| Route | Body | Effect | Audited as |
|---|---|---|---|
| `PUT …/{id}` | `{ "employeeName": "…", "email": "…", "branch": "…" }` — any subset | Edits the roster fields; the employee code is immutable | `user.updated` |
| `PUT …/{id}/roles` | `{ "roleCodes": ["team_leader", "validation_agent"] }` | **Replaces** the whole set (rows + the denormalised cache); refuses machine roles and unknown codes | `user.roles-changed` |
| `PUT …/{id}/password` | `{ "newPassword": "…" }` | Creates or resets the password; refused on a deactivated account | `user.password-changed` |
| `PUT …/{id}/org-unit` | `{ "orgUnitId": "…" }` or `{ "orgUnitId": null }` | Sets or clears the membership; a unit leader cannot be moved away from the unit they lead | `user.org-unit-changed` |

```json
PUT /api/v1/core/users/793576f2-51a4-424e-a23f-6d7b334a35ac/roles
{ "roleCodes": ["validation_agent", "team_leader"] }
```

```json
{ "success": true, "message": "Roles replaced.",
  "data": { "userId": "793576f2-…", "roleCodes": ["team_leader", "validation_agent"] } }
```

`roleCodes` comes back sorted, so a diff against the request tells the editor whether anything changed.

#### `GET /api/v1/core/users` — the paged roster

| Parameter | Type | Default | Effect |
|---|---|---|---|
| `search` | string | — | contains over `employeeCode`, `employeeName`, `email` |
| `roleCode` | string | — | exact role code |
| `orgUnitId` | GUID | — | members of that unit only (not the subtree) |
| `status` | string | `Active` | `Active`, `Inactive`, `All` |
| `pageNumber`, `pageSize` | int | `1` / `25` | `pageSize` clamped to 200, as everywhere else |
| `sortBy`, `sortDirection` | string | `employeeCode` / `asc` | `employeeCode`, `employeeName`, `createdAt` |

An unknown `status` or `sortBy` is **400 `validation_failed`** naming the parameter, rather than a filter that
is silently ignored.

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "items": [
      {
        "userId": "793576f2-51a4-424e-a23f-6d7b334a35ac",
        "employeeCode": "EMP-9001",
        "employeeName": "Noura Al-Harbi",
        "email": "noura@optimafy.local",
        "gender": "F",
        "branch": "HQ",
        "roleCodes": ["validation_agent"],
        "orgUnitId": "0e9e0cf7-79cb-4579-884b-cf572d9ee691",
        "orgUnitPath": "/HQ/",
        "leaderAgentId": "8b1e4c2a-6f3d-4b19-8e7c-2d5a9b0c1e3f",
        "status": "Active",
        "openCaseload": 0,
        "passwordSet": true,
        "firstLoginRequired": false,
        "lastSignInAt": "2026-12-01T11:25:48+00:00",
        "passwordChangedAt": "2026-12-01T11:25:44+00:00",
        "createdAt": "2026-12-01T11:25:44+00:00"
      }
    ],
    "pagination": { "pageNumber": 1, "pageSize": 25, "totalRecords": 137, "totalPages": 6 }
  }
}
```

`orgUnitPath` saves the roster screen one call per row for its "team / department" column, `leaderAgentId` is
the manager the org tree says this person reports to, and `firstLoginRequired` is derived from the credential
(`lastSignInAt is null`), not stored on the roster row. Null members are omitted from the JSON, so a client
must treat a missing key and `null` the same way.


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

Two different things share the word "role", and mixing them is the most common wiring bug:

| | Where it lives | What it decides | Can it be edited? |
|---|---|---|---|
| **Role** — `admin`, `team_leader`, `validation_agent`, … | `UserRoles.RoleCode`, one or more per person | which **permissions** the token carries | yes, the bundle is data (`PUT /api/core/roles/{code}`) |
| **Hierarchy role** — `manager`, `team_lead`, `senior_agent`, `agent` | `AgentTeamMemberships.TeamRole`, one **per team** | where the person sits in a team's reporting line | yes, by replacing their team set |

A hierarchy role is **never** a `RoleCode`. Put `manager` in `roleCodes` and it becomes a `role` claim that
`CaseActorRoles.ToActor` cannot map, which falls back to `CaseActor.System` — the most powerful actor in the
platform. The two vocabularies are validated separately for that reason.

Seeded bundles (`admin` is fixed: it passes every check regardless of what the table says):

| Role | Grants |
|---|---|
| `admin` | every code, immutable |
| `team_leader` | staff: `users.read`, `users.write`, `roles.read`, `audit.read` · org: `org.read`, `org.write`, `org.calendar`, `teams.read`, `teams.write` · supervision: `clients.read`, `clients.review`, `clients.reports.read`, `clientaudit.read`, `workflows.read`, `checks.read`, `lookups.read` |
| `validation_agent` | `users.read`, `org.read`, `lookups.read`, `clients.read` |
| `imt_agent` | `users.read`, `org.read`, `lookups.read`, `clients.read` |
| `key_account_manager` | the client author: `clients.read`, `clients.write`, `clients.caseflow`, `clients.tat`, `clients.onboarding.submit`, `clients.review`, `clients.publish`, `packages.write`, `prices.write`, `personaldata.write`, plus `workflows.read`, `checks.read`, `lookups.read`, `clients.reports.read`, `clientaudit.read` — **not** `clients.deactivate`, `clients.kam`, `workflows.write` or `checks.write` |
| `applicant`, `integration`, `internal` | none — they exist so a principal can be recognised, not to administer |

`integration` and `internal` are machine credentials: registration rejects them for a person. Widening a
bundle changes the **next token**, never the next request.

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
    "permissions": ["audit.read", "org.calendar", "org.read", "org.write", "roles.read", "teams.read", "teams.write", "users.read", "users.write"]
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

### Contract v1 — roles — implemented (catalogue read + bundle write)

`GET /api/v1/core/roles` returns the same catalogue in the v1 envelope; `GET /api/v1/core/permissions`
returns the vocabulary; `PUT /api/v1/core/roles/{code}` replaces a bundle. Field names are the catalogue's own
(`code`, `name`), not the `roleCode`/`roleName` the draft used, so one decoder serves v0 and v1.

```json
{
  "success": true,
  "message": "OK",
  "data": [
    { "code": "validation_agent", "name": "Validation Agent", "description": "…",
      "isSystem": true, "permissions": ["org.read", "users.read"] },
    { "code": "team_leader", "name": "Team Leader", "description": "…",
      "isSystem": true,
      "permissions": ["audit.read", "org.read", "org.write", "roles.read", "users.read",
                      "users.write", "users.deactivate"] }
  ]
}
```

The current catalogue is `admin`, `applicant`, `imt_agent`, `integration`, `internal`, `team_leader`,
`validation_agent` and the permission vocabulary is the eight grants listed on
[v0 roles](#get-apicoreroles--the-catalogue-permission-rolesread). Not built: a `pro` role, `isActive` on a
role, and `pros.read` / `pros.write` — those arrive with the PRO register.

`UserRoles` is many-to-many, so a person *can* hold two roles and `PUT /api/v1/core/users/{userId}/roles`
replaces the whole set. `POST /api/v1/core/users` accepts `roleCode` (one) or `roleCodes` (many).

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

Bare array (no envelope), ordered by code — **excerpt**: the catalogue is 31 codes, and this is every one in
the `audit`, `org`, `roles` and `users` areas:

```json
[
  { "code": "audit.read", "area": "audit", "description": "Read the user, role and organisation audit trail." },
  { "code": "org.calendar", "area": "org", "description": "Set an office's country, city, working week, working day and GMT offset." },
  { "code": "org.read", "area": "org", "description": "Read the organisation hierarchy." },
  { "code": "org.write", "area": "org", "description": "Create, rename, move, (de)activate organisation units and set leaders." },
  { "code": "roles.read", "area": "roles", "description": "Read roles and their permission bundles." },
  { "code": "roles.write", "area": "roles", "description": "Create roles and change permission bundles." },
  { "code": "teams.read", "area": "teams", "description": "Read who belongs to a team, in what hierarchy role and reporting to whom." },
  { "code": "teams.write", "area": "teams", "description": "Place staff in teams, set their hierarchy role and their reporting line." },
  { "code": "users.deactivate", "area": "users", "description": "Deactivate a staff member." },
  { "code": "users.read", "area": "users", "description": "Read the staff roster, its memberships and its audit trail." },
  { "code": "users.write", "area": "users", "description": "Register and update staff members and their memberships." }
]
```

`area` groups the picker: `audit`, `org`, `teams`, `roles`, `users` — plus `clients`, `workflows`, `checks`,
`packages`, `prices`, `lookups`, `personaldata` for the chapters that own them. Use this call to build the
permission picker instead of hard-coding the codes in the SPA.

## Organisation units

Four fixed levels, top-down: `Organization` → `Department` → `Unit` → `Team`. A unit's level is
**derived from its parent**, so the create call never sends it.

| Level | Name | What it is | Carries |
|---|---|---|---|
| 1 | `Organization` | The company, one row | — |
| 2 | `Department` | A business function: Operations, Finance, IT | — |
| 3 | `Unit` | An office: India, UAE, KSA | **the work calendar** (country, city, week, day, GMT offset) |
| 4 | `Team` | A working group: Data Entry, Validation, Verification, KAM | memberships |

Two axes, and keeping them apart is the whole model:

| Axis | Wire field | Cardinality | Meaning |
|---|---|---|---|
| **Seat** | `user.orgUnitId` (a `Unit` or a `Team`) | exactly one | which office the person sits in — and therefore which calendar governs them |
| **Membership** | `user.teams[]` | **1..N** | which working groups they are in, with the hierarchy role and reporting line **per team** |
| **Permission** | `user.roleCodes[]` | 0..N | what an endpoint lets them do (unchanged) |

A person may be *Manager* of Data Entry and *Agent* in Validation at the same time; that is two
memberships, not two roles. **Department is derived**, never sent: it is the parent of your office, and
`GET /api/v1/core/users` returns it already resolved.

**The tree that ships** (`OrgStructureSeeder`, insert-only and idempotent — it creates what is missing and
never overwrites a rename, a move or a hand-edited calendar):

| Level | Seeded nodes |
|---|---|
| Organization | `HQ` — OptimaFY |
| Department | `OPS` Operations · `FIN` Finance · `IT` Information Technology |
| Unit (office) | `OPS-IN` Chennai · `OPS-AE` Dubai · `OPS-SA` Riyadh (and the same trio under `FIN` and `IT`) |
| Team | `DATA-IN`, `VAL-IN`, `VER-IN`, `KAM-IN` — the four working groups, per office |

The seeded weeks are the real ones: India and the UAE run Monday–Friday 09:00–18:00 (+330 / +240), Saudi
Arabia Sunday–Thursday 08:00–17:00 (+180). Teams are seeded under the **Operations** offices only.

> **A hierarchy role is not a permission.** `manager`, `team_lead`, `senior_agent` and `agent` never appear
> in `roleCodes`, because that list becomes the token's `role` claim and an unmapped slug falls through to
> `CaseActor.System` — the most powerful actor in the platform.

### `GET /api/core/org-units` — tree and pickers (permission `org.read`)

| Parameter | Type | Effect |
|---|---|---|
| `parentId` | GUID | Direct children of a unit |
| `level` | string | `Organization`, `Department`, `Unit`, `Team` (case-insensitive) |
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
      "code": "OPS",
      "name": "Operations",
      "level": "Department",
      "parentId": "8f0a1f4b-6c3d-4e2a-9b7c-5d4e3f2a1b0c",
      "path": "/HQ/OPS/",
      "isActive": true,
      "leaderAgentId": null,
      "memberCount": 0,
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

`path` is the materialised code path (`/HQ/OPS/OPS-IN/DATA-IN/`) — perfect for breadcrumbs and for a
client-side "is descendant of" test without a tree walk. `memberCount` and `childCount` save the tree view
two calls per node.

An unparseable `level` is a **400** from the handler, not the binder:

```json
{
  "success": false,
  "status": { "code": 400, "description": "validation_failed: One or more validation errors occurred." },
  "validationErrors": [
    { "field": "level", "message": "Unknown level 'Branch'. Use Organization, Department, Unit or Team." }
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
    "code": "OPS-IN",
    "name": "Operations — Chennai",
    "level": "Unit",
    "parentId": "8f0a1f4b-6c3d-4e2a-9b7c-5d4e3f2a1b0c",
    "path": "/HQ/OPS/OPS-IN/",
    "isActive": true,
    "leaderAgentId": null,
    "memberCount": 12,
    "childCount": 4,
    "countryCode": "IN",
    "cityName": "Chennai",
    "workingDays": ["monday", "tuesday", "wednesday", "thursday", "friday"],
    "workdayStart": "09:00:00",
    "workdayEnd": "18:00:00",
    "gmtOffsetMinutes": 330,
    "utcWorkdayStart": "03:30:00",
    "utcWorkdayEnd": "12:30:00"
  }
}
```

Read `utcWorkdayStart`/`utcWorkdayEnd` — never the local pair — when you compare against an SLA window: the
server has already applied the offset and wrapped the day
([why](#the-office-calendar--implemented-v1)).

Unknown id — **404** `org_unit_not_found: Organisation unit {unitId} does not exist.`

### `POST /api/core/org-units` (permission `org.write`)

```http
POST /api/core/org-units/
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{ "code": "FIN", "name": "Finance", "parentId": "8f0a1f4b-6c3d-4e2a-9b7c-5d4e3f2a1b0c" }
```

`parentId` is **required here**: `null` is rejected with `org_unit_level_invalid` because the single root
(`Organization`, `AccessBootstrap:RootCode`, default `HQ`) is created by the bootstrap, not by this route.
`level` is never sent — it is the parent's level + 1. A **`Unit` also needs `calendar`** (see
[the office calendar](#the-office-calendar--implemented-v1)); a `Department` or `Team` must not send one.

Response — **201**, the `OrgUnitResponse`:

```json
{
  "success": true,
  "status": { "code": 201, "description": "OK" },
  "value": {
    "id": "2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11",
    "code": "FIN",
    "name": "Finance",
    "level": "Department",
    "parentId": "8f0a1f4b-6c3d-4e2a-9b7c-5d4e3f2a1b0c",
    "path": "/HQ/FIN/",
    "isActive": true,
    "leaderAgentId": null,
    "memberCount": 0,
    "childCount": 0
  }
}
```

| HTTP | `status.description` |
|---|---|
| 409 | `org_unit_code_exists: An organisation unit with code 'FIN' already exists.` |
| 404 | `org_unit_not_found: Organisation unit {parentId} does not exist.` |
| 409 | `org_unit_inactive: Parent unit 'OPS' is deactivated.` |
| 400 | `org_unit_level_invalid: A parent unit is required; only the bootstrap creates the root.` |
| 400 | `org_unit_level_invalid: 'DATA' is a Team and cannot have children: the hierarchy is Organization -> Department -> Unit -> Team (4 levels).` |
| 400 | `org_unit_calendar_required` / `_not_allowed` — the calendar does not match the new node's level |
| 400 | `validation_failed` with field `Code` — `A code of 1-50 letters, digits, dashes or underscores is required.` |

The code is normalised (upper-cased) and is immutable afterwards.

### `PUT /api/core/org-units/{unitId}` — rename, set the leader

```http
PUT /api/core/org-units/2d1c5b64-9a3e-4c0a-8f7e-1f0d3b7c9a11
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{ "name": "Operations — Global", "leaderAgentId": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21" }
```

Both fields are optional; omitting one keeps the stored value. Response is the updated `OrgUnitResponse` in
the envelope (same shape as the single-unit read).

| HTTP | `status.description` |
|---|---|
| 404 | `org_unit_not_found: Organisation unit {unitId} does not exist.` |
| 409 | `org_unit_leader_not_member: 'EMP-3001' is not a member of 'OPS'.` |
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
| 409 | `org_unit_cycle: 'OPS' cannot move under 'OPS-IN': that would make the hierarchy cyclic.` |
| 400 | `org_unit_level_invalid: 'OPS-IN' is level 3; its parent must be level 2.` |
| 400 | `org_unit_level_invalid: The root unit cannot be moved.` |
| 400 | `org_unit_level_invalid: A destination parent is required; units cannot become roots.` |
| 404 | `org_unit_not_found` — the unit or the destination does not exist |
| 409 | `org_unit_inactive: Parent unit 'FIN' is deactivated.` |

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
  "status": { "code": 409, "description": "org_unit_has_members: 'DATA-IN' still has active members; move them first." }
}
```

| HTTP | `status.description` |
|---|---|
| 409 | `org_unit_has_members: 'DATA-IN' still has active members; move them first.` — counts seats **and** team memberships |
| 409 | `org_unit_has_children: 'OPS' still has active child units; deactivate them first.` |
| 409 | `org_unit_inactive: 'OPS-IN' cannot be reactivated while its parent is deactivated.` |

Deactivation also clears the leader. There is **no delete route**: units are deactivated and audited
(`org-unit.deactivated` / `org-unit.activated`), never removed. Deactivating an already inactive unit answers
200 unchanged.


## The office calendar — implemented (v1)

Only an office (`Unit`) carries a calendar, and it must: a working week that is not anchored to an office
cannot answer "is the UAE desk open at 18:00 on Thursday". Creating a `Unit` without one answers **400
`org_unit_calendar_required`**; sending one on the root, a department or a team answers **400
`org_unit_calendar_not_allowed`**. The dedicated route is gated on `org.calendar`; the same block sent to
`POST /api/v1/core/org-units` rides on `org.write`.

```http
PUT /api/v1/core/org-units/{unitId}/calendar
Authorization: Bearer <token>
Content-Type: application/json

{
  "countryCode": "AE",
  "cityName": "Dubai",
  "workingDays": ["monday", "tuesday", "wednesday", "thursday", "friday"],
  "workdayStart": "09:00:00",
  "workdayEnd": "18:00:00",
  "gmtOffsetMinutes": 240
}
```

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "id": "…", "code": "OPS-AE", "name": "Operations — Dubai", "level": "Unit", "levelName": "Unit",
    "parentId": "…", "parentCode": "OPS", "parentName": "Operations",
    "path": "/HQ/OPS/OPS-AE/", "isActive": true, "leaderAgentId": null,
    "memberCount": 12, "childCount": 4, "teamMemberCount": 0,
    "countryCode": "AE", "countryName": "United Arab Emirates", "cityName": "Dubai",
    "workingDays": ["monday", "tuesday", "wednesday", "thursday", "friday"],
    "workdayStart": "09:00:00", "workdayEnd": "18:00:00", "gmtOffsetMinutes": 240,
    "utcWorkdayStart": "05:00:00", "utcWorkdayEnd": "14:00:00",
    "createdAt": "2026-04-01T08:00:00+00:00"
  }
}
```

**Why two windows.** `workdayStart`/`workdayEnd` are what an operator edits; `utcWorkdayStart`/
`utcWorkdayEnd` are what the TAT clock compares against. Render the local pair in the form and never do
the offset arithmetic yourself — the server wraps the day instead of overflowing (08:00-16:00 at GMT+10
reads 22:00-06:00 UTC).

| Failure | Meaning |
|---|---|
| `org_unit_calendar_required` | A `Unit` was sent without a calendar, or the calendar is missing a part |
| `org_unit_calendar_not_allowed` | A calendar was sent for a level that cannot own one |
| `org_unit_calendar_invalid` | Unreadable working day, a window that ends before it starts, or a blank/over-long city |
| `country_not_found` / `country_inactive` | The country is not in the master, or has been deactivated |
| `org_unit_not_seat` | A staff member was assigned to the root or a department |

`workingDays` accepts day names, abbreviations and ranges (`["sun-thu"]`, `["mon","tue"]`, `["all"]`); the
response always comes back as the canonical Sunday..Saturday list, so treat it as server-owned.

## Teams — the second axis — implemented (v1)

A staff member sits in one office but works in **1..N teams**, and may hold a different hierarchy role in
each. Membership is **replace-all**: you send the set, the server derives the difference.

```http
PUT /api/v1/core/users/{userId}/teams
Authorization: Bearer <token>
Content-Type: application/json

{
  "teams": [
    { "teamId": "…VAL-IN", "teamRole": "manager", "isPrimary": true },
    { "teamId": "…VER-IN", "teamRole": "agent", "reportsToAgentId": "…" }
  ]
}
```

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": [
    {
      "teamId": "…", "teamCode": "VAL-IN", "teamName": "Validation", "teamRole": "manager",
      "agentId": "…", "employeeCode": "EMP-1042", "fullName": "Huda Al-Zahrani",
      "email": "huda@optimafy.local", "isActive": true,
      "reportsToAgentId": null, "reportsToName": null, "isPrimary": true,
      "joinedAt": "2026-04-01T08:00:00+00:00"
    }
  ]
}
```

| Rule | Failure |
|---|---|
| At least one team, and never the same team twice | `team_membership_required` · `validation_failed` |
| One `isPrimary` at most; if none is sent the first team becomes primary | `validation_failed` |
| The team must be an active `Team` node **inside the member's own office** | `org_unit_level_invalid` · `org_unit_inactive` · `team_not_in_agent_unit` |
| The role must be `manager`, `team_lead`, `senior_agent` or `agent` | `team_role_invalid` |
| `reportsToAgentId` must be another member of the same team; no self, no cycle | `team_reports_to_invalid` · `team_cycle` |
| A team with members cannot be deactivated | `org_unit_has_members` |
| A deactivated account cannot be placed in a team | `account_inactive` |

`GET /api/v1/core/teams/roles` is the catalogue for the picker — never hard-code the four codes.
`GET /api/v1/core/teams?unitId=` lists an office's teams with its calendar and head-count, and
`GET /api/v1/core/teams/{teamId}/members` returns the roster, managers and leads first.

## The v1 tree routes — implemented

| Method | Path | Permission | Purpose |
|---|---|---|---|
| GET | `/api/v1/core/org-units` | `org.read` | `level`, `parentId`, `departmentId`, `search`, `includeInactive`, `paginate=false` for a picker |
| GET | `/api/v1/core/org-units/lookup` | `org.read` | `{ id, code, name, level, path }` rows, active only, capped at 500 |
| GET | `/api/v1/core/org-units/{unitId}` | `org.read` | one node, with the calendar |
| GET | `/api/v1/core/org-units/{unitId}/audit` | `audit.read` | `{ unit, history[] }` — the "who changed this office" panel |
| POST | `/api/v1/core/org-units` | `org.write` | **InsertUpdate**: `id` absent creates, present updates; answers `{ unit, changes[] }` |
| PUT | `/api/v1/core/org-units/{unitId}` | `org.write` | rename, set the leader, replace the calendar |
| PUT | `/api/v1/core/org-units/{unitId}/parent` | `org.write` | move a branch; every descendant is re-pathed |
| PATCH | `/api/v1/core/org-units/{unitId}/activate` · `/deactivate` | `org.write` | there is no delete route, ever |
| GET | `/api/v1/core/departments` | `org.read` | the business functions |
| GET | `/api/v1/core/units` | `org.read` | offices, optionally `?departmentId=` or `?countryCode=` |

`POST /api/v1/core/org-units` is the master-data grid's save button — one route for create and update:

```http
POST /api/v1/core/org-units
Authorization: Bearer <token>

{
  "id": null,
  "code": "KAM-SA",
  "name": "Key Account Management",
  "parentId": "…OPS-SA",
  "leaderAgentId": null,
  "calendar": null,
  "isActive": true
}
```

`calendar` must be present exactly when the new node is a `Unit`. A `code` is immutable on update — it is
baked into every descendant's path — so a recode answers `409 org_unit_code_exists`; move the node instead.

Every organisation write lands on the platform audit trail — `org-unit.created`, `.renamed`, `.moved`,
`.leader-changed`, `.calendar-changed`, `.activated`, `.deactivated`, plus `user.teams-changed` when the team
set is replaced. The screen's "history" panel and `GET /api/v1/core/org-units/{unitId}/audit` read the same
rows; the full action table is in [Audit trail](#audit-trail).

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

The trail is append-only: no route edits or deletes a row, and the newest entry is first. These are **all
17** actions identity and organisation writes can emit — there is no other vocabulary, so a `switch` on this
list is complete:

| Action | `entityType` | Written when | The summary carries |
|---|---|---|---|
| `user.registered` | `user` | a staff member is created (v1 `POST /users` or the v0 upsert) | the code and the role set |
| `user.updated` | `user` | name, email or branch edited | the new values |
| `user.roles-changed` | `user` | `PUT /users/{id}/roles` | the old set → the new set |
| `user.org-unit-changed` | `user` | the **seat** is set or cleared | the unit id |
| `user.teams-changed` | `user` | `PUT /users/{id}/teams` replaces the **membership** set | the teams added and removed |
| `user.password-changed` | `user` | password set at create, reset, or the bootstrap seed | the code, never the password |
| `user.activated` · `user.deactivated` | `user` | `PATCH /users/{id}/activate` · `/deactivate` | the code |
| `role.created` · `role.updated` | `role` | `PUT /roles/{code}` | the role and its new bundle |
| `org-unit.created` · `org-unit.renamed` · `org-unit.moved` | `org-unit` | the tree changes shape | the unit; a move adds the re-pathed descendant count |
| `org-unit.leader-changed` | `org-unit` | a node gets or loses a leader | the unit and the person |
| `org-unit.calendar-changed` | `org-unit` | an office's country, working week, working day or GMT offset is set, replaced or cleared | the unit |
| `org-unit.activated` · `org-unit.deactivated` | `org-unit` | the lifecycle moves | the unit |

`GET /api/v1/core/audit` and `GET /api/v1/core/org-units/{unitId}/audit` return these rows; there is no
separate organisation trail, which is why the office screen's history panel and the platform audit page
never disagree.

Planned, not written yet (they need the auth audit channel, which does not exist):

| Action | `entityType` | Blocked on |
|---|---|---|
| `user.created` (as distinct from `user.registered`) | `user` | a naming decision; today the create row is `user.registered` |
| `pro.created`, `pro.activated`, `pro.deactivated` | `pro` | the `Pros` table |
| `login.success`, `login.failure` | `auth` | a sign-in audit writer — the sign-in path writes none today, deliberately, so a failed password cannot flood the trail |
| `logout` | `auth` | sessions + denylist |
| `otp.requested`, `otp.verified`, `otp.failed` | `auth` | the same auth channel; the code itself must never be written |

`GET /api/v1/core/audit` is read-only and paged in the v1 shape; the entry shape is the v0
`AuditEntryResponse`:

```json
{
  "success": true,
  "message": "OK",
  "data": {
    "items": [
      {
        "id": "c4d3e2f1-0a9b-4c8d-9e7f-6a5b4c3d2e1f",
        "occurredAt": "2026-12-01T11:26:02+00:00",
        "actorId": "492be42f-9f2f-4cc5-bbc9-616cbcd3716c",
        "actorName": "OptimaFY Administrator",
        "action": "user.activated",
        "entityType": "user",
        "entityId": "793576f2-51a4-424e-a23f-6d7b334a35ac",
        "summary": "EMP-9001 reactivated."
      }
    ],
    "pagination": { "pageNumber": 1, "pageSize": 25, "totalRecords": 42, "totalPages": 2 }
  }
}
```

`actorRole`, `reason` and `ipAddress` are **not** on the row yet: the audit entry records who (`actorId`,
`actorName`) and what, and the reason a caller typed is not accepted by any route.

`login.failure` will be the loudest row in the table once it exists — one per bad password — so decide the
retention policy with it: keep authentication rows 90 days and identity rows forever, or the trail becomes
unusable by March.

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
| 400 | `validation_failed` | A field failed: `validationErrors[]` names it (`employeeCode`, `email`, `roleCodes`, `gender`, `userType`, `identifier`, `password`, `newPassword`, `orgUnitId`, …) |
| 401 | `invalid_credentials` | Wrong identifier **or** wrong password — one message for both, and the unknown-identifier path still runs a hash against a decoy, so the timing matches too |
| 403 | `account_inactive` | A deactivated principal. `IsActive` is decided **before** the password, so a disabled employee learns nothing about their password. `refresh` answers it too when the account is deactivated while signed in — the guard re-reads the account, so a session cannot outlive the person's access |
| 403 | `account_locked` | `FailedAttempts ≥ MaxFailedAttempts`; the message carries `LockedUntil`. Also decided before the hash |
| 403 | `dev_otp_not_enabled` | `isDev: 1` on a host whose `AllowDevOtpResponse` is off — named so an operator can find the setting |
| 501 | `not_implemented` | `userType: Pro` / `Applicant` on `login`. **Checked before the `isDev` gate**, so a flow that does not exist is never reported as a setting that is off — and a `Pro` refresh answers 501 too, because a session exists for a principal who cannot sign in |
| 400 | `otp_invalid`, `otp_expired`, `otp_already_used` | `verify-otp`: unknown challenge id **or** wrong code (one answer for both), past `OtpExpirySeconds`, already redeemed |
| 429 | `otp_attempts_exceeded` | `verify-otp` after `OtpMaxAttempts` wrong codes — a throttle, so the challenge is burned |
| 401 | `token_revoked` | The bearer's `jti` is in `CoreTokenDenylist` (written by `logout`) — answered by the shared JWT validation, so every engine honours it. A token whose session was revoked by a reset, deactivation or replay fails on **refresh** instead — see [roadmap 11](../10-Roadmap-and-Known-Gaps#11-revocation-reaches-the-refresh-chain-but-not-the-token-in-flight) |
| 401 | `refresh_token_invalid` | `refresh`: unknown, empty, expired, already-spent or revoked refresh token. One answer for all of them, so the route cannot be probed; a *spent* token additionally revokes every live session of that subject. `logout` never answers it — an unrecognised token is simply ignored, because the caller is already authenticated |
| 404 | `user_not_found` | Unknown user id |
| 404 | `not_found`, `role_not_found`, `org_unit_not_found` | An unknown agent id, role code or org unit (role editing is an upsert, so it does not raise `role_not_found`) |
| 409 | `conflict` | Duplicate email on the v0 upsert, or deactivating/activating twice |
| 409 | `duplicate_employee_code`, `duplicate_email` | A v1 create that would collide — the reason `POST /api/v1/core/users` is create-only |
| 409 | `cannot_deactivate_self`, `last_super_admin` | The deactivation would leave nobody able to administer |
| 409 | `user_leads_org_unit` | Deactivation blocked: the user leads a unit |
| 409 | `role_immutable` | Editing `admin` / `internal` — their grants are code, not data |
| 409 | `org_unit_code_exists`, `org_unit_cycle`, `org_unit_has_children`, `org_unit_has_members`, `org_unit_inactive`, `org_unit_leader_not_member`, `org_unit_root_exists` | The hierarchy rules (H1–H16) refusing the change |
| 400 | `org_unit_level_invalid`, `org_unit_not_seat` | A node at the wrong depth for the parent, or a staff member seated on the root/a department |
| 400 | `org_unit_calendar_required`, `org_unit_calendar_not_allowed`, `org_unit_calendar_invalid` | The office calendar is missing, sent at a level that cannot own one, or unreadable |
| 400 | `team_membership_required`, `team_role_invalid`, `team_reports_to_invalid`, `team_not_in_agent_unit` | The team set is empty, a hierarchy role is unknown, the reporting line is not a teammate, or the team sits in another office |
| 409 | `team_cycle` | The reporting line would loop |
| 403 | *(no body)* | The token lacks the permission, or it is an applicant token |

### Codes only the target contract introduces — Planned

| HTTP | Code | When |
|---|---|---|
| 409 | `duplicate_pro_code` | Uniqueness on the PRO create route, once `/api/v1/core/pros` exists |
| 400 | `invalid_role` | The picker sent a role code that is unknown or inactive (today an unknown role answers `validation_failed` on `roleCodes`) |
| 400 | `password_too_short`, `password_needs_digit`, `password_needs_special`, `password_reused` | One entry per unmet policy rule. Today the policy is a single length rule and answers `validation_failed` on `newPassword` |
| 429 | `otp_resend_too_soon`, `sign_in_rate_limited` | Throttles beyond the per-challenge attempt cap — the challenge burns, but the *route* is not rate-limited yet |

## React notes

### Gating and the token

- **One screen, three permissions.** The user admin page is driven by `users.read` (open it), `users.write`
  (the register form) and `users.deactivate` (the deactivate button). Read the claim, not `roles` — a
  `team_leader` has `users.write` but not `users.deactivate`.
- **The org module adds two more.** `org.calendar` gates the calendar form and `teams.write` gates the team
  panel; a `team_leader` holds both, a `validation_agent` holds neither.
- **After a role edit**, show a banner: "Permissions change at the next sign-in" — that is the honest
  behaviour of a claim-based check.
- **Two decoders, not one.** v0 commands answer `{ success, status, value }`; v1 answers
  `{ success, message, data }`. Keep `command()` for v0 and write `v1Command()` beside it — teaching one
  function to sniff the shape produces silent `undefined` on whichever surface it guessed wrong.
- **OTP is one route and two screens.** `POST /api/v1/core/auth/login` answers either a token or a
  challenge. Branch on `data.otpRequired`; never on the role or on a separate "is this a PRO" toggle.

### Roster

- **Register doubles as edit on v0.** The same form posts to `POST /api/core/users`; there is no
  `PUT /api/core/users/{id}`. Keep `employeeCode` read-only when editing.
- **Register is not edit on v1.** `POST /api/v1/core/users` answers 409 on a duplicate code, so an edit form
  must never post to it. Until `PUT /api/v1/core/users/{userId}` lands, editing stays on the v0 upsert.
- **Deactivate is not delete.** Show `openCaseload` in the confirm dialog, and render the
  `user_leads_org_unit` 409 as an instruction ("hand the unit over first", with a link to the org screen),
  not as a red toast.
- **Set a password through the API, not SQL.** `PUT /api/core/users/{id}/password` (`users.write`) gives an
  existing staff member a credential. Only the hash is stored, so a forgotten password is reset, never
  recovered.
- **Roles picker:** from `GET /api/core/roles`, filtering out `integration` and `internal` (the server
  rejects them anyway) so the user does not hit a 400. Hierarchy roles (`manager`, `team_lead`, …) are a
  different picker, fed by `GET /api/v1/core/teams/roles`.

### The tree, the calendar and teams

- **Load lazily.** Roots with `?level=Organization`, children with `?parentId=…`. Use `path` for breadcrumbs
  and to decide whether a node is inside the selected subtree; never walk `parentId` chains in the browser.
- **One form per level.** The create dialog asks for code + name + parent at every level, and adds the
  calendar block **only** when the parent is a `Department` (that is, the new node is a `Unit`). Sending a
  calendar anywhere else is a 400, not a shrug.
- **Render the local window, store nothing.** The calendar form shows `workdayStart`/`workdayEnd`; the UTC
  pair is read-only output. Never recompute the offset in the browser — a `+10:00` office wraps past
  midnight and the arithmetic will not.
- **Membership is replace-all.** `PUT /users/{id}/teams` sends the whole set; diff the response, do not
  PATCH one team at a time. Warn before dropping the last membership — the server answers
  `team_membership_required`.
- **Deactivate, never delete.** No route removes a node or a person. `org_unit_has_members` means "move
  them first", and it counts seats **and** team memberships.

### Session

- **No refresh token in this release.** Keep the access token in memory and the identifier in
  `sessionStorage`; on a 401 with a well-formed token, re-issue rather than retry.
- **`Pro` sign-in is not built; `Applicant` sign-in has its own routes.** `POST /api/v1/core/auth/login`
  still answers `501 not_implemented` for `userType: "Pro"` (and `Applicant`), because applicants sign in
  through their own two-step flow under `/api/v1/core/applicant` — see
  [the applicant path — shipped](#the-applicant-path--shipped).
- **The legacy staff token is closed by default.** `POST /api/auth/agent-token` answers 403 unless the host
  turns `OptimumCore:Auth:AllowLegacyEmployeeCodeTokens` on. Do not build a screen against it.

## Build order — what has to land before the remaining v1 screens are real

The identity and organisation halves are **done**: credentials, OTP challenges, the staff v1 routes, the
four-level tree with its calendar, teams, and the `v1` gateway route all answer today. What is left is the
external principal and the notification feed:

| # | Work | Why it blocks the next step |
|---|---|---|
| 1 | `userType` claim (`OptimaFyClaims.UserType`) on `TokenService.Issue`, plus `Roles.Pro`, `CaseActor.Pro` and the `CaseActorRoles.ToActor` branch | a token that omits it is read elsewhere as `System` |
| 2 | `Pros` table, `/api/v1/core/pros` (4 routes), `pros.read` / `pros.write` in `Permissions.All` and the seed | the external register has no backing row yet — that is why the paths answer **501**, not 404 |
| 3 | ~~`CoreUserSessions` + `CoreTokenDenylist`, `Auth:Otp:*` and `Jwt:AccessTokenMinutes` in `appsettings.json`~~ | **closed:** sessions, rotation, the denylist and the 60/480 pair ship — see [roadmap 11](../10-Roadmap-and-Known-Gaps#11-revocation-reaches-the-refresh-chain-but-not-the-token-in-flight); the `Auth:Otp:*` settings are already in `appsettings.json` |
| 4 | delivery wiring — `notification.requested` enqueued by OptimumCore (smaller) or a `fy.identity.events` subscriber — plus the `user.welcome`, `pro.welcome`, `auth.otp`, `user.deactivated` templates | nothing on that feed has a consumer or a producer worth the name today |
| 5 | SPA: `v1Command()`, the OTP screen, the first-login screen, the PRO register | the visible half |

Every step is additive: `/api/auth/*`, `/api/agents/*` and `/api/core/*` keep answering exactly as they do
today (the one intended change is that the legacy staff-token route is now closed by default), and one more
gateway route is an extra entry, not a rewrite.

## What is still open

| # | Question | Why this page does not decide it |
|---|---|---|
| 1 | ~~60-minute access token + 480-minute refresh, instead of a single 480-minute token?~~ | **decided:** the 60/480 pair ships. What is left is a client choice — rotate proactively before `exp`, or react to the first 401 by calling `refresh` |
| 2 | Does `PUT /api/v1/core/users/{userId}/roles` ship in the same slice as create? | it decides whether the v1 screen can edit a multi-role user at all |
| 3 | Does `team_leader` receive `pros.read` / `pros.write` in the same migration as `admin`? | a product decision, not an engineering one |
| 4 | Is an OTP message body masked or dropped after dispatch? | `NotificationResponse.body` keeps the **rendered** text, so a stored OTP stays readable in the message history |
| 5 | Does the office calendar become an input to the SLA maths? | `ChainAsync` still measures on the platform calendar; wiring a per-office week into it changes every client's TAT and needs a commercial decision |
| 6 | Does deactivating an office cascade to its teams, or block? | today it blocks (`org_unit_has_children`); a cascade would be silent data loss for the members |
| 7 | Does `POST /api/auth/applicant-token` survive v1? | see below — it is the one genuinely breaking change in this chapter |

### The applicant path — shipped

`POST /api/auth/applicant-token` used to mint a token from an `externalId` and an email with **no credential
of any kind**. It is now off by default (`OptimumCore:Auth:AllowApplicantExternalIdTokens: false`), and
applicants have their own thirteen routes under `/api/v1/core/applicant`:

| Step | Route |
|---|---|
| 1 | `POST /api/v1/core/applicant/register` — sign-up against a published client (email + identity document unique **per client**) |
| 2 | `POST /api/v1/core/applicant/sign-in { customerId, email, password }` — a challenge, never a token |
| 3 | `POST /api/v1/core/applicant/verify-otp { challengeId, otp }` — the token, the refresh pair and the dashboard |
| 4 | `POST /api/v1/core/applicant/password/change/request` → `POST /api/v1/core/applicant/password/change/confirm` — the first-login/forced-change path, and the same pair for `password/forgot` |
| 5 | `GET /api/v1/core/applicant/profile`, `PUT /profile`, `POST /identity-documents`, `GET /dashboard` — the signed-in surface |

The credential identifier is composite — `{CLIENTCODE}:{email}` — so one mailbox may be an applicant of two
clients, never twice of one. The flow, the profile lock and the MRZ scan are described in
[API reference](../04-API-Reference#v1-applicant-self-service--apiv1coreapplicant),
[Security model](../07-Security-Model#applicant-sign-in) and the SPA recipe in
[04 · Login and Dashboards](04-Login-and-Dashboards#recipe-7--applicant-sign-up-sign-in-and-the-dashboard).
All **31** applicant endpoints (these thirteen plus packages, documents, drafts, LOA, submit and follow-up)
are documented request-by-request in [14 · Applicant Website](14-Applicant-Website).

