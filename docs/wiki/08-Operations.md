# Operations

## Health probes

| Probe | Checks | Use |
|---|---|---|
| `GET /health/live` | Nothing (`Predicate = _ => false`) | Liveness: the process is up and the pipeline responds |
| `GET /health/ready` | Every registered check, including the service `DbContext` | Readiness: dependencies reachable |

Liveness deliberately runs **no** checks: a database outage must not restart a healthy process.
Readiness reports the database, so a failed `EnsureCreated` shows up here instead of crashing the
host at startup.

## Configuration reference

Every host reads these sections (only the ones it needs are meaningful):

| Section | Keys | Notes |
|---|---|---|
| `ConnectionStrings` | one entry per service (named after the host), `Workflows` when Elsa is on | SQL Server. The approved target is a single `OptimaFY` entry for every host (R1) — [§B4](12-Target-Architecture-and-Gap-Analysis#b4-database-organisation). `Workflows` is `OptimaWF_DB` (see [Workflows](06-Workflows-Elsa#where-the-engine-lives)) |
| `Database` | `EnsureCreated`, `Migrate` | Dev-only schema bootstrap; default `true`. OptimumCore sets `EnsureCreated=false` + `Migrate=true`, so its EF migrations apply at start-up |
| `Kafka` | `Enabled`, `BootstrapServers`, `ClientId`, `SchemaRegistryUrl` | `localhost:29092` locally |
| `Messaging` | `UseInMemory`, `TopicPrefix` | `UseInMemory=true` implies the in-process bus |
| `Outbox` | `Enabled`, `BatchSize`, `PollInterval`, `MaxAttempts` | See [Messaging](05-Messaging-and-Outbox) |
| `Jwt` | `Issuer`, `Audience`, `SigningKey`, `AccessTokenMinutes`, `RefreshTokenMinutes`, `Authority`, `RequireHttpsMetadata` | See [Security](07-Security-Model) |
| `InternalAuth` | `HeaderName`, `ApiKey` | Machine-to-machine credential |
| `WorkingDay` | `StartTime`, `EndTime`, `WorkingDays`, `Holidays` | Drives the SLA calendar |
| `Sla` | `SweepInterval` | CaseSlaEngine background sweep, default `00:05:00` |
| `Assignment` | `AutoAssign`, `DefaultAgentId` | Fallback owner when Identity has no candidate |
| `Identity` | `BaseUrl`, `InternalApiKey`, `Bootstrap:*` | Roster client and first administrator |
| `OptimumCore:Auth` | `AllowLegacyEmployeeCodeTokens`, `AllowApplicantExternalIdTokens`, `AllowDevOtpResponse`, `OtpExpirySeconds`, `OtpMaxAttempts`, `MaxFailedAttempts`, `LockoutDuration`, `MinPasswordLength` | Sign-in policy — see [Security](07-Security-Model#credentials-and-sign-in). `AllowDevOtpResponse` is `true` in the development file and must be `false` anywhere real |
| `Workflows` | `Enabled`, `ConnectionStringName`, `Endpoints:*` | See [Workflows](06-Workflows-Elsa#where-the-engine-lives) |
| `Insufficiency` | `SweepInterval`, `ResponseWindowWorkingDays`, band thresholds, `FollowUpChannels`, `EvidencePath`, `MaxEvidenceBytes`, `MaxEvidencePerAttempt`, `AllowedEvidenceTypes`, `EscalationRecipient`, `DefaultPageSize`, `MaxPageSize`, `MaxWorklistRows`, `DefaultAuditPageSize` | House default agreement, follow-up plan, evidence store, escalation and the worklist/audit paging caps (InsuffEngine) |

Override any value with an environment variable (`Kafka__Enabled=true`), which is how the container
images are configured.

## Schema creation

| Environment | Approach |
|---|---|
| Local | `Database:EnsureCreated=true` → `DatabaseInitializer<TContext>` creates the schema at startup |
| Deployed | `Database:EnsureCreated=false` + EF migrations applied before the host starts |

The deployed path, including the logins, the migration order and the accepted alternative for this
release, is [Deployment](11-Deployment).

> **Target change (R1).** `EnsureCreated` cannot serve the approved one-database topology: on a shared
> database it creates the first context's tables and silently does nothing for the rest, so the other
> hosts' readiness checks fail. Migrations stop being an improvement and become the prerequisite.
> Two further changes ship with them: a migrations history table per context
> (`__EFMigrationsHistory_<Service>`) and per-service names for `OutboxMessages`/`InboxMessages`
> (T21). Details in [§B4](12-Target-Architecture-and-Gap-Analysis#b4-database-organisation).

`EnsureCreated` runs once in `IHostedService.StartAsync`, logs a warning on failure and never blocks
startup. It is **not** a substitute for migrations: it cannot evolve an existing schema, and the two
approaches cannot be mixed in one database.

> **Warning — a local database is never updated.** Because `EnsureCreated` only ever *creates*, a
> database built by an earlier build keeps its old schema. The BRD §6 work added columns and a table
> (`ApplicantPhone`, `FollowUpChannelPlan`, `Recipient`, `TemplateKey`, `ProviderMessageId`,
> `CalledNumber`, `InsufficiencyFollowUpEvidence`), and the worklist/triage work added `ApplicantName`,
> `AssignedTo`, `AssignedAt`, `AssignedBy`, `Mark`, `MarkedAt`, `MarkedBy`, `MarkNote` and the
> `InsufficiencyAuditTrail` table — so drop `OptimaFY_InsuffEngine` once after pulling it.

```bash
docker exec -it optimafy-sql /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P 'OptimaFY!2026' \
  -Q 'DROP DATABASE IF EXISTS OptimaFY_InsuffEngine'
```

The host recreates it on the next start. Evidence files live outside the database under
`Insufficiency:EvidencePath` (`evidence/insufficiencies` by default, relative to the content root) and
are **not** deleted with it — remove the directory too when you want a clean slate.

Migrations are not committed yet. Per service context:

```bash
dotnet ef migrations add InitialCreate \
  --project src/OptimaFY.CaseEngine \
  --context CaseDbContext \
  --output-dir Persistence/Migrations
```

Do the same for `SpokeDbContext`, `InsuffDbContext`, `SlaDbContext`, `NotificationDbContext`,
`IntegrationDbContext`, `OptimumCoreDbContext` and the Elsa persistence context. The order does not matter —
no foreign key crosses a service boundary — but case first is the convention because it is the aggregate
everything else references by `CaseId`.

### Deployment-time SQL (`deploy/sql`)

Tables are the engines' own business; a few objects are not. `deploy/sql/` holds that remainder and is
applied **after** the tables exist (see its `README.md` for the order and the preconditions):

| File | Objects | Applied to |
|---|---|---|
| `ods_read_surface.sql` | `dbo.vw_CaseStatus`, `dbo.vw_CaseDocumentState`, `dbo.vw_CaseSlaState`, `dbo.vw_CaseInsufficiencyState` + four covering indexes | the shared `OptimaFY` database |
| `ods_read_login.sql` | the `optimafy_read` login/user, `SELECT` on those four views only | same database |

Both scripts are idempotent and both stop with an explanation rather than half-applying: the surface
refuses to run until the five source tables live in one database (R1), and the login script refuses to
run without `-v OdsReadPassword=…`. Today's per-service dev databases cannot host the views, so a local
run succeeds only after R1 lands. The read surface is [R8](12-Target-Architecture-and-Gap-Analysis#d-implementation-roadmap);
no reader is connected to it yet.

## Containers

`docker-compose.yml` runs **infrastructure only** (SQL Server, Kafka, Kafka UI); the hosts themselves
are started with `dotnet run` during development. Service images are not built yet — see
[Roadmap](10-Roadmap-and-Known-Gaps) — so `.dockerignore` is prepared but no `Dockerfile` exists.
A shared environment is deployed from published output and a process supervisor; the full runbook is in
[Deployment](11-Deployment).

| Service | Port |
|---|---|
| Gateway | 5080 |
| CaseEngine | 5081 |
| SpokeEngine | 5082 |
| InsuffEngine | 5083 |
| CaseSlaEngine | 5084 |
| NotificationEngine | 5085 |
| OptimumCore | 5087 |

## Logging and correlation

- `X-Correlation-Id` is accepted or generated by `CorrelationIdMiddleware` and echoed back; the
  outbox carries it into `EventEnvelope.CorrelationId`, so one id links HTTP request → event →
  consumer.
- `ApiExceptionMiddleware` converts unhandled exceptions into the standard failure envelope and logs
  them once.
- Expected failures are `Result` values, not exceptions, so the log stays signal-only.

## Troubleshooting

| Symptom | Likely cause |
|---|---|
| `/health/ready` unhealthy, host still up | SQL Server not reachable, or `EnsureCreated` failed — read the startup warning |
| A cross-service flow stops after one step | `Kafka:Enabled=false`: the in-process bus cannot reach the other service |
| `401` on an internal endpoint | The key is not `InternalAuth:ApiKey`, or the endpoint requires a user role |
| `403` with a valid token | The policy needs a different role, or the state machine refused the actor |
| A user cannot sign in and the answer is **`account_locked`** | Five consecutive wrong passwords; the message carries `LockedUntil`. Wait out `LockoutDuration` (15 min) or clear it: `UPDATE CoreCredentials SET FailedAttempts = 0, LockedUntil = NULL WHERE Identifier = 'EMP-1001'` |
| `401 invalid_credentials` for an account that certainly exists | The identifier must be the **employee code** for `Internal` (not the email, not the user id), and an unknown identifier answers exactly like a wrong password on purpose |
| A password reset is refused | `PUT /api/v1/core/users/{id}/password` answers **403** for a deactivated account (reactivate it first) and **400** when the new password misses `PasswordPolicy` (`MinPasswordLength`, floor 8). The bootstrap's `SeedPassword` only seeds a credential when none exists, so a restart never undoes a reset |
| `403 dev_otp_not_enabled` on a sign-in that sent `isDev: 1` | `OptimumCore:Auth:AllowDevOtpResponse` is `false` on that host, which is correct outside development. The flag is decided **before** any credential work, so the password was never even compared |
| A sign-in response has no `otp` field | Expected: it is omitted (not `null`) unless `isDev: 1` is sent **and** the host allows it |
| A code is refused as **`otp_already_used`** / **`otp_expired`** | Single use and 300 s are the contract (`OtpExpirySeconds`). Sign in again for a fresh challenge |
| `CoreOtpChallenges` grows without bound | It should not: issuing a code deletes that principal's earlier challenges and the endpoints are the only writers. Growth means the sign-in is failing before the prune commits — read the OptimumCore log |
| Notifications stay `Pending` | No transport attempted: `NotificationChannelRouter` found no sender for that channel |
| A message is `Failed` with `notification_template_missing` | No active template for that key/channel/locale — check `/api/notification-templates?includeInactive=true` and `Notifications:SeedTemplates` |
| Sends succeed but nothing leaves the machine | Every channel is served by `SimulatedNotificationSender` until SMTP/Graph/SMS credentials exist |
| Elsa host fails to start | `Workflows:Enabled=true` without a resolvable `Workflows` connection string (provision `OptimaWF_DB` first — [Workflows](06-Workflows-Elsa#where-the-engine-lives)) |
| `Login failed for user 'optimafy_workflow…'` (`18456`) while `sqlcmd` with the same credentials succeeds | The host is not talking to the server you provisioned: another SQL Server (a second Docker daemon, an SSH tunnel) holds the port. `lsof -nP -iTCP:14334 -sTCP:LISTEN` shows who |
| Elsa fails at startup with `Msg 262` (no `CREATE` permission) | `Workflows:RunMigrations=true` on a host configured with the runtime login. The schema is a release step: run it once with `optimafy_workflow_deploy`, then set `RunMigrations=false` |
| Elsa's tables are missing after an engine upgrade | The release ran the new assemblies without its migration step: re-run the one-off `Workflows__RunMigrations=true` pass with the deploy login — `Database:EnsureCreated` never creates these |
| Insufficiency clock not moving | The sweeper is the only thing that re-scores open clocks: check the `Insufficiency:SweepInterval` log line and `InsufficiencyOptions` binding, or call `POST /api/insufficiencies/sweep` |
| Remaining time looks wrong for a customer | `insuff.sla_profile_name` / `Clock.SlaProfile` on the insufficiency is the snapshot; edit `/api/insufficiency-sla-profiles/{customerId}` only affects insufficiencies raised afterwards |
| `Invalid column name 'CustomerId'` / `TemplateId`, or `Invalid object name 'WorkflowBindings'`, after an upgrade | `EnsureCreated` never alters an existing schema — it adds neither columns nor tables: re-create the service database (or add a migration) and start the host again |
