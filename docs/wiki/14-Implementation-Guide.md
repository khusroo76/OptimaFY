# 14 · Implementation Guide — the front-end API manual

> **Audience:** the developer building the React front-end (IMS applicant portal, agent workspace, IMT
> worklist) against this backend.
>
> **How this section is organised.** One chapter per step of the business flow, in the order the work
> happens. Every endpoint in a chapter carries its **request** (`http` fence: method, path, headers, body)
> and its **response** (`json` fence: the real envelope), followed by the failure strings it can return and
> the UI notes that matter for it.
>
> **Source of truth.** Each host publishes OpenAPI at `/swagger` (and `/swagger/v1/swagger.json`). When
> this guide and Swagger disagree, Swagger wins — and the page needs fixing, so raise it.

## Start here — four things that answer most questions

| Question | Answer |
|---|---|
| Where do I send requests? | One origin, `http://localhost:5080` locally. Every path below is relative to it. |
| How do I authenticate? | `POST /api/v1/core/auth/login` → `data.accessToken`; send `Authorization: Bearer <token>` on everything else. |
| What does a response look like? | **Commands** return the envelope (`{ success, status, value }`); **lists** return the page raw (`{ items, page, pageSize, totalCount, totalPages, hasNext }`). |
| How do I gate a button? | On the token's `permission` claims, never on the role. `admin` passes every check. |

Everything else on this page is the shared plumbing: the gateway, the token, the two response shapes, the
error codes and a typed client you can paste. The chapters below are the business flows, one page each.

## The chapters

| # | Business step | Engines | Chapter |
|---|---|---|---|
| 01 | Staff, roles, organisation (departments → offices → teams), office calendar, audit, sign-in | OptimumCore | [User Management](14-Implementation-Guide/01-User-Management) |
| 02 | Client submits; case file opened, assigned, activated | CaseEngine | [Client Module](14-Implementation-Guide/02-Client-Module) |
| 03 | The checks are created and worked | Checks (`SpokeEngine` host), `/api/checks` (alias `/api/spokes`) | [Check Creation](14-Implementation-Guide/03-Check-Creation) |
| 04 | Landing screen per role, composed of read calls | all of the above | [Login & Dashboards](14-Implementation-Guide/04-Login-and-Dashboards) |
| 05 | Validation decisions and the insufficiency worklist | InsuffEngine | [Validation](14-Implementation-Guide/05-Validation) |
| 06 | The applicant correction loop and evidence | InsuffEngine | [Insufficiency & Evidence](14-Implementation-Guide/06-Insufficiency-and-Evidence) |
| 07 | Two stopwatch clocks, configured per client (unit, week, bands, pause stages) | CaseSlaEngine | [Timers & SLA](14-Implementation-Guide/07-Timers-and-SLA) |
| 08 | What the applicant is told (messages and templates) | NotificationEngine | [Templates & Messages](14-Implementation-Guide/08-Templates-and-Messages) |
| 09 | Client master, workflow binding, check adoption, design catalogues | OptimumCore | [Client Management](14-Implementation-Guide/09-Client-Management-Frontend) |
| 10 | Packages, per-currency prices, keywords, and the pinned intake | OptimumCore + CaseEngine | [Packages & Check Intake](14-Implementation-Guide/10-Packages-and-Check-Intake) |
| 11 | The onboarding ladder that releases a client's configuration | OptimumCore | [Client Onboarding](14-Implementation-Guide/11-Client-Onboarding) |
| 12 | The master data every screen borrows from, FX history, and checks a client writes itself | OptimumCore | [Reference & Master Data](14-Implementation-Guide/12-Reference-Data-and-Lookups) |
| 13 | Applicant portal: package discovery, per-check documents + OCR, draft, LOA signature, payment, case view | OptimumCore (+ CaseEngine internal intake) | [Applicant Case Creation](14-Implementation-Guide/13-Applicant-Case-Creation) |
| 14 | The applicant website: every one of the 31 applicant endpoints with its request and response strings, from sign-up to activity log | OptimumCore (`/api/v1/core/applicant`) | [Applicant Website](14-Implementation-Guide/14-Applicant-Website) |
| 15 | The corporate (PRO / business-partner) portal and the IMS corporate screens: registration, review, two-step sign-in, wallet and users | OptimumCore (`/api/v1/core/corporate`, `/api/v1/core/corporates`) | [Corporate & PRO Portal](14-Implementation-Guide/15-Corporate-and-PRO-Portal) |

Almost every screen needs chapter **01** first — it is where sign-in, the permission claim and the org tree
come from. Read chapter **04** when you need the landing screen of one role: it is a recipe of the read calls
the other chapters define, not new endpoints.

**Read the fence labels.** A block marked *implemented* is what the running build answers. A block marked
*Target contract v1 — Planned* is an agreed shape that resolves to **404 today**; it is a commitment, not
documentation of the build. Chapter [01](14-Implementation-Guide/01-User-Management) is where the two kinds
sit side by side, so start there if you are unsure which is which.

## The flow these chapters follow

```
01 users & roles ─┐
                  ├─→ 02 applicant submits → case opened → assign → activate
                  │                                   └─→ 03 checks created & worked (by check code)
                  ├─→ 04 sign-in → dashboard recipe per role
                  ├─→ 05 validate → insufficiency raised (worklist, follow-ups)
                  ├─→ 06 applicant returns → evidence attached → re-validation
                  ├─→ 07 clocks: the case clock + the applicant's clock, stopwatches on the client's TAT
                  ├─→ 08 messages: every stage change notifies, wording from templates
                  ├─→ 09 clients: master, owner, workflow binding, checks → configures 02 and 03
                  ├─→ 10 packages, prices, keywords → the pinned intake that creates 02's case
                  ├─→ 11 onboarding: draft → submitted → approved → published → gates 10
                  └─→ 12 reference data every screen borrows from
                      · 13/14 the applicant website: the flow (13) and all 31 endpoint contracts (14)
```

## One origin: the gateway

| Environment | Base URL | Notes |
|---|---|---|
| Local development | `http://localhost:5080` | `scripts/dev-up.sh` starts all seven hosts |
| UAT (Windows / IIS) | `http://<uat-server>:5080` | One IIS site per host; only the gateway is public — see [Deployment](11-Deployment#windows-server--iis-deployment-uat) |
| Anything shared | `https://<host>` | TLS terminates at the gateway; the engines speak HTTP internally |

Every path below is relative to that base URL, e.g. `POST {base}/api/v1/core/auth/login`. The gateway
forwards to the engine that owns the prefix:

| Path prefix | Engine | Port |
|---|---|---|
| `/api/cases/{**catch-all}` | CaseEngine | 5081 |
| `/api/applicant/{**catch-all}` | CaseEngine | 5081 |
| `/api/checks/{**catch-all}` | SpokeEngine | 5082 |
| `/api/spokes/{**catch-all}` | SpokeEngine (deprecated alias) | 5082 |
| `/api/insufficiencies/{**catch-all}` | InsuffEngine | 5083 |
| `/api/insufficiency-sla-profiles/{**catch-all}` | InsuffEngine | 5083 |
| `/api/sla/{**catch-all}` | CaseSlaEngine | 5084 |
| `/api/notifications/{**catch-all}` | NotificationEngine | 5085 |
| `/api/auth/{**catch-all}` | OptimumCore | 5087 |
| `/api/agents/{**catch-all}` | OptimumCore | 5087 |
| `/api/core/{**catch-all}` | OptimumCore | 5087 |
| `/api/v1/{**catch-all}` | OptimumCore | 5087 |

`GET /gateway/routes` is **anonymous** and returns the live table — the quickest way to confirm a fresh
environment is wired correctly:

```http
GET /gateway/routes
```

```json
{
  "gateway": "OptimaFY",
  "routes": [
    { "name": "auth", "path": "/api/auth/{**catch-all}", "cluster": "optimum-core" },
    { "name": "cases", "path": "/api/cases/{**catch-all}", "cluster": "case-engine" },
    { "name": "core", "path": "/api/core/{**catch-all}", "cluster": "optimum-core" }
  ]
}
```

Two paths are **not** routed, because they belong to the gateway itself: `/health/live`, `/health/ready`
(its probes) and `/swagger`, `/gateway/routes`.

### Reading a gateway error

| Response | Meaning | What the SPA should do |
|---|---|---|
| `502 Bad Gateway` | The engine is down or its app pool is stopped | Back off, show "service unavailable", retry with jitter |
| `504 Gateway Timeout` | The engine accepted the request but did not answer in time | Retry once for a read; never auto-retry a command |
| `404` with an HTML body | The path matched no route | A typo, or a route that does not exist yet |
| `200` with HTML | The request hit IIS, not the gateway | Wrong port/host in `VITE_API_BASE` |
| `401` / `403` with an empty body | An engine rejected the token/claims | Re-issue the token (401) or hide the action (403) |

A `502` from one prefix while the others work is always the owning engine's site, not the gateway: check
`Get-WebAppPoolState -Name OptimaFY-<Engine>` on the server (see
[Deployment](11-Deployment#step-w6--harden-before-handing-uat-to-testers)).

### What the gateway does not do

- **No aggregation.** There is no "case 360" route that fans out; the SPA composes case + spokes + SLA +
  insufficiencies + notifications with parallel requests.
- **No caching, no response rewriting, no rate limiting.** ETags, `Cache-Control` and compression come from
  each engine; throttling belongs in the IIS/proxy layer.
- **No CORS.** Serve the SPA from the gateway origin (see the conventions table below).

Fire the five calls of the case screen together and fail soft — a missing SLA or notification history is
not a reason to blank the page:

```ts
const [caseFile, spokes, insufficiencies, timers, messages] = await Promise.all([
  command<CaseResponse>(`/api/cases/${caseId}`, token),
  list<unknown>(`/api/checks/case/${caseId}`, token).catch(() => []),
  list<unknown>(`/api/insufficiencies/case/${caseId}`, token).catch(() => []),
  list<unknown>(`/api/sla/${caseId}`, token).catch(() => []),
  list<unknown>(`/api/notifications/case/${caseId}`, token).catch(() => []),
])
```

`command()` is defined below; `list()` is a plain fetch + `response.json()` for endpoints that return a bare
array.

### Known gaps at the edge

- **`/api/notification-templates` is not routed.** There is no entry in `ReverseProxy:Routes`, so through the
  gateway that path matches nothing and answers 404 from YARP. Until it is added, the template admin screen
  must reach NotificationEngine on its own host (5085) or stay feature-flagged
  ([08](14-Implementation-Guide/08-Templates-and-Messages)).
- **`/api/v1` is routed in full.** YARP forwards `/api/v1/{**catch-all}` to `optimum-core`, and the host
  maps every path chapter [01](14-Implementation-Guide/01-User-Management) documents: sign-in, the second
  step, the roster, roles, permissions and the audit trail. Two things are still *not* built:
  `Pro`/`Applicant` sign-in answers **501 `not_implemented`**, and `/api/v1/core/pros` does not exist
  (there is no `Pros` table yet).
- **No CORS**, as above: a browser on another origin fails preflight.
- **Swagger is exposed on every host.** Block `/swagger` at the proxy for shared environments.

## Authentication

Staff sign in with a password. The sign-in route is **anonymous** — a caller with no token uses it.

| Who | Call | Body |
|---|---|---|
| Staff (agent, IMT, team leader, admin) | `POST /api/v1/core/auth/login` | `{"userType":"Internal","identifier":"EMP-1001","password":"OptimaFY#2026"}` |
| Second step (dev hosts) | `POST /api/v1/core/auth/verify-otp` | `{"challengeId":"otp_dfcbed61","otp":"659057"}` |
| Applicant (IMS portal) | `POST /api/auth/applicant-token` | `{"externalId":"APL-1","email":"noor@example.com","fullName":"Noor Al-Harbi"}` |

Send `"isDev": 1` on a host whose `OptimumCore:Auth:AllowDevOtpResponse` is on to get the freshly issued
code back in `data.otp`; every other sign-in omits the field entirely and a host with the flag off answers
**403 `dev_otp_not_enabled`**. The code is single use and burns on redemption — and because the password
step already returns a token, the second step is demonstrable but not yet enforced
([Security](07-Security-Model#the-isdev-echo--and-what-it-is-not)).

`POST /api/auth/agent-token` — the employee-code-only route — still exists but answers **403 `forbidden`**
unless the host sets `OptimumCore:Auth:AllowLegacyEmployeeCodeTokens`. An employee code is not a
credential; do not build a screen against it
([01](14-Implementation-Guide/01-User-Management#legacy-staff-route--closed-by-default)).

The staff token sits in the v1 envelope, at `.data`:

```json
{
  "success": true,
  "message": "Authentication successful.",
  "data": {
    "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...",
    "tokenType": "Bearer",
    "expiresAt": "2026-11-30T12:15:00+00:00",
    "user": { "userId": "7f2c1d4e-…", "employeeCode": "EMP-1001", "roleCodes": ["admin"], "permissions": ["users.read", "…"] }
  }
}
```

The applicant token keeps the older envelope, with the token at `.value`.

Send it on every call: `Authorization: Bearer <accessToken>`.

### What the token tells the UI

`MapInboundClaims = false`, so the claim names are the raw short ones:

| Claim | Meaning | Use it for |
|---|---|---|
| `sub` | User id (GUID for staff) | "my" filters, avoiding an extra round trip |
| `name` | Display name | Header, avatar |
| `role` | One claim per role slug: `applicant`, `validation_agent`, `imt_agent`, `team_leader`, `admin` | Menu-level gating |
| `actor` | Derived actor (`ValidationAgent`, `ImtAgent`, …) | Audit-facing labels |
| `permission` | One claim per permission code (see below) | **Button-level gating** |
| `employee_code`, `branch` | Staff attributes | Profile chips |

Permission codes — the eleven this chapter gates on (the catalogue holds 31 in total; `GET
/api/v1/core/permissions` returns all of them with descriptions):

`users.read` · `users.write` · `users.deactivate` · `roles.read` · `roles.write` · `org.read` ·
`org.write` · `org.calendar` · `teams.read` · `teams.write` · `audit.read`

`org.calendar` and `teams.read`/`teams.write` are the organisation module's own grants: keeping an office's
working week current is a different job from moving the tree, and seating people in teams is a different job
from editing their account.

`admin` passes every permission check, so a UI that hides buttons on permissions keeps working for
administrators without a special case.

> **Grants are data.** Widening a role bundle in `/api/core/roles/{code}` changes the **next token**, not
> the next request. After an administrator edits a role, ask the affected user to sign in again (or mint
> a fresh token) — a stale token keeps the old claims until it expires.

There is **no refresh token** in this release. `expiresAt` is authoritative: re-request a token with the
same employee code / external id before it lapses, and keep the employee code in memory or
`sessionStorage` while the tab lives. A `401` with a well-formed token means it expired.

## Two response shapes — this trips everybody once

**1. The envelope** — every command endpoint and every single-entity read:

```json
{ "success": true, "status": { "code": 200, "description": "OK" }, "value": { } }
```

A failure has the same shape with `success: false`, no `value`, and a `validationErrors` array:

```json
{
  "success": false,
  "status": { "code": 409, "description": "insufficiency_already_open: The case already has an open insufficiency." },
  "validationErrors": [{ "field": "reason", "message": "Reason is required." }]
}
```

**2. The list shape** — list endpoints return the page **raw**, with no envelope:

```json
{ "items": [], "page": 1, "pageSize": 25, "totalCount": 0, "totalPages": 0, "hasNext": false }
```

So `response.value` is right for a command and `response.items` is right for a list. `status.description`
is `"<machine_code>: <human message>"`: branch on the part before the colon, never on the prose.

### Conventions your types can rely on

| Thing | Rule |
|---|---|
| Property casing | camelCase, always |
| Enums | **strings**, the C# member name (`InProgress`, `PendingActionRequired`, `not_an_enum`) — never numbers |
| Timestamps | ISO 8601 with offset, e.g. `2026-11-30T09:15:00+00:00`; every `DateTimeOffset` is absolute |
| Dates | `yyyy-MM-dd` for `DateOnly` query parameters (`raisedFrom`, `dueFrom`, …) |
| Nulls | omitted, not `null` (`DefaultIgnoreCondition = WhenWritingNull`) — type optional fields as `foo?: T` |
| Ids | GUID strings, lowercase with dashes |
| Paging | `page` starts at 1; `pageSize` defaults to 25, clamped to 200 |
| Correlation | echo `X-Correlation-Id` back on the response; send your own and support will find the request in the logs |
| CORS | **none configured** — the SPA must be served from the same origin as the gateway (or the gateway must proxy it). Until CORS is added, a browser on another origin will fail preflight |

### Error codes you will actually handle

| HTTP | `status.description` prefix | UI behaviour |
|---|---|---|
| 400 | `validation_failed`, `reason_required`, `back_dating_not_allowed`, `insufficiency_not_due`, `org_unit_level_invalid`, `org_unit_calendar_*`, `org_unit_not_seat`, `team_*` | Show field errors from `validationErrors`; keep the form open |
| 401 | *(empty body from the auth middleware)* | Token missing/expired: re-issue, retry once, else send to sign-in |
| 403 | *(empty body)* | Authenticated but not allowed: hide the action, do not retry |
| 404 | `not_found`, `user_not_found`, `insufficiency_not_found`, `spoke_*` | Row vanished or wrong id: refresh the list |
| 409 | `conflict`, `owner_unchanged`, `insufficiency_already_open`, `attempt_out_of_sequence`, `role_immutable`, `org_unit_cycle`, `org_unit_has_members`, `team_cycle`, … | Someone else moved it first, or the action does not apply any more: reload and explain |
| 422 | `document_too_large`, `document_type_not_allowed`, `checks_not_terminal`, … | The request is well formed but not allowed in this state |
| 503 | `no_agent_available`, `dependency_unavailable` | Downstream down / loud failure: back off and show "try again" |

`401` and `403` come from the authentication middleware, so they carry **no envelope** — check
`response.ok` and the status before parsing. Every 4xx/5xx that originates in a handler does carry the
envelope, and 500s are turned into a ProblemDetails body by `ApiExceptionMiddleware`.


## A typed client in ten minutes

### 1. The four types every page needs

```ts
export interface StatusDto { code: number; description: string }
export interface ValidationErrorDto { field: string; message: string }

export interface ApiEnvelope<T> {
  success: boolean
  status: StatusDto
  validationErrors?: ValidationErrorDto[]
  value?: T
}

export interface Paged<T> {
  items: T[]
  page: number
  pageSize: number
  totalCount: number
  totalPages: number
  hasNext: boolean
}
```

The insufficiency worklist is a list **with** dashboard counts, so it extends `Paged<T>` instead of
using it directly (`items`, `page`, `pageSize`, `totalCount`, `totalPages`, `hasMore`, `unpaged`,
`truncated`, `totals`).

### 2. One fetch wrapper, two unwrappers

```ts
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    message: string,
    readonly validationErrors: ValidationErrorDto[] = [],
  ) {
    super(message)
  }
}

const baseUrl = import.meta.env.VITE_API_BASE ?? 'http://localhost:5080'

async function request(path: string, token?: string, init: RequestInit = {}): Promise<Response> {
  const headers = new Headers(init.headers)
  if (token) headers.set('Authorization', `Bearer ${token}`)
  if (init.body && !(init.body instanceof FormData)) headers.set('Content-Type', 'application/json')
  headers.set('X-Correlation-Id', crypto.randomUUID())

  const response = await fetch(`${baseUrl}${path}`, { ...init, headers })

  // 401/403 come from the auth middleware and carry no body.
  if (response.status === 401 || response.status === 403) {
    throw new ApiError(response.status, response.status === 401 ? 'unauthorized' : 'forbidden', 'Not allowed')
  }

  return response
}

/** Command endpoints and single-entity reads. */
export async function command<T>(path: string, token?: string, init: RequestInit = {}): Promise<T> {
  const response = await request(path, token, init)
  const body = (await response.json()) as ApiEnvelope<T>

  if (!response.ok || !body.success) {
    const [code, ...rest] = (body.status?.description ?? 'unexpected_error:').split(':')
    throw new ApiError(response.status, code.trim(), rest.join(':').trim(), body.validationErrors ?? [])
  }

  return body.value as T
}

/** List endpoints: the page is the body, there is no envelope. */
export async function page<T>(path: string, token?: string): Promise<Paged<T>> {
  const response = await request(path, token)
  if (!response.ok) {
    const body = (await response.json().catch(() => null)) as ApiEnvelope<null> | null
    throw new ApiError(response.status, body?.status?.description ?? 'unexpected_error', 'Request failed')
  }

  return (await response.json()) as Paged<T>
}
```


### 3. Gate buttons on the permission claim

```ts
import { jwtDecode } from 'jwt-decode'

interface OptimaFyClaims {
  sub: string
  name: string
  role: string | string[]
  permission?: string | string[]
  employee_code?: string
  branch?: string
}

export function claimsOf(token: string) {
  const claims = jwtDecode<OptimaFyClaims>(token)
  const asArray = (value?: string | string[]) =>
    value === undefined ? [] : Array.isArray(value) ? value : [value]

  return { ...claims, roles: asArray(claims.role), permissions: asArray(claims.permission) }
}
```

A JWT carries `permission` as a single string when only one permission is granted, so normalise it before
using `includes`. `admin` passes every permission-gated endpoint — treat
`roles.includes('admin')` as "all permissions" when deciding what to render. The claim decides what is
worth rendering; the server re-checks every request, so hiding a button is UX, not security.

### 4. Lists: keep the state in the URL

Filters, sort and paging belong in the query string: the server owns them, and `totalCount` counts the
**filtered** set. Filtering a page in the browser shows wrong totals and hides rows that exist.

```ts
const params = new URLSearchParams({ page: '1', pageSize: '25', open: 'true', sort: 'dueDate', order: 'asc' })
```

### 5. Uploads

Evidence is `multipart/form-data`. Never set `Content-Type` by hand — the browser must add the boundary.

```ts
const form = new FormData()
form.append('attemptNumber', '2')
form.append('outcome', 'Answered')
form.append('notes', 'Applicant promised to send the missing certificate')
form.append('evidence', file)          // 0..n files; limits are on the engine page

await command(`/api/insufficiencies/${id}/call-attempts`, token, { method: 'POST', body: form })
```

### 6. What to poll (and what not to)

| Screen | Endpoint | Interval |
|---|---|---|
| IMT worklist | `GET /api/insufficiencies?…` | 30–60 s, or on user action only |
| Live clock strip | `GET /api/insufficiencies/clocks` | 60 s |
| Case detail | `GET /api/cases/{caseId}` | 15–30 s while `InProgress` or `Pending` |
| SLA timers | `GET /api/sla/{caseId}` | 60 s |
| Case notifications | `GET /api/notifications/case/{caseId}` | on demand |

Clocks are computed from the **server's** working-day calendar (holidays included), so never compute
"days remaining" in the browser: render `remainingWorkingDays`, `percentUsed` and `band` exactly as they
arrive, and use `windowEndsAt` only for absolute dates.

## When the guide is not enough

| I need… | Read |
|---|---|
| the raw contract — every field, every code, every message | [04 API reference](04-API-Reference) |
| which state may follow which, and what each transition requires | [03 Case lifecycle](03-Case-Lifecycle) |
| how a token is validated, and which claim the server trusts | [07 Security model](07-Security-Model) |
| the organisation and permission model behind chapter 01 | [13 OptimumCore](13-OptimumCore) |
| what is deliberately not built yet | [10 Roadmap & known gaps](10-Roadmap-and-Known-Gaps) |
| how to run the seven hosts, and how to test them | [02 Getting started](02-Getting-Started) · [09 Testing](09-Testing) |

