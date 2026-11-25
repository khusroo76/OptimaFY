# API reference

Every host exposes the same envelope, so clients only parse one shape:

```json
{ "success": true, "status": { "code": 200, "message": "OK" }, "validationErrors": null, "value": { } }
```

Failures use the same envelope with `success: false` and a domain error code; the HTTP status comes
from `ErrorCodes.ToStatusCode` (`validation_failed` → 400, `forbidden` → 403, `not_found` → 404,
`invalid_transition` → 409, …). Swagger UI is available at `/swagger` on every host.

## CaseEngine — `:5081`

| Method | Path | Policy | Purpose |
|---|---|---|---|
| POST | `/api/cases/` | Applicant | Submit a case |
| GET | `/api/cases/{caseId}` | BusinessUser | Read one case with its spoke checks |
| GET | `/api/cases/by-reference/{reference}` | BusinessUser | Read by `FY-YYMMDD-NNNNN` |
| GET | `/api/cases/` | ValidationAgent | Paged list (`stage`, `ownerAgentId`, `applicantId`, `open`, `page`, `pageSize`) |
| POST | `/api/cases/{caseId}/assign` | ValidationAgent | Assign or reassign an owner |
| POST | `/api/cases/{caseId}/activate` | ValidationAgent | Shortcut for the `Activate` transition |
| POST | `/api/cases/{caseId}/transitions/{trigger}` | BusinessUser | Any legal transition |
| POST | `/internal/cases/{caseId}/spokes/{spoke}/result` | InternalService | Spoke reports a terminal result |

```bash
curl -X POST http://localhost:5081/api/cases/ \
  -H "Authorization: Bearer $APPLICANT_TOKEN" -H 'Content-Type: application/json' \
  -d '{"applicantId":"APP-1001","applicantName":"Katherine Johnson",
       "applicantEmail":"katherine@example.com","subjectName":"Katherine Johnson"}'
```

`trigger` is one of `Activate`, `MarkInsufficient`, `SubmitCorrections`, `RejectCorrections`,
`AcceptCorrections`, `MarkSufficient`, `SendToCsg`, `HandToQa`; the optional body is
`{ "reason": "..." }` and is mandatory for the transitions listed in
[Case lifecycle](03-Case-Lifecycle#transitions).

## SpokeEngine — `:5082`

| Method | Path | Policy | Purpose |
|---|---|---|---|
| GET | `/api/spokes/case/{caseId}` | BusinessUser | All three spoke checks for a case |
| POST | `/api/spokes/{caseId}/{spoke}/mlr-gap` | ValidationAgent | Record an MRL gap reason |
| POST | `/api/spokes/{caseId}/{spoke}/mlr-met` | ValidationAgent | Record that the MRL was met |
| POST | `/api/spokes/{caseId}/{spoke}/corrections` | ValidationAgent | Attach corrections |
| POST | `/api/spokes/{caseId}/{spoke}/verify` | ValidationAgent | Mark verified |
| POST | `/api/spokes/{caseId}/{spoke}/complete` | InternalService | Complete the check and report the result |
| POST | `/api/spokes/commands/{messageId}/complete` | InternalService | Acknowledge a command |

## InsuffEngine — `:5083`

| Method | Path | Policy | Purpose |
|---|---|---|---|
| GET | `/api/insufficiencies/case/{caseId}` | BusinessUser | Insufficiencies of a case |
| GET | `/api/insufficiencies/{insufficiencyId}` | BusinessUser | One insufficiency with attempts |
| POST | `/api/insufficiencies/` | InternalService | Raise an insufficiency |
| POST | `/api/insufficiencies/{id}/attempts` | ValidationAgent | Record a contact attempt |
| POST | `/api/insufficiencies/{id}/follow-ups` | ValidationAgent | Issue the next follow-up |
| POST | `/api/insufficiencies/{id}/resolve` | ValidationAgent | Applicant responded, gap closed |
| POST | `/api/insufficiencies/{id}/return` | Applicant | Applicant submitted corrections |
| POST | `/api/insufficiencies/{id}/expire` | InternalService | Window elapsed → unsuccessful |

## CaseSlaEngine — `:5084`

| Method | Path | Policy | Purpose |
|---|---|---|---|
| GET | `/api/sla/{caseId}` | BusinessUser | All clocks for a case |
| POST | `/api/sla/{caseId}` | InternalService | Start the clocks for a case |
| POST | `/api/sla/{caseId}/pause/{kind}` | InternalService | Pause a clock (waiting on the applicant) |
| POST | `/api/sla/{caseId}/resume/{kind}` | InternalService | Resume a clock |
| POST | `/api/sla/{caseId}/evaluate/{kind}` | InternalService | Evaluate now, raise a breach event if due |
| POST | `/api/sla/{caseId}/close` | BusinessUser | Close all clocks |

A background sweeper (`Sla:SweepInterval`, default 5 minutes) evaluates every open clock, so a
breach is raised even when nobody calls the service.

## NotificationEngine — `:5085`

| Method | Path | Policy | Purpose |
|---|---|---|---|
| POST | `/api/notifications/` | InternalService | Send (persist, then dispatch) |
| GET | `/api/notifications/case/{caseId}` | BusinessUser | Notifications for a case |
| POST | `/api/notifications/{notificationId}/retry` | ValidationAgent | Retry a failed notification |

```json
{ "caseId": "…", "recipient": "katherine@example.com", "templateKey": "case.insufficiency.raised",
  "subject": "Action required", "body": "Please upload the missing certificate.", "channel": 1 }
```

Retries are capped at three attempts, after which the notification is `Abandoned` and no further
retry is accepted — the cap lives on the aggregate (`CanRetry`), not in the endpoint.

## IntegrationEngine — `:5086`

| Method | Path | Policy | Purpose |
|---|---|---|---|
| GET | `/api/integration/csg/` | ValidationAgent | List handovers (`?status=`) |
| GET | `/api/integration/csg/{caseId}` | BusinessUser | Handover for a case |
| POST | `/api/integration/csg/{caseId}/retry` | ValidationAgent | Retry a failed handover |
| POST | `/api/integration/csg/webhook` | Anonymous + HMAC | CSG acknowledgement |

The webhook is anonymous by design (CSG cannot hold an OptimaFY token); the credential is the
signature:

```
X-Csg-Signature: <lowercase hex HMAC-SHA256 of the raw body, key = Csg:WebhookSecret>
```

Comparison uses `CryptographicOperations.FixedTimeEquals`. A missing `Csg:WebhookSecret` makes the
endpoint answer `dependency_unavailable` instead of accepting unsigned traffic, so the endpoint fails
closed. Handover creation is idempotent through a unique index on `CsgHandover.CaseId`: a redelivered
command is a no-op, never a second handover.

## IdentityEngine — `:5087`

| Method | Path | Policy | Purpose |
|---|---|---|---|
| POST | `/api/auth/agent-token` | Anonymous | Token for `{ "employeeCode": "EMP-1001" }` |
| POST | `/api/auth/applicant-token` | Anonymous | Token for `{ "externalId", "email", "fullName" }` |
| POST | `/api/agents/` | Administrator | Register or update an agent |
| GET | `/api/agents/` | BusinessUser | List (`?role=`, `?includeInactive=`) |
| POST | `/api/agents/{agentId}/deactivate` | Administrator | Deactivate |
| GET | `/api/agents/next?role=` | InternalService | Lowest open caseload, used for auto-assignment |

Token responses carry `accessToken`, `tokenType`, `expiresAt`, `subject` and `roles`. IdentityEngine
signs with `Jwt:SigningKey` (HS256, key ≥ 32 bytes); every other host validates with the same settings,
so there is no introspection round trip on the hot path.

## Gateway — `:5080`

| Method | Path | Purpose |
|---|---|---|
| GET | `/gateway/routes` | Runtime route table (`path → cluster → address`) |

Routes are plain YARP configuration in `appsettings.json` (`/api/cases/**` → `case-engine`,
`/api/spokes/**` → `spoke-engine`, …). The gateway forwards headers untouched — including
`Authorization` and `X-Internal-Api-Key` — so authorisation stays with the owning service.

