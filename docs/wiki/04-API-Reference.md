# API reference

Every host exposes the same envelope, so clients only parse one shape:

```json
{ "success": true, "status": { "code": 200, "description": "OK" }, "value": { } }
```

Failures use the same envelope with `success: false`, a `validationErrors` array when the rejection is
field-level, and `status.description` set to `"{code}: {message}"`. The HTTP status comes from
`ErrorCodes.ToStatusCode` (`validation_failed` → 400, `forbidden` → 403, `not_found` → 404,
`owner_unchanged` → 409, `insufficiency_closed` → 422, `no_agent_available` → 503, …). Swagger UI is
available at `/swagger` on every host.

> **Building the front-end?** Start with the [implementation guide](14-Implementation-Guide). It has one
> page per engine written for a React developer — TypeScript types, request/response examples and the
> errors worth handling — and this page stays the exhaustive contract behind it.

A few endpoints answer the bare payload instead of the envelope (the paged case list, the per-case spoke
and SLA arrays, the InsuffEngine reads and the sweep counter).

**[Contract detail](#contract-detail)** below is the enumerable half of this page: the wire conventions,
every enum's wire spelling, the catalogue of error codes with the message the server sends, and per
interface the request shape, the success payload and every failure path.

## CaseEngine — `:5081`

| Method | Path | Policy | Purpose |
|---|---|---|---|
| POST | `/api/cases/` | Applicant | Submit a case |
| POST | `/api/cases/intake` | Applicant | 1..N intake: base64 documents, validated, pinned and dispatched |
| GET | `/api/cases/{caseId}` | BusinessUser | Read one case with its checks |
| GET | `/api/cases/by-reference/{reference}` | BusinessUser | Read by `MMYYYY-{SHORT}-NNNNNN` (customer short name = `Client.ClientCode`, or `GEN`; sequence resets on 1 January) |
| GET | `/api/cases/` | ValidationAgent | Paged list (`stage`, `ownerAgentId`, `applicantId`, `open`, `page`, `pageSize`) |
| POST | `/api/cases/{caseId}/assign` | ValidationAgent | Assign or reassign an owner |
| POST | `/api/cases/{caseId}/activate` | ValidationAgent | Shortcut for the `Activate` transition |
| POST | `/api/cases/{caseId}/transitions/{trigger}` | BusinessUser | Any legal transition |
| POST | `/internal/cases/{caseId}/checks/{checkCode}/result` | InternalService | A check reports a terminal result |
| POST | `/internal/cases/{caseId}/spokes/{spoke}/result` | InternalService | Legacy alias: `spoke` is mapped onto its check code |
| POST | `/internal/cases/intake` | InternalService | Same pipeline as `/api/cases/intake`, called by OptimumCore on the applicant's behalf |
| GET | `/internal/cases/by-applicant/{applicantId}/by-reference/{referenceNumber}` | InternalService | One case of one applicant; another applicant's reference answers 404 |
| GET | `/internal/cases/by-applicant/{applicantId}` | InternalService | The applicant's case list for the dashboard and profile lock |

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
`AcceptCorrections`, `MarkSufficient`, `Finalise`, `HandToQa`; the optional body is
`{ "reason": "..." }` and is mandatory for the transitions listed in
[Case lifecycle](03-Case-Lifecycle#transitions).

### The 1..N intake — `POST /api/cases/intake`

```jsonc
{
  "applicantId": "APP-1001", "applicantName": "Katherine Johnson",
  "applicantEmail": "katherine@example.com", "applicantPhone": "+966500000000",
  "clientCode": "ACME",                         // mandatory: a case is never unpinned
  "packageCode": "PACK_STD",                    // optional: the client's active package if omitted
  "selectedOptionalChecks": ["DEGREE"],         // optional members the applicant chose (and pays for, D4)
  "requestedChecks": [],                        // explicit codes instead of the package selection
  "freeText": "I also need my degree attested", // matched against the client's keywords (D5)
  "documents": [
    { "checkCode": "SALARY", "fileName": "salary.pdf", "contentType": "application/pdf",
      "contentBase64": "JVBERi0xLjQK…", "values": { "employeeName": "Katherine Johnson" } }
  ]
}
```

The pipeline is **resolve → validate → create → pin → dispatch**:

1. OptimumCore's resolve names the checks, their families, versions, fingerprints and schemas (D2).
2. Each check needs at least one document (`400 intake_document_missing`); documents must be PDF, JPEG or PNG
   (`400 document_type_not_allowed`), decode as base64 and be ≤ 5 MiB (`400 document_too_large`), and an
   intake may carry ≤ 20 (`400 document_limit_exceeded`).
3. The values are validated against the check's frozen schema; failures come back per field, prefixed with the
   check code (`validation_failed`, e.g. `SALARY.employeeName`).
4. Only then is the case created, pinned to the workflow/package/check fingerprints and activated — so it
   dispatches one `spoke.checks-started` command per check and answers **201** `CaseResponse` carrying
   `packageCode`, `packageVersion`, `packagePrice`, `packageCurrency` and `quoteTotal`.

A refusal writes nothing: every failure above is answered before the case row exists. The acknowledgement to
the applicant is a `notification.requested` in the same outbox transaction (`case.intake-received`).

## Checks (`SpokeEngine` host) — `:5082`

The host keeps its project name (`OptimaFY.SpokeEngine`), its classes and its error codes, while the API
surface speaks **checks**: the canonical prefix is `/api/checks`. The old `/api/spokes/**` paths and the
`/{spoke}` legacy routes remain as deprecated aliases with identical handlers.

| Method | Path | Policy | Purpose |
|---|---|---|---|
| GET | `/api/checks/case/{caseId}` | BusinessUser | Every check of a case (1..N) |
| POST | `/api/checks/{caseId}/checks/{checkCode}/mlr-gap` | ValidationAgent | Record an MRL gap reason |
| POST | `/api/checks/{caseId}/checks/{checkCode}/mlr-met` | ValidationAgent | Record that the MRL was met |
| POST | `/api/checks/{caseId}/checks/{checkCode}/corrections` | ValidationAgent | Attach corrections |
| POST | `/api/checks/{caseId}/checks/{checkCode}/verify` | InternalService | Mark verified |
| POST | `/api/checks/{caseId}/checks/{checkCode}/complete` | InternalService | Complete the check and report the result |
| `/api/spokes/**` | as above | as above | Deprecated aliases: same six routes under the old prefix |
| POST | `/api/spokes/{caseId}/{spoke}/…` | as above | Deprecated legacy aliases (`Education`/`Employment`/`Certification`) |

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
| `band` | `Green`, `Amber`, `Red`, `Purple`, `Black` | computed from the clock, not stored; `Black` is past the purple threshold — the breach band |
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
Assignee is a free-text agent code (OptimumCore's `employeeCode`, max 100 chars); notes are trimmed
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
| POST | `/api/sla/{caseId}` | InternalService | Start the clocks for a case (`{ referenceNumber, kind, customerId? }`) |
| POST | `/api/sla/{caseId}/stage/{stage}` | InternalService | Apply the customer's pause rules for a case stage (idempotent) |
| POST | `/api/sla/{caseId}/pause/{kind}` | InternalService | Pause a clock (waiting on the applicant) |
| POST | `/api/sla/{caseId}/resume/{kind}` | InternalService | Resume a clock from its remainder |
| POST | `/api/sla/{caseId}/reopen/{kind}` | InternalService | Restart a closed clock with what it had left |
| POST | `/api/sla/{caseId}/evaluate/{kind}` | BusinessUser | Evaluate now, raise a breach event if due |
| POST | `/api/sla/{caseId}/close/{kind}` | InternalService | Close one clock |
| POST | `/api/sla/{caseId}/close` | InternalService | Close all clocks |

Each clock carries its own snapshot of the client's TAT agreement (`unit`, `target`, `thresholds`,
working week, `pauseStages`) — see [07 · Timers & SLA](14-Implementation-Guide/07-Timers-and-SLA).

A background sweeper (`Sla:SweepInterval`, default 5 minutes) evaluates every open clock, so a
breach is raised even when nobody calls the service.

## NotificationEngine — `:5085`

Producers name the notification **type** and supply the token data; the engine owns the wording.

| Method | Path | Policy | Purpose |
|---|---|---|---|
| POST | `/api/notifications/` | InternalService | Send: resolve template → render → persist → dispatch |
| GET | `/api/notifications/{notificationId}` | BusinessUser | One message with its status and provider id |
| GET | `/api/notifications/case/{caseId}` | BusinessUser | Notifications for a case |
| GET | `/internal/notifications/by-recipient?recipient=` | InternalService | One recipient's notification history, newest first (the applicant portal's `/notifications` reads this) |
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

## The retired integration engine (`:5086`)

`OptimaFY.IntegrationEngine` was deleted in C0. It served the CSG handover (`GET /api/integration/csg/`,
`GET /api/integration/csg/{caseId}`, `POST /api/integration/csg/{caseId}/retry`) and an anonymous,
HMAC-signed acknowledgement webhook (`POST /api/integration/csg/webhook`). Nothing published a handover
command and `Csg:BaseUrl` was never set, so the endpoints only ever served a table nobody wrote.

The case now ends inside CaseEngine at `Finalise` → `Finalised`. Port 5086, the
`fy.integration.commands` topic and the `policy.integration` policy are retired with it;
`fy.integration.events` stays reserved for the client-facing egress (R14, `OptimaQB`).

## OptimumCore — `:5087`

| Method | Path | Policy | Purpose |
|---|---|---|---|
| POST | `/api/v1/core/auth/login` | Anonymous | Staff sign-in: `{ "userType": "Internal", "identifier": "EMP-1001", "password": "…" }` → 200 `{ success, message, data: { accessToken, tokenType, expiresAt, user, otp? } }`; `isDev: 1` adds `data.otp` when `OptimumCore:Auth:AllowDevOtpResponse` is on; `Pro` answers 501 `not_implemented`; applicants sign in under `/api/v1/core/applicant` |
| POST | `/api/v1/core/auth/verify-otp` | Anonymous | Redeem a one-time code: `{ "challengeId": "otp_1f3a9c2d", "otp": "605714" }` → the same `SignInResult` envelope |
| GET | `/api/v1/core/auth/password-policy` | Anonymous | `{ "minLength": 10 }` — what the sign-in screen validates against |
| GET | `/api/v1/core/users` | `users.read` | Paged roster (`?search=&roleCode=&orgUnitId=&status=&sortBy=&sortDirection=&pageNumber=&pageSize=`) |
| POST | `/api/v1/core/users` | `users.write` | Create a user → **201**; a second create for the same code/email answers 409 |
| GET | `/api/v1/core/users/{id}` | `users.read` | One user in the v1 row shape |
| PUT | `/api/v1/core/users/{id}` | `users.write` | Edit name, email and branch |
| PUT | `/api/v1/core/users/{id}/roles` | `users.write` | Replace the role set (`{ "roleCodes": ["team_leader"] }`) |
| PATCH | `/api/v1/core/users/{id}/activate` · `/deactivate` | `users.deactivate` | Lifecycle; refused for yourself and for the last active administrator |
| PUT | `/api/v1/core/users/{id}/password` | `users.write` | Set or reset the password (`{ "newPassword": "…" }`) |
| PUT | `/api/v1/core/users/{id}/org-unit` | `users.write` | Set or clear the membership |
| GET | `/api/v1/core/roles` · `/api/v1/core/permissions` | `roles.read` | The catalogue and the permission vocabulary |
| PUT | `/api/v1/core/roles/{code}` | `roles.write` | Create a role or replace its bundle |
| GET | `/api/v1/core/audit` | `audit.read` | Paged audit trail (`?entityType=&entityId=&action=&pageNumber=&pageSize=`) |
| POST | `/api/auth/agent-token` | Anonymous, **403 by default** | Legacy employee-code token — only answers with `OptimumCore:Auth:AllowLegacyEmployeeCodeTokens: true` |
| POST | `/api/auth/applicant-token` | Anonymous, **403 by default** | Legacy IMS token — only answers with `OptimumCore:Auth:AllowApplicantExternalIdTokens: true`; applicants sign in under `/api/v1/core/applicant` |
| POST | `/api/agents/` | Administrator | Register or update an agent |
| GET | `/api/agents/` | BusinessUser | List (`?role=`, `?includeInactive=`) |
| POST | `/api/agents/{agentId}/deactivate` | Administrator | Deactivate |
| GET | `/api/agents/next?role=` | InternalService | Lowest open caseload, used for auto-assignment |
| POST | `/api/core/users` | `users.write` | Register or upsert a user (employee code is the key) |
| GET | `/api/core/users` | `users.read` | Paged roster (`?search=&role=&orgUnitId=&includeInactive=&page=&pageSize=`) |
| GET | `/api/core/users/{id}` | `users.read` | One user |
| POST | `/api/core/users/{id}/deactivate` | `users.deactivate` | Deactivate (refused while leading a unit) |
| PUT | `/api/core/users/{id}/org-unit` | `users.write` | Set or clear the membership |
| PUT | `/api/core/users/{id}/password` | `users.write` | Set or reset a sign-in password (`{ "newPassword": "…" }`); audited as `user.password-changed` |
| GET | `/api/core/roles` | `roles.read` | Roles with their permission bundles |
| PUT | `/api/core/roles/{code}` | `roles.write` | Create a role or replace its bundle |
| GET | `/api/core/permissions` | `roles.read` | Permission vocabulary |
| GET | `/api/core/org-units` | `org.read` | Paged (`?parentId=&level=&search=&includeInactive=`) — `Organization`, `Department`, `Unit`, `Team` |
| GET | `/api/core/org-units/{id}` | `org.read` | One node with member/child/team counts and, for a `Unit`, its calendar (local **and** UTC) |
| POST | `/api/core/org-units` | `org.write` | Create a child unit; a `Unit` needs `{ calendar }` |
| PUT | `/api/core/org-units/{id}` | `org.write` | Rename, set the leader, replace the calendar |
| POST | `/api/core/org-units/{id}/move` | `org.write` | Re-parent; descendant paths follow |
| POST | `/api/core/org-units/{id}/deactivate` · `/activate` | `org.write` | Lifecycle |
| GET · POST · PUT | `/api/v1/core/org-units…` | `org.read` · `org.write` · `org.calendar` | The v1 tree: InsertUpdate, `/{id}/calendar`, `/{id}/parent`, `/{id}/audit`, `/lookup`, `/departments`, `/units` |
| GET · PUT | `/api/v1/core/teams` · `/api/v1/core/users/{id}/teams` | `teams.read` · `teams.write` | Teams and the 1..N membership with its per-team role and reporting line |
| GET | `/api/core/audit` | `audit.read` | Paged audit trail (`?entityType=&entityId=&action=`) |

Token responses carry `accessToken`, `tokenType`, `expiresAt`, `subject` and `roles`, plus one
`permission` claim per grant the roles resolve to (see [OptimumCore](13-OptimumCore)). The `/api/core/*`
routes require a permission rather than a role; `/api/auth/*` and `/api/agents*` keep their original
contracts. OptimumCore
signs with `Jwt:SigningKey` (HS256, key ≥ 32 bytes); every other host validates with the same settings,
so there is no introspection round trip on the hot path.

## Gateway — `:5080`

| Method | Path | Policy | Purpose |
|---|---|---|---|
| GET | `/gateway/routes` | Anonymous | Runtime route table (`name → path → cluster`) |

Twelve path prefixes are proxied — `/api/cases/**` and `/api/applicant/**` → `case-engine`, `/api/checks/**`
and `/api/spokes/**` → `spoke-engine`, `/api/insufficiencies/**` and `/api/insufficiency-sla-profiles/**` →
`insuff-engine`, `/api/sla/**` → `sla-engine`, `/api/notifications/**` → `notification-engine`,
`/api/auth/**`, `/api/agents/**`, `/api/core/**` and `/api/v1/**` → `optimum-core`.
`/api/notification-templates/**` and `/internal/**` have **no** route, so they only work on the owning
service's port (see the *Gateway* section of the contract detail below).
The gateway forwards headers untouched — including `Authorization` and `X-Internal-Api-Key` — and enforces
no policy of its own, so authorisation stays with the owning service. `GET /gateway/routes` is generated
from `ReverseProxy:Routes`, so it lists exactly the twelve above.

---

# Contract detail

The exact contract of all 65 HTTP interfaces: wire conventions, enum spellings, the error catalogue, and
per interface the request, the success payload and every failure path with its code, message and status.
Nothing here is aspirational — each row is read from `src/OptimaFY.*Engine/Endpoints/*.cs`, the DTOs they
bind and the `ErrorCodes` constants they return.

## Wire conventions

| Aspect | Contract |
|---|---|
| Transport | HTTP/1.1; JSON (`application/json; charset=utf-8`) except the two multipart endpoints and the evidence download |
| JSON naming | camelCase (`JsonNamingPolicy.CamelCase`) |
| Nulls | `JsonIgnoreCondition.WhenWritingNull` — a null property is **omitted**, never sent as `null`. Treat absent as null |
| Enums out | names: `"stage": "Pending"` (`JsonStringEnumConverter`) |
| Enums in | names, case-insensitive; numeric values bind too. **Exception:** `POST /api/notifications/` binds `channel` as a `byte`, so it accepts only a number (`1` = Email) |
| Correlation | `X-Correlation-Id` echoed back, else the trace identifier |
| Auth | `Authorization: Bearer <jwt>` for the user policies, `X-Internal-Api-Key` for `InternalService` (`InternalAuth:ApiKey`) |
| Time | ISO-8601 with offset; query dates are `yyyy-MM-dd` (`DateOnly`) |
| Ports | Case 5081, Spoke 5082, Insuff 5083, Sla 5084, Notification 5085, Identity 5087, Gateway 5080 |

Success is **200** everywhere except six creates that answer **201**: `POST /api/cases/`,
`POST /api/insufficiencies/`, `POST /api/sla/{caseId}`, `POST /api/notifications/`,
`POST /api/notification-templates/`, `POST /api/agents/`.

### Envelope

```json
{ "success": true, "status": { "code": 200, "description": "OK" }, "value": { } }
```

```json
{
  "success": false,
  "status": { "code": 400, "description": "validation_failed: One or more validation errors occurred." },
  "validationErrors": [ { "field": "ApplicantId", "message": "Applicant id is required." } ]
}
```

| Field | Type | Notes |
|---|---|---|
| `success` | bool | `true` only on 2xx |
| `status.code` | int | same as the HTTP status |
| `status.description` | string | `OK`, else **`"{code}: {message}"`** — split on the first `": "` for the machine code |
| `validationErrors` | `{field, message}[]` | omitted unless field-level |
| `value` | object | the payload; omitted on failure |

`validationErrors[].field` is the key the server used and is **not** re-cased: request validators send the
C# property name (`ApplicantId`, `CustomerId`), query parsers send the parameter name (`status`,
`pageSize`), the multipart endpoints send the form field (`attemptNumber`, `outcome`, `form`). Compare
case-insensitively.

### Endpoints without the envelope

Those return the bare payload on success (failures still use the envelope):

| Endpoint | Bare payload |
|---|---|
| `GET /api/cases/` | `{ items, page, pageSize, totalCount, totalPages }` |
| `GET /api/checks/case/{caseId}` (deprecated alias `/api/spokes/case/{caseId}`) | `SpokeCheckResponse[]` |
| `GET /api/sla/{caseId}` | `SlaTimerResponse[]` |
| `GET /api/insufficiencies/case/{caseId}`, `/clocks`, `/` | array / `InsufficiencyListResponse` |
| `GET /api/insufficiencies/{id}/attempts/{n}/evidence/{evidenceId}` | the file itself (`Content-Type` of the stored file) |
| `GET /api/insufficiency-sla-profiles/` | `InsufficiencySlaProfileResponse[]` |
| `GET /api/notifications/case/{caseId}`, `GET /api/notification-templates/`, `GET /api/agents/` | array of the corresponding response |
| `POST /api/insufficiencies/sweep` | integer (clock changes in that pass) |

## Enum spellings on the wire

| Enum | Wire values |
|---|---|
| `CaseStage` | `Submitted`, `InProgress`, `Pending`, `UnderReview`, `Sufficient`, `Finalised`, `HandedToQa` |
| `CaseStatusId` | `None`, `AgentReview`, `ParallelChecksRunning`, `AggregationPending`, `Aggregated`, `InsufficiencyIdentified`, `RaisedToApplicant`, `FollowUp1Issued`, `FollowUp2Issued`, `ResponseReceived`, `Resolved`, `Returned`, `FulfilmentUnsuccessful`, `CorrectionsReceived`, `AwaitingFinalisation` |
| `PortalStatus` | `ApplicationInProgress`, `PendingActionRequired`, `Closed` |
| `ValidationOutcome` | `Unset`, `Sufficient`, `Insufficient` |
| `CaseReportOutcome` | `Pending`, `Positive`, `Negative`, `Utv` |
| `CaseTransitionTrigger` | `Activate`, `MarkInsufficient`, `SubmitCorrections`, `RejectCorrections`, `AcceptCorrections`, `MarkSufficient`, `Finalise`, `HandToQa` |
| `SpokeType` | `Education`, `Employment`, `Certification` — **legacy alias vocabulary only**: a check is identified by its `checkCode` (a string, e.g. `DEGREE_ATTESTATION`), and `family` carries `Education`/`Employment`/`Certification` as open text |
| `SpokeStage` | `DataValidation`, `Insufficiency`, `Verification`, `Completed` |
| `SpokeStatusId` | `None`, `MlrGap`, `MlrMet`, `AwaitingRevalidation`, `ApplicantFixes`, `VerificationInProgress`, `VerificationComplete` |
| `CheckResult` | `None`, `Positive`, `Negative`, `Utv` |
| `SlaKind` | `Validation`, `Insufficiency` |
| `SlaBand` | `Green`, `Amber`, `Red`, `Purple`, `Black` |
| `SlaClockState` | `Running`, `Paused`, `Expired`, `Closed` |
| `InsufficiencyType` | `MissingDocuments`, `MissingData`, `MissingDocumentAndData` |
| `InsufficiencyStatusId` | `Identified`, `RaisedToApplicant`, `FollowUp1Issued`, `FollowUp2Issued`, `ResponseReceived`, `Resolved`, `Returned`, `FulfilmentUnsuccessful`, `HandedToQa` |
| `InsufficiencyMark` | `None`, `Acknowledged`, `UnderReview`, `Flagged` |
| `AttemptChannel` | `Email`, `Sms`, `Call`, `WhatsApp` |
| `AttemptStatus` | `Scheduled`, `Performed`, `Suspended`, `Cancelled` |
| `AttemptOutcome` | `Answered`, `NoAnswer`, `WrongNumber`, `PromisedToSubmit`, `EmailBounced`, `SmsUndelivered`, `Sent`, `DeliveryFailed` |
| `NotificationChannel` | `Email` (1), `Sms` (2), `InApp` (3), `WhatsApp` (4) — on `POST /api/notifications/` only the number binds |
| `NotificationStatus` | `Pending`, `Sent`, `Failed`, `Abandoned` |

## Error catalogue

`ErrorCodes.ToStatusCode` is the single mapping. `{…}` marks a value the server interpolates.

| Code | HTTP | Message the API sends | Raised by |
|---|---|---|---|
| `validation_failed` | 400 | `One or more validation errors occurred.` (plus `validationErrors[]`, from a request validator or the evidence reader) · or the framework binder's text with no `validationErrors` — see the note under this table | every request validator; the framework's parameter binder |
| `not_found` | 404 | endpoint-specific, see the tables below | aggregate lookups (case, spoke, agent, notification, template, SLA clock) |
| `conflict` | 409 | `The record was modified by another user. Reload and retry.` | a `rowversion` clash; also *nothing to clear* on a triage call, and `Spoke status '{status}' is not a progress update.` |
| `forbidden` | 403 | `The caller is not allowed to perform this operation.` | an `UnauthorizedAccessException` inside a handler |
| `unauthorized` | 401 | — | reserved: a rejected token is answered by the JWT handler |
| `unexpected_error` | 500 | `An unexpected error occurred.` Production appends *Quote the correlation id when contacting support.*, Development appends `({Exception}: {message})` | any unhandled exception, via `ApiExceptionMiddleware` (the 500 wins over the 422 the mapping would give) |
| `dependency_unavailable` | 503 | `{dependency}: {message}` | an infrastructure probe failing |
| `invalid_case_transition` | 422 | `Stage '{from}' is terminal; no transition is allowed.` · `Transition '{trigger}' is not allowed from stage '{from}'. Allowed: {allowed}.` · `Unknown trigger '{trigger}'.` · `Transition '{trigger}' is not allowed from spoke status '{from}'.` | the case and spoke state machines |
| `reason_required` | 400 | `Transition '{trigger}' requires a reason.` · `An insufficiency needs a reason.` | transitions flagged as reason-mandatory; `POST /api/insufficiencies/` |
| `owner_required` | 422 | `The case must have an owner agent before this transition.` | the state machine |
| `case_read_only` | 422 | `A closed case cannot be reassigned.` | `POST /api/cases/{id}/assign` on a closed case |
| `checks_not_started` | 422 | `The three parallel checks must be dispatched before the case can be closed.` | `MarkSufficient` before `Activate` |
| `checks_not_terminal` | 422 | `Every check must reach a terminal result before the case can be marked sufficient.` | a spoke still running |
| `case_report_not_composed` | 422 | — | reserved, no handler returns it today |
| `owner_unchanged` | 409 | `Case is already owned by agent '{agentId}'.` · `The insufficiency is already assigned to '{agentId}'.` · `The insufficiency is already marked '{mark}'.` | a no-op assign or mark |
| `no_agent_available` | 503 | `No active '{role}' agent is available for assignment.` | `GET /api/agents/next?role=` |
| `document_too_large` | 422 | `Evidence is limited to {limit} MB per file.` (`Insufficiency:MaxEvidenceBytes`, default 10 MB) | evidence upload over the cap |
| `document_type_not_allowed` | 422 | `'{type}' is not an accepted evidence type; use {allowed}.` · `A telephone follow-up is evidenced by an image (JPEG, PNG or WebP).` | evidence upload with a rejected content type |
| `document_limit_exceeded` | 422 | `Attempt {n} already holds {limit} pieces of evidence.` (`Insufficiency:MaxEvidencePerAttempt`, default 10) | the per-attempt evidence cap |
| `insufficiency_not_found` | 404 | `Insufficiency {id} does not exist.` | every `/api/insufficiencies/{id}/…` route |
| `insufficiency_already_open` | 409 | — | reserved, no handler returns it today |
| `insufficiency_closed` | 422 | `A closed insufficiency cannot receive attempts.` | an attempt on a resolved, returned or handed-over item |
| `insufficiency_not_due` | 400 | `The response window is still open.` | `POST /api/insufficiencies/{id}/expire` before the deadline |
| `attempt_out_of_sequence` | 409 | `Attempt {expected} is the next one in the plan, not {n}.` | a skipped attempt number |
| `attempt_already_performed` | 409 | `Attempt {n} has already been recorded.` · `Attempt {n} is not waiting for a notification outcome.` | recording the same attempt twice |
| `back_dating_not_allowed` | 400 | — | reserved: timestamps are always the server's |
| `sla_expired` | 422 | — | reserved, no handler returns it today |
| `insufficiency_status_not_allowed` | 422 | `Insufficiency cannot move from '{from}' to '{to}'.` · `A follow-up cannot be issued while the insufficiency is '{status}'.` | the insufficiency state machine |
| `sla_profile_not_found` | 404 | `No service level agreement exists for customer '{key}'.` | a clock read or a raise for a customer with no profile |
| `sla_profile_invalid` | 400 | the first rule `InsufficiencySlaPolicy.Validate()` breaks — `Response window must be between 1 and 60 working days.` · `A service level agreement needs a name.` · `The green threshold must be greater than zero.` · `Band thresholds must ascend: green <= amber <= red <= purple.` · `The purple threshold cannot exceed the response window.` · `The follow-up plan must name {n} channels, one per attempt, e.g. 'email,email,call,call,call,sms,whatsapp'.` · `The follow-up plan needs 15 days but the response window is 10; shorten the plan or widen the window.` | `PUT /api/insufficiency-sla-profiles/{customerId}` |
| `spoke_already_started` | 404 | — | reserved (note its mapping is 404, not 409) |
| `spoke_not_terminal` | 409 | — | reserved, no handler returns it today |
| `spoke_result_immutable` | 409 | `The '{spoke}' check is already complete; its result cannot change.` · `The '{type}' check is already terminal; its result cannot change.` · `The '{type}' check is terminal and cannot report an MRL gap.` · `The check is completed; its result can no longer change.` | a late command on a completed check |
| `spoke_result_required` | 400 | `A terminal result (Positive, Negative or UTV) is required.` | `POST /api/checks/{caseId}/checks/{checkCode}/complete` with no `result` |
| `delivery_not_found` | 404 | — | reserved by the retired integration engine |
| `invalid_signature` | 403 | — | reserved by the retired webhook |
| `notification_not_found` | 404 | `Notification {id} does not exist.` | notification read or retry |
| `notification_not_retryable` | 409 | `Notification {id} is '{status}' and cannot be retried.` | retry after `Sent`, or once `Notifications:MaxAttempts` is spent |
| `notification_template_not_found` | 404 | `Notification template {id} does not exist.` · `No {channel} template '{key}' ({locale}) exists.` | template read, update, activate or preview |
| `notification_template_exists` | 409 | `A {channel} template for '{key}' ({locale}) already exists; update it instead of creating another.` | duplicate key + channel + locale |
| `notification_template_missing` | 422 | `No active {channel} template '{key}' exists yet; create it and retry.` · `{reason} Create the template (or send a pre-rendered body) and retry notification {id}.` | a send with no active template and no pre-rendered body |

Two statuses are produced **before** the endpoint runs and carry no envelope, because the pipeline
registers no `OnChallenge`/`OnForbidden` handler and no status-code pages: a missing or invalid bearer
token answers **401** and a policy the caller fails answers **403**, both with an empty body plus the
framework's `WWW-Authenticate` header. An unknown route answers **404** empty for the same reason.
Everything a handler decides comes back in the envelope.

### Parameter binding

One more pre-endpoint failure is worth pinning down. `RouteHandlerOptions.ThrowOnBadRequest` is left at its
default, so it is `true` only under `ASPNETCORE_ENVIRONMENT=Development` (no host ships a
`launchSettings.json`, and neither compose file sets the variable):

| Environment | A parameter that will not bind — `?page=abc`, `?stage=NotAStage`, a `{spoke}`/`{trigger}` token that is not a member, a body that is not JSON |
|---|---|
| `Development` | the binder throws and `ApiExceptionMiddleware` catches it: **400** `validation_failed` whose message is the binder's own text (`Failed to bind parameter "int page" from "abc".`, `Failed to read parameter "SubmitCaseRequest request" from the request body as JSON.`), with no `validationErrors`. The middleware's `Malformed JSON body: {parser detail}` branch belongs to messaging deserialisation and is not reachable from an HTTP body |
| anything else — the shipped default | the framework logs the failure and answers **400** with an **empty body** and no `Content-Type`; nothing is enveloped |

Neither variant is a 422 and neither carries a machine code a client can branch on, so validate enums,
numbers and dates before sending. Everything else below assumes the payload itself binds.

Reserved codes are part of the contract: a client may branch on them today, and a handler that starts
returning one is not a breaking change.

## CaseEngine — `:5081` · every interface

`SubmitCaseRequest`

```json
{ "applicantId": "APP-1001", "applicantName": "Katherine Johnson",
  "applicantEmail": "katherine@example.com", "subjectName": "Katherine Johnson",
  "customerId": "ACME", "applicantPhone": "+966500000001" }
```

`applicantId`, `applicantName` and `applicantEmail` are required (`string`, no length cap);
`subjectName`, `customerId` (≤ 64 chars) and `applicantPhone` (≤ 32 chars) are optional. The body is
trimmed before it is stored.

| Interface | Request | Success | Failures |
|---|---|---|---|
| `POST /api/cases/` · Applicant | `SubmitCaseRequest` | **201** `CaseResponse` | `400 validation_failed` (see below) — auto-assignment can leave the case unowned, but it never fails the submission |
| `GET /api/cases/{caseId}` · BusinessUser | — | 200 `CaseResponse` | `404 not_found` |
| `GET /api/cases/by-reference/{reference}` · BusinessUser | `FY-YYMMDD-NNNNN` | 200 `CaseResponse` | `404 not_found` |
| `GET /api/cases/` · ValidationAgent | `?stage=&ownerAgentId=&applicantId=&open=&page=1&pageSize=25` | 200 bare `{items, page, pageSize, totalCount, totalPages}` | none from the handler — values are normalised (`page < 1` → `1`, `pageSize` outside `1…200` → `25`); an unparseable `stage`/`open`/`page`/`pageSize` is the binder's 400 (see [Parameter binding](#parameter-binding)) |
| `POST /api/cases/{caseId}/assign` · ValidationAgent | `{ "agentId": "EMP-1001" }` | 200 `CaseResponse` | `404` · `422 case_read_only` · `409 owner_unchanged` · `400 validation_failed` |
| `POST /api/cases/{caseId}/activate` · ValidationAgent | — | 200 `CaseResponse` | `404` · `422 invalid_case_transition` · `422 reason_required` · `422 owner_required` |
| `POST /api/cases/{caseId}/transitions/{trigger}` · BusinessUser | `{ "reason": "…" }` (optional, may be omitted) | 200 `CaseResponse` | `404` · `400 validation_failed` (unknown trigger token) · `422` state-machine codes |
| `POST /internal/cases/{caseId}/checks/{checkCode}/result` · InternalService | `{ "result": "Positive" }` | 200 `CaseResponse` | `404` · `409 spoke_result_immutable` |

Submission validation, all four as `validationErrors` on one `400`:

| Field | Message |
|---|---|
| `ApplicantId` | `Applicant id is required.` |
| `ApplicantName` | `Applicant name is required.` |
| `ApplicantEmail` | `A valid applicant email is required.` (empty, or no `@`) |
| `CustomerId` | `A customer key cannot be longer than 64 characters.` |
| `ApplicantPhone` | `An applicant phone number cannot be longer than 32 characters.` |

Failure messages the rest of the engine produces:

| Situation | Code · HTTP | Message |
|---|---|---|
| unknown id (all routes) | `not_found` · 404 | `Case {caseId} does not exist.` |
| unknown reference | `not_found` · 404 | `Case '{referenceNumber}' does not exist.` |
| assign a closed case | `case_read_only` · 422 | `A closed case cannot be reassigned.` |
| (`agentId`) empty | `validation_failed` · 400 | `An agent id is required.` |
| same owner again | `owner_unchanged` · 409 | `Case is already owned by agent '{agentId}'.` |
| illegal transition | `invalid_case_transition` · 422 | `Transition '{trigger}' is not allowed from stage '{from}'. Allowed: {allowed}.` |
| terminal stage | `invalid_case_transition` · 422 | `Stage '{from}' is terminal; no transition is allowed.` |
| `{trigger}` is not a member | binder 400 | in `Development`: `validation_failed` with `Failed to bind parameter "CaseTransitionTrigger trigger" from "{value}".`; elsewhere the 400 body is empty |
| transition needs a reason | `reason_required` · 400 | `Transition '{trigger}' requires a reason.` |
| transition needs an owner | `owner_required` · 422 | `The case must have an owner agent before this transition.` |
| sufficiency before dispatch | `checks_not_started` · 422 | `The case's checks must be dispatched before it can be closed.` |
| sufficiency with a live check | `checks_not_terminal` · 422 | `Every check must reach a terminal result before the case can be marked sufficient.` |
| result on a finished check | `spoke_result_immutable` · 409 | `The '{checkCode}' check is already terminal; its result cannot change.` |
| check never started | `not_found` · 404 | `No '{checkCode}' check has been started for case {id}.` |
| any write that races another | `conflict` · 409 | `The record was modified by another user. Reload and retry.` |

`CaseResponse` (200 / 201 `value`; the same shape the other engines read):

```json
{
  "id": "…", "referenceNumber": "FY-260302-00001", "applicantId": "APP-1001",
  "applicantName": "Katherine Johnson", "applicantEmail": "katherine@example.com",
  "subjectName": "Katherine Johnson", "applicantPhone": "+966500000001",
  "stage": "InProgress", "status": "ParallelChecksRunning", "portalStatus": "ApplicationInProgress",
  "outcome": "Unset", "reportOutcome": "Pending", "ownerAgentId": "EMP-1001",
  "submittedAt": "…", "activatedAt": "…", "checksStartedAt": "…", "lastTransitionAt": "…",
  "customerId": "ACME",
  "checks": [
    { "checkCode": "EDUCATION", "family": "Education", "stage": "Verification",
      "status": "VerificationInProgress", "result": "None", "startedAt": "…" }
  ]
}
```

Null members (`subjectName`, `closedAt`, `insufficiencyReason`, `mlrGapReason`, `completedAt`) are absent
in a real response.

`checks` holds one row per check the case dispatched — as many rows as the pinned configuration named, and
never fewer than one in the platform-default case. It is ordered by `family` then `checkCode`. Two checks of
the same family are two rows; `checkCode` is the identity (see
[Packages and check intake](15-Packages-and-Check-Intake)). `PagedResult<T>` for the list route adds
`totalPages` (`pageSize <= 0` → `0`); `page < 1` reads as `1` and a `pageSize` outside `1…200` reads as `25`.

## Checks (`SpokeEngine` host) — `:5082` · every interface

Canonical routes live under `/api/checks`; every `/api/spokes/...` path below is a deprecated alias with the
same handler. `SpokeCheckResponse` is the payload of every mutating route below:

```json
{ "caseId": "…", "referenceNumber": "FY-260302-00001", "checkCode": "EDUCATION",
  "family": "Education", "stage": "Verification", "status": "VerificationInProgress",
  "result": "UTV", "attempt": 1, "startedAt": "…", "lastUpdatedAt": "…" }
```

`mlrGapReason` and `completedAt` appear once they have a value.

| Interface | Request | Success | Failures |
|---|---|---|---|
| `GET /api/checks/case/{caseId}` · BusinessUser | — | 200 bare `SpokeCheckResponse[]` ordered by `family`, then `checkCode` — empty array for an unknown case, never a 404 | none |
| `POST /api/checks/{caseId}/checks/{checkCode}/mlr-gap` · ValidationAgent | `{ "reason": "Bank statement unreadable" }` | 200 `SpokeCheckResponse` | `400 validation_failed` · `404` · `409 spoke_result_immutable` |
| `POST /api/checks/{caseId}/checks/{checkCode}/mlr-met` · ValidationAgent | — (send no body) | 200 `SpokeCheckResponse` | `404` · `409 spoke_result_immutable` |
| `POST /api/checks/{caseId}/checks/{checkCode}/corrections` · ValidationAgent | — | 200 `SpokeCheckResponse` | `404` · `409 spoke_result_immutable` |
| `POST /api/checks/{caseId}/checks/{checkCode}/verify` · InternalService | — | 200 `SpokeCheckResponse` carrying the gateway's result | `404` · `409 spoke_result_immutable` |
| `POST /api/checks/{caseId}/checks/{checkCode}/complete` · InternalService | `{ "result": "Positive" }` | 200 `SpokeCheckResponse` | `400 spoke_result_required` · `404` · `409 spoke_result_immutable` |
| `POST /api/spokes/{caseId}/{spoke}/*` · as above | same body | same payload | deprecated legacy alias: `Education`/`Employment`/`Certification` resolve to their check codes |

| Situation | Code · HTTP | Message |
|---|---|---|
| no reason on `mlr-gap` | `validation_failed` · 400 | `validationErrors: [{ "field": "reason", "message": "An MRL gap reason is required." }]` |
| `{checkCode}` check not started | `not_found` · 404 | `The '{checkCode}' check for case {caseId} has not been started.` |
| `{spoke}` on a legacy route is not a member | binder 400 | in `Development`: `validation_failed` with `Failed to bind parameter "SpokeType spoke" from "{value}".`; elsewhere the 400 body is empty |
| check already terminal | `spoke_result_immutable` · 409 | `The '{checkCode}' check is already complete; its result cannot change.` |
| `complete` without a result | `spoke_result_required` · 400 | `A terminal result (Positive, Negative or UTV) is required.` (also what `"result": "None"` produces) |

## Case SLA engine — `:5084` · every interface

```json
{ "id": "…", "caseId": "…", "referenceNumber": "FY-260302-00001", "kind": "Validation",
  "band": "Amber", "state": "Running", "elapsed": 12.4,
  "startedAt": "…" }
```

`elapsed` is rounded to two decimals and counts **working** time; `pausedAt`, `expiredAt` and `closedAt`
appear once set.

| Interface | Request | Success | Failures |
|---|---|---|---|
| `GET /api/sla/{caseId}` · BusinessUser | — | 200 bare `SlaTimerResponse[]` ordered by `kind` (empty for an unknown case) | none |
| `POST /api/sla/{caseId}` · InternalService | `{ "referenceNumber": "FY-260302-00001", "kind": "Validation", "customerId": "ACME" }` | **201** `SlaTimerResponse` | `400 validation_failed` (unknown `kind`) |
| `POST /api/sla/{caseId}/stage/{stage}` · InternalService | — | 200 bare `SlaTimerResponse[]` after the pause rules were applied | none (idempotent) |
| `POST /api/sla/{caseId}/pause/{kind}` · InternalService | — | 200 `SlaTimerResponse` | `404` · `409 conflict` |
| `POST /api/sla/{caseId}/resume/{kind}` · InternalService | — | 200 `SlaTimerResponse` — resumed from the remainder | `404` · `409 conflict` |
| `POST /api/sla/{caseId}/reopen/{kind}` · InternalService | — | 200 `SlaTimerResponse` — a closed clock restarted with what it had left | `404` · `409 conflict` (not closed) |
| `POST /api/sla/{caseId}/evaluate/{kind}` · BusinessUser | — | 200 `SlaTimerResponse` with a fresh band | `404` |
| `POST /api/sla/{caseId}/close/{kind}` · InternalService | — | 200 `SlaTimerResponse` | `404` |
| `POST /api/sla/{caseId}/close` · InternalService | — | 200 `SlaTimerResponse` — the first timer; `404` when the case never had one | `404` |

`POST /api/sla/{caseId}` is **idempotent**: a clock that already exists for that `kind` comes back
unchanged with **201** — unless it was `Closed`, in which case it is **reopened with its remainder** and a
`sla.resumed` event is published. `customerId` pins the client's TAT agreement onto the clock; without it
the house baseline is used.

| Situation | Code · HTTP | Message |
|---|---|---|
| no clock for that `kind` | `not_found` · 404 | `No '{kind}' SLA clock exists for case {caseId}.` |
| pause/resume in the wrong state | `conflict` · 409 | `The '{kind}' SLA clock cannot change state from '{state}'.` |

`SlaKind` is `Validation` or `Underwriting`; `SlaBand` is `Green`, `Amber`, `Red`, `Purple`; `SlaClockState`
is `Running`, `Paused`, `Expired`, `Closed`. The sweeper is a hosted service, not an HTTP route: a client
cannot trigger it.

## Insufficiency engine — `:5083` · every interface

### Raise a follow-up (`POST /api/insufficiencies/`, InternalService, **201**)

```json
{ "caseId": "…", "referenceNumber": "FY-260302-00001", "type": "MissingInformation",
  "reason": "Bank statement page 3 is missing", "customerId": "ACME",
  "applicantEmail": "katherine@example.com", "applicantPhone": "+966500000001",
  "applicantName": "Katherine Johnson", "locale": "en", "ownerAgentId": "EMP-1001" }
```

`caseId`, `referenceNumber`, `type` and `reason` are required; everything else is optional and defaults to the
house plan (`email,email,call,call,call,sms,whatsapp` over 21 working days). An omitted `customerId` runs on
the default SLA profile.

### The worklist (`GET /api/insufficiencies/`, BusinessUser)

Every filter is optional; `status`, `band`, `type`, `mark` and `channel` accept repeats **and** comma lists
(`?band=Amber,Red`). `pageSize=0` or `all=true` returns the whole set (`unpaged: true`), capped by
`Insufficiency:MaxWorklistRows` (default 1000, then `truncated: true`). `sort` is one of `raisedAt`,
`dueDate`, `remainingDays`, `referenceNumber`, `status`, `lastEvaluatedAt`; `order` is `asc`/`ascending` or
`desc`/`descending` (default `raisedAt desc`). An unknown `sort` is a 400, an unknown `order` falls back to
descending **and** reports a 400.

```json
{ "items": [ { "id": "…", "referenceNumber": "FY-260302-00001", "type": "MissingInformation",
               "status": "AttemptsInProgress", "band": "Amber", "clockState": "Running",
               "elapsedWorkingDays": 7.5, "remainingWorkingDays": 13.5, "percentUsed": 35.7,
               "attemptCount": 2, "attemptsRemaining": 5, "nextAttemptNumber": 3,
               "nextAttemptChannel": "Call", "evidenceCount": 1,
               "assignedTo": "EMP-1001", "mark": "UnderReview", "raisedAt": "…", "windowEndsAt": "…" } ],
  "page": 1, "pageSize": 25, "totalCount": 41, "totalPages": 2,
  "hasMore": true, "unpaged": false, "truncated": false,
  "totals": { "total": 41, "open": 39, "expired": 2, "unassigned": 6, "marked": 14,
              "byBand": { "Green": 18, "Amber": 15, "Red": 6, "Purple": 2 },
              "byStatus": { "Raised": 3, "AttemptsInProgress": 20, "Resolved": 9 } } }
```


### The other routes

| Interface | Request | Success | Auth |
|---|---|---|---|
| `GET /api/insufficiencies/case/{caseId}` | — | 200 bare `InsufficiencyResponse[]` (empty for an unknown case) | BusinessUser |
| `GET /api/insufficiencies/clocks?customerId=&includeClosed=` | — | 200 bare `InsufficiencyClockResponse[]`, most urgent first | BusinessUser |
| `GET /api/insufficiencies/` | the filters above | 200 `InsufficiencyListResponse` | BusinessUser |
| `GET /api/insufficiencies/{insufficiencyId}` | — | 200 `InsufficiencyResponse` | BusinessUser |
| `GET /api/insufficiencies/{insufficiencyId}/detail?auditPageSize=` | — | 200 `{insufficiency, nextAction, audit}` | BusinessUser |
| `GET /api/insufficiencies/{insufficiencyId}/clock` | — | 200 `InsufficiencyClockResponse` | BusinessUser |
| `GET /api/insufficiencies/{insufficiencyId}/audit?action=&from=&to=&page=&pageSize=&all=` | — | 200 `InsufficiencyAuditTrailResponse` (oldest line first) | BusinessUser |
| `GET /api/insufficiencies/{insufficiencyId}/follow-ups` | — | 200 `InsufficiencyFollowUpLogResponse` | BusinessUser |
| `GET /api/insufficiencies/{id}/attempts/{n}/evidence/{evidenceId}` | — | 200 the stored file (`Content-Type` + `Content-Disposition`), **no envelope** | BusinessUser |
| `POST /api/insufficiencies/{insufficiencyId}/attempts` | `{ "attemptNumber": 3, "outcome": "Sent", "notes": "…" }` | 200 `InsufficiencyResponse` | ValidationAgent |
| `POST /api/insufficiencies/{insufficiencyId}/call-attempts` | multipart (below) | 200 `InsufficiencyResponse` | ValidationAgent |
| `POST /api/insufficiencies/{id}/attempts/{n}/evidence` | multipart `files` + `notes` | 200 `InsufficiencyResponse` | BusinessUser |
| `POST /api/insufficiencies/{insufficiencyId}/follow-ups` | — (no body) | 200 `InsufficiencyResponse` | ValidationAgent |
| `POST /api/insufficiencies/{insufficiencyId}/assign` | `{ "agentId": "EMP-1002", "note": "…" }` | 200 `InsufficiencyResponse` | ValidationAgent |
| `DELETE /api/insufficiencies/{insufficiencyId}/assignment?note=` | — | 200 `InsufficiencyResponse` | ValidationAgent |
| `POST /api/insufficiencies/{insufficiencyId}/mark` | `{ "mark": "UnderReview", "note": "…" }` | 200 `InsufficiencyResponse` | ValidationAgent |
| `DELETE /api/insufficiencies/{insufficiencyId}/mark` | — | 200 `InsufficiencyResponse` | ValidationAgent |
| `POST /api/insufficiencies/{insufficiencyId}/resolve` | — | 200 `InsufficiencyResponse` | ValidationAgent |
| `POST /api/insufficiencies/{insufficiencyId}/return` | — | 200 `InsufficiencyResponse` | **Applicant** |
| `POST /api/insufficiencies/{insufficiencyId}/expire` | — | 200 `InsufficiencyResponse` | InternalService |
| `POST /api/insufficiencies/{insufficiencyId}/handover-to-qa` | — | 200 `InsufficiencyResponse` | QualityAssurance |
| `POST /api/insufficiencies/sweep` | — | 200 a bare integer: how many clocks moved | InternalService |

`call-attempts` is the only multipart route with a schema:

| Part | Required | Notes |
|---|---|---|
| `attemptNumber` | yes | must be the next attempt in the plan |
| `outcome` | yes | `Answered`, `NoAnswer`, `WrongNumber`, `PromisedToSubmit` (case-insensitive; anything else, including `Sent`, is a 400) |
| `calledNumber` | yes | the number the agent dialled |
| `durationSeconds` | no | an integer; negative is rejected |
| `notes` | no | the log note |
| `evidenceNotes` | no | applies to every file in the same request |
| `files` | yes (≥ 1) | the evidence images; the engine reads every file part regardless of its name |

All multipart routes call `DisableAntiforgery()`, so they need no antiforgery token.

### Insufficiency failure paths

| Situation | Code · HTTP | Message |
|---|---|---|
| unknown id (every `{insufficiencyId}` route) | `insufficiency_not_found` · 404 | `Insufficiency {insufficiencyId} does not exist.` |
| raise without a reason | `reason_required` · 400 | `An insufficiency needs a reason.` |
| attempt on a closed item | `insufficiency_closed` · 422 | `A closed insufficiency cannot receive attempts.` |
| attempt number is not next | `attempt_out_of_sequence` · 409 | `Attempt {expected} is the next one in the plan, not {attemptNumber}.` |
| attempt already recorded | `attempt_already_performed` · 409 | `Attempt {attemptNumber} has already been recorded.` |
| attempt waiting on a notification | `attempt_already_performed` · 409 | `Attempt {attemptNumber} is not waiting for a notification outcome.` |
| evidence attachment to an attempt outside `1…7` | `not_found` · 404 | `Attempt {attemptNumber} is not part of this follow-up plan.` |
| call outcome on a message attempt | `validation_failed` · 400 | `Attempt {n} is a {Channel} attempt; those outcomes are only valid for calls.` |
| message outcome on a call attempt | `validation_failed` · 400 | `Attempt {n} is a call; record answered, no answer, wrong number or promised to submit.` |
| call detail on a non-call attempt | `validation_failed` · 400 | `Attempt {n} is a {Channel} attempt; call details belong to a call attempt.` |
| `calledNumber` empty | `validation_failed` · 400 | `The number that was called is required.` |
| negative duration | `validation_failed` · 400 | `The call duration cannot be negative.` |
| `call-attempts` with no file | `validation_failed` · 400 | `A telephone follow-up needs at least one evidence image.` |
| evidence route with no file | `validation_failed` · 400 | `No evidence file was supplied.` |
| not `multipart/form-data` | `validation_failed` · 400 | `validationErrors: [{ "field": "form", "message": "Send the evidence as multipart/form-data." }]` (the call route says *Send the call details and the evidence image as multipart/form-data.*) |
| `attemptNumber` missing on `call-attempts` | `validation_failed` · 400 | `validationErrors: [{ "field": "attemptNumber", "message": "attemptNumber is required (the next attempt in the plan)." }]` |
| `outcome` missing/invalid on `call-attempts` | `validation_failed` · 400 | `validationErrors: [{ "field": "outcome", "message": "outcome must be Answered, NoAnswer, WrongNumber or PromisedToSubmit." }]` |
| evidence cap reached | `document_limit_exceeded` · 422 | `Attempt {attemptNumber} already holds {maxFilesPerAttempt} pieces of evidence.` |
| evidence type rejected | `document_type_not_allowed` · 422 | `'{type}' is not an accepted evidence type; use {allowed}.` · on a call: `A telephone follow-up is evidenced by an image (JPEG, PNG or WebP).` |
| evidence over the cap | `document_too_large` · 422 | `Evidence is limited to {limit} MB per file.` |
| evidence id not on that attempt | `not_found` · 404 | `Evidence {evidenceId} is not attached to attempt {attemptNumber}.` |
| evidence file gone from disk | `not_found` · 404 | `Evidence {evidenceId} is no longer on disk.` |
| follow-up from a closed status | `insufficiency_status_not_allowed` · 422 | `A follow-up cannot be issued while the insufficiency is '{status}'.` |
| any other illegal move | `insufficiency_status_not_allowed` · 422 | `Insufficiency cannot move from '{from}' to '{to}'.` |
| `expire` before the deadline | `insufficiency_not_due` · 400 | `The response window is still open.` |
| assign without an agent id | `validation_failed` · 400 | `An agent id is required.` |
| assign over the length cap | `validation_failed` · 400 | `An agent id cannot be longer than {max} characters.` |
| assign to the same agent | `owner_unchanged` · 409 | `The insufficiency is already assigned to '{agentId}'.` |
| clear an unassigned item | `conflict` · 409 | `The insufficiency is not assigned to anyone.` |
| unknown mark value | `validation_failed` · 400 | `'{n}' is not a known insufficiency mark.` |
| mark = `None` | `validation_failed` · 400 | `Use the clear operation to remove a mark; a mark must be Acknowledged, UnderReview or Flagged.` |
| same mark again | `owner_unchanged` · 409 | `The insufficiency is already marked '{mark}'.` |
| clear an unmarked item | `conflict` · 409 | `The insufficiency carries no mark.` |
| bad worklist filter | `validation_failed` · 400 | `'X' is not a sort key. Allowed: …` · `'X' is not an order. Allowed: asc, desc.` · `page must be 1 or greater.` · `pageSize must be 0 (all rows) or a positive number.` · `Send either assignedTo or unassigned, not both.` · `raisedFrom must be on or before raisedTo.` · `dueFrom must be on or before dueTo.` · `'X' is not a valid band. Allowed: …` |
| a write that races another | `conflict` · 409 | `The record was modified by another user. Reload and retry.` |

### `InsufficiencyResponse`

```json
{ "id": "…", "caseId": "…", "referenceNumber": "FY-260302-00001", "customerId": "ACME",
  "type": "MissingInformation", "reason": "Bank statement page 3 is missing",
  "status": "AttemptsInProgress", "raisedAt": "…", "windowEndsAt": "…",
  "attemptCount": 2, "nextAttemptDueAt": "…", "isOpen": true,
  "clock": { "band": "Amber", "state": "Running", "elapsedWorkingDays": 7.5,
             "remainingWorkingDays": 13.5, "remainingWorkingHours": 108,
             "remainingWorkingMinutes": 6480, "percentUsed": 35.7,
             "responseWindowWorkingDays": 21, "nextAttemptNumber": 3,
             "nextAttemptChannel": "Call", "attemptsRemaining": 5, "expired": false },
  "attempts": [ { "attemptNumber": 1, "channel": "Email", "status": "Performed",
                  "outcome": "Sent", "performedAt": "…", "evidence": [] } ],
  "applicantEmail": "katherine@example.com", "applicantName": "Katherine Johnson",
  "locale": "en", "followUpPlan": ["Email","Email","Call","Call","Call","Sms","WhatsApp"],
  "evidenceCount": 1, "assignedTo": "EMP-1001", "mark": "UnderReview" }
```

`insufficiencyId`, `caseId`, `referenceNumber`, `customerId`, `applicant*`, `locale`, `followUpPlan`,
`evidenceCount`, `assignedTo`, `markedAt`/`markedBy` are optional in the DTO and simply absent when empty;
`attempts` is always present, ordered by `attemptNumber`.

### SLA profiles — `/api/insufficiency-sla-profiles`

| Interface | Request | Success | Auth |
|---|---|---|---|
| `GET /api/insufficiency-sla-profiles/?includeInactive=` | — | 200 bare `InsufficiencySlaProfileResponse[]` | BusinessUser |
| `GET /api/insufficiency-sla-profiles/{customerId}` | — | 200 `InsufficiencySlaProfileResponse` | BusinessUser |
| `PUT /api/insufficiency-sla-profiles/{customerId}` | the body below | 200 `InsufficiencySlaProfileResponse` | Administrator |
| `DELETE /api/insufficiency-sla-profiles/{customerId}` | — | 200 `InsufficiencySlaProfileResponse` with `isActive: false` | Administrator |

```json
{ "name": "ACME 2026", "responseWindowWorkingDays": 30,
  "greenMaxWorkingDays": 10, "amberMaxWorkingDays": 18,
  "redMaxWorkingDays": 24, "purpleMaxWorkingDays": 30,
  "pauseWindowWhileReviewing": true }
```

`PUT` is an upsert keyed by the normalised customer key (`AC-100` and ` ac-100 ` are the same agreement)
and answers **200** whether it created or updated the row.

```json
{ "id": "…", "customerId": "acme", "name": "ACME 2026", "responseWindowWorkingDays": 30,
  "thresholds": { "greenMax": 10, "amberMax": 18, "redMax": 24, "purpleMax": 30 },
  "pauseWindowWhileReviewing": true, "isActive": true,
  "createdAt": "…", "updatedAt": "…",
  "followUpPlan": ["Email","Email","Call","Call","Call","Sms","WhatsApp"] }
```

| Situation | Code · HTTP | Message |
|---|---|---|
| empty customer key | `validation_failed` · 400 | `A customer key is required.` |
| key too long | `validation_failed` · 400 | `A customer key cannot be longer than {max} characters.` |
| policy rule broken | `sla_profile_invalid` · 400 | the rules listed in the [error catalogue](#error-catalogue) |
| unknown customer | `sla_profile_not_found` · 404 | `No service level agreement exists for customer '{key}'.` |

A profile stores no channel mix through this API; `followUpPlan` is the resolved house plan unless the mix
was seeded directly. `DELETE` keeps already-raised insufficiencies on the policy snapshot they started with.

## Notification engine — `:5085`

| Interface | Request | Success | Auth |
|---|---|---|---|
| `POST /api/notifications/` | the body below | **201** `NotificationResponse` | InternalService |
| `GET /api/notifications/{notificationId}` | — | 200 `NotificationResponse` | BusinessUser |
| `GET /api/notifications/case/{caseId}` | — | 200 bare `NotificationResponse[]`, newest first | BusinessUser |
| `POST /api/notifications/{notificationId}/retry` | no body | 200 `NotificationResponse` | ValidationAgent |
| `GET /api/notification-templates/?key=&channel=&includeInactive=` | — | 200 bare `NotificationTemplateResponse[]` | BusinessUser |
| `GET /api/notification-templates/{templateId}` | — | 200 `NotificationTemplateResponse` | BusinessUser |
| `POST /api/notification-templates/` | the template body below | **201** `NotificationTemplateResponse` | Administrator |
| `PUT /api/notification-templates/{templateId}` | the same body | 200 `NotificationTemplateResponse` | Administrator |
| `POST /api/notification-templates/{templateId}/activate` | no body | 200 `NotificationTemplateResponse` | Administrator |
| `POST /api/notification-templates/{templateId}/deactivate` | no body | 200 `NotificationTemplateResponse` | Administrator |
| `POST /api/notification-templates/{templateKey}/preview` | the preview body below | 200 `NotificationPreviewResponse` | BusinessUser |

### Send

```json
{ "caseId": "0f1c…", "recipientId": "APP-1001", "recipient": "katherine@example.com",
  "templateKey": "case.submitted", "channel": 1, "locale": "en",
  "data": { "referenceNumber": "FY-260302-00001", "applicantName": "Katherine Johnson" },
  "subject": null, "body": null }
```

Only `recipient` and `templateKey` are required. `channel` is a **`byte`**, not an enum: it binds `1` (Email),
`2` (Sms), `3` (InApp), `4` (WhatsApp) and nothing else — a string name never binds, and the request delegate
answers 400 before the service runs (see [Parameter binding](#parameter-binding)). `subject`/`body` are a
pre-rendered fallback used only when no active
template exists. `templateKey` is normalised (`Case.Submitted` → `case.submitted`); the template is looked up
for `(key, channel, locale)` and falls back to `en` when the requested translation is missing — an inactive
template never resolves.

`NotificationResponse`:

```json
{ "id": "…", "caseId": "…", "recipientId": "APP-1001", "recipient": "katherine@example.com",
  "channel": "Email", "templateKey": "case.submitted", "templateId": "…",
  "subject": "Your case FY-260302-00001 was received", "body": "Dear Katherine Johnson, …",
  "status": "Sent", "attempts": 1, "createdAt": "…", "sentAt": "…",
  "providerMessageId": "sim-3f2a…" }
```

`status` is `Pending`, `Sent`, `Failed` or `Abandoned`. `providerMessageId`, `sentAt` and `lastError` are
absent until they mean something: `lastError` appears only on a failed or abandoned row, `sentAt` and
`providerMessageId` only after a provider accepted the message. `attempts` counts real provider attempts — a
row that had no template or no transport is `Failed` with `attempts: 0`.

### Retry

`POST /api/notifications/{notificationId}/retry` sends the stored message again and takes **no body**:

- only `Failed` and `Pending` rows are retryable (`CanRetry`); `Sent` and `Abandoned` answer `409`;
- a row that never reached a provider because its template was missing (`templateId` absent and no frozen
  body) is **re-rendered** from the stored token data — create the template, then call `retry`;
- a row the provider rejected is dispatched again as-is, because its text was already final;
- every retry counts (`attempts++`); at `Notifications:MaxAttempts` (default `3`) the row becomes `Abandoned`
  and stays unretryable. The cap lives on the aggregate, not in the endpoint.

### Preview

`POST /api/notification-templates/{templateKey}/preview` — the key comes from the route, the locale defaults
to `en`, and nothing is persisted or sent:

```json
{ "channel": "Email", "locale": "en",
  "data": { "referenceNumber": "FY-260302-00001" } }
```

```json
{ "templateId": "…", "templateKey": "case.submitted", "channel": "Email", "locale": "en",
  "tokens": ["referenceNumber", "applicantName"],
  "subject": "Your case FY-260302-00001 was received",
  "body": "Dear , …", "missingTokens": ["applicantName"], "length": 412 }
```

`missingTokens` lists the placeholders the sample data did not cover — they render as empty text in both the
preview and a real send, so a preview never shows a literal `{{applicantName}}`. Preview resolves an inactive
template too (it is an editor tool), unlike send.

### Templates

```json
{ "key": "insufficiency.reminder", "channel": "Email", "subject": "Reminder: {{referenceNumber}}",
  "body": "Dear {{applicantName}}, …", "locale": "en", "isActive": true }
```

```json
{ "id": "…", "key": "insufficiency.reminder", "channel": "Email", "locale": "en",
  "subject": "Reminder: {{referenceNumber}}", "body": "Dear {{applicantName}}, …",
  "isActive": true, "tokens": ["referenceNumber", "applicantName"],
  "createdAt": "…", "updatedAt": "…" }
```

`tokens` is derived from the stored subject and body, not stored. `key`, `channel` and `locale` are the
identity of a template and **cannot be changed** by `PUT` — the attempt is a `400`, so a rename means create a
new template and deactivate the old one. `PUT` is otherwise an edit of wording plus the `isActive` flag.
Templates seeded from `NotificationTemplateCatalog.Defaults` at start-up (`Notifications:SeedTemplates`,
default `true`) are never overwritten.

### Notification failure paths

| Situation | Code · HTTP | Message |
|---|---|---|
| send without a recipient | `validation_failed` · 400 | `validationErrors: [{ "field": "Recipient", "message": "A recipient is required." }]` |
| send without a template key | `validation_failed` · 400 | field `TemplateKey`, `A notification type (template key) is required.` |
| send with an undefined channel number | `validation_failed` · 400 | field `Channel`, `Unknown notification channel '9'; valid values are Email, Sms, InApp and WhatsApp.` |
| send with a channel name instead of a number | binder 400 | `channel` is a `byte`, so `"Email"` never binds — see [Parameter binding](#parameter-binding) |
| no active template and no fallback body | `notification_template_missing` · 422 | `No active {channel} template '{key}' ({locale}). Create the template (or send a pre-rendered body) and retry notification {notificationId}.` |
| unknown notification | `notification_not_found` · 404 | `Notification {notificationId} does not exist.` |
| retry a `Sent`/`Abandoned` row | `notification_not_retryable` · 409 | `Notification {notificationId} is '{status}' and cannot be retried.` |
| retry before the template exists | `notification_template_missing` · 422 | `No active {channel} template '{key}' exists yet; create it and retry.` |
| unknown template id | `notification_template_not_found` · 404 | `Notification template {templateId} does not exist.` |
| preview an unknown template | `notification_template_not_found` · 404 | `No {channel} template '{key}' ({locale}) exists.` |
| preview without a key | `validation_failed` · 400 | field `TemplateKey`, `A template key is required.` |
| create a second template for the same `(key, channel, locale)` | `notification_template_exists` · 409 | `A {channel} template for '{key}' ({locale}) already exists; update it instead of creating another.` |
| `PUT` that renames or re-channels | `validation_failed` · 400 | `'{oldKey}' {oldChannel} ({oldLocale}) cannot be renamed to '{key}' {channel} ({locale}); create a new template and deactivate this one.` |
| empty key | `validation_failed` · 400 | field `Key`, `A template key is required (for example case.submitted).` |
| key over 100 characters | `validation_failed` · 400 | field `Key`, `A template key may not exceed 100 characters.` |
| key not matching `^[a-z0-9]+([._-][a-z0-9]+)*$` | `validation_failed` · 400 | field `Key`, `A template key may only contain lower case letters, digits and '.', '-', '_' separators.` |
| undefined channel number | `validation_failed` · 400 | field `Channel`, `Unknown notification channel '9'; valid values are Email, Sms and InApp.` |
| locale over 10 characters | `validation_failed` · 400 | field `Locale`, `A locale may not exceed 10 characters.` |
| empty body | `validation_failed` · 400 | field `Body`, `A template body is required.` |
| body over 8000 characters | `validation_failed` · 400 | field `Body`, `A template body may not exceed 8000 characters.` |
| non-SMS template without a subject | `validation_failed` · 400 | field `Subject`, `A {channel} template needs a subject.` |
| subject over 300 characters | `validation_failed` · 400 | field `Subject`, `A subject may not exceed 300 characters.` |

An SMS template silently drops its subject (SMS has no subject line), so `subject` is absent on every stored
SMS template. Transports are simulated: `SimulatedNotificationSender` logs the message and returns
`sim-{guid}`, and a channel without a registered sender fails the row instead of dropping it.

## Identity engine — `:5087`

| Interface | Request | Success | Auth |
|---|---|---|---|
| `POST /api/v1/core/auth/login` | `{ "userType": "Internal", "identifier": "EMP-1001", "password": "OptimaFY#2026" }`; add `"isDev": 1` to ask for the one-time code | 200 v1 envelope `{ success, message, data: SignInResult }` | **Anonymous** |
| `POST /api/v1/core/auth/verify-otp` | `{ "challengeId": "otp_1f3a9c2d", "otp": "605714" }` | 200 the same `SignInResult` (no `otp`) | **Anonymous** |
| `GET /api/v1/core/auth/password-policy` | — | 200 `{ success, message, data: { "minLength": 10 } }` | **Anonymous** |
| `POST /api/auth/agent-token` | `{ "employeeCode": "EMP-1001" }` | **403 `forbidden`** unless `AllowLegacyEmployeeCodeTokens` | **Anonymous** |
| `POST /api/auth/applicant-token` | `{ "externalId": "APP-1001", "email": "k@example.com", "fullName": "Katherine Johnson" }` | **403 `forbidden`** unless `AllowApplicantExternalIdTokens` | **Anonymous** |
| `POST /api/agents/` | the registration body below | **201** `AgentResponse` | Administrator |
| `GET /api/agents/?role=&includeInactive=` | — | 200 bare `AgentResponse[]`, lowest caseload first | BusinessUser |
| `POST /api/agents/{agentId}/deactivate` | — (no body) | 200 `AgentResponse` with `isActive: false` | Administrator |
| `GET /api/agents/next?role=` | — | 200 `AgentResponse` | InternalService |

```json
{ "success": true, "message": "Authentication successful.",
  "data": { "accessToken": "eyJhbGci…", "tokenType": "Bearer",
            "expiresAt": "2026-03-02T18:14:00+00:00",
            "user": { "userId": "6f2c…", "userType": "Internal", "isSuperAdmin": false,
                      "employeeCode": "EMP-1001", "employeeName": "Katherine Johnson",
                      "roleCodes": ["validation_agent"], "permissions": ["org.read"],
                      "orgUnitId": "2d1c…" } } }
```

```json
{ "employeeCode": "EMP-1001", "email": "katherine@example.com",
  "fullName": "Katherine Johnson", "branch": "RUH-01",
  "roles": ["validation_agent"] }
```

### `isDev` and the one-time code

`isDev` is a hint, not an authority: send `1` and the host returns the code it just issued, for a front end
being wired up against a host with no SMS gateway. Anything else (or omitting it) is an ordinary sign-in.
The code is a **real** challenge — six digits from the cryptographic RNG, stored only as a salted SHA-256
hash in `CoreOtpChallenges`, single use, `OptimumCore:Auth:OtpExpirySeconds` seconds of life (default 300)
and `OtpMaxAttempts` wrong tries (default 5) before it burns. It is `int?` on the request, so only `1`
opts in — `true` is a `validation_failed` rather than a silent opt-in.

```json
POST /api/v1/core/auth/login
{ "userType": "Internal", "identifier": "EMP-1001", "password": "OptimaFY#2026", "isDev": 1 }
```

```json
{ "success": true, "message": "Authentication successful.",
  "data": { "accessToken": "eyJhbGci…", "tokenType": "Bearer",
            "expiresAt": "2026-12-01T19:25:20+00:00",
            "user": { "userId": "492be42f-…", "userType": "Internal", "isSuperAdmin": true,
                      "employeeCode": "EMP-1001", "employeeName": "OptimaFY Administrator",
                      "roleCodes": ["admin"],
                      "permissions": ["audit.read", "org.read", "org.write", "roles.read",
                                      "roles.write", "users.deactivate", "users.read", "users.write"],
                      "orgUnitId": "0e9e0cf7-…" },
            "otp": { "challengeId": "otp_86ad9a7d", "code": "605714",
                     "expiresAt": "2026-12-01T11:30:20+00:00", "expiresInSeconds": 300 } } }
```

```json
POST /api/v1/core/auth/verify-otp
{ "challengeId": "otp_86ad9a7d", "otp": "605714" }
```

`verify-otp` answers the same envelope **without** `otp`; `otp` is omitted (not `null`) on every response
that has no code to hand back, so an ordinary sign-in cannot be mistaken for a second factor. The token is
minted by the password step in both cases — the challenge is the second step of the flow, not a substitute
for the first. Read that as the current state, not the target: because step 1 already returned a usable
token, a client that skips `verify-otp` still signs in. Making the code a **gate** (step 1 returns a
challenge, step 2 returns the token) needs a delivery channel first and is
[roadmap item 12](10-Roadmap-and-Known-Gaps#12-the-second-factor-is-issued-but-not-required-and-nothing-delivers-it).

```json
{ "id": "…", "employeeCode": "EMP-1001", "email": "katherine@example.com",
  "fullName": "Katherine Johnson", "branch": "RUH-01",
  "roles": ["validation_agent"], "isActive": true, "openCaseload": 7 }
```

A token is also minted from an existing agent record (`POST /api/agents/`), and it is re-issued by calling the
same route again — the legacy route predates password sign-in. Both legacy routes (`agent-token`,
`applicant-token`) are closed by default. Applicants sign in themselves through the two-step flow under
`/api/v1/core/applicant` (see [v1 applicant self-service](#v1-applicant-self-service--apiv1coreapplicant)) and
always receive the single role `applicant`; a session is renewed by `POST /api/v1/core/auth/refresh`.

### v1 user management

`/api/v1/core/users` is a create-and-edit surface, not an upsert: `POST` answers **201** for a new employee
code and **409** for one that already exists, so a replayed HR feed cannot silently reset a password or wipe
a role set. Every row carries the joined extras the console needs (`orgUnitPath`, `leaderAgentId`,
`passwordSet`, `firstLoginRequired`), and null members are omitted rather than sent as `null`.

```json
POST /api/v1/core/users
{ "employeeCode": "EMP-9001", "employeeName": "Noura Al-Harbi",
  "email": "noura@optimafy.local", "gender": "F",
  "orgUnitId": "0e9e0cf7-79cb-4579-884b-cf572d9ee691",
  "roleCode": "validation_agent", "password": "Optima#2026-dev" }
```

```json
{ "success": true, "message": "User EMP-9001 created.",
  "data": { "userId": "793576f2-…", "employeeCode": "EMP-9001",
            "employeeName": "Noura Al-Harbi", "email": "noura@optimafy.local",
            "gender": "F", "branch": "HQ", "roleCodes": ["validation_agent"],
            "orgUnitId": "0e9e0cf7-…", "orgUnitPath": "/HQ/", "status": "Active",
            "openCaseload": 0, "passwordSet": true, "firstLoginRequired": true,
            "passwordChangedAt": "2026-12-01T11:25:44+00:00",
            "createdAt": "2026-12-01T11:25:44+00:00" } }
```

```json
GET /api/v1/core/users?pageSize=2&status=Active&sortBy=employeeCode&sortDirection=asc
```

```json
{ "success": true, "message": "OK",
  "data": { "items": [ { "userId": "492be42f-…", "employeeCode": "EMP-1001",
                         "employeeName": "OptimaFY Administrator",
                         "email": "admin@optimafy.local", "branch": "HQ",
                         "roleCodes": ["admin"], "orgUnitPath": "/HQ/",
                         "status": "Active", "openCaseload": 0, "passwordSet": true,
                         "firstLoginRequired": false,
                         "lastSignInAt": "2026-12-01T11:25:19+00:00" } ],
            "pagination": { "pageNumber": 1, "pageSize": 2,
                            "totalRecords": 4, "totalPages": 2 } } }
```

`?status=` accepts `Active` (the default), `Inactive` or `All`; `?sortBy=` accepts `employeeCode` (default),
`employeeName` or `createdAt`. Anything else is `validation_failed` with the field named rather than a silently
ignored parameter. `password` is honoured on **create only** — later changes go through
`PUT /api/v1/core/users/{id}/password`, which is audited as `user.password-changed`.


### v1 applicant self-service — `/api/v1/core/applicant`

Thirteen routes for the applicant portal, all in the v1 envelope. The sign-up form is anonymous; everything
else is either the two-step sign-in or is scoped to the `sub` of the applicant token (never an id from the
body). Every applicant route — these thirteen plus the portal flow below, 31 calls in all — has its full
request, response and failure table in
[14 · Applicant Website](14-Implementation-Guide/14-Applicant-Website).

| Method | Path | Auth | Notes |
|---|---|---|---|
| GET | `/clients` | Anonymous | The picker: active clients whose onboarding status is `Published` |
| GET | `/identity-document-types` | Anonymous | Active rows of the `identity-document-types` reference-data set (`PASSPORT`, `NATIONAL_ID`, `RESIDENCE_PERMIT`) |
| POST | `/identity-documents/scan` | Anonymous | `{ "contentBase64": "...", "contentType": "text/plain" }` or `{ "mrzText": "P<UTO...\nL8989..." }` → `MrzScanResponse` |
| POST | `/register` | Anonymous | Sign-up against a published client; **201** `ApplicantRegisterResponse` |
| POST | `/sign-in` | Anonymous | Step 1: `{ customerId, email, password, isDev? }` → `ApplicantChallengeResponse` (never a token) |
| POST | `/verify-otp` | Anonymous | Step 2: `{ challengeId, otp }` → `ApplicantSessionResponse` with the token **and** the dashboard |
| POST | `/password/change/request` | `policy.applicant` | `{ currentPassword, isDev? }` → code for the password change |
| POST | `/password/change/confirm` | Anonymous (the code is the credential) | `{ challengeId, otp, newPassword, confirmPassword? }` → `ApplicantPasswordChangedResponse` |
| POST | `/password/forgot` | Anonymous | `{ customerId, email, isDev? }` → code for a forgotten password (same confirm route consumes it) |
| GET | `/profile` | `policy.applicant` | `ApplicantProfileResponse` |
| PUT | `/profile` | `policy.applicant` | Partial edit; **409 `case_in_progress`** while a case is in flight |
| POST | `/identity-documents` | `policy.applicant` | `{ documentType, fileName, contentType, contentBase64 }` → **201** `ApplicantDocumentResponse` |
| GET | `/dashboard` | `policy.applicant` | Profile + cases (current status only) + document metadata |

**The identifier is composite.** An applicant signs in with `customerId` + `email`; the credential row is keyed
by `{CLIENTCODE}:{email}` (`Applicant.ComposeExternalId`), so one mailbox may be an applicant of two clients
and a duplicate is only a duplicate **within** one client (`409 duplicate_applicant`, checked on both email and
identity-document number).

**Sign-up.** Required: `customerId`, `email`, `firstName`, `lastName`, `dateOfBirth`, `nationality`,
`identityDocumentType`, `identityDocumentNumber`, `identityDocumentExpiry`. `password` is optional: when it is
omitted the platform generates a temporary one, emails it (`auth.temporary-password`) and marks the credential
`MustSetPassword`, so the next sign-in answers `mustChangePassword: true`. On a host with
`AllowDevOtpResponse` the caller may send `isDev: 1` to have the temporary password echoed in the response.
An optional `mrzText` is parsed and compared with the typed fields; every difference is a **warning**, never a
refusal (the form is the declaration, the scan is a convenience). An expired document, an unknown type or a
draft client is refused before a row exists.

**The scan.** The parser is ICAO 9303 (`PassportMrz.Parse`, TD1/TD2/TD3) and verifies every check digit: an
unreadable payload is `400 mrz_unreadable`, a bad check digit or an impossible date is `400 mrz_invalid`. This
build ships no OCR engine: a `text/*` payload (OCR in the browser) or an explicit `mrzText` is parsed, and an
image payload is `503 mrz_ocr_unavailable` until a host registers an OCR-backed `IMrzReader`.

**Sign-in is always two steps.** Step 1 verifies the password and answers
`{ challengeId, expiresAt, expiresInSeconds, purpose: "sign-in", mustChangePassword, otp? }` — never a token.
Step 2 redeems the code for the access token, the refresh pair and the dashboard:

```json
{ "success": true, "message": "Authentication successful.",
  "data": { "accessToken": "eyJhbGci…", "tokenType": "Bearer", "expiresAt": "2026-12-01T19:25:20+00:00",
            "user": { "applicantId": "…", "customerId": "ACME", "email": "applicant@example.com",
                      "fullName": "ANNA MARIA ERIKSSON", "roles": ["applicant"] },
            "sessionId": "sess_…", "refreshToken": "rt_…", "refreshExpiresAt": "2026-12-02T03:25:20+00:00",
            "mustChangePassword": false,
            "dashboard": { "profile": { … }, "hasCaseInProgress": false, "casesUnavailable": false,
                           "cases": [], "documents": [] } } }
```

The access token carries `user_type: "Applicant"`, the single role `applicant`, `actor: "Applicant"` and the
`customer_id` claim. The shared `POST /api/v1/core/auth/refresh` rotates the session and rebuilds those claims.

**The profile lock and the dashboard.** `PUT /profile` asks CaseEngine for the applicant's cases; any case
that has not reached a terminal stage (`Finalised`, `HandedToQa`, `Cancelled`) locks the edit with
`409 case_in_progress`, and an unreachable CaseEngine refuses the edit (`503 dependency_unavailable`). The
dashboard degrades instead: `casesUnavailable: true` with an empty list, so an outage next door never locks an
applicant out of their own page. `POST /identity-documents` accepts PDF/JPEG/PNG up to 5 MB
(`422 document_type_not_allowed`, `422 document_too_large`), stores the bytes with their SHA-256 in
`ApplicantDocuments`, and lists metadata only.

New error codes: `duplicate_applicant` (409), `applicant_not_found` (404), `applicant_inactive` (403),
`case_in_progress` (409), `mrz_unreadable` / `mrz_invalid` (400), `mrz_ocr_unavailable` (503),
`identity_document_type_not_allowed` (400), `identity_document_not_found` (404).

### v1 applicant case creation — `/api/v1/core/applicant`

Every route below requires `policy.applicant` and is scoped to the token's `sub`; none takes an applicant id
from the body. All answer the v1 envelope.

| Method | Path | Notes |
|---|---|---|
| GET | `/packages` | Active packages the applicant's client has adopted, with required/optional members and prices |
| GET | `/packages/{packageCode}` | One package with its checks' frozen field definitions (`fields[]`, `documentTypes[]`) |
| POST | `/case-documents` | **201** upload a check document `{ applicationNumber, checkReference, checkCode, fileName, contentType, contentBase64 }`; stores the bytes, hashes them and runs OCR (detected type, flagged type, extracted fields, OCR flags) |
| GET | `/case-documents` | Metadata list (`?applicationNumber=`) |
| GET | `/case-documents/{documentId}` | One owned document **with** `contentBase64`; another applicant's id answers 404 |
| POST | `/drafts` | Auto-save: creates (answers `DRF-MMYYYY-{SHORT}-NNNNNN`, **201**) when `draftNumber` is omitted, updates in place otherwise; a submitted draft is read-only (409) |
| GET | `/drafts` | The applicant's drafts, newest first |
| GET | `/drafts/{draftNumber}` | Full draft data `{ persona, identity, checks: [{ checkReference, checkCode, values, documentIds[] }] }` |
| POST | `/drafts/{draftNumber}/validate` | Validates values against the frozen check schema and requires ≥1 document per check; returns `errors`, checks and the resolved quote |
| GET | `/drafts/{draftNumber}/acknowledgment` | Only when valid: applicant, client, checks, quote, declaration text |
| GET | `/drafts/{draftNumber}/loa` | Letter of Authorisation HTML (unsigned or signed) |
| POST | `/drafts/{draftNumber}/signature` | `{ signerName, signatureImageBase64?, signatureContentType? }` (JPEG up to 1 MB or a typed name) → renders and stores the signed LOA PDF; answers its sha256 + base64 (the image-type error still reports field `signatureImageContentType`) |
| GET | `/drafts/{draftNumber}/loa.pdf` | The stored signed LOA PDF (`409 conflict` before signing) |
| POST | `/cases` | Submit a validated, signed draft `{ draftNumber, subjectName?, payment? }` → **201** case created in CaseEngine (`032026-ACME-000001` style reference) |
| GET | `/cases/{referenceNumber}` | Case view: status, checks, package/quote, payment summary, documents, insufficiency state |
| POST | `/cases/{referenceNumber}/insufficiencies/{checkCode}/documents` | Attach an additional document to an open insufficiency (**409**/404 when none is open; `intake_check_unresolved` for an unknown check); queues `case.insufficiency-document-uploaded` |
| GET | `/notifications` | Notification history; delivery states mapped `Sent → Delivered`, `Failed/Abandoned → Failed`, `Pending → Pending` |
| GET | `/activity` | The applicant's ALCOA+ activity log page (`?page=&pageSize=`) with `chainValid` and per-row sequence/hash chain |

**Payment.** For a `B2C` client the submit body must carry the details of a payment the frontend already
completed: `{ paymentReference, paidAt, amount }` plus optional itemisation (`currency`, `packageCode`,
`packageCost`, `additionalChecks[]`, `checkCount`, `total`). The backend validates it against the resolved
quote (amount = package + selected optional checks, currency/package/cost/check count consistent), refuses a
future or stale `paidAt` (7-day capture window), and stores one `ApplicantPayments` row per reference
(`409 conflict` on reuse by an active record; a `Rejected` row from a refused case is retried with the same
reference). For a `B2B` client payment is skipped and no row is written. Clients default to `B2B`; staff switch
a client with `PUT /api/v1/core/clients/{clientId}/payment-type` (`{ "paymentType": "B2C" }`, permission
`clients.write`). The dashboard (`GET /dashboard`) carries `paymentType`. The same permission sets a client's
business-partner portal switches (roadmap item 18) with
`PUT /api/v1/core/clients/{clientId}/portal-features`
(`{ "enableBusinessPartners": true, "autoApproveBusinessPartners": false }`; both optional, an omitted switch
keeps its value, and turning registration off turns auto-approval off with it). The client read model carries
`enableBusinessPartners` and `autoApproveBusinessPartners`.

The rest of the Add/Edit Client screen's profile blocks (roadmap item 18, migration
`AddClientProfileFields`) go through `PUT /api/v1/core/clients/{clientId}/profile` (`clients.write`):
identity (`aliasName`, `urlName`), service configuration (`serviceProvider`, `serviceType`,
`paymentGateway`, `smsGateway`, `authenticationMethod`), the two other portal switches
(`enableReferenceBasedRegistration`, `enableFeedback`), the descriptions (`descriptionEn`, `descriptionAr`)
and the eight branding links (`baseUrl`, `homePageUrl`, `supportUrl`, `aboutUsUrl`, `privacyPolicyUrl`,
`termsOfUseUrl`, `pricingUrl`, `youTubeUrl`). Every member is optional - omitted keeps the stored value, an
empty string clears it - a link must be an absolute http(s) URL (`validation_failed` naming the field) and
the whole set is on the client read model.

**OCR.** Every case-document upload runs `IDocumentOcrEngine`: the shipped `StubDocumentOcrEngine` is
deterministic and parses MRZ zone text with `PassportMrz` (detected type `PASSPORT`, extracted fields); setting
`Ocr:Provider=Http` with `Ocr:Endpoint`/`Ocr:ApiKey` swaps in `HttpDocumentOcrEngine`. A detected type outside
the check definition's expected `documentTypes` (an optional `ocrExtract` object in the frozen check body;
defaults to `PASSPORT`, `NATIONAL_ID`, `RESIDENCE_PERMIT`) sets `documentTypeFlagged: true`.

**Draft reminders.** `ApplicantDraftReminders` (`Enabled`, `IntervalMinutes`, `ReminderAfterHours`,
`ReminderIntervalHours`, `MaxReminders`, `ResumeBaseUrl`) drives a hosted sweep: an untouched draft gets one
`case.draft-reminder` email per interval (up to the maximum) with a deep link `{ResumeBaseUrl}/{draftNumber}`;
the next auto-save resets the reminder window.

**Activity log.** Every document upload, draft save/validation, acknowledgment, signature, payment,
submission, insufficiency upload and reminder appends a row to `ApplicantActivities` with actor, server UTC
timestamp, correlation id, per-applicant gap-free sequence, previous hash and hash. The log has no update or
delete path; `GET /activity` recomputes the chain and reports `chainValid`.

**Case references.** `MMYYYY-{SHORT}-{000001}` where `SHORT` is the customer's `Client.ClientCode` (or `GEN`),
from a year-scoped counter that resets on 1 January.

### v1 corporate portal — `/api/v1/core/corporate` and `/api/v1/core/corporates`

Roadmap item 19: the PRO / business-partner portal and its IMS surface, all in the v1 envelope. Samples and the
failure tables live in
[15 · Corporate & PRO Portal](14-Implementation-Guide/15-Corporate-and-PRO-Portal).

| Method | Path | Auth | Notes |
|---|---|---|---|
| POST | `/corporate/register` | Anonymous | Self registration → **201**; requires `clientCode` (roadmap item 18: the client must be active, published and have `enableBusinessPartners`; `403 corporate_registration_closed` otherwise) — or a `referenceCode` issued by the client, which selects the client instead and requires `enableReferenceBasedRegistration` (`400 reference_code_invalid` for an unknown or revoked code, `validation_failed` on `referenceCode` when a `clientCode` sent alongside names another client); lands `Pending` - or `Active` with no payment method when the client's `autoApproveBusinessPartners` is on; registering person becomes the primary owner |
| GET | `/corporate/clients` | Anonymous | The registration form's client picker: active, published clients with `enableBusinessPartners`, each with `autoApprove` |
| POST | `/corporate/feedback` | `policy.corporate` | `{ rating, comment? }` → **201** `{ id, clientId, rating, comment, submittedAt }`; the client is the one the caller's corporate is bound to, never a value from the body; 1-5 and ≤1000 characters (`validation_failed` on `rating` / `comment`); `403 corporate_not_active` for a corporate that is not Active, `403 corporate_feedback_closed` while the client's `enableFeedback` switch is off |
| POST | `/corporate/sign-in` | Anonymous | Step 1: `{ email, password, isDev? }` → `CorporateChallengeResponse` (never a token) |
| POST | `/corporate/verify-otp` | Anonymous | Step 2: `{ challengeId, otp }` → `CorporateSessionResponse` (role `pro`, `user.permissions`, `profile`, refresh pair) |
| POST | `/corporate/password/change/request` | `policy.corporate` | `{ currentPassword, isDev? }` → code for the password change |
| POST | `/corporate/password/change/confirm` | Anonymous (the code is the credential) | `{ challengeId, otp, newPassword, confirmPassword? }` → `{ proId, corporateId, changedAt, sessionsRevoked }` |
| POST | `/corporate/password/forgot` | Anonymous | `{ email, isDev? }` → code for a forgotten password, and the way an invited user sets a first password |
| POST | `/corporate/demo-requests` | Anonymous | `{ fullName, email, phoneNumber?, corporateName?, message? }` → **201** |
| GET / PUT | `/corporate/profile` | `policy.corporate` | The corporate profile; PUT is a partial edit |
| GET | `/corporate/wallet` | `policy.corporate` | `{ currency, totalToppedUp, totalUsed, balance, entries[] }` — sums of the ledger |
| GET | `/corporate/users` | `policy.corporate` + `manage_users` | The corporate's users with `permissions` codes |
| POST / PUT / DELETE | `/corporate/users[/{proId}]` | `policy.corporate` + `manage_users` | Invite (`{ fullName, email, phoneNumber?, permissions? }`), edit / replace permissions / activate, remove (the primary owner is refused) |
| POST | `/corporate/users/{proId}/resend-invite` | `policy.corporate` + `manage_users` | Fresh invitation hash + set-password flag |
| GET | `/corporate/packages` | `policy.corporate` (Active) | The packages of the corporate's client (`client_package_not_found` on an unknown code via `/{packageCode}`) |
| GET | `/corporate/packages/{packageCode}` | `policy.corporate` (Active) | One package with the frozen field schema of each of its checks |
| POST | `/corporate/cases` | `policy.corporate` + `create_case` | B2B submission on behalf of an applicant: `{ applicantName, applicantEmail, applicantPhone?, subjectName?, packageCode, selectedOptionalChecks?, documents? }` → **201** `{ status: "submitted", paymentMethod, chargeStatus, case }`, or `status: "awaiting_payment"` with `pendingSubmission` when the method is `pay_on_submit`; the intake carries the corporate, the user and the user's name |
| POST | `/corporate/submissions/{submissionId}/payment` | `policy.corporate` + `create_case` | `{ paymentReference, paidAt?, amount? }` — releases a held pay-on-submit submission: the reference must be present and unused (`corporate_payment_reference_invalid`), the amount must cover the held price, and only then does the case reach CaseEngine |
| GET | `/corporate/cases` | `policy.corporate` (Active) | Case dashboard: `cards` (total / pending / inProgress / closed), `rows` with `submittedByUserName` and paging; filters `status` (`pending` / `in_progress` / `closed`), `keyword`, `from`, `to`; without `view_all_cases` only the caller's own rows |
| GET | `/corporate/cases/{referenceNumber}` | `policy.corporate` (Active) | One case view; a reference another corporate submitted (or another user's without `view_all_cases`) answers 404 |
| POST | `/corporate/cases/{referenceNumber}/insufficiencies/{checkCode}/documents` | `policy.corporate` + `create_case` | Attaches a document to an open insufficiency on the applicant's behalf (**409** `insufficiency_not_found` when none is open, `intake_check_unresolved` for an unknown check, 404 for a case the corporate did not submit or the user cannot see); queues `corporate.case.insufficiency-document-uploaded` to the uploader |
| GET | `/corporate/notifications` | `policy.corporate` (Active) | The signed-in user's own notification history, with the applicant portal's delivery-state mapping |
| GET | `/corporate/billing/summary` | `policy.corporate` + `view_billing` | Finance dashboard: `currency`, `walletBalance`, `totalToppedUp`, `totalUsed`, `remainingCredit`, `outstandingTotal`, `outstandingInvoices`, `monthToDateSpend` |
| GET | `/corporate/invoices` | `policy.corporate` + `view_billing` | The corporate's invoices, `status` filter (`issued` / `paid` / `overdue` / `void`), paged, without lines |
| GET | `/corporate/invoices/{invoiceId}` | `policy.corporate` + `view_billing` | One invoice with its `lines` |
| GET | `/corporates` | `corporates.read` | List Corporate: `search`, `status`, `corporateType`, `paymentMethod`, `email`, `phoneNumber`, `clientCode`, `corporateName`, paged, with `memberCount`, `pendingInvitations`, `walletBalance`, `applicationsCount` |
| GET | `/corporates/summary` | `corporates.read` | The KPI strip (total / pending / active / suspended corporates, users, wallet, demo requests) |
| GET / PUT | `/corporates/{corporateId}` | `corporates.read` / `corporates.write` | One profile; the edit |
| POST | `/corporates/{corporateId}/review` | `corporates.review` | `{ reviewStatus, paymentMethod?, remarks? }` — status + payment method is the approval |
| GET | `/corporates/{corporateId}/users` | `corporates.read` | CorpPro Users List |
| POST / PUT / DELETE | `/corporates/{corporateId}/users[/{proId}]` | `corporates.write` | Add (invites), edit/activate, remove (the primary owner is refused) |
| POST | `/corporates/{corporateId}/users/{proId}/resend-invite` | `corporates.write` | Fresh invitation hash + set-password flag |
| GET | `/corporates/{corporateId}/wallet` | `corporates.read` | The wallet header and its entries |
| POST | `/corporates/{corporateId}/wallet/top-ups` | `corporates.wallet` | `{ amount, currency, reference?, note? }` |
| GET | `/corporates/{corporateId}/applications` | `corporates.read` | The corporate's Applications tab: `cards`, `rows` (with `submittedByUserName`), filters `status`, `keyword`, `from`, `to`, paging |
| GET | `/corporates/{corporateId}/applications/summary` | `corporates.read` | The four case cards only |
| GET | `/corporates/{corporateId}/invoices[/{invoiceId}]` | `corporates.read` | The corporate's invoices and one invoice with its lines |
| POST | `/corporates/{corporateId}/invoices/generate` | `corporates.wallet` | `{ period? }` (`yyyy-MM`, the current month when omitted) — collects the period's unbilled charges into one invoice; a second run finds nothing left to bill |
| POST | `/corporates/{corporateId}/invoices/{invoiceId}/pay` | `corporates.wallet` | `{ paymentReference?, paidAt?, notes? }` — marks the invoice paid |
| GET / PATCH | `/corporates/demo-requests[/{id}]` | `corporates.read` / `corporates.write` | The demo-request list (`status`) and its update |

A corporate user is a `Pro` row carrying `CorporateId`, and its credential lives under `userType = Pro` keyed by
email. Sign-in is two-step (`isDev: 1` echoes the code on a host with `AllowDevOtpResponse`); the token carries
the single role `pro`, one `corporate_permission` claim per granted permission code (`create_case`,
`view_billing`, `view_all_cases`, `manage_users`; the primary owner holds all four implicitly) and the shared
`POST /api/v1/core/auth/refresh` rotates it, re-reading the permissions from the `Pro` row. A trade action
passes the gate: an active account, an `Active` corporate (`corporate_not_active` for a pending, suspended or
rejected one) and the permission the action needs (`corporate_permission_denied`). The wallet is always computed
as sums over the append-only ledger, and top-ups are recorded by Finance — there is no payment gateway
(`wallet_top_up`, `monthly_invoice`, `pay_on_submit`; the draw-down per B2B submission is not built yet).
Error codes: `duplicate_corporate_email` (409), `corporate_not_found` (404), `corporate_member_not_found` (404),
`corporate_user_not_found` (404), `corporate_not_active` (403), `corporate_permission_denied` (403),
`corporate_client_missing` (409), `corporate_review_invalid` (400),
`corporate_payment_method_required` (409), `corporate_pending_submission_not_found` (404),
`corporate_payment_reference_invalid` (400), `corporate_wallet_insufficient` (409),
`corporate_wallet_currency_mismatch` (409), `corporate_demo_request_not_found` (404),
`corporate_feedback_closed` (403), `reference_code_invalid` (400), `reference_code_exists` (409),
`reference_code_not_found` (404). The corporate portal's
emails use the corporate-worded templates `corporate.auth.otp`, `corporate.auth.password-changed` (slice 9)
and `corporate.case.insufficiency-document-uploaded` (slice 10). Invoice generation is also run by the monthly
sweep (`CorporateInvoices` settings, slice 11), which bills the previous UTC month for Active monthly-invoice
corporates on or after the configured issue day.

### v1 client management

The client master, its configuration and the two design catalogues. All of these answer the v1 envelope
and are permission-checked — full request/response samples, the adopt/migrate lifecycle and the UI states
are in [09 · Client Management](14-Implementation-Guide/09-Client-Management-Frontend).

| Method | Path | Permission |
|---|---|---|
| `GET` | `/api/v1/core/clients?search=&kamAgentId=&status=&serviceProvider=&serviceType=&paymentGateway=&smsGateway=&authenticationMethod=&enableBusinessPartners=&autoApproveBusinessPartners=&enableReferenceBasedRegistration=&enableFeedback=&sort=&direction=&pageNumber=&pageSize=` | `clients.read` (`sort`: `clientCode` / `clientName` / `createdAt` / `updatedAt` / `serviceProvider` / `paymentGateway`, `direction`: `asc` / `desc`, an unknown key falls back to `clientCode`; the five service-configuration filters match case-insensitively) |
| `GET` | `/api/v1/core/clients/export` (the same filters and sort) | `clients.read` — `text/csv` download of the filtered, sorted list, unpaged |
| `POST` | `/api/v1/core/clients` | `clients.write` |
| `GET` · `PUT` | `/api/v1/core/clients/{clientId}` | `clients.read` · `clients.write` |
| `PUT` | `/api/v1/core/clients/{clientId}/profile` | `clients.write` (identity, service configuration, portal switches, descriptions, branding links — item 18) |
| `GET` | `/api/v1/core/clients/{clientId}/counters` | `clients.read` (the eight List-client counters — item 18) |
| `GET` · `POST` | `/api/v1/core/clients/{clientId}/reference-codes` | `clients.read` · `clients.write` (item 18: `{ code?, label? }`, a generated `REF-XXXXXXXX` when `code` is omitted) |
| `POST` | `/api/v1/core/clients/{clientId}/reference-codes/{codeId}/revoke` | `clients.write` (item 18: keeps the row, sets `revokedAt`) |
| `PATCH` | `/api/v1/core/clients/{clientId}/activate` · `/deactivate` | `clients.deactivate` |
| `PUT` | `/api/v1/core/clients/{clientId}/key-account-manager` | `clients.kam` |
| `GET` | `/api/v1/core/key-account-managers` | `clients.kam` |
| `GET` | `/api/v1/core/clients/{clientId}/configuration?includeHistory=` | `clients.read` |
| `PUT` | `/api/v1/core/clients/{clientId}/caseflow` | `clients.caseflow` |
| `GET` | `/api/v1/core/clients/{clientId}/tat` | `clients.read` (the client's TAT agreement, or the house baseline with `isDefault: true`) |
| `PUT` · `DELETE` | `/api/v1/core/clients/{clientId}/tat` | `clients.tat` (author / withdraw the agreement the clocks run on) |
| `GET` | `/api/v1/core/tat-agreements/{clientCode}` | `internal` key (what CaseSlaEngine and InsuffEngine read) |
| `POST` · `DELETE` | `/api/v1/core/clients/{clientId}/checks` · `/checks/{checkCode}` | `checks.write` |
| `POST` | `/api/v1/core/clients/{clientId}/checks/{checkCode}/validate` | `checks.write` |
| `GET` | `/api/v1/core/clients/{clientId}/packages` | `clients.read` |
| `POST` | `/api/v1/core/clients/{clientId}/packages` | `packages.write` (authors a client-owned package) |
| `POST` | `/api/v1/core/clients/{clientId}/packages/adopt` | `packages.write` (copies a catalogue package + its checks) |
| `PUT` · `DELETE` | `/api/v1/core/clients/{clientId}/packages/{packageId}` | `packages.write` |
| `POST` | `/api/v1/core/clients/{clientId}/packages/quote` | `clients.read` |
| `PUT` · `DELETE` | `/api/v1/core/clients/{clientId}/packages/{packageId}/prices/{currencyCode}` | `prices.write` |
| `GET` · `POST` | `/api/v1/core/clients/{clientId}/check-keywords` | `clients.read` · `checks.write` |
| `DELETE` | `/api/v1/core/clients/{clientId}/check-keywords/{keyword}` | `checks.write` |
| `GET` · `POST` | `/api/v1/core/workflow-definitions` | `workflows.read` · `workflows.write` |
| `GET` | `/api/v1/core/workflow-definitions/{definitionId}` · `…/versions/{version}` | `workflows.read` |
| `POST` | `/api/v1/core/workflow-definitions/{definitionId}/versions` | `workflows.write` |
| `GET` · `POST` | `/api/v1/core/check-definitions` | `checks.read` · `checks.write` |
| `GET` | `/api/v1/core/check-definitions/{id}` · `…/versions/{version}` | `checks.read` |
| `POST` | `/api/v1/core/check-definitions/{id}/versions` | `checks.write` |
| `GET` · `POST` | `/api/v1/core/check-packages` | `checks.read` · `checks.write` |
| `GET` | `/api/v1/core/check-packages/{id}` · `…/versions/{version}` | `checks.read` |
| `POST` | `/api/v1/core/check-packages/{id}/versions` | `checks.write` |
| `POST` | `/api/v1/core/workflow-definitions/{definitionId}/retire` | `workflows.write` |
| `POST` | `/api/v1/core/check-definitions/{id}/retire` | `checks.write` |
| `POST` | `/api/v1/core/check-packages/{id}/retire` | `checks.write` |
| `GET` | `/api/v1/core/clients/{clientId}/onboarding` · `…/history` · `…/publication` | `clients.read` |
| `POST` | `/api/v1/core/clients/{clientId}/onboarding/submit` | `clients.onboarding.submit` |
| `POST` | `/api/v1/core/clients/{clientId}/onboarding/approve` · `/reject` | `clients.review` |
| `GET` | `/api/v1/core/clients/{clientId}/onboarding/review` | `clients.review` |
| `POST` | `/api/v1/core/clients/{clientId}/onboarding/publish` | `clients.publish` |
| `GET` | `/api/v1/core/clients/{clientId}/audit?action=&entityType=&pageNumber=&pageSize=` | `clientaudit.read` |
| `GET` · `POST` | `/api/v1/core/clients/{clientId}/personal-data` | `clients.read` · `personaldata.write` |
| `PUT` · `DELETE` | `/api/v1/core/clients/{clientId}/personal-data/{fieldId}` | `personaldata.write` |
| `GET` · `POST` | `/api/v1/core/lookups/countries` · `/lookups/currencies` | `lookups.read` · `lookups.write` |
| `PUT` · `PATCH …/active` | `/api/v1/core/lookups/{countries\|currencies}/{code}` | `lookups.write` |
| `GET` | `/api/v1/core/reference-data` · `/reference-data/{set}` · `/{set}/{code}` · `/{set}/{code}/usage` | `lookups.read` |
| `POST` · `PUT` · `PATCH …/active` · `DELETE` | `/api/v1/core/reference-data/{set}[/{code}]` | `lookups.write` |
| `GET` · `POST` | `/api/v1/core/reference-data/currencies/rates` · `/currencies/{code}/rates[/as-of]` | `lookups.read` · `lookups.write` |
| `PUT` | `/api/v1/core/clients/{clientId}/country` | `clients.write` |
| `GET` · `POST` | `/api/v1/core/clients/{clientId}/check-definitions` | `checks.read` · `checks.write` |
| `GET` · `PUT` · `DELETE` | `/api/v1/core/clients/{clientId}/check-definitions/{checkCode}[/revisions]` | `checks.read` · `checks.write` |
| `GET` | `/api/v1/core/reports/onboarding` | `clients.reports.read` |

All three catalogues are **append-only**: a version is published, never edited, and a client's copy of it is
frozen at adoption. `updateAvailable` is derived on every read, not stored.

A **retire** withdraws a definition from adoption without deleting anything: published versions stay on
disk (the copies clients took from them must remain explainable) and a retired definition can no longer be
adopted (`workflow_not_assignable`). It answers **409 `definition_in_use`** while a case is still in flight
on it — or while a case cannot prove which definition it runs, because such a case may be on this one — and
**503 `dependency_unavailable`** when CaseEngine cannot be asked. Retiring an already retired definition is
idempotent.

A check body is **bilingual by rule**: `{ code, title, titleAr, fields[] }` with a `labelAr` on every
field, required at publish (≤200 characters, no bidirectional override characters). A `dropdown` /
`multiselect` option is either a bare value string or `{ "value": "A", "labelEn": "…", "labelAr": "…" }`,
and submitted data is matched on `value` only — the labels are presentation. The stored canonical form is
compact, null-free, with Arabic written as Arabic.

**Families are data, but publishing needs one.** A check declares a family (`Education`, `Employment`,
`Certification`, or any value a client invents) at create or publish; publishing without one answers
**400 `check_family_missing`**. The family is frozen onto the version and copied to every client copy, so a
case reports under the heading it started with.

A **package** body is `{ code, title, titleAr, price, currency, checks: [{ checkCode, isOptional, unitCost }] }`.
Publishing it answers its own gates: **400 `package_has_no_checks`**, **400 `duplicate_check_in_package`**,
**400 `optional_check_needs_price`** (an optional member must carry its own cost, D4), and **400
`check_package_invalid`** when the body names a check the catalogue does not have. A member with no published
version — or a retired one — is **409 `check_not_published`**. Retiring a package answers **409
`check_package_in_use`** while an in-flight case still runs one of its checks. **Authoring** and **adopting**
are separate routes on purpose: `POST /clients/{id}/packages` writes a new client-owned package (its members
must be checks the client already adopted), while `POST /clients/{id}/packages/adopt` copies a catalogue
package **and adopts every member check**, so one call configures a client end to end. The quote
(`POST /clients/{id}/packages/quote { selectedOptionalChecks }`) is `price + Σ(selected optional unitCost)`,
and prices are one row per currency (`PUT …/packages/{packageId}/prices/{currencyCode}`) — nothing converts.

**Onboarding is a ladder, not a flag.** `onboardingStatus` runs `Draft → Submitted → Approved|Rejected →
Published`; every decision records the `configurationVersion` it was taken on, and any configuration write
bumps that version and drops the record back to `Draft`. `GET …/onboarding/review` returns what a publication
would release **and** the `blockingIssues[]` that stop it (`client-inactive`, `country`, `caseflow`,
`checks`, `packages`, `package-price`, `personal-data`), using the same validation as `publish` — which refuses
with **409 `client_publish_blocked`** while any blocker stands and **409 `client_onboarding_state_invalid`**
when the record is not `Approved`. Publishing writes an immutable `CoreClientPublications` row
(`snapshotJson`, SHA-256 `fingerprint`, per-client `publicationNumber`); a client that was never published
answers **409 `client_not_published`** on the publication read. The full contract is
[11 · Client Onboarding](14-Implementation-Guide/11-Client-Onboarding).

**Keywords are client-scoped** (D5): `POST /clients/{id}/check-keywords { checkCode, keyword, language }` is
**409 `check_not_configured_for_client`** when the client has not adopted that check and **409
`check_keyword_exists`** when the keyword is already mapped (normalised: trimmed, whitespace collapsed,
case-folded), so two clients may use the same word for different checks.

Service-to-service routes carry the DTO directly (no envelope) and need the `X-Internal-Api-Key` scheme:

| Method | Path | Purpose |
|---|---|---|
| `GET` | `/internal/clients/{clientId}/caseflow` | the client's frozen workflow + fingerprint |
| `GET` | `/internal/clients/by-code/{clientCode}/caseflow` | the same, keyed by `CaseFile.CustomerId` |
| `GET` | `/internal/clients/by-code/{clientCode}/configuration` | readiness + the versions a new case must pin (workflow, package and checks) |
| `GET` | `/internal/clients/kam/{agentId}/codes` | the client codes a KAM owns; empty means "see nothing" |
| `GET` | `/internal/workflow-definitions/{definitionId}/{version}` | a published body + fingerprint |
| `GET` | `/internal/workflow-manifest` · `/internal/check-manifest` · `/internal/check-package-manifest` | fingerprints only, no bodies |
| `POST` | `/internal/intake/resolve` | which checks this client would run, with schemas and the quote |

`POST /internal/intake/resolve` takes `{ clientCode, packageCode?, requestedChecks?, selectedOptionalChecks?,
freeText?, locale? }` and answers `{ clientCode, packageCode, packageVersion, packageFingerprint,
packagePrice, currency, checks: [{ checkCode, checkNameEn, checkNameAr, family, version, fingerprint,
isOptional, unitCost, inPackage, definitionJson }], quoteTotal, matchedKeywords }`. It is **read-only,
cacheable and fails closed**: an unknown client (`404 client_not_found`), an unready one (`409
client_not_ready`), a package the client does not run (`409 package_not_configured_for_client`), a duplicate
check (`400 intake_duplicate_check`) or a check the client has not adopted (`400 intake_check_unresolved`) are
all refusals — never an empty resolution that would start a case with nothing to run.

CaseEngine exposes the mirror image of the third guard, under the same internal key:

| Method | Path | Purpose |
|---|---|---|
| `GET` | `/internal/cases/in-flight?clientCode=&definitionId=&checkCode=` | the cases still in flight, filtered |
| `GET` | `/internal/cases/counts?clientCode=` | `{ total, inFlight }` for one client — what the client counters read |
| `POST` | `/internal/cases/clients/{clientCode}/deactivate` | cancels every in-flight case of a deactivated client |
| `POST` | `/internal/cases/{caseId}/spokes/{spoke}/result` | a spoke reporting a terminal result |

### Token shape

| Aspect | Contract |
|---|---|
| Algorithm | HS256 over `Jwt:SigningKey` (must be ≥ 32 bytes, checked at start-up) |
| `iss` / `aud` | `Jwt:Issuer` / `Jwt:Audience` — the `JwtOptions` defaults are `optimafy` / `optimafy-clients`, while every shipped `appsettings.json` sets `optima-fy-identity` / `optima-fy`. Every service must be configured with the **same** pair, because each one validates issuer and audience itself |
| Lifetime | `Jwt:AccessTokenMinutes`, default `60` (1 h); `expiresAt` is the exact expiry. The refresh pair lives `Jwt:RefreshTokenMinutes`, default `480` |
| Claims | `sub` (subject id), `name`, `actor`, `branch` (agents only), and one `role` claim per slug |
| `actor` | derived from the roles: `internal` → `System`, `admin` → `Admin`, `team_leader` → `TeamLeader`, `imt_agent` → `ImtAgent`, `validation_agent` → `ValidationAgent`, `integration` → `Integration`, `applicant` → `Applicant`, `key_account_manager` → `KeyAccountManager`. An unmapped slug falls through to `System`, which is why every slug in `Roles.All` must have a branch |
| Validation | issuer, audience, signing key and lifetime are all checked; `ClockSkew` is 30 s and `MapInboundClaims` is off, so `sub` and `role` arrive under those exact names |

Role slugs — the only values `POST /api/agents/` accepts (they are trimmed and lower-cased): `applicant`,
`validation_agent`, `imt_agent`, `team_leader`, `key_account_manager`, `integration`, `admin`, `internal`.

### What a policy means

| Policy | Satisfied by |
|---|---|
| `BusinessUser` | any authenticated principal |
| `Applicant` | `applicant` or `admin` |
| `ValidationAgent` | `validation_agent` or `admin` |
| `CaseDeskRead` | `validation_agent`, `admin` or `key_account_manager` — the case list and detail read path; a KAM's row scope is applied in the endpoint |
| `QualityAssurance` | `imt_agent`, `team_leader` or `admin` |
| `Administrator` | `admin` |
| `InternalService` | the `X-Internal-Api-Key` scheme only (`InternalAuth:ApiKey`) — the policy pins `AuthSchemes.Internal`, so a JWT cannot satisfy it even with the `internal` role |


A missing, expired or malformed token is `401` with an **empty body**; an authenticated principal without the
required role is `403`, also empty. The gateway forwards `Authorization` and `X-Internal-Api-Key` untouched,
so the policy is always evaluated by the owning engine.

### Identity failure paths

| Situation | Code · HTTP | Message |
|---|---|---|
| `login` with an unknown identifier **or** a wrong password | `invalid_credentials` · **401** | `The identifier or password is incorrect.` — the same code and message either way, so the form cannot enumerate staff |
| `login` on a deactivated agent | `account_inactive` · 403 | `This account is deactivated. Contact an administrator.` — the account state is checked **before** the password, so a disabled employee never reaches the hash |
| `login` after 5 consecutive failures (`MaxFailedAttempts`) | `account_locked` · 403 | `Too many failed sign-in attempts. Try again after …` |
| `login` without `userType`, or with an unknown one | `validation_failed` · 400 | `errors: [{ "field": "userType", "code": "validation_failed", "message": "A user type is required: Internal, Pro or Applicant." }]` |
| `login` with `userType: Pro` or `Applicant` | `not_implemented` · **501** | `… sign-in ships with the OTP challenge, which is not built yet. …` — for `Applicant` the shared route is simply not theirs: use `/api/v1/core/applicant/sign-in` |
| `login` with `isDev: 1` on a host without `AllowDevOtpResponse` | `dev_otp_not_enabled` · **403** | `This host does not return one-time codes. Set OptimumCore:Auth:AllowDevOtpResponse to true on a development host and send isDev: 1 again.` |
| `verify-otp` with an unknown challenge id **or** a wrong code | `otp_invalid` · **400** | `The one-time code is not valid.` — one answer for both, so the route cannot probe which challenges exist |
| `verify-otp` after the code was already redeemed | `otp_already_used` · **400** | `This one-time code has already been used. Sign in again for a new one.` |
| `verify-otp` past `OtpExpirySeconds` | `otp_expired` · **400** | `This one-time code has expired. Sign in again for a new one.` |
| `verify-otp` after `OtpMaxAttempts` wrong codes | `otp_attempts_exceeded` · **429** | `Too many attempts on this one-time code. Sign in again for a new one.` |
| `verify-otp` without `challengeId` or `otp` | `validation_failed` · 400 | field `challengeId` / `otp` |
| `POST /api/v1/core/users` with an employee code that exists | `duplicate_employee_code` · **409** | `Employee code 'EMP-9001' is already in use.` — approve the code change instead of editing |
| `POST /api/v1/core/users` with an email another user owns | `duplicate_email` · **409** | `Email 'noura@optimafy.local' already belongs to another user.` |
| `POST /api/v1/core/users` without `orgUnitId` | `validation_failed` · 400 | field `orgUnitId`, `An organisation unit is required.` |
| `POST /api/v1/core/users` with `gender` other than `M`/`F` | `validation_failed` · 400 | field `gender`, `Gender must be 'M' or 'F'.` |
| `POST /api/v1/core/users` with a machine role | `validation_failed` · 400 | field `roleCodes`, `Machine role(s) cannot be granted to a person: integration.` |
| `PATCH .../deactivate` on your own account | `cannot_deactivate_self` · **409** | `You cannot deactivate your own account; ask another administrator to do it.` |
| `PATCH .../deactivate` on the only active `admin` | `last_super_admin` · **409** | `'EMP-1001' is the last active administrator; grant admin to someone else first.` |
| `PATCH .../activate` on an active account | `conflict` · 409 | `User 'EMP-1001' is already active.` |
| `agent-token` on a host that closed it | `forbidden` · **403** | `POST /api/auth/agent-token is disabled on this host. Sign in with POST /api/v1/core/auth/login (userType, identifier and password).` |
| `agent-token` with an unknown employee code (opt-in host) | `not_found` · 404 | `Agent '{employeeCode}' does not exist.` |
| `agent-token` for a deactivated agent (opt-in host) | `forbidden` · 403 | `Agent '{employeeCode}' is deactivated.` |
| `applicant-token` without an `externalId` or `email` | `validation_failed` · 400 | `validationErrors: [{ "field": "ExternalId", "message": "An external id and an email are required." }]` |
| `PUT /api/core/users/{id}/password` with a short password | `validation_failed` · 400 | field `newPassword`, `The password must be at least 10 characters long.` (length from `OptimumCore:Auth:MinPasswordLength`) |
| register with an unknown role | `validation_failed` · 400 | field `Roles`, `Unknown role(s): finance_ops.` |
| register with no code or no roles | `validation_failed` · 400 | field `EmployeeCode`, `An employee code and at least one role are required.` |
| deactivate an unknown id | `not_found` · 404 | `Agent {agentId} does not exist.` |
| `next` when no active agent holds that role | `no_agent_available` · **503** | `No active '{role}' agent is available for assignment.` |
| `next` without `role` | binder 400 | `role` is a required non-nullable query parameter, so a missing value is rejected before the handler runs — see [Parameter binding](#parameter-binding) |

`POST /api/agents/` is an **upsert** on `employeeCode`: an unknown code registers (**201**), a known code
updates the record and still answers **201** with the merged record, and either way `identity.agent-upserted`
is published. Deactivation is idempotent — a second call answers 200 and publishes
`identity.agent-deactivated` again. `applicant-token` always answers 200 and registers the applicant on first
use, publishing nothing.

`GET /api/agents/next` is what CaseEngine calls when a submission is auto-assigned (`OptimumCore:BaseUrl`, with
the internal key). The pick is the active agent carrying the role (matched case-insensitively) with the
smallest `openCaseload`, ties broken by `createdAt`, so the answer is deterministic. It is a machine route:
only the internal API key can call it. CaseEngine treats both `no_agent_available` and a transport failure the
same way — the case is still submitted, just without an owner — so this route can never block a submission.

One caveat for the reader wiring this up: `openCaseload` is persisted and indexed
(`(IsActive, OpenCaseload)`) but **nothing in this repository increments it yet** — there is no consumer that
reacts to case-assignment events. Until one exists, every agent is `0` and "lowest caseload" degenerates into
"oldest `createdAt` first", which is still deterministic but not load balanced.

### The bootstrap administrator

`OptimumCore:Bootstrap` (enabled by default) seeds `EMP-1001` / `admin@optimafy.local` with the `admin` role
**only when the roster is empty**, because registration itself needs the administrator policy. It also seeds
that administrator's sign-in credential from `OptimumCore:Bootstrap:SeedPassword` (`OptimaFY#2026` in
`appsettings.json`) — and only when no credential exists yet, so restarting never resets a changed password.
Turn the section off once real staff exist, and change the seeded password on the first run with
`PUT /api/core/users/{id}/password`. The seeded agent's `id` is stable across restarts, so tokens issued
against it stay valid for their full lifetime.

## Gateway — `:5080` · proxy routes

| Interface | Request | Success | Auth |
|---|---|---|---|
| `GET /gateway/routes` | — | 200 `{ "gateway": "OptimaFY", "routes": [{ "name": "cases", "path": "/api/cases/{**catch-all}", "cluster": "case-engine" }] }` | **Anonymous** |
| `* /api/cases/{**catch-all}` | the caller's own body | case-engine · `:5081` | forwarded |
| `* /api/applicant/{**catch-all}` | the applicant's own bearer | case-engine · `:5081` | forwarded |
| `* /api/spokes/{**catch-all}` | — | spoke-engine · `:5082` | forwarded |
| `* /api/checks/{**catch-all}` | — | spoke-engine · `:5082` | forwarded (canonical alias of `/api/spokes/**`) |
| `* /api/insufficiencies/{**catch-all}` | — | insuff-engine · `:5083` | forwarded |
| `* /api/insufficiency-sla-profiles/{**catch-all}` | — | insuff-engine · `:5083` | forwarded |
| `* /api/sla/{**catch-all}` | — | sla-engine · `:5084` | forwarded |
| `* /api/notifications/{**catch-all}` | — | notification-engine · `:5085` | forwarded |
| `* /api/auth/{**catch-all}` | — | optimum-core · `:5087` | forwarded |
| `* /api/agents/{**catch-all}` | — | optimum-core · `:5087` | forwarded |
| `* /api/core/{**catch-all}` | — | optimum-core · `:5087` | forwarded |
| `* /api/v1/{**catch-all}` | — | optimum-core · `:5087` | forwarded |

Those twelve prefixes are the whole `ReverseProxy:Routes` map, and `/gateway/routes` is generated from it, so
the two can never drift. Two path families that **exist on the services but have no gateway route** are worth
knowing when you integrate through `:5080`:

| Path | Reaches the gateway as | Where it actually lives |
|---|---|---|
| `/api/notification-templates/**` | proxy 404 (no route match) | :5085 |
| `/internal/cases/{caseId}/spokes/{spoke}/result` | proxy 404 (no route match) | :5081 |

Call those two on the owning service's port (or add a route and destination to
`ReverseProxy:Routes`/`Clusters` — the shapes are already there). Everything else is transparent: the gateway
forwards `Authorization`, `X-Internal-Api-Key`, `X-Correlation-Id` and the body unchanged and re-emits the
response verbatim, so the status code, error code and message are **exactly** the ones documented above. A
proxied 404 for an unknown path is a proxy 404 with an empty body, not the `not_found` service error.

The proxy itself enforces no policy — it only runs `UseAuthentication()`, so an anonymous call is forwarded
and the owning engine answers `401`. Each engine re-authorizes (defence in depth) against the same `Jwt` and
`InternalAuth` sections, which is why the gateway holds both keys.

## Health on every host

`ServiceDefaults` maps two probe routes on all seven hosts; both answer `application/json`, not text:

```json
{ "status": "Healthy", "totalDurationMs": 1.4,
  "checks": [ { "name": "database", "status": "Healthy", "durationMs": 1.2, "description": null } ] }
```

| Route | Behaviour |
|---|---|
| `GET /health/live` | liveness only — no checks run (`Predicate = _ => false`), so it is `200 Healthy` whenever the process answers |
| `GET /health/ready` | runs every registered check and answers `503` with the same body when any is not `Healthy`. The only check in the box is the EF one named `database` (tag `ready`, registered by `AddOptimaFyDatabase<TContext>`), so a host with no database — the gateway — always reports `Healthy` with an empty `checks` |

Both are anonymous. `/swagger` and `/swagger/v1/swagger.json` are mapped too (`UseSwagger`), so every host
serves its own OpenAPI document; they are disabled only by calling `UseOptimaFyPipeline(exposeSwagger: false)`,
which no shipped host does.

## Where a client should look next

The DTOs above are the wire shapes; the rules behind them live in
[Case lifecycle](03-Case-Lifecycle) — states, transitions, insufficiencies and SLA bands — and in
[Security model](07-Security-Model) for the policies, the token settings and the internal key. Error
handling, correlation ids and health probes are described in [Operations](08-Operations). Every code in
these tables is declared once, in `src/OptimaFY.Core/Common/Errors/ErrorCodes.cs`, and mapped to its status
in the same file — if a code is not listed there, no engine can return it.

