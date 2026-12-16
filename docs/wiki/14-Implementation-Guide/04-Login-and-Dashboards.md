# 04 · Login & Dashboards — the first screen of every role

> **Engines:** `OptimaFY.OptimumCore` (sign-in), `OptimaFY.CaseEngine`, `OptimaFY.InsuffEngine`,
> `OptimaFY.CaseSlaEngine`, `OptimaFY.NotificationEngine` (the four reads every dashboard composes)
> **Gateway prefixes:** `/api/v1/core/auth`, `/api/auth`, `/api/cases`, `/api/insufficiencies`, `/api/sla`, `/api/notifications`
>
> There is **no dashboard endpoint**. No route called `/dashboard`, `/api/dashboard/*` or `/api/stats/*`
> exists in any host — YARP answers **404** for them. A dashboard is a **recipe**: an ordered list of the
> read endpoints below, called with the signed-in user's token. This chapter is those recipes, per role.

## Sign in

```http
POST /api/v1/core/auth/login
Content-Type: application/json

{ "userType": "Internal", "identifier": "EMP-3001", "password": "Str0ng!Passphrase" }
```

Response (chapter [01](01-User-Management) has the full contract, failure codes and lifetime):

```json
{
  "success": true,
  "message": "Authentication successful.",
  "data": {
    "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...",
    "tokenType": "Bearer",
    "expiresAt": "2026-11-30T18:15:00+00:00",
    "user": {
      "userId": "7f2c1d4e-5a6b-4c8d-9e0f-1a2b3c4d5e6f",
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

The screen is **three inputs**: user type, identifier (the employee code for staff) and password. Nothing
else mints a token. `POST /api/auth/agent-token` is the old code-only route and answers **403** unless the
host turns `OptimumCore:Auth:AllowLegacyEmployeeCodeTokens` back on — do not ship a form against it.

Applicants sign in through their own two-step flow under `/api/v1/core/applicant` (see
[Recipe 7](#recipe-7--applicant-sign-up-sign-in-and-the-dashboard)) and receive `roles: ["applicant"]` with no
permissions; the legacy `POST /api/auth/applicant-token` is off by default. `Pro`/`Applicant` through the
shared password route answer **501 `not_implemented`** — that answer comes back before the `isDev` gate, so a
caller is told the flow is missing rather than that a host setting is off.

### The second step (optional in this build)

`POST /api/v1/core/auth/verify-otp` is live: send `{ "challengeId", "otp" }` and it answers with the same
`data` shape as the password step. The challenge exists only on a host that lets the sign-in echo it:

```http
POST /api/v1/core/auth/login
{ "userType": "Internal", "identifier": "EMP-3001", "password": "Str0ng!Passphrase", "isDev": 1 }
```

```json
"data": {
  "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...",
  "otp": { "challengeId": "otp_dfcbed61", "code": "659057", "expiresAt": "2026-12-01T09:05:00+00:00", "expiresInSeconds": 300 }
}
```

Build the SPA as two screens — identifier/password, then the code — because that is the eventual shape.
Two warnings for the wiring: `data.otp` is **absent** (not `null`) unless the caller sent `isDev: 1` *and*
the host sets `OptimumCore:Auth:AllowDevOtpResponse` (off by default, 403 `dev_otp_not_enabled` otherwise);
and the password step already returned a usable token, so skipping the second screen still signs a user in.
The code is a real single-use challenge — hashed, 300 s, five attempts — but it is not yet a gate
([Security](../07-Security-Model#the-isdev-echo--and-what-it-is-not),
[Roadmap](../10-Roadmap-and-Known-Gaps#12-the-second-factor-is-issued-but-not-required-and-nothing-delivers-it)).

### What the token tells the SPA

| Claim | Use it for |
|---|---|
| `role` (one claim per role) | which *screens* render at all: `admin`, `team_leader`, `imt_agent`, `validation_agent`, `applicant` |
| `permission` (one claim per grant) | which *buttons* render inside a screen: `users.read`, `users.write`, `users.deactivate`, `roles.read`, `roles.write`, `org.read`, `org.write`, `org.calendar`, `teams.read`, `teams.write`, `audit.read` |
| `sub`, `name` | display name; `sub` is the employee id you pass as `ownerAgentId` when a user says "my cases" |
| `exp` / `expiresAt` | proactive re-issue before the 60-minute lifetime ends, or rotate through `POST /api/v1/core/auth/refresh` with the stored refresh token |

Decode once at sign-in into a client-side session object; do not re-read claims per request.

## Which landing screen

| Role | Landing screen | First call |
|---|---|---|
| `validation_agent` | My desk (assigned, open) | `GET /api/cases?ownerAgentId={sub}&open=true` |
| `imt_agent` | Verification queue (insufficiencies awaiting action) | `GET /api/insufficiencies?open=true&sort=dueDate&order=asc` |
| `team_leader` | Team board (caseload per agent + unassigned work) | `GET /api/core/users?role=validation_agent` then `GET /api/insufficiencies?unassigned=true` |
| `admin` | Operations overview (audit + catalogue + org) | `GET /api/core/audit?pageSize=25` |
| `applicant` | My application (by reference, from the notification link) | `GET /api/cases/by-reference/{reference}` |

A user with several roles gets the union; `admin` sees everything but should land on the operations
overview, not on a desk.

## Recipe 1 — validation agent: "My desk"

```http
GET /api/cases?ownerAgentId=0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21&open=true&page=1&pageSize=25
Authorization: Bearer eyJ...
```

Bare `PagedResponse` (no envelope), newest activity first:

```json
{
  "items": [
    {
      "id": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
      "referenceNumber": "PSV-2026-000148",
      "applicantName": "Noor Al-Harbi",
      "stage": "Pending",
      "status": "FollowUp1Issued",
      "portalStatus": "PendingActionRequired",
      "ownerAgentId": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21",
      "submittedAt": "2026-11-24T06:41:12+00:00",
      "lastTransitionAt": "2026-11-30T08:02:55+00:00"
    }
  ],
  "page": 1,
  "pageSize": 25,
  "totalCount": 1,
  "totalPages": 1,
  "hasNext": false
}
```

Then, for the row the agent opens, `GET /api/cases/{caseId}` (full `CaseResponse`), then
`GET /api/sla/{caseId}` for the rings and `GET /api/notifications/case/{caseId}` for the message history.
Those three are the only calls the detail pane needs — the check panel comes from `case.checks` or
`GET /api/checks/case/{caseId}` (deprecated alias `/api/spokes/case/{caseId}`).

## Recipe 2 — the badge counts: insufficiencies in one call

`GET /api/insufficiencies/` is the only read that returns server-side **aggregates**, so build the desk
badges from it rather than counting rows client-side.

```http
GET /api/insufficiencies?open=true&page=1&pageSize=20
Authorization: Bearer eyJ...
```

```json
{
  "items": [],
  "page": 1, "pageSize": 20, "totalCount": 0, "totalPages": 0,
  "hasMore": false, "unpaged": false, "truncated": false,
  "totals": {
    "total": 14, "open": 9, "expired": 2, "unassigned": 3, "marked": 4,
    "byBand": { "Green": 5, "Amber": 2, "Red": 1, "Purple": 1, "Black": 0 },
    "byStatus": {
      "Identified": 0, "RaisedToApplicant": 2, "FollowUp1Issued": 3, "FollowUp2Issued": 1,
      "ResponseReceived": 1, "Resolved": 1, "Returned": 0, "FulfilmentUnsuccessful": 0,
      "HandedToQa": 1
    }
  }
}
```

`totals` is zero-filled and always describes the **evaluated set**, not the current page, so it is safe to
use as a badge source. Two flags matter:

- `truncated: true` — the table holds more rows than `Insufficiency:MaxWorklistRows` (default 1000); the
  totals then describe the evaluated slice, so label the tile "… of the latest 1000".
- `unpaged: true` — the call asked for everything (`pageSize=0` or `all=true`).

Filters that compose with the recipes: `caseId`, `customerId`, `referenceNumber`, `status` (repeatable),
`band`, `type`, `mark`, `channel`, `assignedTo`, `unassigned`, `open`, `raisedFrom`, `raisedTo`, `dueFrom`,
`dueTo`, `sort`, `order`, `page`, `pageSize`, `all`. An unknown enum value is a **400** with field
`status` / `band` / … naming the parameter.

## Recipe 3 — the SLA ring for a case

```http
GET /api/sla/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d
Authorization: Bearer eyJ...
```

Bare array (no envelope), one entry per clock the case started:

```json
[
  {
    "id": "9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d",
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "kind": "Validation",
    "band": "Green",
    "state": "Running",
    "elapsed": 21.5,
    "startedAt": "2026-11-29T06:41:13+00:00",
    "pausedAt": null,
    "expiredAt": null,
    "closedAt": null
  },
  {
    "id": "3c2d1e0f-9a8b-4c6d-8e4f-5a6b7c8d9e0f",
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "kind": "Insufficiency",
    "band": "Amber",
    "state": "Paused",
    "elapsed": 6.25,
    "startedAt": "2026-11-24T06:41:13+00:00",
    "pausedAt": "2026-11-30T07:00:00+00:00",
    "expiredAt": null,
    "closedAt": null
  }
]
```

`kind` is `Validation` or `Insufficiency`; `band` is `Green` → `Amber` → `Red` → `Purple` → `Black`;
`state` is `Running`, `Paused`, `Expired`, `Closed`. `elapsed` is **working hours** computed by the server
on the working calendar — never recompute or tick it in the browser, and never derive the band yourself
(chapter [07](07-Timers-and-SLA)).

An empty array means no clock was started for that case yet — render "not started", not an error.

## Recipe 4 — team leader: the team board

```http
GET /api/core/users?role=validation_agent&includeInactive=false&page=1&pageSize=50
Authorization: Bearer eyJ...
```

Bare `PagedResponse<UserResponse>`; `openCaseload` per row is the assignment weight (chapter
[01](01-User-Management) shows the full object). Then:

```http
GET /api/insufficiencies?unassigned=true&open=true&page=1&pageSize=20
```

for the triage column, and `GET /api/cases?stage=Pending&page=1&pageSize=25` for work waiting on an
applicant. Three calls, one board — there is no aggregate endpoint for "cases per agent"; sort the roster
by `openCaseload` instead.

## Recipe 5 — admin: the operations overview

| Tile | Call |
|---|---|
| What changed on the platform | `GET /api/core/audit?page=1&pageSize=25` |
| Role catalogue drift | `GET /api/core/roles/` |
| Organisation tree health | `GET /api/core/org-units?includeInactive=true&pageSize=50` |
| SLA pressure | `GET /api/insufficiencies?open=true&pageSize=20` → `totals.byBand` |
| Onboarding pipeline (`clients.reports.read`) | `GET /api/v1/core/reports/onboarding` → `draft`, `awaitingReview`, `liveWithUnpublishedChanges` |

All of them are permission-gated (`audit.read`, `roles.read`, `org.read`, any staff token for the
insufficiency worklist, `clients.reports.read` for the onboarding tile), so the tiles must be built from the
`permission` claims, not from `roles`. The onboarding counters are described endpoint by endpoint in
[11 · Client Onboarding](11-Client-Onboarding).

## Recipe 6 — applicant: "my application"

An applicant token has its own case list now — `GET /api/applicant/cases` (gateway route `/api/applicant/**`,
CaseEngine, `policy.applicant`), always filtered to the token's `sub`. The list is the same for every caller;
a case can still be opened from the reference number in the notification:

```http
GET /api/applicant/cases
Authorization: Bearer eyJ...            # applicant token
```

```http
GET /api/cases/by-reference/PSV-2026-000148
Authorization: Bearer eyJ...            # applicant token
```

Full `CaseResponse` (chapter [02](02-Client-Module)). Branch the UI on `portalStatus` only:
`ApplicationInProgress`, `PendingActionRequired` (show the action banner and `insufficiencyReason`),
`Closed`. Notification history comes from:

```http
GET /api/notifications/case/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d
Authorization: Bearer eyJ...
```

```json
[
  {
    "id": "b1a2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d",
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "recipientId": "APL-1",
    "recipient": "noor@example.com",
    "channel": "Email",
    "templateKey": "insufficiency-raised",
    "templateId": "4e5f6a7b-8c9d-4e0f-9a1b-2c3d4e5f6a7b",
    "subject": "Action required on PSV-2026-000148",
    "body": "Employment letter is missing the employer stamp.",
    "status": "Sent",
    "attempts": 1,
    "createdAt": "2026-11-26T09:03:41+00:00",
    "sentAt": "2026-11-26T09:03:42+00:00",
    "providerMessageId": "sim-001",
    "lastError": null
  }
]
```

## Recipe 7 — applicant: sign-up, sign-in and the dashboard

The applicant portal has its own routes under `/api/v1/core/applicant` (thirteen for sign-up/session/profile,
plus the portal flow of chapter 13); the sign-up screen and the sign-in screen are the two entry points.
Every call, with its request and response strings, is in
[14 · Applicant Website](14-Applicant-Website).

**Sign-up.** `GET /clients` fills the client picker (only active `Published` clients). `GET
/identity-document-types` fills the document picker (`PASSPORT`, `NATIONAL_ID`, `RESIDENCE_PERMIT`).
`POST /identity-documents/scan` takes the zone text the browser read (`text/plain` base64, or `mrzText`) and
answers the form fields — it refuses an image with `503 mrz_ocr_unavailable` (no OCR engine ships). `POST
/register` creates the account and answers **201**; a `password` is optional, and without one the response
carries `mustChangePassword: true` (the temporary password goes by email, and is echoed only on a host with
`AllowDevOtpResponse` when the form sends `isDev: 1`). `warnings[]` names every difference between the typed
fields and the MRZ — they never block.

**Sign-in is always two steps.** `POST /sign-in { customerId, email, password }` answers a challenge, never a
token; `POST /verify-otp { challengeId, otp }` answers the access token, the refresh pair and the whole
dashboard. On a host that exposes codes, send `isDev: 1` to receive the code in the challenge. A
`mustChangePassword: true` on either step routes the portal straight to the change form
(`POST /password/change/request` with the current password → code → `POST /password/change/confirm`). A
forgotten password is `POST /password/forgot { customerId, email }` → the same confirm route.

**The dashboard.** `data.dashboard` (and `GET /api/v1/core/applicant/dashboard`) is:

```json
{
  "profile": { "id": "…", "customerId": "ACME", "email": "applicant@example.com",
               "fullName": "ANNA MARIA ERIKSSON", "dateOfBirth": "1990-01-01",
               "identityDocumentType": "PASSPORT", "identityDocumentNumber": "X1234567" },
  "hasCaseInProgress": true,
  "casesUnavailable": false,
  "cases": [ { "caseId": "…", "referenceNumber": "PSV-2026-000148", "stage": "InProgress",
               "status": "InProgress", "portalStatus": "ApplicationInProgress",
               "packageCode": "PACK_STANDARD", "submittedAt": "…", "lastTransitionAt": "…",
               "closedAt": null, "isOpen": true } ],
  "documents": [ { "id": "…", "documentType": "PASSPORT", "fileName": "passport.pdf",
                   "contentType": "application/pdf", "sizeBytes": 1024,
                   "sha256": "…", "uploadedAt": "…" } ]
}
```

`casesUnavailable: true` means CaseEngine could not be read: show the profile and an inline "case status
unavailable, retry" notice rather than an empty list. `PUT /profile` is locked while `hasCaseInProgress`
(`409 case_in_progress`) and also answers `503 dependency_unavailable` when CaseEngine is unreachable —
disable the edit form when either applies. `POST /identity-documents` takes base64 PDF/JPEG/PNG up to 5 MB.

## Rules that apply to every recipe

1. **No CORS is configured.** The SPA must be served from the same origin as the gateway (reverse-proxied
   `/api`), or the browser blocks every call. See [Deployment](../11-Deployment).
2. **Send `Authorization: Bearer <jwt>` on every call.** There is no cookie and no server session.
3. **One failure never blanks the screen.** A tile whose call answers 403 (permission missing) renders
   "not available for your role"; a 5xx renders a retry affordance. Do not treat them as sign-out.
4. **401 means re-issue once.** Call the token endpoint again with the stored employee code, retry the
   original request once, then sign out.
5. **Polling, not websockets.** Detail 15–30 s, lists 30–60 s while a screen is focused; pause when the tab
   is hidden.
6. **Clock arithmetic is the server's.** `elapsed`, `band`, `dueAt` and `remainingDays` are computed
   server-side against the working calendar; the browser renders them.
