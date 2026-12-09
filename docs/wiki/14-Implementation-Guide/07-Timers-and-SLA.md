# 07 · Timers & SLA — one stopwatch per clock, configured by the KAM

> **Engine:** `OptimaFY.CaseSlaEngine` · **Gateway prefix:** `/api/sla` · **Direct host (internal):**
> `http://127.0.0.1:5084` · **Swagger:** `/swagger`
>
> Every case carries **two clocks**. The **case clock** (`Validation`) answers "how long did we hold the
> file?"; the **insufficiency clock** (`Insufficiency`) answers "how long has the applicant had?". Both are
> **stopwatches**: they accumulate consumed time, they stop on the stages the customer's contract names, and
> they resume with exactly the remainder they had. Neither is a deadline recomputed from "start + N".

## Who decides the numbers

The target, the unit, the working week, the bands, the stages each clock pauses on and the follow-up plan are
**one document**: the client's **TAT agreement** (`TatAgreement`). It is authored by the **key account
manager** in OptimumCore, under the `clients.tat` permission, and it is part of the client configuration:

| Property | Where it lives | Why it matters |
|---|---|---|
| The document | `OptimumCore` · `CoreClientTatAgreements` (one row per client, JSON + SHA-256 fingerprint) | one system of record for every clock |
| Versioning | `Client.ConfigurationVersion` is bumped on every write | a change un-publishes a published client until it is reviewed again |
| Audit | `tat.updated` / `tat.reset` in the client audit trail | "who promised what, at which version" |
| Publication | the publication snapshot carries the document + fingerprint | "which TAT did this client go live under?" |
| Consumption | `GET /api/v1/core/tat-agreements/{clientCode}` (machine to machine) | the clocks read the same bytes |

A client without an agreement runs the **house baseline** (12 working hours / 21 working days, the BRD
numbers) rather than failing: a missing contract is a configuration gap, not an outage.

## The document

```json
{
  "customerId": "ACME",
  "name": "ACME 2026 contract",
  "caseClock": {
    "kind": "Validation",
    "unit": "WorkingHours",
    "target": 12,
    "week": "sunday,monday,tuesday,wednesday,thursday",
    "thresholds": { "greenMax": 7, "amberMax": 12, "redMax": 24, "purpleMax": 48 },
    "pauseStages": ["Pending"]
  },
  "insufficiencyClock": {
    "kind": "Insufficiency",
    "unit": "WorkingDays",
    "target": 21,
    "week": "sunday,monday,tuesday,wednesday,thursday",
    "thresholds": { "greenMax": 9, "amberMax": 13, "redMax": 17, "purpleMax": 21 },
    "pauseStages": ["UnderReview"]
  },
  "insufficiencyAttempts": 7,
  "attemptDelaysDays": [1, 3, 3, 3, 3, 1, 1],
  "followUpChannels": "email,email,call,call,call,sms,whatsapp",
  "pauseWindowWhileReviewing": true,
  "configurationVersion": 4
}
```

| Field | Rule |
|---|---|
| `unit` | `WorkingHours`, `WorkingDays`, `CalendarHours` or `CalendarDays` |
| `target` | the promise, in `unit`; must be > 0 and ≤ the purple bound |
| `week` | the working week the clock counts on (CSV, Sunday→Saturday; `sun-thu`, `mon-fri`, `all` accepted on input) |
| `thresholds` | ascending, `green > 0`, `purple ≥ target` |
| `pauseStages` | the case stages during which this clock is **stopped** |
| `insufficiencyAttempts` | 1–20; the plan length. The BRD's seven is the default, not a constant |
| `attemptDelaysDays` | one offset per attempt, relative to the previous one; `sum ≤ window` |
| `followUpChannels` | one channel per attempt, at least one of email/SMS/WhatsApp |

`POST`/`PUT` answer `400` with the first reason the agreement cannot run, so a manager is told what to fix
instead of discovering it on a live case.

## Units and the working week

| Unit | Calendar | Dimension |
|---|---|---|
| `WorkingHours` | the customer's week × the configured day window (08:00–16:00) minus holidays | hours |
| `WorkingDays` | same, divided by the length of a working day | days |
| `CalendarHours` | 24/7 | hours |
| `CalendarDays` | 24/7, a day is 24 h | days |

The unit is a **calendar choice plus a dimension**, and both travel with the agreement, so "three clear days"
for a Monday–Friday account and "three working days" for a Sunday–Thursday one are the same code path over
two different calendars. Time is never read as `now - start`: see `WorkingTimeClock`, the stopwatch that folds
a run into `ConsumedMinutes` and never loses a pause.

## Pausing on a stage, resuming on a stage

A clock does not pause because of an event name; it pauses because **the case reached a stage its rule
names**. The engine forwards the stage and each clock decides for itself (`SlaService.ApplyStageAsync`):

```
case.status-changed { to: "Pending" }
   ├── case clock        pauseStages ["Pending"]        → paused
   └── insufficiency     pauseStages ["UnderReview"]    → unaffected (running)

case.status-changed { to: "UnderReview" }
   ├── case clock        not in ["Pending"]             → resumes from its remainder
   └── insufficiency     in ["UnderReview"]             → paused
```

The defaults are the BRD behaviour:

| Clock | Pauses on | Meaning |
|---|---|---|
| case (`Validation`) | `Pending` | the applicant owes us documents; the desk is not holding the file |
| insufficiency (`Insufficiency`) | `UnderReview` | the applicant cannot act while we review |

Any other pair is a configuration change, not a deployment: a customer who wants the case clock stopped while
corrections are reviewed writes `pauseStages: ["Pending", "UnderReview"]`.

**Leaving a paused stage resumes from the remainder.** A case paused at 2 h of a 12 h target comes back with
10 h left, however long the pause lasted. There is no "recompute from the start" path anywhere.

## The case lifecycle, as wired

| Event | What the engine does |
|---|---|
| `case.activated` | starts the case clock, pinning the client's agreement (`customerId` rides on the payload) |
| `case.status-changed` | `ApplyStageAsync(stage)` then a band pass over every live clock |
| `case.insufficiency-marked` | starts the insufficiency clock, then applies stage `Pending` (case clock stops) |
| `case.corrections-submitted` | applies stage `UnderReview` (applicant's clock stops, ours runs) |
| `case.corrections-rejected` | applies stage `Pending` (applicant's clock resumes from the remainder) |
| `case.corrections-accepted` / `case.marked-sufficient` | **closes the insufficiency clock only**, then applies stage `Sufficient` (the case clock keeps running) |
| `case.finalised` / `case.handed-to-qa` / `case.cancelled` | closes every clock |

The accepted-corrections row is the one that used to be wrong: closing *both* clocks threw away the desk's
measurement halfway through the file. A sufficiency followed by another insufficiency round now **reopens** the
case clock (`SlaTimer.Reopen`) with what it had consumed, instead of finding a closed row and silently stopping.

## Routes

| Method | Path | Policy | For |
|---|---|---|---|
| `GET` | `/api/sla/{caseId}` | any authenticated user | the SLA panel on the case |
| `POST` | `/api/sla/{caseId}/evaluate/{kind}` | any authenticated user | "recalculate now" (the sweeper does it every 5 minutes) |
| `POST` | `/api/sla/{caseId}` | `internal` key | start a clock (`{ referenceNumber, kind, customerId }`) |
| `POST` | `/api/sla/{caseId}/stage/{stage}` | `internal` key | apply the pause rules for a stage (the case lifecycle) |
| `POST` | `/api/sla/{caseId}/pause/{kind}` | `internal` key | explicit pause (an operator, a workflow) |
| `POST` | `/api/sla/{caseId}/resume/{kind}` | `internal` key | explicit resume |
| `POST` | `/api/sla/{caseId}/reopen/{kind}` | `internal` key | restart a closed clock with its remainder |
| `POST` | `/api/sla/{caseId}/close/{kind}` | `internal` key | close one clock |
| `POST` | `/api/sla/{caseId}/close` | `internal` key | close every clock (terminal stage) |

`{kind}` is `Validation` or `Insufficiency`; `{stage}` is a `CaseStage` name (`Pending`, `UnderReview`, …).
`pause`, `resume` and `reopen` answer `409` when the clock cannot make that transition — `stage` is idempotent
and always answers `200` with the resulting clocks, so a redelivered event is harmless.

## Read the clocks

`GET /api/sla/{caseId}` → a **bare array** (0–2 items):

```json
[
  {
    "id": "2a3b4c5d-6e7f-4a8b-9c0d-1e2f3a4b5c6d",
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "customerId": "ACME",
    "referenceNumber": "PSV-2026-000148",
    "kind": "Validation",
    "band": "Amber",
    "state": "Paused",
    "unit": "WorkingHours",
    "target": 12,
    "elapsed": 9.75,
    "remaining": 2.25,
    "percentUsed": 81.25,
    "thresholds": { "greenMax": 7, "amberMax": 12, "redMax": 24, "purpleMax": 48 },
    "pauseStages": ["Pending"],
    "startedAt": "2026-11-24T06:41:12+00:00",
    "pausedAt": "2026-11-26T09:03:41+00:00",
    "expiredAt": null,
    "closedAt": null,
    "projectedDueAt": null
  }
]
```

| Field | Meaning |
|---|---|
| `unit` / `target` | the clock's own snapshot of the agreement — **never** re-read from the client |
| `elapsed` | consumed time in `unit` (working or calendar, hours or days), 4 decimals |
| `remaining` | `max(0, target − elapsed)`; the number the desk actually manages |
| `percentUsed` | `elapsed / target × 100`, clamped at 1000 |
| `thresholds` | the bands this clock is scored against (per customer, not the BRD table) |
| `pauseStages` | the stages that stop this clock |
| `projectedDueAt` | the instant the target is reached **if the clock keeps running**; walks the customer's calendar; `null` while paused |
| `state` | `Running`, `Paused`, `Expired`, `Closed` |

An empty array means no clock has been started for that case yet (still `Submitted`) — render "not started",
not an error. `band` is always computed by the server from the snapshot; the SPA never classifies.

## Bands

The house baseline, kept as the fallback when a client has no agreement:

| Kind | Unit | Green | Amber | Red | Purple | Black |
|---|---|---|---|---|---|---|
| `Validation` | working **hours** | 0–7 | 7–12 | 13–24 | 25–48 | 49+ |
| `Insufficiency` | working **days** | 1–9 | 10–13 | 14–17 | 18–21 | 22+ |

The upper bound belongs to the lower band (7.0 h is green, 7.1 h amber) — the legend the business already
uses. With an agreement in place the numbers come from the clock's `thresholds`; read them, never hard-code
the table.

## Sweeper and breach

`SlaSweeper` walks every `Running`/`Paused` clock every `Sla:SweepInterval` (default 5 minutes) and publishes
what changed:

| Event | When |
|---|---|
| `sla.started` / `sla.paused` / `sla.resumed` / `sla.closed` | a lifecycle transition (payload carries band, state, elapsed, remaining, unit) |
| `sla.band-changed` | the colour moved |
| `sla.breached` | the purple bound was passed; the clock moves to `Expired` |

A `Paused` clock is still swept: a clock cannot drift while it is stopped, but its band is re-read so a state
change is not left un-published.

## Configuration, end to end

```http
PUT /api/v1/core/clients/{clientId}/tat          # clients.tat        author the promise
GET /api/v1/core/clients/{clientId}/tat          # clients.read       read it back (with the fingerprint)
DELETE /api/v1/core/clients/{clientId}/tat       # clients.tat        withdraw it (house baseline again)
GET  /api/v1/core/tat-agreements/{clientCode}    # internal           what the clocks read
```

1. The key account manager writes the agreement; `TatAgreement.Validate()` decides.
2. `Client.BumpConfiguration` moves the client's configuration version and takes a published client back to
   `Draft` — the released version no longer describes the client.
3. An audit line (`tat.updated`) records the actor, the version and the document.
4. The next publication captures the document and its fingerprint.
5. `CaseSlaEngine` and `InsuffEngine` read it over `Tat.Xxx` configuration (`TatAgreementClient`, cached for
   `Tat:CacheSeconds`, falling back to the house baseline when OptimumCore is unreachable) and **snapshot it
   onto the artefact they start** — the clock row, the insufficiency row. Editing the agreement afterwards
   cannot rewrite a deadline the applicant has already been told about.

## Invariants (and the tests that hold them)

| Invariant | Test |
|---|---|
| a pause costs the case nothing; resuming keeps the remainder | `SlaTimerTests.Pausing_and_resuming_keeps_the_remainder` |
| a closed clock reopens with its remainder, not a fresh budget | `SlaTimerTests.A_closed_clock_reopens_with_what_it_had_left` |
| the pause rule is data, on any pair of stages | `SlaTimerTests.The_pause_rule_is_stage_driven` |
| calendar days and working days differ over a weekend | `SlaTimerTests.A_calendar_day_target_ignores_the_working_week` |
| the customer's week is applied to the clock | `SlaTimerTests.The_customer_week_is_applied_to_the_clock` |
| bands come from the snapshot, not a constant | `SlaTimerTests.Bands_come_from_the_clock_snapshot_not_from_a_constant` |
| a plan that outlives its window is refused | `ClientTatAdminTests.An_agreement_whose_plan_outlives_its_window_is_refused`, `InsufficiencySlaPolicyTests.The_plan_must_fit_inside_the_response_window` |
| editing the TAT takes a submitted client back to draft | `ClientTatAdminTests.Editing_the_tat_takes_a_submitted_client_back_to_draft` |
| both engines read one document | `ClientTatAdminTests.The_clocks_read_the_document_the_manager_authored` |
