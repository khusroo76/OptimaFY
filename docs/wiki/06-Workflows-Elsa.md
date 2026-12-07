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
| `Schema` | `Elsa` | Schema inside the workflow database |
| `MigrationsHistoryTable` | `__ElsaMigrationsHistory` | EF's history table, in `Schema` |
| `RunMigrations` | `false` | Apply Elsa's migrations at startup. Needs the DDL identity, so it is a bootstrap step, not a host setting |
| `MigrationConnectionString` | empty | Connection string used only while `RunMigrations` is true; falls back to `MigrationConnectionStringName` |
| `MigrationConnectionStringName` | `WorkflowsMigrations` | Connection string key for the migration identity |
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

## Who owns a definition (and who may not touch it)

The client configuration module (5a) made the ownership rule explicit, and it is worth reading before
editing anything under the `Elsa` schema:

| Artifact | Owner | Rule |
|---|---|---|
| The **document** — the workflow JSON, its versions and its fingerprint | OptimumCore (`CoreWorkflowDefinitions` / `…Versions`) | authored and published through `/api/v1/core/workflow-definitions`; append-only |
| The **projection** — `Elsa.WorkflowDefinitions` rows in `OptimaWF_DB` | CaseEngine (5b, not built) | **rebuildable, never hand-edited** |
| What actually **runs** today | `AddWorkflowsFrom(assembly)` | the code-first lifecycle, unchanged |

Two consequences that a reviewer should hold onto:

1. **Nothing in this build materialises a client's JSON.** Publishing a version stores a document and a
   fingerprint; it does not create an Elsa definition. Running it is 5b, gated on the Elsa proof (R7).
2. **A fingerprint mismatch is a health-check failure, not a repair instruction.** If a projection ever
   disagrees with `GET /internal/workflow-manifest`, the projection is rebuilt from the document — it is
   never patched in place. That is what keeps "the document is authoritative" true.

The authoring side validates against a **pinned activity vocabulary** (`WorkflowDefinitionRules`), which
is a hand-maintained list of the activities this repository registers — `Sequence`, `Flowchart`, `If`,
`Switch`, `ForEach`, `While`, `Parallel`, `Fork`, `Join`, `Delay`, `WriteLine`,
`CallOptimaFyEndpointActivity`, `SendAttemptNotificationActivity`. Add an activity to that list only when
it is registered in `AddOptimaFyWorkflows`, or an authored document will reference something the host
cannot build.

OptimumCore deliberately does **not** reference Elsa, which is why the vocabulary is a string list rather
than reflection over activity types. See [OptimumCore](13-OptimumCore#client-master-and-configuration).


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

## Where the engine lives

OptimaWF runs **inside CaseEngine** and keeps its state in its own database, `OptimaWF_DB`:

| | Choice | Why |
|---|---|---|
| Host | `OptimaFY.CaseEngine` only | One process writes the engine's tables: no double-hosted scheduler, no two writers racing on a definition. Moving the registration to its own host later is a configuration change, not a redesign |
| Database | `OptimaWF_DB`, schema `Elsa`, history table `__ElsaMigrationsHistory` | Workflow history grows with every timer, bookmark and activity execution. Its own database gives it its own backup schedule and restore point instead of sharing case data's |
| Login | `optimafy_workflow` (`db_datareader` + `db_datawriter`) | The runtime identity cannot create or drop a table. `optimafy_workflow_deploy` (`db_ddladmin`) exists only for the migration step |
| Identity | OptimaFY JWT only | Elsa's own identity provider stays off — no second issuer, no second login, no second place for a role bug |
| Public surface | none, `ExposeApi=false` | The portal talks to a designer BFF on CaseEngine, not to `/elsa/api` |

Provisioning is two committed scripts —
[`deploy/sql/create_workflow_database.sql`](../../deploy/sql/create_workflow_database.sql) (the database,
`READ_COMMITTED_SNAPSHOT` on) and
[`deploy/sql/create_workflow_logins.sql`](../../deploy/sql/create_workflow_logins.sql) (the two logins,
with assertions that refuse `db_owner` and `sysadmin`). Elsa's tables are **not** created by either
script: they belong to Elsa's migrations from the pinned assemblies.

> **Supersedes the ADR's database note (amendment 2026-11-30).** ADR-001 §B4 framed Elsa as a schema
> inside the single shared `OptimaFY` database, with everything else in that database. Two things
> changed that, and both are recorded in
> [the ADR amendment](12-Target-Architecture-and-Gap-Analysis#b4-database-organisation):
>
> - **The engine gets its own database.** Its retention, backup cadence and restore point are unrelated
>   to case data, and this is the one schema in the platform the repository does not own.
> - **Clients are separated by tenant inside it, not by database** (see [Tenancy](#tenancy--one-engine-one-definition-per-client)).
>   The client → definition mapping is a business fact and lives in CaseEngine's database, where the rest
>   of the client's configuration lives.
>
> [§B4 of the target architecture](12-Target-Architecture-and-Gap-Analysis#b4-database-organisation)
> still draws the older picture — this page is the decision of record until that section is amended.

## Caching — a definition is read once, not once per case

Elsa 3.10.2 ships the caching decorators but **does not install them**: with a plain `AddElsa`,
`IWorkflowDefinitionStore` resolves to the persistence store, so every dispatch reads the definition
row and re-materialises the activity graph. `AddOptimaFyWorkflows` turns both features on
(`management.UseCache()` and `runtime.UseCache()`), and `WorkflowCachingTests` fails if an upgrade
stops doing so.

| Cached | What it removes from the execution path |
|---|---|
| Materialised definition, per definition id + version (`CachingWorkflowDefinitionStore`, `CachingWorkflowDefinitionService`) | A store read **and** activity-graph materialisation per dispatch |
| Trigger index (`CachingTriggerStore`) | A trigger query per dispatch |

The cache is `IMemoryCache`: in process, per host, evicted on publish
(`EvictWorkflowDefinitionServiceCache`, `InvalidateTriggersCache`) and lost on restart, when the next
dispatch re-reads from `OptimaWF_DB`. Nothing about a running case is cached — instances, bookmarks and
execution records are durable engine state and are written as they happen.

**The one thing that changes this decision is a second CaseEngine replica.** Eviction is local, so
another replica keeps serving the previous version until its own eviction or restart, and timers and
bookmarks are dispatched from each replica's own scheduler. That — not latency — is when a distributed
cache and a single dispatcher become necessary (R12 in the
[gap analysis](12-Target-Architecture-and-Gap-Analysis)).

## Tenancy — one engine, one definition per client

Definitions are **tenant-scoped inside the single engine database**. Elsa 3.10.2 keeps a tenant id on
the definition (`20261101100001_TenantScopedDefinitionIds`), so each client has its own copy of
`optimafy-case-lifecycle` in `OptimaWF_DB` and a tenant-scoped read cannot see another client's.

| Concern | Where it lives |
|---|---|
| Definition, versions, publish flag, materialised graph | `OptimaWF_DB`, `Elsa` schema, tenant = client id |
| Client → definition binding (definition id, version, effective from) | CaseEngine's database, `WorkflowBindings` |
| Instances, bookmarks, execution records | `OptimaWF_DB`, tenant-scoped, written only by this host |

**Why not a database per client.** Each client would need its own copy of the Elsa schema, its own
migration run on every engine upgrade, its own backup and restore point, and a routing layer to pick the
connection string — for state that is one row-set with a tenant column. **Why the definition cannot move
to a client database either.** Versioning, the publish flag, the materialised graph and the
instance → version binding are all Elsa's store; relocating them means reimplementing
`IWorkflowDefinitionStore` and losing those semantics.

Every path that reaches the engine runs inside a tenant scope — dispatch, timer and bookmark resume, and
the designer BFF — so a definition id is never resolved without its client. Publishing writes the
binding and warms that tenant's cache entry, so the first case after a publish does not pay for
materialisation.

> **Status.** The engine side exists today (tenant-scoped definitions, schema, logins, migrations), and
> the client side is persisted: `WorkflowBindings` in CaseEngine's database behind
> `IWorkflowBindingStore`, one row per client, replaced in place on publish. What remains of stage 4 in
> the [roadmap](10-Roadmap-and-Known-Gaps) is the publish flow that writes the binding and warms the
> cache, and the tenant scope around dispatch; until then CaseEngine dispatches under the default tenant.

## Turning it on

```bash
# 1. one-time: create the Elsa schema with the DDL identity
export Workflows__Enabled=true
export Workflows__RunMigrations=true
export ConnectionStrings__WorkflowsMigrations="Server=localhost,14334;Database=OptimaWF_DB;User Id=optimafy_workflow_deploy;Password=<secret>;TrustServerCertificate=True;Encrypt=False"
dotnet run --project src/OptimaFY.CaseEngine      # prints "No migrations were applied" on later runs

# 2. day to day: the runtime identity, no DDL, no migrations
export Workflows__RunMigrations=false
export ConnectionStrings__Workflows="Server=localhost,14334;Database=OptimaWF_DB;User Id=optimafy_workflow;Password=<secret>;TrustServerCertificate=True;Encrypt=False"
dotnet run --project src/OptimaFY.CaseEngine
```

Four things must exist first:

1. **The database and its logins** — `create_workflow_database.sql`, then `create_workflow_logins.sql`
   in [the documented order](../../deploy/sql/README.md). On a developer machine without `sqlcmd`,
   `./scripts/sqlcmd.sh -b -i deploy/sql/…` runs the same scripts from a container.
2. **The Elsa schema.** Elsa creates its own tables from its own migrations (step 1 above).
   `Database:EnsureCreated` bootstraps the six business schemas only and must never be pointed at
   `OptimaWF_DB`.
3. **A resolvable connection string.** With persistence requested and no `Workflows` connection string,
   the registration falls back to Elsa's in-memory store — definitions and instances survive until the
   process stops, which looks like success until the first restart. The host refuses that combination at
   startup instead.
4. **The identity each step needs.** `RunMigrations=true` with no `WorkflowsMigrations` string silently
   uses the runtime login, which cannot create a table; the startup log warns when that happens.

Until all four are true, keep `Workflows:Enabled=false`: the no-op orchestrator keeps every case
transition working exactly as before.
