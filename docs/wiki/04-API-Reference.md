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
| GET | `/api/insufficiencies/` | BusinessUser | Worklist: filters, sort and paging (`?status=`, `?band=`, `?mark=`, …) |
| GET | `/api/insufficiencies/clocks` | BusinessUser | Open clocks, most urgent first (`customerId`, `includeClosed`) |
| GET | `/api/insufficiencies/{insufficiencyId}` | BusinessUser | One insufficiency with attempts and clock |
| GET | `/api/insufficiencies/{insufficiencyId}/detail` | BusinessUser | 360 view: aggregate + `nextAction` + head of the audit trail |
| GET | `/api/insufficiencies/{insufficiencyId}/clock` | BusinessUser | Remaining working days/hours, band, next attempt |
| GET | `/api/insufficiencies/{insufficiencyId}/audit` | BusinessUser | Append-only trail (`?action=`, `?from=`, `?to=`, paging) |
| POST | `/api/insufficiencies/{id}/assign` | ValidationAgent | Put the gap in an agent's queue (does not move the status) |
| DELETE | `/api/insufficiencies/{id}/assignment` | ValidationAgent | Back to the shared IMT queue (`?note=`) |
| POST | `/api/insufficiencies/{id}/mark` | ValidationAgent | Acknowledge / under-review / flag, with an optional note |
| DELETE | `/api/insufficiencies/{id}/mark` | ValidationAgent | Remove the mark |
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

### Worklist — `GET /api/insufficiencies/`

The grid the IMT desk works from: one page of rows, each enriched with the live clock, the owner and
the operator mark, plus totals for the dashboard chips.

| Parameter | Values | Notes |
|---|---|---|
| `caseId` | guid | exact |
| `customerId` | agreement key | normalized like `PUT /api/insufficiency-sla-profiles/{customerId}` |
| `referenceNumber` | text | substring match on `FY-YYMMDD-NNNNN` |
| `status` | repeated or comma list | `Identified`, `RaisedToApplicant`, `FollowUp1Issued`, `FollowUp2Issued`, `ResponseReceived`, `Resolved`, `Returned`, `FulfilmentUnsuccessful`, `HandedToQa` |
| `band` | `Green`, `Amber`, `Red`, `Purple` | computed from the clock, not stored |
| `type` | `MissingDocuments`, `MissingData`, `MissingDocumentAndData` | |
| `mark` | `None`, `Acknowledged`, `UnderReview`, `Flagged` | |
| `channel` | `Email`, `Sms`, `Call`, `WhatsApp` | the **next** planned attempt, i.e. what has to happen next |
| `assignedTo` | agent code | exact; cannot be combined with `unassigned` |
| `unassigned` | `true` | rows nobody owns |
| `open` | `true` / `false` | `ResolvedAt` null / not null; omit for both |
| `raisedFrom`, `raisedTo` | date (`2026-03-01`) | whole-day bounds, inclusive |
| `dueFrom`, `dueTo` | date | bounds on the response deadline |
| `sort` | `raisedAt` (default), `dueDate`, `remainingDays`, `referenceNumber`, `status`, `lastEvaluatedAt` | |
| `order` | `desc` (default), `asc` | `sort=remainingDays&order=asc` is the urgency view |
| `page` | ≥ 1 | default 1 |
| `pageSize` | ≥ 0 | default `Insufficiency:DefaultPageSize` (25), clamped to `MaxPageSize` (200); `0` = every row |
| `all` | `true` | readable alias of `pageSize=0` |

Enum parameters accept both shapes — `?status=Resolved&status=Returned` and `?status=Resolved,Returned`.
A value that is not a member is a `400 validation_failed` carrying a field-level message
(`{"status": ["'Foo' is not a valid status. Allowed: …"]}`), never an empty page.

```bash
curl -G http://localhost:5083/api/insufficiencies/ \
  -H "Authorization: Bearer $AGENT_TOKEN" \
  -d status=RaisedToApplicant,FollowUp1Issued -d band=Red,Purple \
  -d unassigned=true -d sort=remainingDays -d order=asc -d pageSize=20
```

```json
{
  "items": [
    {
      "id": "…", "caseId": "…", "referenceNumber": "FY-260302-00001", "customerId": "acme",
      "applicantName": "Katherine Johnson", "type": "MissingDocuments",
      "reason": "Employment letter missing", "status": "FollowUp2Issued", "isOpen": true,
      "slaProfileName": "acme-retail", "usesDefaultProfile": false,
      "band": "Red", "clockState": "Running", "elapsedWorkingDays": 5.4,
      "remainingWorkingDays": 4.6, "percentUsed": 54, "windowExpired": false,
      "raisedAt": "2026-03-02T08:00:00+00:00", "windowEndsAt": "2026-03-16T08:00:00+00:00",
      "resolvedAt": null, "lastEvaluatedAt": "2026-03-09T08:00:00+00:00",
      "attemptCount": 2, "attemptsRemaining": 5, "nextAttemptNumber": 3,
      "nextAttemptChannel": "Call", "nextAttemptDueAt": "2026-03-11T08:00:00+00:00",
      "evidenceCount": 1, "assignedTo": null, "assignedAt": null,
      "mark": "Acknowledged", "markNote": "Applicant called back, documents promised",
      "markedAt": "2026-03-09T09:12:00+00:00", "markedBy": "EMP-1001"
    }
  ],
  "page": 1, "pageSize": 20, "totalCount": 1, "totalPages": 1,
  "hasMore": false, "unpaged": false, "truncated": false,
  "totals": {
    "total": 1, "open": 1, "expired": 0, "unassigned": 1, "marked": 1,
    "byBand": { "Green": 0, "Amber": 0, "Red": 1, "Purple": 0, "Black": 0 },
    "byStatus": {
      "Identified": 0, "RaisedToApplicant": 0, "FollowUp1Issued": 0, "FollowUp2Issued": 1,
      "ResponseReceived": 0, "Resolved": 0, "Returned": 0, "FulfilmentUnsuccessful": 0,
      "HandedToQa": 0
    }
  }
}
```

Both dictionaries are zero-filled, so a chip can read `totals.byBand.Red` without a null check. Fields
that are null (`customerId`, `resolvedAt`, `assignedTo`, `mark` on an untriaged row) are omitted from
the JSON rather than sent as `null` — the same serializer option the other endpoints use.

Three flags with different meanings, because part of the filtering happens in memory:

- `band`, `remainingDays` and the next channel are derived from the clock, which EF cannot translate,
  so the engine evaluates the newest `Insufficiency:MaxWorklistRows` rows (default 1000) and finishes
  the filter, sort and paging in memory;
- `truncated: true` means the table holds more rows than that cap — `totals`, `totalCount` and the
  pages then describe **the evaluated slice**, not the whole table;
- `hasMore: true` just means another page exists, and `unpaged: true` echoes `pageSize=0` / `all=true`.
  Rows are never silently dropped: an unpaged call returns everything that was evaluated.

`totals` always covers the whole evaluated set (not the current page), so the chips stay stable while
the operator pages.

### Detail — `GET /api/insufficiencies/{id}/detail`

One call for the 360 screen: the aggregate with attempts **and their evidence metadata**, the
`nextAction` the UI renders as a button, and the head of the audit trail. `?auditPageSize=` controls
that head (default `Insufficiency:DefaultAuditPageSize`, 50; `0` = the whole trail).

```json
{
  "insufficiency": { "id": "…", "status": "FollowUp2Issued", "attempts": [ … ], "…": "…" },
  "nextAction": "record-call",
  "audit": { "totalCount": 12, "page": 1, "pageSize": 50, "totalPages": 1,
             "hasMore": false, "unpaged": false, "truncated": false,
             "entries": [ { "action": "raised", "actor": "internal-service", "…": "…" } ] }
}
```

`nextAction` is a closed vocabulary so the front-end can switch on it: `raise`, `send-message`,
`record-call`, `await-response`, `review-corrections`, `qa-review`, `closed`.

### Triage — assignment and mark

Two operator concepts that sit **outside** the lifecycle. Neither moves the status the applicant
sees, both are audited, and both are allowed on closed items so the desk can annotate history.

```bash
# take it / hand it over
curl -X POST http://localhost:5083/api/insufficiencies/$ID/assign \
  -H "Authorization: Bearer $AGENT_TOKEN" -H 'Content-Type: application/json' \
  -d '{"agentId":"EMP-1001","note":"picked up from the shared queue"}'

# back to the shared queue (?note= is optional)
curl -X DELETE "http://localhost:5083/api/insufficiencies/$ID/assignment?note=shift%20ended" \
  -H "Authorization: Bearer $AGENT_TOKEN"

# triage chip
curl -X POST http://localhost:5083/api/insufficiencies/$ID/mark \
  -H "Authorization: Bearer $AGENT_TOKEN" -H 'Content-Type: application/json' \
  -d '{"mark":"UnderReview","note":"chasing the employment letter"}'

curl -X DELETE http://localhost:5083/api/insufficiencies/$ID/mark \
  -H "Authorization: Bearer $AGENT_TOKEN"
```

| Mark | Meaning |
|---|---|
| `None` | no mark (the default state) |
| `Acknowledged` | an agent read it and took it into their day |
| `UnderReview` | actively being worked — calling, chasing evidence |
| `Flagged` | escalated for a supervisor: the gap or the contact details look wrong |

`None` is rejected by `POST …/mark` (use the `DELETE` to clear); clearing keeps the earlier note in the
trail. Each call returns the refreshed `InsufficiencyResponse` and writes exactly one audit line
(`assigned`, `assignment-cleared`, `marked`, `mark-cleared`) in the same transaction as the change.
Assignee is a free-text agent code (IdentityEngine's `employeeCode`, max 100 chars); notes are trimmed
and capped at 1000 characters.

| Failure | Code | HTTP |
|---|---|---|
| unknown insufficiency id | `insufficiency_not_found` | 404 |
| already assigned to that agent / already marked that way | `owner_unchanged` | 409 |
| nothing to clear (no assignment / no mark) | `conflict` | 409 |
| `mark: 0`, an unknown mark, an agent id over 100 chars | `validation_failed` | 400 |

The row carries a `rowversion`, so a write that races another write — a second agent, or the clock
sweep touching the same row — comes back as `conflict` (409) with *"The record was modified by another
user"*. Every triage call is a read-then-write of two small columns, so retrying it once is safe and is
what the desk should do.

The actor on the line is the JWT subject (`EMP-1001`), never a claim in the body, so a caller cannot
rewrite who did it.

### Audit trail — `GET /api/insufficiencies/{id}/audit`

The append-only trail, **oldest line first** — the order a reviewer reads it in. Filters: `action`
(repeated or comma list), `from` / `to` (ISO-8601 timestamps), `page`, `pageSize` (`0` = all lines) and
`all=true`. Paging defaults to `Insufficiency:DefaultAuditPageSize` (50) and clamps to `MaxPageSize`.

```bash
curl -G http://localhost:5083/api/insufficiencies/$ID/audit \
  -H "Authorization: Bearer $ADMIN_TOKEN" \
  -d action=assigned -d action=marked -d pageSize=50
```

```json
{
  "insufficiencyId": "…", "caseId": "…",
  "totalCount": 7, "page": 1, "pageSize": 50, "totalPages": 1,
  "hasMore": false, "unpaged": false, "truncated": false,
  "entries": [
    { "id": "…", "action": "raised", "toStatus": "Identified",
      "actor": "internal-service", "occurredAt": "2026-03-02T08:00:00+00:00",
      "note": "Employment letter missing" },
    { "id": "…", "action": "status-changed", "fromStatus": "Identified",
      "toStatus": "RaisedToApplicant", "actor": "internal-service",
      "occurredAt": "2026-03-02T08:00:05+00:00" },
    { "id": "…", "action": "marked", "actor": "EMP-1001",
      "occurredAt": "2026-03-09T09:12:00+00:00",
      "note": "chasing the employment letter · UnderReview" }
  ]
}
```

Null fields (`fromStatus`, `toStatus`, `attemptNumber`, `evidenceId`, `note`) are omitted, and a `marked`
line keeps the mark in the note after the note's own text and a `·`, so the chip a reviewer saw is
recoverable from the trail alone.

Actions: `raised`, `status-changed`, `attempt-recorded`, `notification-dispatched`,
`notification-outcome`, `evidence-attached`, `assigned`, `assignment-cleared`, `marked`,
`mark-cleared`, `sla-band-changed`, `clock-paused`, `clock-resumed`, `clock-closed`. The vocabulary is
closed and append-only: a value is never renamed, so a report can branch on it.

`truncated` equals `hasMore` here: the trail is never capped server-side, so the only way lines are
"missing" is that they sit on a later page. Ask for the last page (or `pageSize=0`) to read all of it.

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

