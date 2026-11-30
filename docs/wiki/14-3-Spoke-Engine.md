# Spoke engine — front-end implementation guide

> **Engine:** `OptimaFY.SpokeEngine` · **Gateway prefix:** `/api/spokes` · **Direct host (internal):**
> `http://127.0.0.1:5082` · **Swagger:** `/swagger`
>
> Three parallel checks per case — **Education**, **Employment**, **Certification**. The agent drives
> each one through four stages: data validation (MRL gap / MRL met), insufficiency (applicant fixes),
> verification (the external provider), completed (terminal result).

## Routes

| Method | Path | Policy | For |
|---|---|---|---|
| `GET` | `/api/spokes/case/{caseId}` | any authenticated user | the check panel on the case screen |
| `POST` | `/api/spokes/{caseId}/{spoke}/mlr-gap` | `validation_agent` | record a minimum-requirement-level gap |
| `POST` | `/api/spokes/{caseId}/{spoke}/mlr-met` | `validation_agent` | the documents meet the MRL |
| `POST` | `/api/spokes/{caseId}/{spoke}/corrections` | `validation_agent` | the applicant supplied fixes; back to validation |
| `POST` | `/api/spokes/{caseId}/{spoke}/verify` | `internal` key | **services only** — provider verification |
| `POST` | `/api/spokes/{caseId}/{spoke}/complete` | `internal` key | **services only** — terminal result |

`{spoke}` is the enum member: `Education`, `Employment` or `Certification` (case-sensitive in a URL is
usually tolerated, but send it exactly as shown).

## Read the panel

`GET /api/spokes/case/{caseId}` returns a **bare array** (no envelope, no paging):

```json
[
  {
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "spoke": "Education",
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
    "spoke": "Employment",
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
    "spoke": "Certification",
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

An empty array means the case has not been activated yet — render "checks not started", not an error.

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

`POST /api/spokes/{caseId}/{spoke}/mlr-gap` — reason required.

```json
{ "reason": "Employment letter is missing the employer stamp." }
```

Envelope with the updated `SpokeCheckResponse`. State: `DataValidation` → `Insufficiency`
(`status: "MlrGap"` while the reason is recorded, then `ApplicantFixes` when the applicant is asked to
act). `mlrGapReason` is shown to the applicant verbatim — write it for them.

| Outcome | Meaning |
|---|---|
| 200 + check | Recorded |
| 400 `reason_required` | Empty or missing reason |
| 404 `not_found` | The check has not been started for this case (case not activated) |
| 409 `result_immutable` | The check is no longer in `DataValidation` — the action does not apply |

## Record the MRL as met

`POST /api/spokes/{caseId}/{spoke}/mlr-met` — no body.

Moves `DataValidation` → `Verification` (`status: "MlrMet"` → `VerificationInProgress`), which is the
point where the engine asks the provider (or the simulated gateway) for the result. The next change of
state arrives from the provider side, so poll the panel or the case rather than expecting the response to
be terminal.

## Applicant supplied the fixes

`POST /api/spokes/{caseId}/{spoke}/corrections` — no body.

Moves `Insufficiency` → `DataValidation` (`status: "AwaitingRevalidation"`). The agent then records
`mlr-gap` again or `mlr-met`. A check that has already completed answers 409 `result_immutable`: a
terminal result cannot be re-opened — raise a new insufficiency on the case instead.

## Service-only routes

Both require the `internal` scheme (`X-Internal-Api-Key` + the `internal` role claim). A browser cannot
call them; they are listed so a front-end developer recognises them in the Swagger page and does not try.

| Method | Path | Body | Effect |
|---|---|---|---|
| `POST` | `/api/spokes/{caseId}/{spoke}/verify` | — | asks the provider (simulated in this release) for a result; stays `VerificationInProgress` |
| `POST` | `/api/spokes/{caseId}/{spoke}/complete` | `{ "result": "Positive" }` | terminal result: `stage: Completed`, `status: VerificationComplete`, `completedAt` set |

`result` accepts `Positive`, `Negative`, `Utv`. `None` is rejected with 400 `result_required`.

## How the case reflects a spoke change

Every spoke mutation commits the status change **and** its `fy.spoke.events` row in one transaction;
CaseEngine consumes the event and updates its `spokeChecks` projection. Two consequences for the UI:

- The case response may lag the spoke response by a moment (one event hop). After an MRL action, update
  the spoke panel from the response you got, and refetch the case on the next poll.
- `case.spokeChecks[]` and `GET /api/spokes/case/{id}` must agree. If they disagree for more than a few
  seconds while the bus is in-memory (`Kafka:Enabled=false`), the consumer is not running — see
  [Operations](08-Operations).

## Error cases

| HTTP | Code | When |
|---|---|---|
| 400 | `reason_required` | `mlr-gap` without a reason |
| 400 | `result_required` | `complete` with `None` |
| 404 | `not_found` | The case has no check for that `{spoke}` (case not activated yet) |
| 409 | `result_immutable` | The check is already complete, or the action does not apply to its stage |
| 403 | *(no body)* | A non-agent token calling an agent route, or a browser calling a `internal` route |
| 422 | `validation_failed` | A `{spoke}` value that is not an enum member |

## React notes

1. **Render three columns, not a list.** The contract always holds one row per spoke once checks have
   started (`Education`, `Employment`, `Certification`); map by `spoke`, do not index into the array.
2. **The agent's next action is a function of `stage`:**
   - `DataValidation` → "Record MRL gap" (with reason) or "MRL met"
   - `Insufficiency` → "Corrections received" (after the applicant's upload)
   - `Verification` → read-only, show a spinner and `attempt`
   - `Completed` → read-only, show the `result` chip and `completedAt`
3. **Do not invent a result in the browser.** `result` is written by the provider path, never by an agent
   endpoint, so an agent UI only ever displays it.
4. **`mlrGapReason` is the applicant's message.** Show it verbatim in the applicant portal and in the
   agent's tooltip; it is what the notification copies.

