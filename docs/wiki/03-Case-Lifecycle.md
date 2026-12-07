# Case lifecycle

`OptimaFY.Core.StateMachine.CaseStateMachine` is the single source of truth for the BRD §4 matrix:
which stage changes are legal, who may drive them and what evidence they require. Every service that
mutates a case goes through `CaseStateMachine.Validate`; endpoints never branch on stage themselves.

## Stages

| Stage | Value | Portal label | Meaning |
|---|---|---|---|
| `Submitted` | 1 | Submitted | Applicant submitted; not yet assigned |
| `InProgress` | 2 | In Progress – Agent Review | Auto-assigned to a validation agent |
| `Pending` | 3 | Pending (Action Required) | Insufficiency raised, waiting for the applicant |
| `UnderReview` | 4 | Under Review | Applicant submitted corrections |
| `Sufficient` | 5 | Sufficient | No open insufficiency; awaiting finalisation |
| `Finalised` | 6 | Finalised | Report finalised; read-only, terminal |
| `HandedToQa` | 7 | Handed to QA | Fulfilment unsuccessful / window elapsed, terminal |
| `Cancelled` | 8 | Closed | The client was deactivated while the case was in flight, terminal |

Stage values are persisted as `TINYINT` and **must never be renumbered**.

## Transitions

| From | Trigger | To | Actors | Reason | Owner |
|---|---|---|---|---|---|
| `Submitted` | `Activate` | `InProgress` | System | — | required |
| `InProgress` | `MarkInsufficient` | `Pending` | ValidationAgent, System | required | required |
| `Pending` | `SubmitCorrections` | `UnderReview` | Applicant | — | required |
| `UnderReview` | `RejectCorrections` | `Pending` | ValidationAgent | required | required |
| `UnderReview` | `AcceptCorrections` | `Sufficient` | ValidationAgent | — | required |
| `InProgress` | `MarkSufficient` | `Sufficient` | ValidationAgent | — | required |
| `Sufficient` | `Finalise` | `Finalised` | System, ValidationAgent, TeamLeader | — | required |
| `Pending` | `HandToQa` | `HandedToQa` | System, ImtAgent, TeamLeader | required | required |
| `Submitted`, `InProgress`, `Pending`, `UnderReview`, `Sufficient` | `Cancel` | `Cancelled` | System | required | — |

`admin` bypasses the actor check; it never bypasses the stage, the reason or the ownership rules.

## Lifecycle

::: mermaid
stateDiagram-v2
    [*] --> Submitted: applicant submits
    Submitted --> InProgress: Activate (auto-assign)
    InProgress --> Pending: MarkInsufficient
    Pending --> UnderReview: SubmitCorrections
    UnderReview --> Pending: RejectCorrections
    UnderReview --> Sufficient: AcceptCorrections
    InProgress --> Sufficient: MarkSufficient
    Sufficient --> Finalised: Finalise
    Pending --> HandedToQa: HandToQa
    InProgress --> Cancelled: Cancel (client deactivated)
    Pending --> Cancelled: Cancel (client deactivated)
    Finalised --> [*]
    HandedToQa --> [*]
    Cancelled --> [*]
:::

`Cancelled` is the one stage a case reaches without the desk deciding it: OptimumCore deactivates a
client, and CaseEngine cancels every case that client has in flight
(`POST /internal/cases/clients/{clientCode}/deactivate`, reason required, actor always `System`). It is
terminal, so the case leaves the agent's caseload exactly as a finalisation does, and `case.cancelled`
closes the SLA clock. A client cannot be deactivated without its cases being cancelled first: if the
engine cannot be told, the client stays active.

## Pinning: what a case runs under

Activation is the moment a case starts running a configuration, so it is where the case is **pinned**:
`CaseFile.ConfigurationDefinitionId`, `ConfigurationVersion`, `ConfigurationFingerprint` and
`ConfigurationJson` (the adopted check codes with their versions and fingerprints) are captured from
OptimumCore's `GET /internal/clients/by-code/{clientCode}/configuration` and never rewritten.

| Situation at activation | Result |
|---|---|
| the case carries no client code | activates on the platform's three default checks, unpinned |
| the client is unknown | `client_not_found` (404) |
| the client is deactivated | `client_inactive` (409) |
| the client has no workflow or no checks | `client_not_ready` (409), with the missing parts named |
| the client master cannot be read | `dependency_unavailable` (503) — fail closed |
| the client is ready | pinned, and only the checks it adopted are dispatched |

Because the pin is immutable, migrating a client to a newer definition changes what its *next* case runs
and nothing else: a running case keeps its version and its fingerprints. `StartChecks` dispatches
`CaseFile.ChecksToRun` (the pinned checks, mapped onto plans) instead of a constant, and falls
back to the three defaults only for a case that could not be pinned.

### The intake path pins earlier

`POST /api/cases/intake` (the 1..N pipeline, see [Packages and check intake](15-Packages-and-Check-Intake))
creates the case **and** pins it in one operation: it resolves the client's package, validates the applicant's
documents against the frozen check schemas, writes the case, pins the snapshot (workflow + package + checks)
and then activates it — so `Submitted → InProgress` and the first `case.checks-started` happen in the same
commit as the case row. A second pin is ignored (`PinConfiguration` is idempotent), which is what makes a
redelivered intake harmless, and every refusal (unready client, missing document, failed field) is answered
before the case exists, so nothing half-starts.

The legacy `POST /api/cases/` route still creates an unpinned case that activates later, and it is the only
path that can still reach `PlatformCheckCatalog.Defaults`; the follow-up that removes it is on the
[roadmap](10-Roadmap-and-Known-Gaps#13-the-check-package-pipeline-owes-three-follow-ups).

## Reference numbers

`FY-YYMMDD-NNNNN`, allocated per calendar day (`FY-260302-00001`, `FY-260302-00002`, …). The
sequence is derived inside the case service and covered by `CaseServiceTests`, so two submissions on
the same day can never share a reference.

## Hub and spoke checks

Activation creates three spoke checks — `Education`, `Employment`, `Certification` — and publishes
one `spoke.check-requested` style command row per spoke on `fy.spoke.commands` in the same
transaction. The spoke service records `MlrGap`, `MlrMet`, `Corrections` or `Verify` against its own
copy, then reports a terminal result back to CaseEngine:

```
POST /internal/cases/{caseId}/spokes/{spoke}/result   { "result": "Positive|Negative|NotRequired" }
```

::: mermaid
sequenceDiagram
    autonumber
    participant CE as CaseEngine
    participant K as fy.spoke.commands
    participant SE as SpokeEngine
    CE->>CE: Activate → stage InProgress, 3 checks Pending
    CE->>K: 3 command rows (same SaveChanges)
    K->>SE: deliver
    SE->>SE: record outcome
    SE->>CE: POST /internal/cases/{id}/spokes/{spoke}/result
    CE->>CE: aggregate
:::

## Aggregation

When the last spoke check reaches a terminal result, CaseEngine aggregates:

| Rule | Result |
|---|---|
| Any spoke `Negative` | case `Status = Aggregated`, `ReportOutcome = Negative`, case becomes insufficient |
| All spokes `Positive` | `ReportOutcome = Positive` |
| Any `NotRequired` with the rest positive | `ReportOutcome = Positive` |

Aggregation is refused while a check is still open — `MarkSufficient` returns `ChecksNotTerminal`
instead of silently closing the case. This is asserted in `CaseServiceTests`.

## Insufficiencies

The `Pending` stage mirrors the insufficiency statuses of InsuffEngine (the authoritative copy lives
there; CaseEngine stores the projection):

| Status | Value | Meaning |
|---|---|---|
| `InsufficiencyIdentified` | 11 | Agent flagged a gap |
| `RaisedToApplicant` | 12 | Notification sent |
| `FollowUp1Issued` | 13 | First reminder |
| `FollowUp2Issued` | 14 | Second reminder |
| `ResponseReceived` | 15 | Applicant replied |
| `Resolved` | 16 | Gap closed |
| `Returned` | 17 | Case returned to the agent |
| `FulfilmentUnsuccessful` | 18 | The seven attempts ran out without a response |

InsuffEngine also has `HandedToQa` (its status 9, BRD §6.5); there is deliberately no case-status
value for it, see below.

Status values are grouped per stage (`1x` pending, `2x` under review, `3x` sufficient) so a status
can never be mistaken for another stage's status.

`Resolved`, `Returned`, `FulfilmentUnsuccessful` and `HandedToQa` are terminal: the clock closes, the
remaining attempts are cancelled, and the consumed working time is frozen for reporting. `HandedToQa`
has no counterpart in the case-status mirror (a case status cannot express a stage change), so it
travels on the dedicated `insuff.handed-to-qa` event; `case.handed-to-qa` remains the case engine's own
manual handover.

### The seven contact attempts

The delays are **relative to the previous attempt** (BRD §6.3 reads "3 working days after attempt N"),
not to the window start, so a later plan always fits inside the 21-day window:

| # | Channel (house default) | Due (working days after the previous attempt) |
|---|---|---|
| 1 | Email | +1 (the next working day after the raise) |
| 2 | Email | +3 |
| 3 | Call | +3 |
| 4 | Call | +3 |
| 5 | Call | +3 |
| 6 | SMS | +1 |
| 7 | WhatsApp | +1 |

Fifteen working days of contact, where the last two reminders are a single day apart. The channel mix
is data, not code: `Insufficiency:FollowUpChannels` sets the house plan and a customer agreement may
override it (the SLA profile stores `FollowUpChannelPlan`). Whatever the agreement says is
**snapshotted** onto the insufficiency as `FollowUpChannelPlan` at raise time, so renegotiating a plan
never reshuffles the reminders of a case already in flight.

Recording an attempt always schedules the next one from the moment of the contact, so
`NextAttemptDueAt` is never stale and a late attempt does not push the rest of the plan out.

### The follow-up log

Every attempt is a row in the log with the channel, the recipient, the template the communication
module rendered, the outcome and — for telephone calls — the number dialled, the duration and the
agent. `GET /api/insufficiencies/{id}/follow-ups` returns the whole log in plan order.

* A message attempt (email/SMS/WhatsApp) is dispatched by writing `notification.requested` into the
  outbox **in the same transaction** that records the plan, so an attempt never exists without having
  been handed to the communication module. The attempt stays `Scheduled` until the provider answers;
  `notification.sent` / `notification.failed` (abandoned) then closes it as `Sent` or
  `DeliveryFailed` through the `fy-insuff-notifications` consumer group. A first failure is retried by
  the communication module and is deliberately *not* recorded, so a retry never burns an attempt.
* A call is made by an IMT agent through `POST /api/insufficiencies/{id}/call-attempts`
  (multipart: outcome, called number, duration, notes and one or more evidence images). Evidence is
  mandatory — a call attempt cannot be logged without proof — and only images are accepted there.
* A message attempt with no address (or a call nobody made) stays on the worklist instead of claiming
  the applicant was contacted; the sweeper keeps publishing `insuff.attempt-due` for it.
* Evidence files live under `Insufficiency:EvidencePath` (default `evidence/insufficiencies`), are
  limited to 10 MB and the configured content types, and are downloaded through
  `GET /api/insufficiencies/{id}/attempts/{n}/evidence/{evidenceId}`.

### The clock

One clock per insufficiency, always running:

* elapsed and remaining time are **working time** (nights, weekends and configured holidays do not
  count), derived from `IWorkingDayCalendar` on every read — nothing is stored as a countdown;
* the traffic-light band comes from the agreement in force, not from a constant:
  default 1-9 green, 10-13 amber, 14-17 red, 18-21 purple, 22+ black;
* `ResponseReceived` pauses the clock (and suspends the remaining attempts) while the corrections are
  reviewed; a rejected correction resumes both with exactly the time that was left (this is
  `PausedWindowWhileReviewing`, configurable per customer) and sends the applicant the rejection reason;
* `InsufficiencySweeper` re-scores every open clock every `Insufficiency:SweepInterval` (30 s in the
  development settings), publishes `insuff.sla-band-changed` / `insuff.attempt-due` /
  `insuff.window-expired`, and — without waiting for anybody to open a screen — dispatches the due
  message attempts and hands an elapsed window to QA (`HandedToQa`, `insuff.handed-to-qa`, plus an
  escalation email to `Insufficiency:EscalationRecipient` when configured);
* a terminal status closes the clock and freezes the consumed working time for reporting.

An insufficiency that runs out of attempts *before* the window elapses is `FulfilmentUnsuccessful`;
one whose window elapsed is `HandedToQa`. Both are terminal, so the sweeper never rescues them.

### Assignment, operator mark and the audit trail

Two desk concepts sit **beside** the status lifecycle, and neither of them can move it:

* **Assignment** (`POST /api/insufficiencies/{id}/assign`, `DELETE …/assignment`) — who is working the
  gap. It is free text (an OptimumCore `employeeCode`) with `AssignedAt`/`AssignedBy`; the status the
  applicant sees never changes, and an unassigned gap simply sits in the shared IMT queue.
* **Operator mark** (`POST /api/insufficiencies/{id}/mark`, `DELETE …/mark`) — `Acknowledged`,
  `UnderReview` or `Flagged`, plus a note. It is triage: an "I have seen this", not a workflow state.

Both are allowed on closed items, because annotating history is a legitimate desk action.

Every change to an insufficiency — raise, status transition, attempt, notification outcome, evidence,
assignment, mark, band change, clock pause/resume/close — appends one row to `InsufficiencyAuditTrail`
(`raised`, `status-changed`, `assigned`, `marked`, …) with the actor, the from/to status and the note.
Rows are written inside the same transaction as the change they describe and are never updated or
deleted, so the trail always explains the state a reader sees. `GET /api/insufficiencies/{id}/audit`
pages it oldest-first; `GET /api/insufficiencies/{id}/detail` returns the aggregate, the derived
`nextAction` and the head of the trail in one call.

The worklist (`GET /api/insufficiencies/`) is the read side of all of this: filters on status, band,
type, mark, next channel, owner and date range, sorted and paged, with `totals` covering the whole
evaluated set. See [API reference](04-API-Reference) for the query contract and the `truncated` /
`hasMore` semantics of the paged responses.

### Per-customer agreements

The BRD baseline is 21 working days, but the deadline is contract data:

| Source | When it applies |
|---|---|
| `InsufficiencySlaProfiles` row (managed through `/api/insufficiency-sla-profiles`) | case carries a `customerId` with an active profile |
| `Insufficiency` configuration section | no profile exists (house default) |

The agreement is **snapshotted** onto the insufficiency at raise time (`ResponseWindowWorkingDays`,
the four band thresholds, `PauseWindowWhileReviewing`, `FollowUpChannelPlan`, profile name).
Renegotiating a contract therefore only affects insufficiencies raised afterwards — the deadline and
the reminder plan already communicated to an applicant never move underneath them.

A `FollowUpChannels` value must name exactly seven channels (`email`, `sms`, `whatsapp`, `call`) and
contain at least one messaging channel; anything else is rejected as `SlaProfileInvalid` rather than
silently degraded, so a typo cannot turn a customer's reminder plan into seven emails.

## SLA

| Clock | Window | Padded calendar days used by the sweeper |
|---|---|---|
| Case response (applicant) | 21 working days (or the customer's window) | 29 |
| Follow-up reminder | 5 working days | 7 |

Padding is deliberately conservative: the working-day calendar is authoritative, the calendar-day
value is only the outer bound used by the periodic sweep. `WorkflowTimelineTests` asserts the padded
timeline still fits inside the 21-working-day BRD window.
