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

Apply order on a fresh server:

```bash
sqlcmd -S <server> -b -i deploy/sql/create_databases.sql
sqlcmd -S <server> -b -v IdentityPassword=… CasePassword=… SpokePassword=… \
       InsuffPassword=… SlaPassword=… NotificationPassword=… \
       -i deploy/sql/create_engine_logins.sql
# start the hosts once - each creates its own schema (Database:EnsureCreated=true)
```

Both engine scripts are idempotent: an existing database is never touched, an existing login keeps its
password, and the user plus role membership are re-asserted on every run. The engine logins are
`db_owner` **because** this release still creates its schema from the model — the moment migrations
replace `EnsureCreated` (R1), split them into a `db_ddladmin` deploy identity and a
`db_datareader`/`db_datawriter` runtime identity.

`scripts/release.sh` copies both files into every release artifact under `db/`, so a deployment never
has to fetch them from the repository.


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
