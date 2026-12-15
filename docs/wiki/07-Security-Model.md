# Security model

Authentication and authorisation are shared code in `OptimaFY.Core.Security`, so every host applies
the same rules and the same claim names.

## Two authentication schemes

| Scheme | Credential | Used for |
|---|---|---|
| `Bearer` (JWT, HS256) | `Authorization: Bearer <token>` | People: applicants, agents, IMT, team leaders, admins |
| `InternalApiKey` | `X-Internal-Api-Key: <key>` | Machine-to-machine calls between services |

The internal key handler issues a principal with the `internal` role, so internal endpoints
(`Policies.InternalService`) can never be reached with a user token that happens to be valid, and
vice versa.

## Credentials and sign-in

`POST /api/v1/core/auth/login` is the only route that turns an identifier plus a verified password into a
token. The credential is a row in `CoreCredentials`, one per principal, unique inside its own `userType`
namespace, and the clear text is never stored anywhere:

```
pbkdf2-sha256$210000$<base64 16-byte salt>$<base64 32-byte hash>
```

`PasswordHasher` derives with `Rfc2898DeriveBytes` (no third-party dependency) and compares in constant
time. The format is self-describing, so raising the work factor is a code change plus a rehash on the
next sign-in, not a migration. `FailedAttempts`, `LockedUntil` and `LastSignInAt` are the bookkeeping;
`firstLoginRequired` on the roster is **derived** from `LastSignInAt is null`, never stored.

| Rule | Why |
|---|---|
| An unknown identifier and a wrong password both answer **`invalid_credentials`** (401) | A distinguishable answer is a roster oracle. The unknown path still verifies against a decoy hash, so it costs the same time as a wrong password |
| Five consecutive failures lock the account for 15 minutes (`MaxFailedAttempts`, `LockoutDuration`) | `account_locked` (403) is decided **before** the hash is compared, so a locked account is not a password oracle either |
| A deactivated user answers `account_inactive` | `IsActive` is checked before the password, so a wrong password on a disabled account is indistinguishable from a right one. The trade-off is deliberate: the account's state is observable to anyone who knows the identifier, which is the smaller leak |
| A stale hash is upgraded on a successful sign-in | The work factor moves forward without invalidating existing rows |
| Claims come from the roster and the role catalogue, never from the request body | A caller cannot widen its own permission bundle by signing in |

`GET /api/v1/core/auth/password-policy` publishes the minimum length (`MinPasswordLength`, floor 8,
default 10) so the form and the server cannot disagree; `PasswordPolicy.Validate` is the one place a
password is judged, so registration, an administrator reset and the bootstrap all apply the same rule.

### One-time codes

The second factor is a real challenge in `CoreOtpChallenges`, not a placeholder:

| Property | Value |
|---|---|
| Code | 6 digits from `RandomNumberGenerator` — never `Random`, never derived from the identifier |
| Stored | `SHA-256(salt + code)` with a 16-byte per-challenge salt. The clear code leaves the process exactly once, in the response |
| Lifetime | 300 s (`OtpExpirySeconds`, minimum 30 s) |
| Attempts | 5 (`OtpMaxAttempts`), then **429 `otp_attempts_exceeded`** — a throttling answer, not a validation one |
| Reuse | Single use: `ConsumedAtUtc` is stamped, and a second redemption answers **`otp_already_used`** (400) |
| Re-issue | Issuing a code deletes **every** earlier challenge for that subject and purpose, so codes cannot be accumulated or replayed later |
| Unknown challenge id | Answers `otp_invalid`, exactly like a wrong code — the endpoint cannot be probed for which challenges exist |

`POST /api/v1/core/auth/verify-otp` redeems `{ "challengeId", "otp" }` for the token and re-checks that
the subject is still active, so a code issued before a deactivation cannot resurrect the account.

### The `isDev` echo — and what it is not

`isDev: 1` in the sign-in body asks the host to return the code it just issued, as
`data.otp = { challengeId, code, expiresAt, expiresInSeconds }`. It is an `int?` on the request record —
only `1` opts in, so `true` is a validation error rather than a silent opt-in. It is a hint, not a switch:

- It is gated by `OptimumCore:Auth:AllowDevOtpResponse`, **`false` by default** (the development
  `appsettings.json` sets `true`). A host with the flag off answers **403 `dev_otp_not_enabled`** naming
  the setting, and the check runs before any hashing — so the answer never depends on whether the
  password happened to be right.
- It changes **only** whether the caller may see the code. The challenge is generated, hashed, expired
  and burned identically either way.
- On an ordinary sign-in `data.otp` is **absent**, not `null`, so no response can be mistaken for a second
  factor being delivered for free.

> **The code is issued, not yet required.** The password step returns a usable token and *then* issues a
> challenge, and `verify-otp` mints a second token for the same principal. Nothing rejects the first
> token and no delivery channel exists, so two-step sign-in is demonstrable but not enforced — that gap is
> [recorded in the roadmap](10-Roadmap-and-Known-Gaps#12-the-second-factor-is-issued-but-not-required-and-nothing-delivers-it).

## Roles

| Role slug | BRD actor | Can |
|---|---|---|
| `applicant` | IMS portal user | Submit cases, submit corrections, view own case |
| `validation_agent` | Validation Agent | Own cases, assign, activate, decide sufficiency, finalise the report |
| `imt_agent` | IMT Agent | QA desk |
| `team_leader` | Team Leader | QA desk, escalation |
| `key_account_manager` | Client owner | **Read-only**: its own clients, their configuration, and their cases. Drives no case transition |
| `integration` | Client-facing egress (`OptimaQB`) | No case transition — the machine credential for the outbound side |
| `admin` | Administrator | Everything, including catalogue and roster |
| `internal` | Machine | Internal endpoints only |

`CaseActorRoles.ToActor` maps a token's role set onto exactly one `CaseActor`, highest privilege
first, so a multi-role token behaves predictably.

### The `System` fallback is a trap, and it is guarded

`ToActor` ends with `return CaseActor.System`, which is the **highest-privilege** actor in the transition
matrix. Any role slug without an explicit mapping branch therefore becomes the most powerful caller in
the platform — silently, at request time. `key_account_manager` is the first human role that is not a
desk role, so it was the first one exposed to this; it is mapped explicitly
(`CaseActor.KeyAccountManager = 8`) and `CaseActorRolesTests` pins two invariants: the KAM never resolves
to `System`, and every slug in `Roles.All` except `internal` resolves to a real actor. A future role that
forgets its branch fails the build instead of widening access.

### Row-level scoping (the KAM)

Transport authorisation says *whether* a caller may read cases; it cannot say *which*. For the key
account manager the "which" is data — `CoreClients.KamAgentId` — so `CaseEngine.CaseAccessScope` resolves
it per request:

| Caller | Scope |
|---|---|
| desk role (`admin`, `validation_agent`, `imt_agent`, `team_leader`, `integration`) | unrestricted, no lookup at all |
| KAM that also holds a desk role | unrestricted — highest privilege wins, same rule as `ToActor` |
| KAM only | the client codes it owns, read from OptimumCore `GET /internal/clients/kam/{agentId}/codes` |
| KAM with an unreachable directory | **nothing** — the scope fails closed |

The list is filtered on `CaseFile.CustomerId`, and the detail routes answer **404** rather than 403 so a
KAM cannot confirm that a case outside its clients exists. An empty code set means "see nothing", never
"see everything". See [OptimumCore](13-OptimumCore#a-key-account-manager-sees-its-own-clients-cases-and-nothing-else).

## Applicant sign-in

An applicant is a first-class principal with its own credential row (`UserType.Applicant`) and its own
two-step flow under `/api/v1/core/applicant`:

| Step | What proves what |
|---|---|
| `POST /sign-in` | The password proves the credential; the response is a **challenge**, never a token |
| `POST /verify-otp` | The code proves the mailbox; only now is an access token plus refresh pair minted |

The credential identifier is composite — `{CLIENTCODE}:{email}` (`Applicant.ComposeExternalId`) — so the
unique `(UserType, Identifier)` index makes "one email per client" real in the database: the same mailbox may
be an applicant of two clients, never twice of one. The same decoy-hash timing guard, lockout ladder and
`account_inactive` rule as staff sign-in apply; an inactive client locks its applicants out too.

A code issued for a staff sign-in (`UserType.Internal`) cannot open an applicant session, and the reverse is
refused by the purpose check on the staff flow. A temporary password issued at sign-up marks the credential
`MustSetPassword`; the sign-in challenge and the session both carry `mustChangePassword`, and the password is
only cleared by a one-time-code confirmed change (`POST /password/change/confirm`), which also revokes every
live session of that applicant (`reason: "password-changed"`).

**The anonymous `POST /api/auth/applicant-token` is now off by default.** An IMS external id alone is no
longer a credential: `OptimumCore:Auth:AllowApplicantExternalIdTokens` flipped to `false`. A host that still
needs the legacy route can opt in, with the same shared-key gate the staff route carries.

**Token claims.** An applicant token carries exactly one role, `applicant`, `user_type: "Applicant"`,
`actor: "Applicant"` and the new `customer_id` claim (`OptimaFyClaims.CustomerId`,
`{"customer_id": "ACME"}`). The role satisfies `policy.applicant` (`applicant` or `admin`) and nothing else —
the `applicant` role holds **zero** permissions, so every permission-gated staff route refuses it at the
claim check. `POST /api/v1/core/auth/refresh` rotates the applicant session and rebuilds those claims from the
`Applicants` row.

**Row-level scoping.** Applicant routes take the applicant id from the token's `sub`, never from the body. The
intake route (`POST /api/cases/intake` and `POST /api/cases/`) overwrites `applicantId` with `sub` when the
caller holds the `applicant` role, and the applicant case list lives at `GET /api/applicant/cases` (CaseEngine,
`policy.applicant`) filtered on the same `sub`. OptimumCore reads an applicant's cases only through the
internal route `GET /internal/cases/by-applicant/{applicantId}` (`policy.internal-service`).

**The profile lock fails closed; the dashboard degrades.** `PUT /api/v1/core/applicant/profile` refuses the
edit (`409 case_in_progress`) while any case is in flight, and refuses it too (`503 dependency_unavailable`)
when CaseEngine cannot be read — a guard that cannot see the cases it protects is not a guard. The dashboard
deliberately does the opposite: it answers with `casesUnavailable: true` and an empty list, so a neighbour's
outage never locks an applicant out of their own page.

**MRZ scanning has no OCR engine in this build.** `POST /identity-documents/scan` parses the ICAO 9303 zone
from `text/*` (OCR in the browser) or an explicit `mrzText`, and verifies every check digit
(`400 mrz_unreadable` / `400 mrz_invalid`). An image payload is refused with `503 mrz_ocr_unavailable` until
a host registers an OCR-backed `IMrzReader` — the seam exists so adding Tesseract later is a DI registration,
not a route change.

### Applicant case creation

Every route of the applicant case-creation surface (`/api/v1/core/applicant/packages`, `/case-documents`,
`/drafts`, `/drafts/{draftNumber}/…`, `/cases`, `/cases/{referenceNumber}`, `/notifications`, `/activity`)
requires `policy.applicant` and derives the applicant from the token's `sub`; ownership is checked on every
read (another applicant's draft, document or case reference answers 404, never 403). Documents are stored in
OptimumCore (`ApplicantCaseDocuments`) and never travel to CaseEngine as bytes on the wire — the internal
intake receives base64 only server-to-server over `policy.internal-service` with the internal API key.

**Payment is validated, never charged.** For a `B2C` client the submit request carries details of a payment
already completed on the frontend; the backend validates the reference, amount, currency, itemisation and
`paidAt` against the resolved quote and stores an `ApplicantPayments` row. No gateway credential or call exists
in this flow. A payment reference is unique (`409 conflict` when active); a case refused by CaseEngine marks
the recorded payment `Rejected`, and retrying with the same reference is allowed. `B2B` clients never write a
payment row.

**OCR is a server-side seam.** Uploads run `IDocumentOcrEngine` (deterministic `StubDocumentOcrEngine` by
default; `HttpDocumentOcrEngine` with `Ocr:Provider=Http`, `Ocr:Endpoint`, `Ocr:ApiKey`). The provider answer
is stored with the document; a failure never blocks the upload, and a detected type outside the check's expected
types is flagged rather than refused.

**The applicant activity log is append-only.** `ApplicantActivities` rows carry actor, server UTC timestamp,
correlation id, a per-applicant gap-free sequence, the previous hash and a SHA-256 hash over the canonical row;
there is no update or delete path. `GET /api/v1/core/applicant/activity` returns the page plus `chainValid`
(recomputed over the applicant's whole chain) and `chainBrokenAtSequence` when tampering is detected. The log
is scoped to the token's applicant like every other route.

**Client payment type** is staff configuration: `PUT /api/v1/core/clients/{clientId}/payment-type` requires
`clients.write`, is audited on the client timeline, and defaults every existing client to `B2B`.

## Policies

| Policy | Rule |
|---|---|
| `policy.business-user` | Any authenticated user |
| `policy.internal-service` | `InternalApiKey` scheme **and** `internal` role claim |
| `policy.applicant` | `applicant` or `admin` |
| `policy.validation-agent` | `validation_agent` or `admin` |
| `policy.quality-assurance` | `imt_agent`, `team_leader` or `admin` |
| `policy.case-desk-read` | `validation_agent`, `admin` or `key_account_manager` — the case list and detail read path; KAM scoping is applied in the endpoint, not here |
| `policy.administrator` | `admin` |

### Permission policies

OptimumCore stores role-to-permission grants as data and puts one `permission` claim per grant in the
token. `AddOptimaFyAuthentication` registers a `policy.permission.{code}` policy for every code in
`Permissions.All`, and endpoints require it with `.RequirePermission(Permissions.UsersRead)`. The check
is a claim lookup — no database round trip — and the `admin` role passes every permission policy.
Role policies above stay in place for the case workflow; the two vocabularies are additive, so a
`validation_agent` token can satisfy `policy.validation-agent` and, separately, `users.read`.
See [OptimumCore](13-OptimumCore) for the catalogue and the seeded bundles.

Policies do not replace the state machine: a valid `validation_agent` token can still be refused by
`CaseStateMachine.Validate` if the actor is wrong for that stage or the case has no owner. Transport
authorisation and business authorisation are separate checks on purpose.

## Token contents

```json
{
  "sub": "<agent or applicant id>",
  "name": "Katherine Johnson",
  "role": ["validation_agent"],
  "permission": ["org.read", "users.read"],
  "actor": "ValidationAgent",
  "branch": "Riyadh",
  "iss": "optima-fy-identity",
  "aud": "optima-fy"
}
```

An applicant token carries `"user_type": "Applicant"`, `"role": ["applicant"]`, `"actor": "Applicant"` and
`"customer_id": "ACME"` instead of `branch` and any permission claims.

`Jwt:SigningKey` must be at least 32 bytes; `JwtOptions.Validate` refuses to start otherwise. The
development default is a placeholder — override it per environment (`Jwt__SigningKey`) before any
shared deployment.

`Jwt:Authority` is empty by design: OptimaFY issues its own tokens, so the hosts validate a local
symmetric key rather than fetching a discovery document. Leaving `Authority` empty and
`RequireHttpsMetadata: false` is what allows the suite to run on a laptop; a deployment that
delegates to Entra ID sets `Authority` and drops `SigningKey`.

## The retired inbound webhook

There is no anonymous endpoint left. `OptimaFY.IntegrationEngine` used to accept a signed CSG
acknowledgement at `POST /api/integration/csg/webhook`: HMAC-SHA256 over the raw body, compared with
`CryptographicOperations.FixedTimeEquals`, failing **closed** with `503 dependency_unavailable` when
the secret was unset. The CSG integration was decommissioned in C0 and the host deleted — nothing ever
published a handover, so the endpoint could only ever acknowledge a table nobody wrote.

The `integration` role and its credential stay: they are the machine identity for the client-facing
egress (R14), where the equivalent signing and replay protection is `OptimaQB`'s responsibility. Any
future inbound callback should be reintroduced as a signed, idempotent endpoint with a delivery
ledger, not as a bare HMAC check.

## Development credentials

| Setting | Development value | Replace with |
|---|---|---|
| `Jwt:SigningKey` | `optimafy-development-signing-key-…` | A secret of ≥ 32 random bytes |
| `InternalAuth:ApiKey` | `optimafy-development-internal-key` | A secret rotated with deployment |
| `OptimumCore:Bootstrap` | seeds `EMP-1001` as admin | Disable once real admins exist |
| `OptimumCore:Bootstrap:SeedPassword` | `OptimaFY#2026` — the seeded administrator's sign-in password | A secret from the vault, changed on first sign-in |
| `OptimumCore:Auth:AllowLegacyEmployeeCodeTokens` | `false` | Keep `false`: an employee code is not a credential |
| `OptimumCore:Auth:AllowDevOtpResponse` | `true` in the development `appsettings.json`, `false` in the options class | Keep `false` anywhere real: it decides whether a caller may read a one-time code out of the sign-in response |
| `ConnectionStrings:*` | `sa` / `OptimaFY!2026` | A least-privilege login per database |

None of these are safe defaults for anything but a local stack; they are grouped here so a code
review can grep for them in one place.

## Transport

The hosts run over HTTP locally. In a deployment, terminate TLS at the gateway and reject plain HTTP
for anything that carries a bearer token or the internal key. `X-Correlation-Id` comes from
`CorrelationIdMiddleware` and is forwarded across services so a case can be traced end to end.
