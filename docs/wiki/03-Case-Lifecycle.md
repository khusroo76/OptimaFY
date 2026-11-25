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
| `Sufficient` | 5 | Sufficient | No open insufficiency; awaiting CSG handover |
| `SentToCsg` | 6 | Sent to CSG | Handed over; read-only, terminal |
| `HandedToQa` | 7 | Handed to QA | Fulfilment unsuccessful / window elapsed, terminal |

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
| `Sufficient` | `SendToCsg` | `SentToCsg` | Integration, System | — | required |
| `Pending` | `HandToQa` | `HandedToQa` | System, ImtAgent, TeamLeader | required | required |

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
    Sufficient --> SentToCsg: SendToCsg
    Pending --> HandedToQa: HandToQa
    SentToCsg --> [*]
    HandedToQa --> [*]
:::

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

The `Pending` stage mirrors the eight insufficiency statuses of InsuffEngine (the authoritative copy
lives there; CaseEngine stores the projection):

| Status | Value | Meaning |
|---|---|---|
| `InsufficiencyIdentified` | 11 | Agent flagged a gap |
| `RaisedToApplicant` | 12 | Notification sent |
| `FollowUp1Issued` | 13 | First reminder |
| `FollowUp2Issued` | 14 | Second reminder |
| `ResponseReceived` | 15 | Applicant replied |
| `Resolved` | 16 | Gap closed |
| `Returned` | 17 | Case returned to the agent |
| `FulfilmentUnsuccessful` | 18 | Escalate to QA |

Status values are grouped per stage (`1x` pending, `2x` under review, `3x` sufficient) so a status
can never be mistaken for another stage's status.

## SLA

| Clock | Window | Padded calendar days used by the sweeper |
|---|---|---|
| Case response (applicant) | 21 working days | 29 |
| Follow-up reminder | 5 working days | 7 |

Padding is deliberately conservative: the working-day calendar is authoritative, the calendar-day
value is only the outer bound used by the periodic sweep. `WorkflowTimelineTests` asserts the padded
timeline still fits inside the 21-working-day BRD window.
