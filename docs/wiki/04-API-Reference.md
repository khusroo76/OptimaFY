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
       "applicantEmail":"katherine@example.com","subjectName":"Katherine Johnson",
       "customerId":"ACME"}'
```

`customerId` is optional but decisive: the case carries it into `case.insufficiency-marked`, and
InsuffEngine uses it to pick that customer's response window. Without it the house default (21 working
days) applies.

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
| GET | `/api/insufficiencies/case/{caseId}` | BusinessUser | Insufficiencies of a case (each with its live clock) |
| GET | `/api/insufficiencies/clocks` | BusinessUser | Open clocks, most urgent first (`customerId`, `includeClosed`) |
| GET | `/api/insufficiencies/{insufficiencyId}` | BusinessUser | One insufficiency with attempts and clock |
| GET | `/api/insufficiencies/{insufficiencyId}/clock` | BusinessUser | Remaining working days/hours, band, next attempt |
| POST | `/api/insufficiencies/` | InternalService | Raise an insufficiency (`customerId` picks the agreement) |
| POST | `/api/insufficiencies/{id}/attempts` | ValidationAgent | Record a contact outcome (queues the next one) |
| POST | `/api/insufficiencies/{id}/follow-ups` | ValidationAgent | Issue the next follow-up |
| GET | `/api/insufficiencies/{id}/follow-ups` | BusinessUser | The follow-up log: plan, attempts, outcomes, evidence |
| POST | `/api/insufficiencies/{id}/call-attempts` | ValidationAgent | Telephonic follow-up with evidence (multipart) |
| POST | `/api/insufficiencies/{id}/attempts/{n}/evidence` | BusinessUser | Attach evidence to a recorded attempt (multipart) |
| GET | `/api/insufficiencies/{id}/attempts/{n}/evidence/{evidenceId}` | BusinessUser | Download one evidence file |
| POST | `/api/insufficiencies/{id}/resolve` | ValidationAgent | Applicant responded, gap closed |
| POST | `/api/insufficiencies/{id}/return` | Applicant | Applicant submitted corrections |
| POST | `/api/insufficiencies/{id}/expire` | InternalService | Window elapsed → `HandedToQa` |
| POST | `/api/insufficiencies/{id}/handover-to-qa` | QualityAssurance | Early handover to QA |
| POST | `/api/insufficiencies/sweep` | InternalService | Run one clock pass now (the scheduler does it every 30 s) |
| GET | `/api/insufficiency-sla-profiles/` | BusinessUser | Per-customer agreements (`includeInactive`) |
| GET | `/api/insufficiency-sla-profiles/{customerId}` | BusinessUser | One agreement |
| PUT | `/api/insufficiency-sla-profiles/{customerId}` | Administrator | Create or replace an agreement |
| DELETE | `/api/insufficiency-sla-profiles/{customerId}` | Administrator | Deactivate an agreement |

The response window is data, not a constant: the customer key on the case selects the agreement, and
the clock snapshots it when the insufficiency is raised, so a later contract change never moves a
deadline that the applicant has already been told about.

```bash
# 21 working days by default; this customer negotiated 10 with tighter bands
curl -X PUT http://localhost:5083/api/insufficiency-sla-profiles/ACME \
  -H "Authorization: Bearer $ADMIN_TOKEN" -H 'Content-Type: application/json' \
  -d '{"name":"acme-retail","responseWindowWorkingDays":10,"greenMaxWorkingDays":3,
       "amberMaxWorkingDays":5,"redMaxWorkingDays":7,"purpleMaxWorkingDays":10}'

curl http://localhost:5083/api/insufficiencies/clocks \
  -H "Authorization: Bearer $ADMIN_TOKEN"
```

`GET /api/insufficiencies/{id}/clock` answers the only question the worklist asks:

```json
{
  "customerId": "acme",
  "slaProfile": "acme-retail",
  "state": "Running",
  "band": "Green",
  "elapsedWorkingDays": 0.0124,
  "remainingWorkingDays": 9.9876,
  "remainingWorkingHours": 79.9,
  "percentUsed": 0.12,
  "windowEndsAt": "2026-12-08T13:49:19+03:00",
  "expired": false,
  "nextAttemptNumber": 2,
  "nextAttemptDueAt": "2026-11-30T13:49:19+03:00",
  "attemptsRemaining": 6
}
```

### Telephonic follow-up

The three call steps of the plan have no transport: an IMT agent makes the call and posts the details
together with the proof. The request is `multipart/form-data`; the evidence file is mandatory.

```bash
curl -X POST http://localhost:5083/api/insufficiencies/$ID/call-attempts \
  -H "Authorization: Bearer $AGENT_TOKEN" \
  -F attemptNumber=3 \
  -F outcome=NoAnswer \
  -F calledNumber=+966500000001 \
  -F durationSeconds=48 \
  -F notes="Rang out, no voicemail" \
  -F evidence=@call-log.png
```

`outcome` is one of `Answered`, `NoAnswer`, `WrongNumber`, `PromisedToSubmit`. Evidence is validated
against `Insufficiency:MaxEvidenceBytes` (10 MB) and `Insufficiency:AllowedEvidenceTypes`; a call
attempt accepts images only, while an attempt that is already recorded accepts the configured set
(including PDF) through `.../attempts/{n}/evidence`. Failures come back as `DocumentTooLarge`,
`DocumentTypeNotAllowed` or `ValidationFailed`.

`GET /api/insufficiencies/{id}/follow-ups` returns the log the QA screen renders (enum values are
serialized as names):

```json
{
  "insufficiencyId": "…", "caseId": "…", "referenceNumber": "FY-260302-00001",
  "status": "FollowUp2Issued", "windowEndsAt": "2026-04-01T08:00:00Z",
  "attemptCount": 2, "attemptsRemaining": 5,
  "nextAttemptDueAt": "2026-03-09T08:00:00Z", "nextAttemptChannel": "Call",
  "plan": ["Email", "Email", "Call", "Call", "Call", "Sms", "WhatsApp"],
  "evidenceCount": 1,
  "entries": [
    { "attemptNumber": 1, "channel": "Email", "status": "Performed", "outcome": "Sent",
      "scheduledFor": "2026-03-03T08:00:00Z", "performedAt": "2026-03-03T08:05:00Z",
      "performedBy": "system", "recipient": "applicant@example.com",
      "templateKey": "insufficiency.attempt-1", "providerMessageId": "ses-8f…",
      "evidenceRequested": true, "evidence": [] },
    { "attemptNumber": 2, "channel": "Call", "status": "Performed", "outcome": "NoAnswer",
      "calledNumber": "+966500000001", "callDurationSeconds": 48, "performedBy": "EMP-1001",
      "evidence": [ { "id": "…", "fileName": "call-log.png", "contentType": "image/png",
                      "sizeBytes": 18244, "isImage": true } ] }
  ]
}
```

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

Producers name the notification **type** and supply the token data; the engine owns the wording.

| Method | Path | Policy | Purpose |
|---|---|---|---|
| POST | `/api/notifications/` | InternalService | Send: resolve template → render → persist → dispatch |
| GET | `/api/notifications/{notificationId}` | BusinessUser | One message with its status and provider id |
| GET | `/api/notifications/case/{caseId}` | BusinessUser | Notifications for a case |
| POST | `/api/notifications/{notificationId}/retry` | ValidationAgent | Retry a failed notification |
| GET | `/api/notification-templates/` | BusinessUser | List templates (`?key=`, `?channel=`, `?includeInactive=`) |
| GET | `/api/notification-templates/{templateId}` | BusinessUser | One template |
| POST | `/api/notification-templates/` | Administrator | Create a template |
| PUT | `/api/notification-templates/{templateId}` | Administrator | Edit wording, activate or deactivate |
| POST | `/api/notification-templates/{templateId}/activate` | Administrator | Activate |
| POST | `/api/notification-templates/{templateId}/deactivate` | Administrator | Deactivate |
| POST | `/api/notification-templates/{templateKey}/preview` | BusinessUser | Render with sample data; nothing is sent |

```json
{ "caseId": "…", "recipient": "katherine@example.com", "templateKey": "case.submitted",
  "channel": 1, "locale": "en",
  "data": { "referenceNumber": "FY-260302-0001", "applicantName": "Katherine Johnson" } }
```

How a request becomes a message:

- the key is normalized (`Case.Submitted` → `case.submitted`) and matched with channel and locale; a
  missing translation falls back to `en`, and an inactive template does not resolve at all;
- `{{token}}` placeholders are replaced from `data`; the engine also supplies `caseId`, `recipient`,
  `notificationId`, `templateKey`, `channel` and `locale`, and those cannot be overridden by a caller;
- an unknown token renders empty and is logged, so a recipient never sees the literal
  `{{referenceNumber}}`;
- with no active template and no pre-rendered `subject`/`body`, the message is stored as `Failed`
  (`notification_template_missing`) and published as `notification.failed`; create the template and
  call `retry` — the stored token data is reused for the render;
- the rendered text is frozen on the message row, so editing a template never rewrites history.

Retries are capped at `Notifications:MaxAttempts` (default 3), after which the notification is
`Abandoned` and no further retry is accepted — the cap lives on the aggregate (`CanRetry`), not in
the endpoint.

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

