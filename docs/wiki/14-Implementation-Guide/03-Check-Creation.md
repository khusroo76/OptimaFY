# 03 · Check Creation — the N parallel checks, keyed by check code

> **Engine:** `OptimaFY.SpokeEngine` (the **checks** host — its classes keep their historical `Spoke*` names) ·
> **Gateway prefix:** `/api/checks` (deprecated alias `/api/spokes`) · **Direct host (internal):**
> `http://127.0.0.1:5082` · **Swagger:** `/swagger`
>
> Business flow: activating a case **creates its checks** — whatever the client's package contains, 1..N of
> them, and two of them may belong to the same family. From then on the agent drives each one through four
> stages: data validation (MRL gap / MRL met), insufficiency (applicant fixes), verification (the external
> provider), completed (terminal result). There is no "create a check" endpoint: creation is the `Activate`
> transition on the case ([chapter 02](02-Client-Module)), and the checks come from the client's package or
> its adopted checks, which is [chapter 10](10-Packages-and-Check-Intake)'s subject.
>
> **The identity of a check is its `checkCode`** (`DEGREE_ATTESTATION`, `SALARY`, …), not a fixed enum.
> `family` (`Education`, `Employment`, `Certification`, or any value a client invents) is reporting metadata
> only. Routes keyed by the old `{spoke}` value still resolve as aliases — see the note under the table.

## Routes

| Method | Path | Policy | For |
|---|---|---|---|
| `GET` | `/api/checks/case/{caseId}` | any authenticated user | the check panel on the case screen |
| `POST` | `/api/checks/{caseId}/checks/{checkCode}/mlr-gap` | `validation_agent` | record a minimum-requirement-level gap |
| `POST` | `/api/checks/{caseId}/checks/{checkCode}/mlr-met` | `validation_agent` | the documents meet the MRL |
| `POST` | `/api/checks/{caseId}/checks/{checkCode}/corrections` | `validation_agent` | the applicant supplied fixes; back to validation |
| `POST` | `/api/checks/{caseId}/checks/{checkCode}/verify` | `internal` key | **services only** — provider verification |
| `POST` | `/api/checks/{caseId}/checks/{checkCode}/complete` | `internal` key | **services only** — terminal result |

`/api/spokes/**` still answers every one of these routes with the same handler: it is the deprecated prefix
alias for callers that predate the `checks` surface.

`{checkCode}` is the code the case was pinned to — the one in `case.checks[].checkCode` and in
`configurationCheckCodes[]`. Send it exactly as it appears; matching is case-insensitive but the panel keys on
the string it received.

**Legacy aliases.** `/api/spokes/{caseId}/{spoke}/…` still answers, where `{spoke}` is `Education`,
`Employment` or `Certification`. Every alias is resolved to one check code (`Education` → `EDUCATION`, and so
on) and nothing more, so it only works for a case that actually runs that check. New code should use the
`checks/{checkCode}` form: a case may run two checks of the same family, and a family is not an identity.

`{spoke}` (legacy alias only) is `Education`, `Employment` or `Certification`; the `checks/{checkCode}` routes
take the code instead and are the form to build against.

## Read the panel

`GET /api/checks/case/{caseId}` returns a **bare array** (no envelope, no paging), one row per check the case
runs — as many rows as the package holds:

```http
GET /api/checks/case/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d
Authorization: Bearer eyJ...
```

```json
[
  {
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "checkCode": "DEGREE_ATTESTATION",
    "family": "Education",
    "stage": "Verification",
    "status": "VerificationInProgress",
    "result": "None",
    "mlrGapReason": null,
    "attempt": 1,
    "startedAt": "2026-11-24T06:41:13+00:00",
    "lastUpdatedAt": "2026-11-30T07:15:02+00:00",
    "completedAt": null
  },
  {
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "checkCode": "EMPLOYMENT_LETTER",
    "family": "Employment",
    "stage": "Insufficiency",
    "status": "ApplicantFixes",
    "result": "None",
    "mlrGapReason": "Employment letter is missing the employer stamp.",
    "attempt": 1,
    "startedAt": "2026-11-24T06:41:13+00:00",
    "lastUpdatedAt": "2026-11-26T09:03:41+00:00",
    "completedAt": null
  },
  {
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "checkCode": "SALARY",
    "family": "Employment",
    "stage": "Completed",
    "status": "VerificationComplete",
    "result": "Positive",
    "mlrGapReason": null,
    "attempt": 1,
    "startedAt": "2026-11-24T06:41:13+00:00",
    "lastUpdatedAt": "2026-11-27T10:20:00+00:00",
    "completedAt": "2026-11-27T10:20:00+00:00"
  }
]
```

Two rows share the family `Employment` above, which is exactly why the panel is keyed by `checkCode` and not by
family. An empty array means the case has not been activated yet — render "checks not started", not an error.

### Enums you will render

| `stage` | Meaning | `status` values inside it |
|---|---|---|
| `DataValidation` | Documents are being checked against the MRL | `None`, `MlrGap`, `MlrMet`, `AwaitingRevalidation` |
| `Insufficiency` | Waiting on the applicant's fixes | `ApplicantFixes` |
| `Verification` | With the external provider | `VerificationInProgress` |
| `Completed` | Terminal | `VerificationComplete` |

| `result` | Chip |
|---|---|
| `None` | not decided yet |
| `Positive` | verified |
| `Negative` | not verified |
| `Utv` | unable to verify |

`attempt` increments each time the check re-enters verification after a correction round. `completedAt`
is the field that tells you a check is terminal — the case engine uses exactly that to decide whether
`MarkSufficient` is allowed.

## Record an MRL gap

```http
POST /api/checks/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d/checks/EMPLOYMENT_LETTER/mlr-gap
Authorization: Bearer eyJ...
Content-Type: application/json
```

```json
{ "reason": "Employment letter is missing the employer stamp." }
```

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "checkCode": "EMPLOYMENT_LETTER",
    "family": "Employment",
    "stage": "Insufficiency",
    "status": "ApplicantFixes",
    "result": "None",
    "mlrGapReason": "Employment letter is missing the employer stamp.",
    "attempt": 1,
    "startedAt": "2026-11-24T06:41:13+00:00",
    "lastUpdatedAt": "2026-11-26T09:03:41+00:00",
    "completedAt": null
  }
}
```

State: `DataValidation` → `Insufficiency` (`status: "MlrGap"` while the reason is recorded, then
`ApplicantFixes` when the applicant is asked to act). `mlrGapReason` is shown to the applicant verbatim —
write it for them.

| HTTP | `status.description` |
|---|---|
| 400 | `validation_failed` with field `reason` — `An MRL gap reason is required.` |
| 404 | `not_found: The 'EMPLOYMENT_LETTER' check for case {caseId} has not been started.` — the case is not activated, or it does not run that check |
| 409 | `result_immutable: The 'EMPLOYMENT_LETTER' check is already complete; its result cannot change.` — any action that does not apply to its stage uses this code and message |
| 400 | *(route binding)* the legacy `{spoke}` value is not `Education`, `Employment` or `Certification` — the request never reaches the handler |

## Record the MRL as met

```http
POST /api/checks/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d/checks/DEGREE_ATTESTATION/mlr-met
Authorization: Bearer eyJ...
```

No body. Response — 200 with the check, now in `Verification`:

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "checkCode": "DEGREE_ATTESTATION",
    "family": "Education",
    "stage": "Verification",
    "status": "VerificationInProgress",
    "result": "None",
    "mlrGapReason": null,
    "attempt": 1,
    "startedAt": "2026-11-24T06:41:13+00:00",
    "lastUpdatedAt": "2026-11-30T07:15:02+00:00",
    "completedAt": null
  }
}
```

Moves `DataValidation` → `Verification`, which is the point where the engine asks the provider (or the
simulated gateway) for the result. The next change of state arrives from the provider side, so poll the
panel or the case rather than expecting the response to be terminal. Codes: `404 not_found` (not started),
`409 result_immutable` (a different stage).

## Applicant supplied the fixes

```http
POST /api/checks/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d/checks/EMPLOYMENT_LETTER/corrections
Authorization: Bearer eyJ...
```

No body. Response — 200 with the same `SpokeCheckResponse`, now `stage: "DataValidation"`,
`status: "AwaitingRevalidation"`, `attempt` unchanged until the next verification round.

Moves `Insufficiency` → `DataValidation`. The agent then records `mlr-gap` again or `mlr-met`. A check that
has already completed answers `409 result_immutable`: a terminal result cannot be re-opened — raise a new
insufficiency on the case instead.

## Service-only routes

Both require the `internal` scheme (`X-Internal-Api-Key` + the `internal` role claim). A browser cannot
call them; they are listed so a front-end developer recognises them in the Swagger page and does not try.

```http
POST /api/checks/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d/checks/SALARY/complete
X-Internal-Api-Key: <InternalAuth:ApiKey>
Content-Type: application/json

{ "result": "Positive" }
```

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "checkCode": "SALARY",
    "family": "Employment",
    "stage": "Completed",
    "status": "VerificationComplete",
    "result": "Positive",
    "mlrGapReason": null,
    "attempt": 1,
    "startedAt": "2026-11-24T06:41:13+00:00",
    "lastUpdatedAt": "2026-11-27T10:20:00+00:00",
    "completedAt": "2026-11-27T10:20:00+00:00"
  }
}
```

| Route | Body | Effect |
|---|---|---|
| `POST /api/checks/{caseId}/checks/{checkCode}/verify` | — | asks the provider (simulated in this release) for a result; stays `VerificationInProgress`, same response shape |
| `POST /api/checks/{caseId}/checks/{checkCode}/complete` | `{ "result": "Positive" }` | terminal result: `stage: Completed`, `status: VerificationComplete`, `completedAt` set |

`result` accepts `Positive`, `Negative`, `Utv`. `None` is rejected:

```json
{
  "success": false,
  "status": { "code": 400, "description": "validation_failed: One or more validation errors occurred." },
  "validationErrors": [
    { "field": "result", "message": "A terminal result (Positive, Negative or UTV) is required." }
  ]
}
```

## How the case reflects a check change

Every check mutation commits the status change **and** its `fy.spoke.events` row in one transaction; CaseEngine
consumes the event and updates its `checks[]` projection. The published event type names did not change
(`case.checks-started`, `case.spoke-updated`, `spoke.*`) — only their payloads gained `checkCode`/`family`.
Two consequences for the UI:

- The case response may lag the check response by a moment (one event hop). After an MRL action, update
  the check panel from the response you got, and refetch the case on the next poll.
- `case.checks[]` and `GET /api/checks/case/{id}` must agree. If they disagree for more than a few
  seconds while the bus is in-memory (`Kafka:Enabled=false`), the consumer is not running — see
  [Operations](../08-Operations).

## Where the checks come from

The catalogue this chapter used to call *planned* has shipped. The chain, in order:

| Layer | What it is | Chapter |
|---|---|---|
| `check-definitions` | the platform's check catalogue: code, family, version, evidence schema | [09](09-Client-Management-Frontend) |
| client adoption | the frozen copy the client actually runs (`ClientCheckDefinitions`) | [09](09-Client-Management-Frontend) |
| `check-packages` / client packages | the priced unit naming 1..N checks; optional members carry their own cost | [10](10-Packages-and-Check-Intake) |
| `POST /api/cases/intake` | the applicant's submission that resolves the package, validates the documents and creates the checks | [10](10-Packages-and-Check-Intake) |

What the panel can and cannot do in this build: it lists **whatever the case was dispatched with** — as many
rows as the package holds. There is no "add a check to a running case" route, and nothing edits a check's
schema under a running case (a change is a new catalogue version plus an explicit migration). A case created
by the legacy `POST /api/cases/` with no client still runs `PlatformCheckCatalog.Defaults` — the same three
checks as before — which is why an unpinned case produces the familiar three columns.

## Error cases

| HTTP | Code | When |
|---|---|---|
| 400 | `validation_failed` | `mlr-gap` with an empty `reason` (field `reason`), or `complete` with `None` (field `result`) |
| 404 | `not_found` | The case has no check for that `{checkCode}` (case not activated, or it does not run that check) |
| 409 | `result_immutable` | The check is already complete, or the action does not apply to its stage |
| 403 | *(no body)* | A non-agent token calling an agent route, or a browser calling an `internal` route |
| 400 | — | A legacy `{spoke}` value that is not `Education`, `Employment` or `Certification` (route binding: the request never reaches the handler) |

## React notes

1. **Render one card per check, keyed by `checkCode`.** The array holds one row per check the case runs, which
   is as many as the client's package names — two of them may share a `family`. Map by `checkCode`, group by
   `family` only as a visual nicety, and never index into the array.
2. **The agent's next action is a function of `stage`:**
   - `DataValidation` → "Record MRL gap" (with reason) or "MRL met"
   - `Insufficiency` → "Corrections received" (after the applicant's upload)
   - `Verification` → read-only, show a spinner and `attempt`
   - `Completed` → read-only, show the `result` chip and `completedAt`
3. **Do not invent a result in the browser.** `result` is written by the provider path, never by an agent
   endpoint, so an agent UI only ever displays it.
4. **`mlrGapReason` is the applicant's message.** Show it verbatim in the applicant portal and in the
   agent's tooltip; it is what the notification copies.

   - `DataValidation` → "Record MRL gap" (with reason) or "MRL met"
   - `Insufficiency` → "Corrections received" (after the applicant's upload)
   - `Verification` → read-only, show a spinner and `attempt`
   - `Completed` → read-only, show the `result` chip and `completedAt`
3. **Do not invent a result in the browser.** `result` is written by the provider path, never by an agent
   endpoint, so an agent UI only ever displays it.
4. **`mlrGapReason` is the applicant's message.** Show it verbatim in the applicant portal and in the
   agent's tooltip; it is what the notification copies.

