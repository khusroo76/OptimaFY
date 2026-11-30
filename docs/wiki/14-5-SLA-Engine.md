# SLA engine — front-end implementation guide

> **Engine:** `OptimaFY.CaseSlaEngine` · **Gateway prefix:** `/api/sla` · **Direct host (internal):**
> `http://127.0.0.1:5084` · **Swagger:** `/swagger`
>
> Two clocks per case: **Validation** (measured in working hours) and **Insufficiency** (measured in
> working days). The engine bands them green → amber → red → purple → black. The browser only reads them
> and may ask for an immediate re-evaluation.

## Routes

| Method | Path | Policy | For |
|---|---|---|---|
| `GET` | `/api/sla/{caseId}` | any authenticated user | the SLA panel on the case |
| `POST` | `/api/sla/{caseId}/evaluate/{kind}` | any authenticated user | "recalculate now" (the sweeper does it every 5 minutes) |
| `POST` | `/api/sla/{caseId}` | `internal` key | start a clock (CaseEngine) |
| `POST` | `/api/sla/{caseId}/pause/{kind}` | `internal` key | pause (insufficiency raised) |
| `POST` | `/api/sla/{caseId}/resume/{kind}` | `internal` key | resume (corrections received) |
| `POST` | `/api/sla/{caseId}/close` | `internal` key | close both clocks (case finalised) |

`{kind}` is `Validation` or `Insufficiency`.

## Read the clocks

`GET /api/sla/{caseId}` → a **bare array** (0–2 items):

```json
[
  {
    "id": "2a3b4c5d-6e7f-4a8b-9c0d-1e2f3a4b5c6d",
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "kind": "Validation",
    "band": "Amber",
    "state": "Running",
    "elapsed": 9.75,
    "startedAt": "2026-11-24T06:41:12+00:00",
    "pausedAt": null,
    "expiredAt": null,
    "closedAt": null
  },
  {
    "id": "3b4c5d6e-7f8a-4b9c-8d0e-1f2a3b4c5d6e",
    "caseId": "5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d",
    "referenceNumber": "PSV-2026-000148",
    "kind": "Insufficiency",
    "band": "Green",
    "state": "Paused",
    "elapsed": 2.5,
    "startedAt": "2026-11-26T09:03:41+00:00",
    "pausedAt": "2026-11-28T11:20:00+00:00",
    "expiredAt": null,
    "closedAt": null
  }
]
```

| Field | Meaning |
|---|---|
| `elapsed` | Working time consumed, in the clock's unit — **hours** for `Validation`, **days** for `Insufficiency`, rounded to 2 decimals |
| `state` | `Running`, `Paused`, `Expired`, `Closed` |
| `band` | `Green`, `Amber`, `Red`, `Purple`, `Black` |
| `pausedAt` | When the clock stopped counting (insufficiency raised, corrections pending) |
| `expiredAt`, `closedAt` | Terminal markers; both are null while the clock is live |

An empty array means no clock has been started for that case yet (the case is still `Submitted`) — render
"not started", not an error.

### Bands and their thresholds

| Kind | Unit | Green | Amber | Red | Purple | Black |
|---|---|---|---|---|---|---|
| `Validation` | working **hours** | 0–7 | 7–12 | 13–24 | 25–48 | 49+ |
| `Insufficiency` | working **days** | 1–9 | 10–13 | 14–17 | 18–21 | 22+ |

The upper bound belongs to the lower band (7.0 h is green, 7.1 h is amber) — the legend the business
already uses. Insufficiencies with a per-customer profile can use different numbers: read them from
`/api/insufficiencies/{id}/clock` → `thresholds` instead of hard-coding the table.

## Recalculate

`POST /api/sla/{caseId}/evaluate/{kind}` — no body. Recomputes `elapsed` and `band` against the working
calendar and answers the updated timer in the envelope. Useful after an action that changes the elapsed
time (a pause, a resume), when the case screen wants the chip to be exact without waiting for the sweeper.
It is idempotent.

## What the UI should and should not do

1. **Display `elapsed` + `band`; never compute them.** Working hours exclude weekends and the holiday
   calendar (`WorkingDay:Holidays`), so `now - startedAt` is always wrong.
2. **One chip per clock.** A case in `Pending` normally has the validation clock paused and the
   insufficiency clock running (or vice versa) — render both, labelled.
3. **Poll every 60 s**, or refetch after any transition that pauses/resumes a clock.
4. **Do not call the pause/resume/start/close routes.** They need the internal key; the state changes as a
   consequence of case and insufficiency actions, which is exactly why the browser must not drive them.

## Errors

| HTTP | Code | When |
|---|---|---|
| 404 | `not_found` | Unknown case, or `/evaluate` on a case with no clock of that kind |
| 400 | `validation_failed` | `{kind}` is not `Validation`/`Insufficiency` |
| 403 | *(no body)* | Calling an internal route from a browser |
