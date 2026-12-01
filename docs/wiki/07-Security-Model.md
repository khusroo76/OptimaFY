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

## Roles

| Role slug | BRD actor | Can |
|---|---|---|
| `applicant` | IMS portal user | Submit cases, submit corrections, view own case |
| `validation_agent` | Validation Agent | Own cases, assign, activate, decide sufficiency, finalise the report |
| `imt_agent` | IMT Agent | QA desk |
| `team_leader` | Team Leader | QA desk, escalation |
| `integration` | Client-facing egress (`OptimaQB`) | No case transition — the machine credential for the outbound side |
| `admin` | Administrator | Everything, including catalogue and roster |
| `internal` | Machine | Internal endpoints only |

`CaseActorRoles.ToActor` maps a token's role set onto exactly one `CaseActor`, highest privilege
first, so a multi-role token behaves predictably.

## Policies

| Policy | Rule |
|---|---|
| `policy.business-user` | Any authenticated user |
| `policy.internal-service` | `InternalApiKey` scheme **and** `internal` role claim |
| `policy.applicant` | `applicant` or `admin` |
| `policy.validation-agent` | `validation_agent` or `admin` |
| `policy.quality-assurance` | `imt_agent`, `team_leader` or `admin` |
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
| `ConnectionStrings:*` | `sa` / `OptimaFY!2026` | A least-privilege login per database |

None of these are safe defaults for anything but a local stack; they are grouped here so a code
review can grep for them in one place.

## Transport

The hosts run over HTTP locally. In a deployment, terminate TLS at the gateway and reject plain HTTP
for anything that carries a bearer token or the internal key. `X-Correlation-Id` comes from
`CorrelationIdMiddleware` and is forwarded across services so a case can be traced end to end.
