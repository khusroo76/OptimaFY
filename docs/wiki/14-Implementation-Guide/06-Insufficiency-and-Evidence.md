# 06 · Insufficiency & Evidence — the applicant correction loop

> **Engine:** `OptimaFY.InsuffEngine` (same host as [05](05-Validation), port 5083) ·
> **Gateway prefixes:** `/api/insufficiencies`, `/api/cases`, `/api/notifications`
>
> Business flow: an insufficiency is open, the applicant has been asked for something, and the agent has to
> keep chasing until the documents arrive. This chapter is that loop — what the applicant sends, what the
> agent attaches as proof, and how a file is stored and read back. The endpoint catalogue (worklist, marks,
> attempts, resolve/return, SLA profiles) is in [05](05-Validation); the multipart contracts and the
> evidence endpoints, which are the part that bites in a browser, are here in full.

## The loop, in order

| Step | Who | Call |
|---|---|---|
| 1. Something is missing | agent | `POST /api/cases/{caseId}/transitions/MarkInsufficient` with a reason → the case goes `Pending` and CaseEngine raises the insufficiency |
| 2. The applicant is told | system | NotificationEngine sends step 1 of the seven-step plan (`insufficiency.raised`) |
| 3. The applicant opens the portal | applicant | `GET /api/cases/by-reference/{reference}` → `portalStatus: "PendingActionRequired"` and `insufficiencyReason` |
| 4. The applicant reports back | applicant | `POST /api/insufficiencies/{id}/return` — "I uploaded the documents" → `status: Returned` |
| 5. The agent re-validates | agent | `POST /api/checks/{caseId}/checks/{checkCode}/corrections`, then `mlr-gap` / `mlr-met` ([03](03-Check-Creation)) |
| 6. Either side closes it | agent | `POST /api/insufficiencies/{id}/resolve` → `Resolved`; or the clock closes it → `HandedToQa` / `FulfilmentUnsuccessful` |

While the loop is open, the clock keeps running on the **working** calendar ([07](07-Timers-and-SLA)), and
every step above is written to the append-only audit trail.

## What the applicant sees and sends

```http
GET /api/cases/by-reference/PSV-2026-000148
Authorization: Bearer eyJ...            # applicant token, roles: ["applicant"]
```

The `CaseResponse` carries `stage: "Pending"`, `status: "FollowUp1Issued"`,
`portalStatus: "PendingActionRequired"` and `insufficiencyReason` — the reason is the message the agent
wrote, verbatim. There is **no applicant list endpoint**; the portal arrives by reference from the
notification link.

Reporting the documents:

```http
POST /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/return
Authorization: Bearer eyJ...            # applicant token
```

No body. `200`:

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "id": "9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b",
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "status": "Returned",
    "isOpen": true,
    "attemptCount": 2,
    "windowEndsAt": "2026-12-09T17:00:00+00:00"
  }
}
```

`400 insufficiency_closed` when the item is already resolved/returned/expired; `422 status_not_allowed` when
its current status cannot take that action. **The applicant cannot upload against the insufficiency** —
there is no applicant document route (see *Known gaps*), so the portal tells them to reply by email or
WhatsApp, which the agent then attaches as evidence on the next call.

## Call attempt with evidence — one request, one proof

`POST /api/insufficiencies/{id}/call-attempts` writes the follow-up attempt **and** its files in one
transaction, so the log can never show a call without the screenshot that justifies it. Multipart, not JSON.

```http
POST /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/call-attempts
Authorization: Bearer eyJ...
Content-Type: multipart/form-data; boundary=----optima

------optima
Content-Disposition: form-data; name="attemptNumber"

2
------optima
Content-Disposition: form-data; name="outcome"

Answered
------optima
Content-Disposition: form-data; name="calledNumber"

+966500000000
------optima
Content-Disposition: form-data; name="durationSeconds"

95
------optima
Content-Disposition: form-data; name="notes"

Applicant confirmed the letter was sent
------optima
Content-Disposition: form-data; name="evidenceNotes"

WhatsApp screenshot 30/11
------optima
Content-Disposition: form-data; name="evidence"; filename="screenshot.png"
Content-Type: image/png

<binary>
------optima--
```

| Field | Required | Notes |
|---|---|---|
| `attemptNumber` | yes | Must be the **next** step in the plan |
| `outcome` | yes | `Answered`, `NoAnswer`, `WrongNumber`, `PromisedToSubmit` |
| `calledNumber` | no | What was dialled |
| `durationSeconds` | no | Integer |
| `notes` | no | Free text for the audit trail |
| `evidenceNotes` | no | Applied to every file in the request |
| file fields | no | Any file field name works (the whole form's files are read), 0–10 files |

`200` with the updated `InsufficiencyResponse`; the new attempt is the last entry of `attempts`, and each
file appears in its `evidence[]`:

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "id": "9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b",
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "status": "FollowUp2Issued",
    "attemptCount": 2,
    "attempts": [
      {
        "attemptNumber": 2,
        "channel": "Call",
        "status": "Performed",
        "outcome": "Answered",
        "performedAt": "2026-11-30T09:41:02+00:00",
        "performedBy": "EMP-3001",
        "calledNumber": "+966500000000",
        "callDurationSeconds": 95,
        "evidenceRequested": true,
        "evidence": [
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
        ]
      }
    ]
  }
}
```

Failures (the whole request rolls back — no attempt without its file):

| HTTP | `status.description` |
|---|---|
| 422 | `document_too_large: …` — a file over 10 MB |
| 422 | `document_type_not_allowed: …` — not `image/jpeg`, `image/png`, `image/webp` or `application/pdf` |
| 422 | `document_limit_exceeded: …` — more than 10 files on one attempt |
| 400 | `validation_failed` — `outcome` missing or outside the four values, `attemptNumber` not an integer |
| 409 | `attempt_out_of_sequence` · `attempt_already_performed` |
| 400 | `insufficiency_closed` · `back_dating_not_allowed` |
| 404 | `insufficiency_not_found` |

## Attach evidence to an attempt that already exists

```http
POST /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/attempts/2/evidence
Authorization: Bearer eyJ...
Content-Type: multipart/form-data; boundary=----optima

------optima
Content-Disposition: form-data; name="notes"

Letter received by email
------optima
Content-Disposition: form-data; name="file"; filename="letter.pdf"
Content-Type: application/pdf

<binary>
------optima--
```

Same field rules and same limits as above, minus the attempt fields. `200` with the created
`InsufficiencyEvidenceResponse` (bare object, **no envelope**):

```json
{
  "id": "5b4c3d2e-1f0a-4b9c-8d7e-6f5a4b3c2d1e",
  "fileName": "letter.pdf",
  "contentType": "application/pdf",
  "sizeBytes": 84210,
  "isImage": false,
  "notes": "Letter received by email",
  "uploadedBy": "EMP-3001",
  "uploadedAt": "2026-11-30T09:41:02+00:00"
}
```

`404 insufficiency_not_found` for an unknown id, `404 not_found` when that attempt number does not exist.

## Read a file back

```http
GET /api/insufficiencies/9e8d7c6b-5a4f-4e3d-8c2b-1a0f9e8d7c6b/attempts/2/evidence/5b4c3d2e-1f0a-4b9c-8d7e-6f5a4b3c2d1e
Authorization: Bearer eyJ...
```

The response is the **stored file**, not JSON: the original `Content-Type` plus
`Content-Disposition: attachment; filename="screenshot.png"`. Fetch it as a blob and build an object URL —
`<img src>`/`<a href>` cannot send the bearer header, and the API never accepts a token in the query string.
Revoke the object URL on unmount.

## The evidence you will render

`GET /api/insufficiencies/{id}/follow-ups` gives the whole log in one call, each attempt carrying its
`evidence[]` — thumbnails are driven from here, never from a separate listing endpoint:

```json
{
  "attemptsRemaining": 5,
  "nextAttemptChannel": "Call",
  "entries": [
    {
      "attemptNumber": 2,
      "channel": "Call",
      "status": "Performed",
      "outcome": "Answered",
      "performedAt": "2026-11-30T09:41:02+00:00",
      "performedBy": "EMP-3001",
      "calledNumber": "+966500000000",
      "callDurationSeconds": 95,
      "evidence": [
        {
          "id": "5b4c3d2e-1f0a-4b9c-8d7e-6f5a4b3c2d1e",
          "fileName": "screenshot.png",
          "contentType": "image/png",
          "sizeBytes": 148223,
          "isImage": true
        },
        {
          "id": "8e7d6c5b-4a3f-4e2d-9c1b-0a9f8e7d6c5b",
          "fileName": "letter.pdf",
          "contentType": "application/pdf",
          "sizeBytes": 84210,
          "isImage": false
        }
      ]
    }
  ]
}
```

Render `isImage: true` as a blob-backed thumbnail, everything else as a file chip with `fileName` and a
formatted `sizeBytes`.

## Limits and configuration

| Setting | Default | Key |
|---|---|---|
| Max size per file | 10 MB | `Insufficiency:MaxEvidenceBytes` |
| Max files per attempt | 10 | `Insufficiency:MaxEvidenceFilesPerAttempt` |
| Allowed content types | `image/jpeg`, `image/png`, `image/webp`, `application/pdf` | `Insufficiency:AllowedEvidenceContentTypes` |
| Response window | 21 working days | TAT agreement (`PUT /api/v1/core/clients/{id}/tat`) → `insufficiencyClock.target` + `unit` |
| Working week | the deployment's (`WorkingDay:WorkingDays`) | TAT agreement → `insufficiencyClock.week` |
| Follow-up plan | Email, Email, Call, Call, Call, Sms, WhatsApp (7 attempts) | TAT agreement → `insufficiencyAttempts` + `followUpChannels` + `attemptDelaysDays` |
| Local override | — | `/api/insufficiency-sla-profiles` (used only when the client has no TAT agreement) |

The **attempt count and the offsets are configuration**, not the constants they used to be: `attemptCount` is
1–20 and `attemptDelaysDays` carries one offset per attempt, relative to the previous one. Both are
snapshotted onto the insufficiency when it is raised, so a contract change never reshuffles a plan that is
already chasing the applicant. `Validate()` also reconciles the plan with the window — a 7-attempt plan needs
15 working days, so a 10-day window is refused with the arithmetic in the message instead of silently never
reaching attempts 5–7.

A client with no TAT agreement (and no local profile) runs the house baseline above. The full document, its
units and its pause rules are in [07 · Timers & SLA](07-Timers-and-SLA).

Enforce the same limits client-side (size + type) so the operator sees a rejection before a 10 MB upload
finishes — but never trust the client: the server re-checks and answers 422.

## Known gaps to design around

- **The applicant has no upload route.** Evidence is attached by the agent (`call-attempts` /
  `.../evidence`); the portal can only `return` the item. An applicant-facing upload is not in this release.
- **No evidence delete or replace.** The trail is append-only; a wrong file is superseded by a new one.
- **No per-file listing endpoint.** Files hang off attempts; fetch the follow-ups call.
- **No virus scan or OCR.** Content type is taken from the upload and stored as sent.

## React notes

1. **One multipart request per call log.** Send the attempt fields and the files together so the log is
   never inconsistent; if any file fails client-side validation, do not send the attempt.
2. **`AbortController` + per-file progress.** 10 MB × 10 over a VPN is slow: show per-file progress, keep
   cancel available, and disable submit until every file is queued.
3. **Do not re-post on 409.** `attempt_out_of_sequence` means another agent (or the sweeper) moved the plan:
   refetch the item and re-render the next step.
4. **Object URLs:** create on render, `URL.revokeObjectURL` on unmount — a worklist of 50 thumbnails leaks
   memory otherwise.
5. **After `return` or `resolve`, refetch the case.** The stage change (`Pending` → `UnderReview`) happens on
   the event hop, not inside the response.