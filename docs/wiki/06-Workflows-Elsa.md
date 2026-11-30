# Workflows (Elsa)

Elsa 3 is wired in but **optional**. The services talk to it through a thin seam,
`IWorkflowOrchestrator`, so domain code never references an Elsa type:

```csharp
Task<string?> StartAsync(string definitionId,
                         IReadOnlyDictionary<string, object>? input = null,
                         string? correlationId = null,
                         CancellationToken cancellationToken = default);
```

| `Workflows:Enabled` | Registered orchestrator |
|---|---|
| `false` (default) | `NoOpWorkflowOrchestrator` — `IsEnabled == false`, `StartAsync` returns `null` |
| `true` | `ElsaWorkflowOrchestrator` — the real engine |

Because of the seam, every service runs with no BPM database and no Elsa runtime; the switch is the
only difference.

The call flow this orchestration sits inside — the core orchestrator, the five engines it dispatches
to, the operational store they write and the event bus they publish to — is drawn in
[Target architecture › stage 2 in detail](12-Target-Architecture-and-Gap-Analysis#stage-2-in-detail).

## Configuration

| Key | Default | Meaning |
|---|---|---|
| `Enabled` | `false` | Turn the engine on |
| `ConnectionString` | empty | Elsa database; falls back to `ConnectionStringName` |
| `ConnectionStringName` | `WorkflowDb` | Connection string key to resolve |
| `UseEntityFrameworkPersistence` | `true` | Keep definitions and instances in SQL Server |
| `EnableHttpActivities` | `true` | Allow HTTP calls from workflow activities |
| `EnableScheduling` | `true` | Allow timers and delays |
| `ExposeApi` | `true` | Expose the Elsa management API |
| `AutoRegisterDefinitions` | `true` | Register every `WorkflowBase` in the host assembly |

`Endpoints` holds the service URLs the HTTP activities call, plus the internal API key they send:

```json
"Workflows": {
  "Endpoints": {
    "CaseEngineUrl": "http://localhost:5081",
    "InsuffEngineUrl": "http://localhost:5083",
    "NotificationEngineUrl": "http://localhost:5085",
    "InternalApiKey": "optimafy-development-internal-key"
  }
}
```

## Definitions

| Id | Constant | Purpose |
|---|---|---|
| `optimafy-case-lifecycle` | `OptimaFyDefinitions.CaseLifecycle` | Prefetch, parallel detection, insufficiency and finalisation |
| `optimafy-insufficiency-escalation` | `OptimaFyDefinitions.InsufficiencyEscalation` | Attempt, wait, follow up, escalate |
| `optimafy-qa-handover` | `OptimaFyDefinitions.QaHandover` | Escalation to the QA desk |

## Case lifecycle shape

::: mermaid
graph LR
    S([case.activated]) --> P[prefetch spokes]
    P --> D[parallel detection]
    D -->|meter met| H[finalise case]
    D -->|meter not met| I[raise insufficiency]
    I --> A1[attempt 1 · notify]
    A1 --> W1{wait}
    W1 -->|no response| A2[attempt 2 · follow up]
    A2 --> W2{wait}
    W2 -->|no response| U[fulfilment unsuccessful]
    W2 -->|corrections| R[resume validation]
    R --> H
:::

The workflow calls the services back over HTTP with the internal API key — it never writes to a
service database. A 4xx on a transition is logged and treated as final (no retry); only transport
failures are retried.

## Custom activities

| Activity | What it does |
|---|---|
| `CallOptimaFyEndpointActivity` | POSTs to a service path with the internal key, returns the envelope |
| `SendAttemptNotificationActivity` | Sends the follow-up notification through NotificationEngine |

Add an activity by deriving from Elsa's `Activity` and registering it in
`AddOptimaFyWorkflows`; the HTTP helper is already configured with the base URLs.

## Timeline rules

`WorkflowTimeline` converts BRD working-day windows into the calendar delays Elsa can schedule:

| Rule | Working days | Calendar days |
|---|---|---|
| Applicant response window | 21 | 29 |
| Follow-up reminder | 5 | 7 |

Padding is intentionally conservative. `WorkflowTimelineTests` asserts that the padded value never
*exceeds* the working-day window, so a workflow delay can never extend past the BRD limit.

## Turning it on

```bash
export Workflows__Enabled=true
export Workflows__UseEntityFrameworkPersistence=true
export ConnectionStrings__WorkflowDb="Server=localhost,14334;Database=OptimaFY_Workflows;User Id=sa;Password=OptimaFY!2026;TrustServerCertificate=True;Encrypt=False"
dotnet run --project src/OptimaFY.CaseEngine
```

Two things must exist first:

1. **The Elsa schema.** `Database:EnsureCreated` bootstraps service schemas only; Elsa keeps its own
   tables and needs `dotnet ef` migrations (`Elsa.Persistence.EFCore`).
2. **A reachable engine.** With `ExposeApi=true`, Elsa also serves its management API on the host.

> **Target topology (ADR-001).** Elsa does not get its own database. With one shared `OptimaFY`
> database, `ConnectionStrings__WorkflowDb` points at the *same* database and Elsa keeps its tables in
> the `Elsa` schema — the example above still uses a separate database because that is what local
> development does today. See
> [§B4](12-Target-Architecture-and-Gap-Analysis#b4-database-organisation).

Until both are true, keep `Workflows:Enabled=false`: the no-op orchestrator keeps every case
transition working exactly as before.
