# `deploy/sql` — database artifacts

Deployment-time SQL that the application does **not** own. Tables are created by each
engine's EF Core `DbContext` (migrations where a project has them, `EnsureCreated`
otherwise); these scripts add only what a running system needs around that schema.

| File | What it is | Who runs it |
|---|---|---|
| `create_databases.sql` | The six engine databases (`OptimaFY_IdentityEngine`, `OptimaFY_CaseEngine`, `OptimaFY_SpokeEngine`, `OptimaFY_InsuffEngine`, `OptimaFY_CaseSlaEngine`, `OptimaFY_NotificationEngine`), created only if missing and never altered | the DDL login, once per server, before the hosts start |
| `create_engine_logins.sql` | One login per engine database (`optimafy_identity`, `optimafy_case`, `optimafy_spoke`, `optimafy_insuff`, `optimafy_sla`, `optimafy_notification`), each a `db_owner` of **its own** database only | the DDL login, after `create_databases.sql` |
| `ods_read_surface.sql` | The ODS read surface for [R8](../../docs/wiki/12-Target-Architecture-and-Gap-Analysis.md#d-implementation-roadmap): `dbo.vw_CaseStatus`, `dbo.vw_CaseDocumentState`, `dbo.vw_CaseSlaState`, `dbo.vw_CaseInsufficiencyState` plus four covering indexes | the DDL login, on the shared `OptimaFY` database — **needs R1, not applicable to the current build** |
| `ods_read_login.sql` | The `optimafy_read` login/user and `SELECT` on those four views — nothing else | the DDL login — **needs R1, not applicable to the current build** |
| `create_workflow_database.sql` | `OptimaWF_DB`, the workflow engine database (Elsa 3.10.2, hosted by CaseEngine), created only if missing, with `READ_COMMITTED_SNAPSHOT` on; the `Elsa` schema inside it belongs to Elsa's own migrations | the DDL login, once per server, before CaseEngine first runs with `Workflows:Enabled=true` |
| `create_workflow_logins.sql` | Two logins into `OptimaWF_DB`: `optimafy_workflow` (runtime — `db_datareader` + `db_datawriter`) and `optimafy_workflow_deploy` (migrations only — `db_ddladmin`), with assertions that refuse `db_owner`/`sysadmin` | the DDL login, after `create_workflow_database.sql` |

Apply order on a fresh server:

```bash
sqlcmd -S <server> -b -i deploy/sql/create_databases.sql
sqlcmd -S <server> -b -v IdentityPassword=… CasePassword=… SpokePassword=… \
       InsuffPassword=… SlaPassword=… NotificationPassword=… \
       -i deploy/sql/create_engine_logins.sql

# OptimaWF — before CaseEngine runs with Workflows__Enabled=true
sqlcmd -S <server> -b -i deploy/sql/create_workflow_database.sql
sqlcmd -S <server> -b -v WorkflowPassword=… WorkflowDeployPassword=… \
       -i deploy/sql/create_workflow_logins.sql

# start the hosts once - each creates its own schema (Database:EnsureCreated=true)
```

**Where `sqlcmd` does not exist** — a developer Mac, the Apple Silicon `azure-sql-edge` image, a build
agent without the tools — `scripts/sqlcmd.sh` takes exactly these arguments and supplies the client
(a local `sqlcmd` if there is one, otherwise the SQL Server 2022 image inside the compose network):

```bash
./scripts/sqlcmd.sh -b -i deploy/sql/create_workflow_database.sql
DOCKER_CONTEXT=colima ./scripts/sqlcmd.sh -Q "SELECT name FROM sys.databases"
```

The one step these scripts deliberately do **not** perform is creating Elsa's tables: they come from the
pinned engine assemblies, applied by a one-off `Workflows__RunMigrations=true` run of CaseEngine with
`ConnectionStrings__WorkflowsMigrations` (the `optimafy_workflow_deploy` login). See
[Deployment › provisioning](../../docs/wiki/11-Deployment.md) for the command.

All four provisioning scripts are idempotent: an existing database is never touched, an existing login
keeps its password, and the user plus role membership are re-asserted on every run. The six **engine**
logins are `db_owner` **because** this release still creates their schema from the model — the moment
migrations replace `EnsureCreated` (R1), split them into a `db_ddladmin` deploy identity and a
`db_datareader`/`db_datawriter` runtime identity. OptimaWF already has that split (next section).

`scripts/release.sh` copies all four files into every release artifact under `db/`, so a deployment never
has to fetch them from the repository.

## OptimaWF — the workflow engine database

`OptimaWF_DB` holds Elsa 3.10.2 state only: workflow definitions and their versions, instances,
bookmarks, execution records and the scheduler's own tables, all in the `Elsa` schema under a
`__ElsaMigrationsHistory` history table. It is not a business database — no engine reads it, and nothing
in it is the system of record for a case. Three things follow:

- **The schema is Elsa's, not ours.** This is the one schema in the platform the repository does not own,
  so `create_workflow_database.sql` creates the database and stops. `dotnet ef` against this database, or
  a `CREATE TABLE` in this folder, would fork Elsa's model from the assemblies in the release
  (`Elsa.Persistence.EFCore` ships the migrations that match the pinned Elsa version).
- **Two identities, and the runtime one has no DDL.** `optimafy_workflow` (`db_datareader` +
  `db_datawriter`) is what CaseEngine uses day to day; `optimafy_workflow_deploy` (`db_ddladmin`) exists
  only for the migration step and is never configured on a running host. The script asserts both and
  refuses to finish if the runtime login is a `db_owner`, if it kept `db_ddladmin`, or if either login is
  a `sysadmin`/`securityadmin`.
- **`READ_COMMITTED_SNAPSHOT` is on.** The designer's listings and the case-facing "what is this case
  doing" query then read a snapshot instead of blocking on the workflow writer. It is enabled at
  provisioning time, while the database is empty; if it has to be enabled later the script stops with the
  session count rather than killing sessions.

Passwords live in the secret store as `optimafy-workflow` and `optimafy-workflow-deploy`, and the host
resolves the first one through `ConnectionStrings__Workflows`. No `sa` and no `db_owner` credential is ever
configured for the engine. The topology decision (a dedicated database rather than a schema in the shared
`OptimaFY` database) is recorded in [Workflows (Elsa)](../../docs/wiki/06-Workflows-Elsa#where-the-engine-lives).


## Why a read surface at all

The ODS is the shared `OptimaFY` database (decision D2), not a separate host. Its only
readers are the reporting ETL (R9) and `OptimaQB` (`OptimaFY.QueryBroker`, R13/R14), and
the rule is that both read **views**. Integrated clients never read the ODS (`OptimaPI`
reads `OptimaCacheDB`, ADR-010) and `OptimaWH` holds no database login at all
(ADR-011). That is what keeps a client traffic spike out of case processing.

## Apply

```bash
# 1. views + indexes (idempotent)
sqlcmd -S <server> -d OptimaFY -b -i deploy/sql/ods_read_surface.sql

# 2. reader login + grants (idempotent; password from Key Vault, never from a file)
sqlcmd -S <server> -d OptimaFY -b \
       -v OdsReadPassword="$(az keyvault secret show --vault-name <vault> --name optimafy-read --query value -o tsv)" \
       -i deploy/sql/ods_read_login.sql
```

Preconditions:

1. **One database (R1).** All five source tables — `Cases`, `Insufficiencies`,
   `InsufficiencyAttempts`, `InsufficiencyFollowUpEvidence`, `SlaTimers` — must live in the
   same database. The script checks this and stops with an explanation instead of
   half-applying.
2. **Tables exist.** Every engine has started at least once against that database (or its
   migrations were applied).
3. **DDL login.** The caller may `CREATE VIEW`, `CREATE INDEX`, `CREATE LOGIN`/`USER` and
   `GRANT`.

Both files open with `:on error exit`, so `sqlcmd` stops at the first error and a failed run can never
leave a half-applied surface. They also require `sqlcmd` specifically (the directive and `$(OdsReadPassword)`
are `sqlcmd` syntax); running them from a query window with SQLCMD mode off will not work.

## Verify (the R8 acceptance test)

```sql
-- as optimafy_read, in OptimaFY
SELECT TOP (1) * FROM dbo.vw_CaseStatus;      -- succeeds
SELECT TOP (1) * FROM dbo.Cases;              -- Msg 229, permission denied
```

The second statement failing is the point: no base-table grant exists, and ownership
chaining (view and table share the `dbo` owner) resolves the table only *inside* the view.
The reader is in no role, so there is nothing to escalate with.

## Conventions

- **Numeric ids are authoritative.** `StageId`, `StatusId`, `BandId`, … are the byte values
  the engines persist; the matching `*Name` columns are a convenience projection of the same
  enums. The enums are documented as never renumbered — if one gains a member, add the `CASE`
  arm here in the same commit.
- **No PII.** The views expose no applicant name, email, phone or locale, and no
  `StoragePath`. The client-facing cache is built from these views and must stay free of
  personal data (Q14).
- **Watermarks.** Every view ends with `LastChangedAt`, so `OptimaQB`'s scheduled reconcile
  (Q12) can sweep "what changed since" instead of scanning base tables.
- **Elapsed SLA time is not computed in SQL.** It needs the working-day calendar
  (`IWorkingDayCalendar`), so the views expose the raw clock fields and the reader derives
  elapsed/remaining with the same arithmetic the engines use.
- **Views are not schema-bound**, so an engine may still evolve its own tables.

## Deliberately not here

- **Table DDL.** EF Core owns it. A `CREATE TABLE` in this folder would fork the schema.
- **The Elsa schema.** `OptimaWF_DB`'s tables are created by Elsa's own migrations from the pinned
  assemblies; a `CREATE TABLE` here would fork the model Elsa expects.
- **The Resource Governor classifier** (the rest of R8's protection layer). It is
  server-level configuration across workload groups and belongs in the deployment
  parameters, not in a database script.
- **Grants for the per-host logins** (`optimafy_case`, `optimafy_insuff`, …) and the
  `OptimaCacheDB` grants (`optimacache_writer`, `optimacache_reader`). Those arrive with
  R1/R13 as `deploy/sql/grants.sql`; this folder only covers the ODS reader that R8 needs.
- **The analytics star schema** (`OptimaFY_Analytics`, R9) and the client-serving
  `OptimaCacheDB` schema (R13).

## Local development

Today each engine points at its own database (`OptimaFY_CaseEngine`, `OptimaFY_InsuffEngine`,
…) and `EnsureCreated` recreates the schema when the database is dropped. The read surface
therefore **cannot** be applied locally until R1 lands or all engines are pointed at one
database — and when a database is dropped and recreated, both scripts must be applied again.
