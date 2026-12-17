# 08 · Templates & Messages — what the applicant is told

> **Engine:** `OptimaFY.NotificationEngine` · **Gateway prefix:** `/api/notifications`,
> `/api/notification-templates` · **Direct host (internal):** `http://127.0.0.1:5085` ·
> **Swagger:** `/swagger`
>
> Business flow: every stage change has something to say to the applicant, and the wording is
> **configuration, not code**. A producer names a notification *type* (`templateKey`) and supplies the data
> behind it; the engine renders the stored template, picks the channel and records every attempt. The
> front-end reads the resulting history and (as an administrator) edits the templates.

> ⚠ **`/api/notification-templates` has no gateway route today.** YARP only maps
> `/api/notifications/{**catch-all}`, so template calls through the gateway answer **404 from the router**,
> not from the engine. Until the route is added ([10-Roadmap-and-Known-Gaps](../10-Roadmap-and-Known-Gaps)),
> the template screens must call the engine directly (`http://127.0.0.1:5085`) or be feature-flagged off.
> Everything under `/api/notifications` works through the gateway.

> **Expectation for UAT:** this release only ships `SimulatedNotificationSender`. Messages are recorded
> with `status: "Sent"` and a `providerMessageId` starting with `sim-`; **nothing leaves the server**. Do
> not let a tester conclude that email is broken — it is not implemented yet, and the history is the proof
> the pipeline works.

## Routes

| Method | Path | Policy | For |
|---|---|---|---|
| `GET` | `/api/notifications/{notificationId}` | any authenticated user | one message |
| `GET` | `/api/notifications/case/{caseId}` | any authenticated user | "what have we told the applicant?" |
| `POST` | `/api/notifications/{notificationId}/retry` | `validation_agent` | re-dispatch a failed message |
| `POST` | `/api/notifications` | `internal` key | **services only** — send a message |
| `GET` | `/api/notification-templates` | any authenticated user | template list |
| `GET` | `/api/notification-templates/{templateId}` | any authenticated user | one template |
| `POST` | `/api/notification-templates` | `admin` | create a template |
| `PUT` | `/api/notification-templates/{templateId}` | `admin` | edit a template |
| `POST` | `/api/notification-templates/{templateId}/activate` | `admin` | activate |
| `POST` | `/api/notification-templates/{templateId}/deactivate` | `admin` | deactivate |
| `POST` | `/api/notification-templates/{templateKey}/preview` | any authenticated user | render with sample data, persist nothing |

## A message

`GET /api/notifications/{notificationId}` → envelope:

```http
GET /api/notifications/1c2d3e4f-5a6b-4c7d-8e9f-0a1b2c3d4e5f
Authorization: Bearer eyJ...
```

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "id": "1c2d3e4f-5a6b-4c7d-8e9f-0a1b2c3d4e5f",
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "recipientId": "APL-1",
    "recipient": "noor@example.com",
    "channel": "Email",
    "templateKey": "insufficiency.raised",
    "templateId": "9a8b7c6d-5e4f-4a3b-2c1d-0e9f8a7b6c5d",
    "subject": "Action required on application PSV-2026-000148",
    "body": "Dear Noor Al-Harbi,\n\nWe need one more document: ...",
    "status": "Sent",
    "attempts": 1,
    "createdAt": "2026-11-18T08:00:03+00:00",
    "sentAt": "2026-11-18T08:00:04+00:00",
    "providerMessageId": "sim-000123",
    "lastError": null
  }
}
```

`GET /api/notifications/case/{caseId}` returns a **bare array** of the same objects, newest first.

```http
GET /api/notifications/case/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d
Authorization: Bearer eyJ...
```

| Field | UI use |
|---|---|
| `status` | `Pending`, `Sent`, `Failed`, `Abandoned` — chip colour |
| `attempts` | Dispatch attempts so far (max from `Notifications:MaxAttempts`, default 3) |
| `channel` | `Email`, `Sms`, `InApp`, `WhatsApp` |
| `body` | The **rendered** body that was sent, not the template |
| `lastError` | Why the last attempt failed; show it on the timeline for `Failed` |
| `providerMessageId` | `sim-…` in this release |

### Retry a failed message

```http
POST /api/notifications/1c2d3e4f-5a6b-4c7d-8e9f-0a1b2c3d4e5f/retry
Authorization: Bearer eyJ...
```

No body; returns the message in the envelope with `attempts` incremented. `409
notification_not_retryable` when it is not `Failed`/`Abandoned`; `404 notification_not_found`.

## Templates

The seeder ships the case lifecycle templates (`case.submitted`, `case.assigned`,
`case.checks-started`, `case.intake-received`, `case.intake-rejected`, `case.insufficiency-raised`,
`insufficiency.attempt-*`, `insuff.window-expired`, `case.corrections-*`, `case.marked-sufficient`,
`case.finalised`, `case.handed-to-qa`, `sla.breach`, `spoke.mlr-gap`) plus the four applicant-account
templates the applicant portal relies on:

| Key | Channel | Tokens |
|---|---|---|
| `auth.applicant-welcome` | Email | `applicantName`, `customerName` |
| `auth.otp` | Email | `applicantName`, `otpCode`, `expiresInMinutes`, `purpose` (`sign-in`, `password-change`, `password-reset`) |
| `auth.temporary-password` | Email | `applicantName`, `email`, `temporaryPassword` |
| `auth.password-changed` | Email | `applicantName`, `changedAt` |
| `corporate.auth.otp` | Email | `applicantName` (the PRO's name), `otpCode`, `expiresInMinutes`, `purpose` |
| `corporate.auth.password-changed` | Email | `applicantName` (the PRO's name), `changedAt` |
| `corporate.case.insufficiency-document-uploaded` | Email | `applicantName` (the uploading PRO's name), `referenceNumber`, `checkCode` |
| `case.insufficiency-document-uploaded` | Email | `applicantName`, `referenceNumber`, `checkCode` |
| `case.draft-reminder` | Email | `applicantName`, `draftNumber`, `packageCode`, `resumeUrl` |

Seeding is insert-if-missing, so an existing database picks the new rows up on the next start without
overwriting an edited template.

### List

```http
GET /api/notification-templates?key=insufficiency.raised&channel=Email&includeInactive=false
Authorization: Bearer eyJ...
```

**Bare array**:

```json
[
  {
    "id": "9a8b7c6d-5e4f-4a3b-2c1d-0e9f8a7b6c5d",
    "key": "insufficiency.raised",
    "channel": "Email",
    "locale": "en",
    "subject": "Action required on application {{referenceNumber}}",
    "body": "Dear {{applicantName}},\n\nWe need one more document: {{reason}}\n\nPlease upload it before {{windowEndsAt}}.",
    "isActive": true,
    "tokens": ["referenceNumber", "applicantName", "reason", "windowEndsAt"],
    "createdAt": "2026-11-01T10:00:00+00:00",
    "updatedAt": "2026-11-20T12:30:00+00:00"
  }
]
```

`tokens` is extracted from the subject and body for you — build the editor's "available variables" list
from it instead of parsing `{{…}}` yourself.

### Create / update (admin)

```http
POST /api/notification-templates
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{
  "key": "insufficiency.raised",
  "channel": "Email",
  "subject": "Action required on application {{referenceNumber}}",
  "body": "Dear {{applicantName}},\n\nWe need one more document: {{reason}}",
  "locale": "en",
  "isActive": true
}
```

**201** with the stored template:

```json
{
  "success": true,
  "status": { "code": 201, "description": "OK" },
  "value": {
    "id": "9a8b7c6d-5e4f-4a3b-2c1d-0e9f8a7b6c5d",
    "key": "insufficiency.raised",
    "channel": "Email",
    "locale": "en",
    "subject": "Action required on application {{referenceNumber}}",
    "body": "Dear {{applicantName}},\n\nWe need one more document: {{reason}}",
    "isActive": true,
    "tokens": ["applicantName", "reason", "referenceNumber"],
    "createdAt": "2026-11-30T09:41:02+00:00",
    "updatedAt": "2026-11-30T09:41:02+00:00"
  }
}
```

```http
PUT /api/notification-templates/9a8b7c6d-5e4f-4a3b-2c1d-0e9f8a7b6c5d
Authorization: Bearer eyJ...
Content-Type: application/json
```

Same body, **200** with the stored template. Key + channel + locale are the identity of a template, so
changing them is a create, not an update.

| HTTP | `status.description` |
|---|---|
| 409 | `notification_template_exists: …` — that key + channel + locale already exists |
| 404 | `notification_template_not_found: …` — unknown id on `PUT` |
| 400 | `validation_failed` — empty body, unknown channel, … |

```http
POST /api/notification-templates/9a8b7c6d-5e4f-4a3b-2c1d-0e9f8a7b6c5d/activate
Authorization: Bearer eyJ...
```

```http
POST /api/notification-templates/9a8b7c6d-5e4f-4a3b-2c1d-0e9f8a7b6c5d/deactivate
Authorization: Bearer eyJ...
```

No body; **200** with the template and the new `isActive`. A deactivated template is skipped and the
producer's `subject`/`body` fallback is used instead.

### Preview

```http
POST /api/notification-templates/insufficiency.raised/preview
Authorization: Bearer eyJ...
Content-Type: application/json
```

The key is in the **path**, the sample data in the body:

```json
{
  "channel": "Email",
  "locale": "en",
  "data": {
    "referenceNumber": "PSV-2026-000148",
    "applicantName": "Noor Al-Harbi",
    "reason": "Employment letter missing the employer stamp.",
    "windowEndsAt": "09/12/2026"
  }
}
```

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "templateId": "9a8b7c6d-5e4f-4a3b-2c1d-0e9f8a7b6c5d",
    "templateKey": "insufficiency.raised",
    "channel": "Email",
    "locale": "en",
    "tokens": ["applicantName", "reason", "referenceNumber", "windowEndsAt"],
    "subject": "Action required on application PSV-2026-000148",
    "body": "Dear Noor Al-Harbi,\n\nWe need one more document: Employment letter missing the employer stamp.",
    "missingTokens": [],
    "length": 118
  }
}
```

`missingTokens` lists placeholders nobody filled — they render as empty text, so the preview shows exactly
what the recipient would receive. Treat a non-empty list as a warning in the editor; `length` lets you
enforce an SMS limit (160) without counting in the browser. 404 `notification_template_missing` when no
active template matches the key/channel/locale.

## Sending (not from the browser)

`POST /api/notifications` requires the `internal` key. Its body mirrors the Kafka command:

```http
POST /api/notifications
X-Internal-Api-Key: <InternalAuth:ApiKey>
Content-Type: application/json
```

**201** with the created `NotificationResponse` (already dispatched, or `Pending` if the sender is
asynchronous).

```json
{
  "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
  "recipientId": "APL-1",
  "recipient": "noor@example.com",
  "templateKey": "insufficiency.raised",
  "data": { "referenceNumber": "PSV-2026-000148", "reason": "…" },
  "locale": "en",
  "channel": 1
}
```

`channel` is **numeric** in this one request (`1` Email, `2` Sms, `3` InApp, `4` WhatsApp) because the
record declares it as a byte — the only place in the API where an enum is not a string. It matters only to
a test harness; the SPA never calls this route.

## Errors

| HTTP | Code | When |
|---|---|---|
| 404 | `notification_not_found` | Unknown message id |
| 404 | `notification_template_not_found`, `notification_template_missing` | Unknown template id / no active template for the key |
| 409 | `notification_not_retryable` | Retrying a message that is not failed |
| 409 | `notification_template_exists` | Duplicate key + channel + locale |
| 400 | `validation_failed` | Bad body or unknown channel |
| 403 | *(no body)* | A non-admin editing templates |

## React notes

1. **The template editor is a form plus a live preview.** Debounce the preview call (300–500 ms) and show
   `missingTokens` inline next to the token list.
2. **Do not render `body` as HTML.** It is plain text with newlines — use `white-space: pre-wrap`. The
   renderer emits no markup, and treating it as HTML would be an injection path the day a template gains
   an angle bracket.
3. **The history is the audit.** Show `createdAt`, `attempts`, `status` and `lastError` per message on the
   case timeline; that is how support answers "did we tell the applicant?".
4. **`sim-` provider ids are expected in UAT** — see the note at the top.

