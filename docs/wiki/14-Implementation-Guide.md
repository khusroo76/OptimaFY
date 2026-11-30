# Implementation guide (front-end / React)

> **Audience:** the developer building the React front-end (IMS portal, agent workspace, IMT worklist)
> against this backend. Every page below is written from the client's side: what to call, what to send,
> what comes back, what to do when it fails.
>
> **Source of truth.** Each host publishes OpenAPI at `/swagger` (and `/swagger/v1/swagger.json`). When
> this guide and Swagger disagree, Swagger wins — and the page needs fixing, so raise it.

## The engines

Seven hosts, one gateway. The browser only ever talks to the gateway; the engines are internal.

| Engine | Owns | Page |
|---|---|---|
| **OptimumCore** | Staff roster, tokens, roles and permissions, the five-level organisation hierarchy, user audit | [Authentication and user admin](14-1-Authentication-and-User-Admin) |
| **CaseEngine** | The case file: submission, assignment, stage transitions, spoke projection | [Case engine](14-2-Case-Engine) |
| **SpokeEngine** | The three checks (education, employment, certification): MRL gap, corrections, verification, result | [Spoke engine](14-3-Spoke-Engine) |
| **InsuffEngine** | Insufficiencies: raising, the 7-attempt follow-up plan, evidence, the worklist, clocks | [Insufficiency engine](14-4-Insufficiency-Engine) |
| **CaseSlaEngine** | The two SLA clocks and their bands | [SLA engine](14-5-SLA-Engine) |
| **NotificationEngine** | Message dispatch and the editable templates | [Notification engine](14-6-Notification-Engine) |
| **Gateway** | One origin for all of it, plus `/gateway/routes` and request forwarding | [Gateway](14-7-Gateway) |

## Base URLs

| Environment | Base URL | Notes |
|---|---|---|
| Local development | `http://localhost:5080` | `scripts/dev-up.sh` starts all seven hosts |
| UAT (Windows / IIS) | `http://<uat-server>:5080` | One IIS site per host; only the gateway is public — see [Deployment](11-Deployment#windows-server--iis-deployment-uat) |
| Anything shared | `https://<host>` | TLS terminates at the gateway; the engines speak HTTP internally |

Everything below is written relative to that base URL, e.g. `POST {base}/api/auth/agent-token`.

## Authentication

Two token kinds, same issuer, same signature. Both endpoints are **anonymous** — a caller with no token
uses them.

| Who | Call | Body |
|---|---|---|
| Staff (agent, IMT, team leader, admin) | `POST /api/auth/agent-token` | `{"employeeCode":"EMP-1001"}` |
| Applicant (IMS portal) | `POST /api/auth/applicant-token` | `{"externalId":"APL-1","email":"noor@example.com","fullName":"Noor Al-Harbi"}` |

The token is inside the envelope, at `.value`:

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "accessToken": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...",
    "tokenType": "Bearer",
    "expiresAt": "2026-11-30T12:15:00+00:00",
    "subject": "EMP-1001",
    "roles": ["admin"]
  }
}
```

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

Permission codes (all eight live in the catalogue; `GET /api/core/permissions` returns the same list
with descriptions):

`users.read` · `users.write` · `users.deactivate` · `roles.read` · `roles.write` · `org.read` ·
`org.write` · `audit.read`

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
| 400 | `validation_failed`, `reason_required`, `back_dating_not_allowed`, `insufficiency_not_due`, `org_unit_level_invalid` | Show field errors from `validationErrors`; keep the form open |
| 401 | *(empty body from the auth middleware)* | Token missing/expired: re-issue, retry once, else send to sign-in |
| 403 | *(empty body)* | Authenticated but not allowed: hide the action, do not retry |
| 404 | `not_found`, `user_not_found`, `insufficiency_not_found`, `spoke_*` | Row vanished or wrong id: refresh the list |
| 409 | `conflict`, `owner_unchanged`, `insufficiency_already_open`, `attempt_out_of_sequence`, `role_immutable`, `org_unit_cycle`, … | Someone else moved it first, or the action does not apply any more: reload and explain |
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

## Where to go next

| I am building… | Read |
|---|---|
| Sign-in, user admin, org tree, audit view | [14-1 Authentication and user admin](14-1-Authentication-and-User-Admin) |
| Applicant submission, agent worklist, case detail, transitions | [14-2 Case engine](14-2-Case-Engine) |
| The three-check panel (MRL gap, corrections, results) | [14-3 Spoke engine](14-3-Spoke-Engine) |
| IMT worklist, follow-up log, call attempts, evidence | [14-4 Insufficiency engine](14-4-Insufficiency-Engine) |
| SLA band chips and timers | [14-5 SLA engine](14-5-SLA-Engine) |
| Template admin and message history | [14-6 Notification engine](14-6-Notification-Engine) |
| Routing, `/gateway/routes`, environment config | [14-7 Gateway](14-7-Gateway) |
| Raw contract, every error code and message | [API reference](04-API-Reference) |
| Which state may follow which | [Case lifecycle](03-Case-Lifecycle) |

