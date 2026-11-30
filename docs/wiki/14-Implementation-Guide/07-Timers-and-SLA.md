# 07 · Timers & SLA — the two clocks on every case

> **Engine:** `OptimaFY.CaseSlaEngine` · **Gateway prefix:** `/api/sla` · **Direct host (internal):**
> `http://127.0.0.1:5084` · **Swagger:** `/swagger`
>
> Business flow: from the moment a case is activated, the platform must prove how long it sat in
> validation and how long it waited on the applicant. Two clocks per case: **Validation** (working hours)
> and **Insufficiency** (working days). The engine bands each green → amber → red → purple → black; the
> browser reads them and may ask for an immediate re-evaluation. The bands are contractual, so the server
> — never the SPA — computes them.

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

```http
GET /api/sla/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d
Authorization: Bearer eyJ...
```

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

```http
POST /api/sla/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d/evaluate/Validation
Authorization: Bearer eyJ...
```

No body; this one **is** browser-callable (any authenticated user). It recomputes `elapsed` and `band`
against the working calendar and answers the timer in the envelope. Useful after an action that changes the
elapsed time (a pause, a resume), when the case screen wants the chip to be exact without waiting for the
sweeper. It is idempotent.

```json
{
  "success": true,
  "status": { "code": 200, "description": "OK" },
  "value": {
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
  }
}
```

| HTTP | `status.description` |
|---|---|
| 404 | `not_found: No 'Validation' SLA clock exists for case {caseId}.` |
| 400 | `validation_failed` — `{kind}` is not `Validation` / `Insufficiency` |
| 403 | *(no body)* — the token has no case-staff claim |

## Service-only routes (never from the browser)

They require the `internal` scheme (`X-Internal-Api-Key` + the `internal` role claim). CaseEngine drives
them as a consequence of case and insufficiency actions — which is exactly why the SPA must not.

```http
POST /api/sla/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d
X-Internal-Api-Key: <InternalAuth:ApiKey>
Content-Type: application/json

{ "referenceNumber": "PSV-2026-000148", "kind": "Validation" }
```

**201** with the created timer (same object as above, `state: "Running"`, `elapsed: 0`).

```http
POST /api/sla/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d/pause/Validation
X-Internal-Api-Key: <InternalAuth:ApiKey>
```

```http
POST /api/sla/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d/resume/Validation
X-Internal-Api-Key: <InternalAuth:ApiKey>
```

```http
POST /api/sla/5f1c8b2a-3d4e-4a6b-9c7d-8e9f0a1b2c3d/close
X-Internal-Api-Key: <InternalAuth:ApiKey>
```

`pause` / `resume` / `close` take no body and answer 200 with the single updated timer (`state` becomes
`Paused`, `Running`, `Closed`). Illegal state changes answer:

```json
{
  "success": false,
  "status": { "code": 409, "description": "conflict: The 'Validation' SLA clock cannot change state from 'Closed'." }
}
```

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
