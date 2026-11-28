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
| `validation_agent` | Validation Agent | Own cases, assign, activate, decide sufficiency, request handover |
| `imt_agent` | IMT Agent | QA desk |
| `team_leader` | Team Leader | QA desk, escalation |
| `integration` | Integration engine | CSG handover transitions |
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
| `policy.integration` | `integration`, `internal` or `admin` (either scheme) |
| `policy.administrator` | `admin` |

Policies do not replace the state machine: a valid `validation_agent` token can still be refused by
`CaseStateMachine.Validate` if the actor is wrong for that stage or the case has no owner. Transport
authorisation and business authorisation are separate checks on purpose.

## Token contents

```json
{
  "sub": "<agent or applicant id>",
  "name": "Katherine Johnson",
  "role": ["validation_agent"],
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

## The CSG webhook

`POST /api/integration/csg/webhook` is `AllowAnonymous` because CSG cannot present an OptimaFY token.
Its credential is an HMAC over the raw request body:

::: mermaid
sequenceDiagram
    participant CSG
    participant IE as IntegrationEngine
    CSG->>IE: POST /webhook + X-Csg-Signature
    IE->>IE: HMACSHA256(Csg:WebhookSecret, raw body)
    IE->>IE: FixedTimeEquals(expected, header)
    alt match
        IE->>IE: acknowledge handover (idempotent by caseId)
        IE-->>CSG: 200
    else missing / mismatched
        IE-->>CSG: 403 invalid_signature
    end
:::

If `Csg:WebhookSecret` is empty the endpoint returns `503 dependency_unavailable` — it fails **closed**
rather than accepting unsigned acknowledgements.

## Development credentials

| Setting | Development value | Replace with |
|---|---|---|
| `Jwt:SigningKey` | `optimafy-development-signing-key-…` | A secret of ≥ 32 random bytes |
| `InternalAuth:ApiKey` | `optimafy-development-internal-key` | A secret rotated with deployment |
| `Csg:WebhookSecret` | empty | The secret agreed with CSG |
| `Identity:Bootstrap` | seeds `EMP-1001` as admin | Disable once real admins exist |
| `ConnectionStrings:*` | `sa` / `OptimaFY!2026` | A least-privilege login per database |

None of these are safe defaults for anything but a local stack; they are grouped here so a code
review can grep for them in one place.

## Transport

The hosts run over HTTP locally. In a deployment, terminate TLS at the gateway and reject plain HTTP
for anything that carries a bearer token or the internal key. `X-Correlation-Id` comes from
`CorrelationIdMiddleware` and is forwarded across services so a case can be traced end to end.
