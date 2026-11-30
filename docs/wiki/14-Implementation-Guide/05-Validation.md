# 05 · Validation — insufficiencies, follow-ups and evidence

> **Engine:** `OptimaFY.InsuffEngine` · **Gateway prefix:** `/api/insufficiencies`,
> `/api/insufficiency-sla-profiles` · **Direct host (internal):** `http://127.0.0.1:5083` ·
> **Swagger:** `/swagger`
>
> Business flow: while the checks run, the validation agent finds something missing and the case waits on
> the applicant. That waiting period is an **insufficiency**: a 21-working-day response window, a
> seven-step follow-up plan (email → email → call → call → call → sms → whatsapp), the evidence the agent
> collected and an append-only audit trail. This is the busiest engine for the IMT worklist, so most of
> this page is about that screen. Every route below is the real contract — request and response.

## Routes

| Method | Path | Policy | Screen |
|---|---|---|---|
| `GET` | `/api/insufficiencies` | any authenticated user | IMT worklist |
| `GET` | `/api/insufficiencies/clocks` | any authenticated user | live clock strip |
| `GET` | `/api/insufficiencies/case/{caseId}` | any authenticated user | case detail → insufficiencies tab |
| `GET` | `/api/insufficiencies/{id}` | any authenticated user | one item with its attempts |
| `GET` | `/api/insufficiencies/{id}/detail` | any authenticated user | 360 view + next action + audit head |
| `GET` | `/api/insufficiencies/{id}/clock` | any authenticated user | countdown card |
| `GET` | `/api/insufficiencies/{id}/follow-ups` | any authenticated user | follow-up log |
| `GET` | `/api/insufficiencies/{id}/audit` | any authenticated user | audit trail |
| `POST` | `/api/insufficiencies/{id}/assign` | `validation_agent` | assign the item |
| `DELETE` | `/api/insufficiencies/{id}/assignment` | `validation_agent` | clear the owner |
| `POST` | `/api/insufficiencies/{id}/mark` | `validation_agent` | triage chip |
| `DELETE` | `/api/insufficiencies/{id}/mark` | `validation_agent` | clear the chip |
| `POST` | `/api/insufficiencies/{id}/attempts` | `validation_agent` | record an attempt outcome |
| `POST` | `/api/insufficiencies/{id}/follow-ups` | `validation_agent` | issue the next follow-up now |
| `POST` | `/api/insufficiencies/{id}/call-attempts` | `validation_agent` | telephone follow-up **with evidence** (multipart) |
| `POST` | `/api/insufficiencies/{id}/attempts/{n}/evidence` | any authenticated user | attach evidence later (multipart) |
| `GET` | `/api/insufficiencies/{id}/attempts/{n}/evidence/{evidenceId}` | any authenticated user | download one file |
| `POST` | `/api/insufficiencies/{id}/resolve` | `validation_agent` | applicant supplied everything |
| `POST` | `/api/insufficiencies/{id}/return` | `applicant` | "I have uploaded the documents" |
| `POST` | `/api/insufficiencies/{id}/handover-to-qa` | `imt_agent`, `team_leader`, `admin` | early QA handover |
| `POST` | `/api/insufficiencies/{id}/expire` | `internal` key | close the plan (the sweeper does this) |
| `POST` | `/api/insufficiencies/sweep` | `internal` key | manual clock pass |
| `GET`/`PUT`/`DELETE` | `/api/insufficiency-sla-profiles…` | read: any user; write: `admin` | per-customer service levels |

`POST /api/insufficiencies` (raise one) is **internal**: CaseEngine raises insufficiencies, agents do not
create them from the UI.

## The worklist

`GET /api/insufficiencies` — every filter is optional, and the repeatable ones are sent as repeated keys
(`?status=RaisedToApplicant&status=FollowUp1Issued`).

| Parameter | Type | Notes |
|---|---|---|
| `caseId` | GUID | One case's items |
| `customerId` | string | Per-customer view |
| `referenceNumber` | string | Contains match |
| `status` | enum[] | `Identified`, `RaisedToApplicant`, `FollowUp1Issued`, `FollowUp2Issued`, `ResponseReceived`, `Resolved`, `Returned`, `FulfilmentUnsuccessful`, `HandedToQa` |
| `band` | enum[] | `Green`, `Amber`, `Red`, `Purple`, `Black` |
| `type` | enum[] | `MissingDocuments`, `MissingData`, `MissingDocumentAndData` |
| `mark` | enum[] | `None`, `Acknowledged`, `UnderReview`, `Flagged` |
| `channel` | enum[] | Channel of the **next** planned attempt: `Email`, `Sms`, `Call`, `WhatsApp` |
| `assignedTo` | string | Owner agent id |
| `unassigned` | bool | Only items nobody owns |
| `open` | bool | Only items still open |
| `raisedFrom`, `raisedTo` | `yyyy-MM-dd` | Raised-date range |
| `dueFrom`, `dueTo` | `yyyy-MM-dd` | Window-end range |
| `sort` | string | `raisedAt` (default), `dueDate`, `remainingDays`, `referenceNumber`, `status`, `lastEvaluatedAt` |
| `order` | string | `asc` / `desc` |
| `page`, `pageSize` | int | Default from configuration (25); `pageSize=0` **or** `all=true` returns everything, up to `MaxWorklistRows` (1000) |
| `all` | bool | Alias of `pageSize=0` |

```http
GET /api/insufficiencies?status=RaisedToApplicant&status=FollowUp1Issued&band=Amber&open=true&page=1&pageSize=25
Authorization: Bearer eyJ...
```

```json
{
  "items": [
    {
      "id": "9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b",
      "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
      "referenceNumber": "PSV-2026-000148",
      "customerId": "CUST-9",
      "applicantName": "Noor Al-Harbi",
      "type": "MissingDocuments",
      "reason": "Employment letter missing the employer stamp.",
      "status": "FollowUp1Issued",
      "isOpen": true,
      "slaProfileName": "Default",
      "usesDefaultProfile": true,
      "band": "Amber",
      "clockState": "Running",
      "elapsedWorkingDays": 11.4,
      "remainingWorkingDays": 9.6,
      "percentUsed": 54.3,
      "windowExpired": false,
      "raisedAt": "2026-11-18T07:10:00+00:00",
      "windowEndsAt": "2026-12-09T17:00:00+00:00",
      "resolvedAt": null,
      "lastEvaluatedAt": "2026-11-30T09:00:00+00:00",
      "attemptCount": 1,
      "attemptsRemaining": 6,
      "nextAttemptNumber": 2,
      "nextAttemptChannel": "Email",
      "nextAttemptDueAt": "2026-11-29T08:00:00+00:00",
      "evidenceCount": 0,
      "assignedTo": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21",
      "assignedAt": "2026-11-18T07:12:00+00:00",
      "mark": "Acknowledged",
      "markNote": "Called, no answer.",
      "markedAt": "2026-11-19T10:00:00+00:00",
      "markedBy": "EMP-3001"
    }
  ],
  "page": 1,
  "pageSize": 25,
  "totalCount": 1,
  "totalPages": 1,
  "hasMore": false,
  "unpaged": false,
  "truncated": false,
  "totals": {
    "total": 1,
    "open": 1,
    "expired": 0,
    "unassigned": 0,
    "marked": 1,
    "byBand": { "Amber": 1 },
    "byStatus": { "FollowUp1Issued": 1 }
  }
}
```

Two fields keep the grid honest:

- **`totals`** describes the **whole filtered set**, not the page — that is what the dashboard chips render.
- **`truncated: true`** means more rows matched than the engine evaluates in one call (the
  `MaxWorklistRows` cap). Warn the user ("narrow the filters") instead of implying completeness: the
  counts then describe the evaluated slice only.

`clockState` is `Running`, `Paused`, `Expired` or `Closed`. `band` follows the thresholds: green ≤ 9,
amber ≤ 13, red ≤ 17, purple ≤ 21 working days, black beyond.

### The clock strip

`GET /api/insufficiencies/clocks?customerId=CUST-9&includeClosed=false` → a **bare array** of
`InsufficiencyClockResponse`:

```http
GET /api/insufficiencies/clocks?customerId=CUST-9&includeClosed=false
Authorization: Bearer eyJ...
```

```json
[
  {
    "insufficiencyId": "9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b",
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "customerId": "CUST-9",
    "slaProfile": "Default",
    "usesDefaultProfile": true,
    "status": "FollowUp1Issued",
    "state": "Running",
    "band": "Amber",
    "elapsedWorkingDays": 11.4,
    "remainingWorkingDays": 9.6,
    "remainingWorkingHours": 76.8,
    "remainingWorkingMinutes": 4608,
    "percentUsed": 54.3,
    "responseWindowWorkingDays": 21,
    "thresholds": { "greenMax": 9, "amberMax": 13, "redMax": 17, "purpleMax": 21 },
    "startedAt": "2026-11-18T07:10:00+00:00",
    "windowEndsAt": "2026-12-09T17:00:00+00:00",
    "expired": false,
    "pausedAt": null,
    "closedAt": null,
    "nextAttemptNumber": 2,
    "nextAttemptDueAt": "2026-11-29T08:00:00+00:00",
    "attemptsRemaining": 6,
    "evaluatedAt": "2026-11-30T09:00:00+00:00",
    "nextAttemptChannel": "Email",
    "followUpPlan": ["Email", "Email", "Call", "Call", "Call", "Sms", "WhatsApp"],
    "evidenceCount": 0
  }
]
```

Sorted most urgent first. Poll every 60 s, colour the chip by `band`, and use `followUpPlan` to preview the
seven steps without another call.


## One item

### `GET /api/insufficiencies/{id}` — the aggregate

```http
GET /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b
Authorization: Bearer eyJ...
```

Envelope with `InsufficiencyResponse` (abridged here; Swagger has every field):

```json
{
  "id": "9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b",
  "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
  "referenceNumber": "PSV-2026-000148",
  "customerId": "CUST-9",
  "type": "MissingDocuments",
  "reason": "Employment letter missing the employer stamp.",
  "status": "FollowUp1Issued",
  "raisedAt": "2026-11-18T07:10:00+00:00",
  "windowEndsAt": "2026-12-09T17:00:00+00:00",
  "resolvedAt": null,
  "attemptCount": 1,
  "nextAttemptDueAt": "2026-11-29T08:00:00+00:00",
  "isOpen": true,
  "clock": { },
  "attempts": [ ],
  "applicantEmail": "noor@example.com",
  "applicantPhone": "+966500000000",
  "applicantName": "Noor Al-Harbi",
  "locale": "en",
  "followUpPlan": ["Email", "Email", "Call", "Call", "Call", "Sms", "WhatsApp"],
  "evidenceCount": 0,
  "assignedTo": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21",
  "assignedAt": "2026-11-18T07:12:00+00:00",
  "assignedBy": "EMP-1001",
  "mark": "Acknowledged",
  "markNote": "Called, no answer.",
  "markedAt": "2026-11-19T10:00:00+00:00",
  "markedBy": "EMP-3001"
}
```

`clock` is the same `InsufficiencyClockResponse` as the strip; `attempts` is the follow-up log array.

### `GET /api/insufficiencies/{id}/clock` — the countdown card

```http
GET /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/clock
Authorization: Bearer eyJ...
```

Envelope with the single `InsufficiencyClockResponse` (same object the clock strip returns for that row):
`band`, `state`, `remainingWorkingDays`, `percentUsed`, `thresholds`, `followUpPlan`, `nextAttemptDueAt`.

### `GET /api/insufficiencies/{id}/detail` — the 360 view

```http
GET /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/detail?auditPageSize=10
Authorization: Bearer eyJ...
```

```json
{
  "insufficiency": { },
  "nextAction": "Issue follow-up 2 (email) - due 29/11 08:00.",
  "audit": { "totalCount": 7, "page": 1, "pageSize": 10, "totalPages": 1, "entries": [ ] }
}
```

`nextAction` is a ready-made sentence the engine computes from the plan and the clock — render it as the
detail header's subtitle rather than re-deriving it in the browser. `?auditPageSize=` controls the audit
head (default from configuration).

### `GET /api/insufficiencies/{id}/follow-ups` — the log

```http
GET /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/follow-ups
Authorization: Bearer eyJ...
```

Bare object (no envelope):

```json
{
  "insufficiencyId": "9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b",
  "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
  "referenceNumber": "PSV-2026-000148",
  "status": "FollowUp1Issued",
  "windowEndsAt": "2026-12-09T17:00:00+00:00",
  "attemptCount": 1,
  "attemptsRemaining": 6,
  "nextAttemptDueAt": "2026-11-29T08:00:00+00:00",
  "nextAttemptChannel": "Email",
  "plan": ["Email", "Email", "Call", "Call", "Call", "Sms", "WhatsApp"],
  "evidenceCount": 0,
  "entries": [
    {
      "attemptNumber": 1,
      "channel": "Email",
      "status": "Performed",
      "outcome": "Sent",
      "scheduledFor": "2026-11-18T08:00:00+00:00",
      "performedAt": "2026-11-18T08:00:04+00:00",
      "performedBy": "system",
      "notes": null,
      "recipient": "noor@example.com",
      "notificationId": "1c2d3e4f-5a6b-4c7d-8e9f-0a1b2c3d4e5f",
      "templateKey": "insufficiency.raised",
      "providerMessageId": "sim-000123",
      "evidenceRequested": true,
      "calledNumber": null,
      "callDurationSeconds": null,
      "evidence": []
    }
  ]
}
```

### `GET /api/insufficiencies/{id}/audit`

```http
GET /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/audit?action=assigned&action=marked&pageSize=50
Authorization: Bearer eyJ...
```

Bare object with the trail, oldest first:

```json
{
  "insufficiencyId": "9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b",
  "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
  "totalCount": 7,
  "page": 1,
  "pageSize": 50,
  "totalPages": 1,
  "hasMore": false,
  "unpaged": false,
  "truncated": false,
  "entries": [
    {
      "id": "a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d",
      "insufficiencyId": "9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b",
      "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
      "action": "attempt-recorded",
      "fromStatus": "RaisedToApplicant",
      "toStatus": "FollowUp1Issued",
      "actor": "system",
      "occurredAt": "2026-11-18T08:00:04+00:00",
      "attemptNumber": 1,
      "evidenceId": null,
      "note": "Email sent to noor@example.com."
    }
  ]
}
```

Filters: `action[]` (`raised`, `status-changed`, `attempt-recorded`, `notification-dispatched`,
`notification-outcome`, `evidence-attached`, `assigned`, `assignment-cleared`, `marked`, `mark-cleared`,
`sla-band-changed`, `clock-paused`, `clock-resumed`, `clock-closed`), `from`, `to` (ISO timestamps),
`page`, `pageSize`, `all=true`. Oldest line first — the order a reviewer reads it.


## Working an item

Every mutation below returns the updated `InsufficiencyResponse` in the envelope, so refresh the detail
pane from the response instead of re-fetching.

### Assign and un-assign

```http
POST /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/assign
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{ "agentId": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21", "note": "Taking this one." }
```

`note` is optional and lands in the audit trail. To clear the owner:

```http
DELETE /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/assignment
Authorization: Bearer eyJ...
```

Both answer 200 + the updated `InsufficiencyResponse`. `409 owner_unchanged` when it is already that agent,
`409 conflict` when there is no assignment to clear — the code in `status.description` tells them apart.

### Triage mark

```http
POST /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/mark
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{ "mark": "UnderReview", "note": "Chasing the employer by phone." }
```

```http
DELETE /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/mark
Authorization: Bearer eyJ...
```

`mark` is one of `None`, `Acknowledged`, `UnderReview`, `Flagged`. `DELETE` clears it (409 `conflict` if
nothing is marked — treat as success). Both answer 200 + item. The mark is an operator hint, not a state:
it never changes `status`. An unknown value is `400 validation_failed` (field `mark`).

### Record an attempt outcome

```http
POST /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/attempts
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{ "attemptNumber": 2, "outcome": "Answered", "notes": "Applicant will email the letter today." }
```

200 with the updated item; `attempts` now carries the new entry. Failures:

| HTTP | `status.description` |
|---|---|
| 409 | `attempt_out_of_sequence: …` — not the next step due |
| 409 | `attempt_already_performed: …` — that step was already recorded |
| 400 | `back_dating_not_allowed: …` — the claimed time is too far in the past |
| 400 | `insufficiency_closed: …` — the item is resolved/returned/expired |
| 400 | `validation_failed` — `outcome` is not `Answered`, `NoAnswer`, `WrongNumber`, `PromisedToSubmit` |

### Issue the next follow-up now

```http
POST /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/follow-ups
Authorization: Bearer eyJ...
```

No body. Records the next planned attempt as performed and lets NotificationEngine send it
(email/sms/whatsapp; a `Call` step has no transport, so it is scheduled for an agent). `409
insufficiency_not_due` when the step is not due yet; `400 insufficiency_closed` when the item is closed.
200 with the updated item.

### Telephone follow-up with evidence (multipart)

One request writes the attempt **and** its proof, so the log can never show a call without the screenshot
that justifies it.

```http
POST /api/insufficiencies/{id}/call-attempts
Content-Type: multipart/form-data; boundary=...

attemptNumber=2
outcome=Answered
calledNumber=+966500000000
durationSeconds=95
notes=Applicant confirmed the letter was sent
evidenceNotes=WhatsApp screenshot 30/11
evidence=@screenshot.png
```

| Field | Required | Notes |
|---|---|---|
| `attemptNumber` | yes | Next step in the plan |
| `outcome` | yes | `Answered`, `NoAnswer`, `WrongNumber`, `PromisedToSubmit` (anything else → 400 listing them) |
| `calledNumber` | no | What was dialled |
| `durationSeconds` | no | Integer |
| `notes` | no | Free text for the audit trail |
| `evidenceNotes` | no | Applied to every file in the request |
| file fields | no | Any file field name works (the whole form's files are read); 0–10 files |

Limits from `Insufficiency` configuration: **10 MB per file**, **10 files per attempt**, content types
`image/jpeg`, `image/png`, `image/webp`, `application/pdf`. Violations answer 422 `document_too_large` /
`document_type_not_allowed` / `document_limit_exceeded`.

Response: the updated `InsufficiencyResponse`.


### Attach evidence later

`POST /api/insufficiencies/{id}/attempts/{attemptNumber}/evidence` — same multipart shape, but only
`notes` and files. Returns the created `InsufficiencyEvidenceResponse`:

```json
{
  "id": "5b4c3d2e-1f0a-4b9c-8d7e-6f5a4b3c2d1e",
  "fileName": "screenshot.png",
  "contentType": "image/png",
  "sizeBytes": 148223,
  "isImage": true,
  "notes": "WhatsApp screenshot 30/11",
  "uploadedBy": "EMP-3001",
  "uploadedAt": "2026-11-30T09:41:02+00:00"
}
```

### Show evidence

`GET /api/insufficiencies/{id}/attempts/{n}/evidence/{evidenceId}` streams the **file itself** (not JSON)
with `Content-Type` and a `Content-Disposition` filename. Fetch it as a blob and build an object URL — you
cannot put the endpoint in `<img src>` because the bearer header would not be sent (and a token in the
query string is exactly what we avoid).

### Resolve, return, hand over

| Action | Route | Who | Effect |
|---|---|---|---|
| Resolve | `POST /api/insufficiencies/{id}/resolve` | `validation_agent` | `status: Resolved`, clock closed, the case moves on |
| Return | `POST /api/insufficiencies/{id}/return` | `applicant` | Applicant reports the documents are uploaded: `status: Returned` |
| Hand to QA | `POST /api/insufficiencies/{id}/handover-to-qa` | `imt_agent`, `team_leader`, `admin` | Closes the plan and hands the case to QA early |

```http
POST /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/resolve
Authorization: Bearer eyJ...
```

```http
POST /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/return
Authorization: Bearer eyJ...
```

```http
POST /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/handover-to-qa
Authorization: Bearer eyJ...
```

All three take no body and answer 200 with the updated item:

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "id": "9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b",
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "type": "MissingDocuments",
    "reason": "Employment letter missing the employer stamp.",
    "status": "Resolved",
    "isOpen": false,
    "raisedAt": "2026-11-18T07:10:00+00:00",
    "windowEndsAt": "2026-12-09T17:00:00+00:00",
    "resolvedAt": "2026-11-30T09:55:10+00:00",
    "attemptCount": 2,
    "nextAttemptDueAt": null,
    "evidenceCount": 1
  }
}
```

`409 insufficiency_closed` when it is already closed; `422 status_not_allowed` when the item's current status
cannot take that action. The case stage follows on the event hop — refetch the case afterwards.

## Service-only routes (never from the browser)

These three require the `internal` scheme (`X-Internal-Api-Key` + the `internal` role claim). CaseEngine
calls the first; the clock sweeper inside the host calls the others. They are documented so an agent UI
recognises them in Swagger and does not try.

```http
POST /api/insufficiencies/
X-Internal-Api-Key: <InternalAuth:ApiKey>
Content-Type: application/json

{
  "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
  "referenceNumber": "PSV-2026-000148",
  "type": "MissingDocuments",
  "reason": "Employment letter missing the employer stamp.",
  "customerId": "CUST-9",
  "applicantEmail": "noor@example.com",
  "applicantPhone": "+966500000000",
  "applicantName": "Noor Al-Harbi",
  "locale": "en",
  "ownerAgentId": "0b9f3a6e-2f4e-4c31-9c4d-6f2a9f6f1b21"
}
```

**201** with the created `InsufficiencyResponse`; `409 insufficiency_already_open` when that case already
has an open item.

| Route | Body | Response |
|---|---|---|
| `POST /api/insufficiencies/{id}/expire` | — | 200 with the item: `HandedToQa` when the window has expired, `FulfilmentUnsuccessful` when the seven attempts ran out with time left; `400 insufficiency_not_due: The response window is still open.` otherwise |
| `POST /api/insufficiencies/sweep` | — | 200 with a **bare integer**: the number of clock changes in that pass |

## Per-customer service levels

| Method | Path | Who | Body / response |
|---|---|---|---|
| `GET` | `/api/insufficiency-sla-profiles?includeInactive=false` | any user | array of `InsufficiencySlaProfileResponse` |
| `GET` | `/api/insufficiency-sla-profiles/{customerId}` | any user | envelope with the profile (404 `sla_profile_not_found`) |
| `PUT` | `/api/insufficiency-sla-profiles/{customerId}` | `admin` | request below; envelope with the profile |
| `DELETE` | `/api/insufficiency-sla-profiles/{customerId}` | `admin` | deactivates the profile |

```json
{
  "name": "CUST-9 standard",
  "responseWindowWorkingDays": 21,
  "greenMaxWorkingDays": 9,
  "amberMaxWorkingDays": 13,
  "redMaxWorkingDays": 17,
  "purpleMaxWorkingDays": 21,
  "pauseWindowWhileReviewing": true
}
```

```http
PUT /api/insufficiency-sla-profiles/CUST-9
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "id": "7d6c5b4a-3e2f-4a1b-9c8d-7e6f5a4b3c2d",
    "customerId": "CUST-9",
    "name": "CUST-9 standard",
    "responseWindowWorkingDays": 21,
    "thresholds": { "greenMax": 9, "amberMax": 13, "redMax": 17, "purpleMax": 21 },
    "pauseWindowWhileReviewing": true,
    "isActive": true,
    "createdAt": "2026-11-01T08:00:00+00:00",
    "updatedAt": "2026-11-30T09:41:02+00:00",
    "followUpPlan": ["Email", "Email", "Call", "Call", "Call", "Sms", "WhatsApp"]
  }
}
```

```http
GET /api/insufficiency-sla-profiles?includeInactive=false
Authorization: Bearer eyJ...
```

Bare array of that object. `GET /api/insufficiency-sla-profiles/{customerId}` returns one in the envelope and
answers **404 `sla_profile_not_found`** for an unknown customer.

```http
DELETE /api/insufficiency-sla-profiles/CUST-9
Authorization: Bearer eyJ...
```

Deactivates (never deletes) the profile and answers 200 with it, `isActive: false`. Cases on that customer
fall back to the default profile from then on.

Validation: the maxima must ascend and stay inside the window, otherwise 400 `sla_profile_invalid` with the
offending pair named.

## Error cases

| HTTP | Code | When |
|---|---|---|
| 400 | `validation_failed` | Bad query value (`?status=NotAStatus`), bad date, missing form field |
| 400 | `insufficiency_closed`, `back_dating_not_allowed`, `insufficiency_not_due` | The action contradicts the item's state |
| 404 | `insufficiency_not_found` | Unknown id |
| 409 | `insufficiency_already_open` | A second open insufficiency on the same case |
| 409 | `attempt_out_of_sequence`, `attempt_already_performed` | Follow-up numbering |
| 409 | `conflict` | Rowversion clash or "nothing to clear" — reload and retry once |
| 422 | `document_too_large`, `document_type_not_allowed`, `document_limit_exceeded`, `status_not_allowed` | Upload and mark rules |

## React notes

1. **The worklist is the product.** Filters live in the URL, `totals` comes from the response (not the
   page), and the `truncated` warning is shown whenever it is true.
2. **Never compute the clock.** `remainingWorkingDays`, `percentUsed`, `band` and `windowEndsAt` all come
   from the server's working-day calendar (holidays included). Display them; do not subtract dates.
3. **`nextAction` is copy.** Render the string from `/detail` in the header instead of composing your own
   sentence from `nextAttemptChannel` / `nextAttemptDueAt`.
4. **Uploads need progress and cancellation.** 10 MB × 10 files over a VPN is slow: use
   `AbortController`, show per-file progress, and disable the submit until every file has finished.
5. **Evidence previews use object URLs** and must be revoked on unmount.
6. **After resolve/return, refetch the case.** The insuff status drives the case stage (`Pending` →
   `UnderReview`), and that transition happens on the event hop, not inside this response.

