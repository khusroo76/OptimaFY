# Deployment

> **Audience:** the deployment engineer who runs this backend in a shared environment (UAT, staging,
> production). Laptops are covered by [Getting started](02-Getting-Started); everything below assumes a
> real SQL Server and a real Kafka cluster, and no `dotnet run`.

## Deployment note — read this before you start

The note is deliberately blunt: it lists what is shippable **at this revision**, what is still a
development convenience, and which step fails if you skip it.

| Area | State at this revision | What it means for the deployment |
|---|---|---|
| Packaging | `.dockerignore` exists, **no `Dockerfile`** | Ship `dotnet publish` output and supervise the process (systemd/NSSM) or host it in IIS with `deploy/windows/*.ps1`. Container images are roadmap item 5, so do not plan a Kubernetes/Helm rollout for this release |
| Schema | Migrations are committed for **OptimumCore, CaseEngine and SpokeEngine** (design-time factories included); the other services still rely on `EnsureCreated` | Step 4 is a real decision, not a formality. Set `Database:Migrate=true` for the three migrated services **against a fresh database** (a database created by `EnsureCreated` has no migration history and cannot be baselined automatically), and either generate migrations or accept drop-and-recreate for the rest |
| Messaging | `Kafka:Enabled=false` and `Messaging:UseInMemory=true` in every `appsettings.json` | The in-process bus cannot cross a process boundary: every cross-service flow stops after one hop. Set both for a shared environment |
| Topics | `AllowAutoCreateTopics = false` in the consumer, `KAFKA_AUTO_CREATE_TOPICS_ENABLE=false` in compose | Nothing creates topics for you. The 9 topics and their 9 `.dlq` twins must exist before the first start |
| Secrets | Development keys are committed in `appsettings.json` | `Jwt:SigningKey` and `InternalAuth:ApiKey` must be replaced. `JwtOptions.Validate` refuses to start below 32 characters, and the dev key is public |
| Identity | `OptimumCore:Bootstrap` seeds `EMP-1001` as administrator while the roster is empty | Anyone who knows that employee code can mint an admin token. Step 10 closes it |
| Evidence | Uploads are written to `Insufficiency:EvidencePath` on local disk | Needs a persistent volume that survives a redeploy; shared storage before a second InsuffEngine replica |
| Background loops | `InsufficiencySweeper`, `SlaSweeper`, `OutboxDispatcher<TContext>` are plain `BackgroundService` loops with **no lease** | One replica per owning host (see [Scaling](#scaling-and-restart-rules)) |
| Outbox tuning | `Outbox:PollInterval` and `Outbox:Enabled` in `appsettings.json` are **not bound** — `OutboxOptions` exposes `BatchSize`, `PollIntervalMs`, `MaxAttempts` | Use `Outbox__PollIntervalMs` (default 500) if you need to tune it; the dispatcher always runs |
| Swagger | `UseOptimaFyPipeline` serves `/swagger` on every host and nothing disables it per environment | If the security policy forbids it, block `/swagger` and `/swagger/*` at the reverse proxy |
| Time zone | `WorkingDay:TimeZoneId` defaults to `Asia/Riyadh` and falls back to `Arab Standard Time` | The id must resolve on the host OS: install `tzdata` on Linux, or set an id the OS knows |

> **Scope of this guide.** Everything below is a manual procedure: it deploys one build to one set of
> hosts. The build pipeline (R2), the credential and identity-provider migration (R3), observability
> (R4) and cross-region DR (R11) are planned in
> [Target architecture and gap analysis](12-Target-Architecture-and-Gap-Analysis#d-implementation-roadmap).
> Until R2 lands, **this page is the deployment procedure** — keep the deployment record with the
> release ticket so the next deployment is reproducible.

### Deployment record

Fill this in as part of the change ticket and keep it with the release.

| Field | Value |
|---|---|
| Release commit (`git rev-parse --short HEAD`) | |
| Environment (UAT / Production) | |
| Hosts and ports deployed | |
| Schema approach (migrations / `EnsureCreated`) | |
| Secret versions (`Jwt:SigningKey`, `InternalAuth:ApiKey`) | |
| Deployed by / date | |
| Verified by / date | |

## What gets deployed

Eight processes, one database each except the gateway — that is what this release runs. The approved
target is one shared `OptimaFY` database, which doubles as the ODS; the consolidation is R1 in
[Target architecture and gap analysis](12-Target-Architecture-and-Gap-Analysis#d-implementation-roadmap).
Every step below is written against today's code and carries the target change where it applies.
Kafka client ids are the identity a broker operator sees in `kafka-consumer-groups`.

| Process | Project | Port | Database (`ConnectionStrings` name) | Kafka client id |
|---|---|---|---|---|
| OptimumCore | `src/OptimaFY.OptimumCore` | 5087 | `OptimaFY_OptimumCore` | `optima-fy-optimum-core` |
| CaseEngine | `src/OptimaFY.CaseEngine` | 5081 | `OptimaFY_CaseEngine` | `optima-fy-case-engine` |
| SpokeEngine | `src/OptimaFY.SpokeEngine` | 5082 | `OptimaFY_SpokeEngine` | `optima-fy-spoke-engine` |
| InsuffEngine | `src/OptimaFY.InsuffEngine` | 5083 | `OptimaFY_InsuffEngine` | `optima-fy-insuff-engine` |
| CaseSlaEngine | `src/OptimaFY.CaseSlaEngine` | 5084 | `OptimaFY_CaseSlaEngine` | `optima-fy-casesla-engine` |
| NotificationEngine | `src/OptimaFY.NotificationEngine` | 5085 | `OptimaFY_NotificationEngine` | `optima-fy-notification-engine` |
| Gateway | `src/OptimaFY.Gateway` | 5080 | — (stateless) | `optima-fy-gateway` |

Ports are not in `Program.cs` and there is no `launchSettings.json`: a host listens on Kestrel's default
unless you pass `--urls` or set `ASPNETCORE_URLS`. Always set it explicitly.

Every host exposes `GET /health/live`, `GET /health/ready` and `GET /swagger`. The gateway adds
`GET /gateway/routes` (anonymous) so a portal can discover which service owns a path.

## Prerequisites

| Item | Requirement | Why |
|---|---|---|
| Build agent | .NET SDK **10.0.404** (pinned by `global.json`, `rollForward: latestFeature`) | A newer feature band is fine, an older one is not |
| Target host | ASP.NET Core 10 runtime, or publish self-contained | Framework-dependent publish needs the shared runtime |
| SQL Server | 2022 (compatibility level 160), reachable over TCP, TLS certificate trusted by the host | EF Core 10 provider; `EnableRetryOnFailure(5, 10s)` is configured |
| Kafka | 3.x (client `Confluent.Kafka` 2.16), min. 3 brokers | Producer runs `acks=all` + `enable.idempotence=true` |
| Load balancer | TLS termination in front of the gateway | The hosts speak HTTP; transport rules are in [Security](07-Security-Model) |
| Storage | Persistent volume for the evidence root | Uploads are files, not rows |
| Calendar data | Public holidays per year, customer agreements | Drives every SLA deadline |
| OS | `tzdata` installed | `WorkingDay:TimeZoneId` must resolve |

### Prerequisites (Windows Server + IIS)

The UAT server is a Windows Server box running IIS. Everything below is checked by
`deploy/windows/Install-OptimaFY.ps1` before it writes a single file.

| Item | Requirement | Why / how to check |
|---|---|---|
| OS | Windows Server 2019 or 2022, x64, patched | IIS 10 + ASP.NET Core Module V2 |
| .NET runtime | **ASP.NET Core 10 Hosting Bundle (x64)**, not just the runtime | It registers `AspNetCoreModuleV2`; without it every site answers HTTP 500.19. Check: `Get-WebGlobalModule | Where-Object Name -eq 'AspNetCoreModuleV2'` |
| IIS role services | `Web-Server`, `Web-WebSockets`, `Web-Mgmt-Console`, `Web-Http-Logging`, `Web-Stat-Compression`, `Web-Filtering` | `Install-WindowsFeature -Name ... -IncludeManagementTools` |
| IIS features | Static content, default document, HTTP errors, request filtering | Installed with `Web-Server` |
| SQL client | `sqlcmd` (ODBC 18 or MSOLEDBSQL) | Only needed when the installer creates the databases/logins |
| SQL Server | 2022 (compatibility 160), TCP 1433, mixed-mode authentication | The engine logins are SQL logins (`optimafy_core`, …) |
| Ports | 5087, 5081–5085 open on the app server; 5080 (or 80/443) reachable by browsers | The gateway is the only port clients need |
| TLS | Certificate with private key imported into `LocalMachine\My` | Bind HTTPS on the **gateway** site only |
| App pool identity | `ApplicationPoolIdentity` (default) or a domain service account | Read on the site folder, **write** on `logs` and `evidence`, SQL login per engine |
| Disk | Evidence folder on a volume in the backup job | `Insufficiency:EvidencePath` (default `<site>\evidence\insufficiencies`) |
| PowerShell | 5.1 (built in) or 7.x, started **as Administrator** | `Set-ExecutionPolicy -Scope Process Bypass` for the session if scripts are blocked |
| Time zone | `WorkingDay:TimeZoneId` resolvable on Windows | `tzutil /g`; Windows ids (`Arab Standard Time`) resolve, IANA ones do not |
| Kafka (optional) | 3.x reachable from the server, 18 topics pre-created | Needed before `Kafka:Enabled=true`; the in-memory bus is single-process |

## Windows Server / IIS deployment (UAT)

The UAT server is Windows + IIS, so this is the path that is actually used. Two scripts own it:

| Script | Runs on | What it does |
|---|---|---|
| `deploy/windows/publish-optimafy.ps1` | Build machine (needs the .NET SDK) | `dotnet build` + `dotnet test`, publishes the seven hosts into `<OutputPath>\publish\<Host>`, writes `VERSION.txt` and `SHA256SUMS.txt` |
| `deploy/windows/Install-OptimaFY.ps1` | UAT server (needs Administrator) | Creates one IIS site + app pool per host, writes `appsettings.<Env>.json` and `web.config`, sets folder ACLs, optionally creates the databases/logins, health-checks every host |

The numbered steps after this section are the Linux/systemd equivalent; they stay in the wiki because
they document *what* a deployment must contain. Everything they do has a counterpart in the script.

### Shape: one site per host, one app pool per site

| Host | IIS site | App pool | Binding | Public |
|---|---|---|---|---|
| Gateway | `OptimaFY-Gateway` | `OptimaFY-Gateway` | `*:5080` (add HTTPS 443 + certificate) | **yes** |
| CaseEngine | `OptimaFY-CaseEngine` | `OptimaFY-CaseEngine` | `*:5081` | no |
| SpokeEngine | `OptimaFY-SpokeEngine` | `OptimaFY-SpokeEngine` | `*:5082` | no |
| InsuffEngine | `OptimaFY-InsuffEngine` | `OptimaFY-InsuffEngine` | `*:5083` | no |
| CaseSlaEngine | `OptimaFY-CaseSlaEngine` | `OptimaFY-CaseSlaEngine` | `*:5084` | no |
| NotificationEngine | `OptimaFY-NotificationEngine` | `OptimaFY-NotificationEngine` | `*:5085` | no |
| OptimumCore | `OptimaFY-OptimumCore` | `OptimaFY-OptimumCore` | `*:5087` | no |

One site per host, not sub-applications under one site, for two reasons: `ReverseProxy` destinations stay
`http://127.0.0.1:508x/` exactly as in development (no path prefix to strip, so the gateway config is
identical in every environment), and each host recycles on its own — an evidence upload flooding
InsuffEngine must not recycle the token issuer. All pools run **No Managed Code**, `AlwaysRunning`,
preload enabled, idle timeout `00:00:00`, periodic restart disabled: the hosts own background loops
(outbox, sweeps), so a recycled-by-idle pool silently stops them.

### Step W1 — Prepare the server

```powershell
# Elevated PowerShell on the UAT server.
Install-WindowsFeature -Name Web-Server, Web-WebSockets, Web-Mgmt-Console, Web-Http-Logging,
    Web-Stat-Compression, Web-Filtering -IncludeManagementTools

# ASP.NET Core 10 Hosting Bundle (download from dotnet.microsoft.com, "Hosting Bundle")
.\aspnetcore-runtime-10.0.*-win-x64.exe /install /quiet /norestart
iisreset /noforce

Get-WebGlobalModule | Where-Object Name -eq 'AspNetCoreModuleV2'   # must return a row
```

**Exit criterion:** `AspNetCoreModuleV2` is registered and `http://localhost` answers the IIS splash page.

### Step W2 — Build the artifact (on the build machine)

```powershell
.\deploy\windows\publish-optimafy.ps1 -OutputPath D:\artifacts\OptimaFY
```

Framework-dependent by default (`-r win-x64 --self-contained false`) because the Hosting Bundle is a
prerequisite; pass `-SelfContained` only if the server cannot have one. The script fails if the test
run fails, so an artifact that exists is an artifact that passed `592` tests.

**Exit criterion:** `D:\artifacts\OptimaFY\publish` holds seven host folders, plus `VERSION.txt` and
`SHA256SUMS.txt`. Copy the whole `OptimaFY` folder to the server (e.g. `D:\artifacts\OptimaFY`).

### Step W3 — Install

```powershell
# Elevated PowerShell on the UAT server, in the folder that holds the scripts.
Set-ExecutionPolicy -Scope Process Bypass

.\Install-OptimaFY.ps1 `
    -SourcePath D:\artifacts\OptimaFY\publish `
    -EnvironmentName UAT `
    -SqlServer sql01 `
    -SqlUser sa `
    -CreateDatabases `
    -OpenFirewall
```

The SQL password is prompted, never passed on the command line (it would land in PowerShell history and
in the process list). Useful variants:

| Need | Flag |
|---|---|
| Databases and logins already exist | omit `-CreateDatabases` |
| Run the pools as a domain account | `-AppPoolUser 'CONTOSO\svc_optimafy' -AppPoolPassword '…'` (account needs "Log on as a batch job" and SQL access) |
| Kafka instead of the in-memory bus | `-KafkaBootstrapServers 'kafka01:9092,kafka02:9092,kafka03:9092'` |
| Different root / site prefix | `-RootPath D:\sites\OptimaFY -SitePrefix OptimaFY-UAT` |
| Preview without changing anything | `-WhatIf` |
| Remove the sites and pools (files kept) | `-Remove` |
| Non-default runtime JSON | `-HostingBundlePath D:\install\aspnetcore-runtime-10.0.x-win-x64.exe` |

What it writes:

| Path | Content |
|---|---|
| `C:\inetpub\OptimaFY\<Host>\` | the published files for that host |
| `...\<Host>\appsettings.UAT.json` | connection string for that engine's SQL login, `Jwt`, `InternalAuth`, `Kafka`/`Messaging`, `Outbox`, `WorkingDay`, `OptimumCore` client, plus host specifics (`Insufficiency.EvidencePath`, `ReverseProxy` clusters, `OptimumCore.Bootstrap`) |
| `...\<Host>\web.config` | `processPath=".\OptimaFY.<Host>.exe"`, `hostingModel="inprocess"`, `ASPNETCORE_ENVIRONMENT=UAT` |
| `...\_config\secrets.json` | generated `JwtSigningKey`, `InternalApiKey` and the six engine SQL passwords, readable by Administrators and SYSTEM only |
| IIS | site + app pool per host, folder ACLs (pool can read the site, write `logs`, `App_Data`, `evidence`) |

Secrets are **generated once and reused**: re-running the installer keeps the same signing key, so
tokens issued before a redeploy stay valid. To rotate, delete the key from `secrets.json` (or pass
`-JwtSigningKey`) and re-run; every host is reconfigured in the same pass, which is why rotation is a
whole-environment operation, never a per-host one.

**Exit criterion:** the installer prints `ready` for all seven hosts. `live, not ready` means the host
started but SQL is unreachable — fix that before handing over; `DOWN` means read the diagnostics it
prints (stdout log, Event Viewer, `HTTPERR`).

### Step W4 — Verify through the gateway

```powershell
# 1. Every host answered /health/ready during the install; the gateway publishes its routing table:
Invoke-RestMethod http://localhost:5080/gateway/routes | ConvertTo-Json -Depth 3

# 2. A token, then a permission-gated read (the pair that proves auth works end to end):
$token = (Invoke-RestMethod -Method Post -Uri http://localhost:5080/api/v1/core/auth/login `
    -ContentType 'application/json' `
    -Body '{"userType":"Internal","identifier":"EMP-1001","password":"OptimaFY#2026"}').data.accessToken

Invoke-RestMethod 'http://localhost:5080/api/core/users?page=1&pageSize=25' `
    -Headers @{ Authorization = "Bearer $token" } | ConvertTo-Json -Depth 3

# 3. Swagger per host (block it at the proxy in production):
Start-Process http://localhost:5080/swagger
```

**Exit criterion:** `routes` lists 11 routes; the token has `role` and `permission` claims (decode it at
`https://jwt.ms` if in doubt); `/api/core/users` returns `items`, `page`, `pageSize`, `totalCount`,
`totalPages`. An applicant token on the same URL must answer **403** — that is the check that
authorization, not just authentication, is working.
### Step W5 — Re-deploy and roll back

A redeploy is the same command as W3: the installer stops each app pool, copies the new files over the
old ones, rewrites `appsettings.<Env>.json` and `web.config`, recycles and health-checks. It never
deletes `evidence` or `logs`.

```powershell
# Redeploy a new build
.\Install-OptimaFY.ps1 -SourcePath D:\artifacts\OptimaFY\publish -EnvironmentName UAT -SqlServer sql01

# Roll back: point the installer at the previous artifact folder (keep at least one)
.\Install-OptimaFY.ps1 -SourcePath D:\artifacts\OptimaFY-previous\publish -EnvironmentName UAT -SqlServer sql01
```

Because pool identity and secrets are reused, a rollback is code-only and takes a couple of minutes.
Take a site down politely by dropping `app_offline.htm` in its folder — `Stop-Website` answers a bare IIS
error page, whereas `app_offline.htm` answers 503 with maintenance text the portal can render.

**Exit criterion:** the W4 verification passes against the rolled-back build, and `VERSION.txt` in the
artifact folder matches the release ticket. Schema caveat: with `Database:EnsureCreated=true` there is
no down-migration, so a rollback across a schema change needs the database restored — see
[Rollback](#rollback).

### Step W6 — Harden before handing UAT to testers

| Item | Action |
|---|---|
| TLS | Add an HTTPS binding (443) to `OptimaFY-Gateway` with the UAT certificate (SNI), then redirect HTTP to HTTPS. The engines stay plain HTTP and are never exposed |
| Surface | Only the gateway port is opened in Windows Firewall (`-OpenFirewall`). Bind the engine ports to `127.0.0.1` or block them by rule so they are not reachable from the LAN |
| Swagger | `/swagger` is served by every host. Block it on the gateway (YARP filter or IIS request filtering) if the environment is reachable outside the delivery team |
| Upload limit | Evidence is capped at 10 MB by `Insufficiency:MaxEvidenceBytes`; IIS `maxAllowedContentLength` defaults to ~28.6 MB. Raise **both** or neither |
| stdout logging | `web.config` ships `stdoutLogEnabled="false"`. Turn it on only while diagnosing — the file is written synchronously and can stall a busy host |
| Logs | Keep `logs\stdout_*.log`, IIS logs (`%SystemDrive%\inetpub\logs\LogFiles`) and `%SystemRoot%\System32\LogFiles\HTTPERR` in the ops rotation |
| Secrets | `_config\secrets.json` is the environment's only copy of the signing key and the SQL passwords. Back it up into the secret store, not into the release folder |
| Identity | Replace the seeded `EMP-1001` administrator with real staff, then set `OptimumCore:Bootstrap:Enabled=false` in `OptimumCore\appsettings.UAT.json` and recycle that pool |

## Step-by-step deployment (Linux / systemd reference)

The Windows path above is what UAT runs. The steps below express the same deployment for a Linux host
under systemd and remain the normative list of what any deployment must contain — including the schema,
secret and messaging decisions the installer only automates.

Each step has an **exit criterion**. Do not start the next step until it is met; almost every failure
below shows up as a *later* step timing out rather than as the real cause.






### Step 1 — Pin and verify the release

```bash
git fetch --tags
git checkout <tag-or-sha>
git rev-parse --short HEAD                  # record this in the deployment record

dotnet build OptimaFY.slnx -c Release
dotnet test  tests/OptimaFY.Tests -c Release
```

**Exit criterion:** build has 0 errors / 0 warnings and the test run reports
`Passed: 592, Failed: 0`. If the count differs, the artifact is not the release the wiki documents —
stop and ask.

### Step 2 — Publish the artifacts

Publish per host; publishing the solution also emits the test project, which does not belong on the
server.

```bash
RELEASE=/srv/optimafy/releases/$(git rev-parse --short HEAD)

for host in OptimumCore CaseEngine SpokeEngine InsuffEngine CaseSlaEngine \
            NotificationEngine Gateway; do
  dotnet publish "src/OptimaFY.$host" -c Release -o "$RELEASE/$host"
done
```

Add `-r linux-x64 --self-contained true` when the target has no ASP.NET Core 10 runtime. Do **not**
copy `appsettings.json` values into the release folder as the environment configuration: ship the file
as built and override per environment in Step 7, so a rollback flips code and configuration together.

The scripted form — and what a release is actually cut with — is `scripts/release.sh`. It builds with
the release build number (`git rev-list --count HEAD`), runs the suite, publishes the same seven hosts,
copies `deploy/sql/` into the artifact and writes `VERSION.txt`, `RELEASE-NOTES.md` and
`SHA256SUMS.txt`. `Directory.Build.props` stamps that number into every assembly, so a DLL on a server
identifies its release exactly:

```bash
strings OptimaFY.Core.dll | grep -o '1\.0\.0+build\.[0-9]*'   # 1.0.0+build.46
```

`FileVersion` is `1.0.0.<build>` and `AssemblyVersion` stays `1.0.0.0`, so the build number never
affects binding. The release commit is tagged `v<version>-build<build>`; the number is reproducible
from the tag, which is what makes "which build is on this VM?" answerable from the DLL alone.

**Exit criterion:** eight folders under `$RELEASE`, each containing `OptimaFY.<Host>.dll` plus
`appsettings.json` — or one `<version>-build<build>` folder from `scripts/release.sh` whose
`publish/` holds the same seven hosts and whose `SHA256SUMS.txt` verifies.

### Step 3 — Provision SQL Server

One database per service, one **login per database**. No service reads another service's tables — that
is what this release runs, and it is the isolation the consolidation has to reproduce with grants.

> **Target change (R1).** The approved architecture is **one `OptimaFY` database** (shared schema,
> logical ownership) and that database **is the ODS**. The database count below collapses to one and the
> isolation moves from "separate databases" to "separate logins with grants": `optimafy_case`,
> `optimafy_spoke`, `optimafy_insuff`, `optimafy_sla`, `optimafy_notification`,
> `optimafy_core`, `optimafy_workflow` — each granted DML on its own tables only, no
> `db_datareader` for anyone, a separate DDL login for migrations, plus `optimafy_read` with `SELECT` on
> the ODS views for the reporting ETL and the new **`OptimaQB`** (`OptimaFY.QueryBroker`), which also
> holds `optimacache_writer` on the client-serving `OptimaCacheDB`. **There is no `OptimaPI` login on
> `OptimaFY` and no `OptimaWH` login anywhere:** clients read `OptimaCacheDB` only (ADR-010), and
> `OptimaWH` is reached exclusively by `OptimaQB`'s signed HTTP/HTTPS webhooks (ADR-011, R13/R14). The
> grant script and the owner table are in
> [Target architecture §B4](12-Target-Architecture-and-Gap-Analysis#b4-database-organisation). The ODS
> reader's DDL and login are already committed under `deploy/sql/` (`ods_read_surface.sql`,
> `ods_read_login.sql`, with `deploy/sql/README.md` for the apply order); they cannot be applied against
> today's per-service databases because the four source tables do not live in one database. Until R1
> ships, use the per-service procedure below — it is what the current code expects.

All three steps are committed and idempotent — free the operator from typing SQL:

```bash
sqlcmd -S <server> -b -i deploy/sql/create_databases.sql
sqlcmd -S <server> -b -v IdentityPassword=… CasePassword=… SpokePassword=… \
       InsuffPassword=… SlaPassword=… NotificationPassword=… \
       -i deploy/sql/create_engine_logins.sql

# OptimaWF (the workflow engine) - before CaseEngine runs with Workflows__Enabled=true
sqlcmd -S <server> -b -i deploy/sql/create_workflow_database.sql
sqlcmd -S <server> -b -v WorkflowPassword=… WorkflowDeployPassword=… \
       -i deploy/sql/create_workflow_logins.sql

# OptimaWF schema - Elsa's own migrations, one off, with the DDL login
Workflows__Enabled=true \
Workflows__RunMigrations=true \
ConnectionStrings__WorkflowsMigrations='Server=<server>;Database=OptimaWF_DB;User Id=optimafy_workflow_deploy;Password=…;Encrypt=True' \
  dotnet OptimaFY.CaseEngine.dll          # "No migrations were applied" on every later run
```

The migration run is the **only** time `optimafy_workflow_deploy` is configured: it is a property of the
release step, not of the host. Serving the first request with it — or with `RunMigrations=true` left on —
hands the running process `db_ddladmin` on the engine's database.

On a shell without `sqlcmd`, `scripts/sqlcmd.sh <same arguments>` runs the identical scripts from a
container (it uses a local install when there is one, and picks the compose network otherwise).

All four files ship inside every release artifact under `db/` (`scripts/release.sh` copies them), and
`deploy/sql/README.md` documents what each one refuses to do. By hand, for one engine, the equivalent is:

```sql
CREATE DATABASE OptimaFY_OptimumCore;   -- repeat for the other five
GO
CREATE LOGIN optimafy_core WITH PASSWORD = '<generated>';
GO
USE OptimaFY_OptimumCore;
CREATE USER optimafy_core FOR LOGIN optimafy_core;
ALTER ROLE db_owner ADD MEMBER optimafy_core;   -- EnsureCreated release: needs DDL
GO
```

Repeat for `OptimaFY_CaseEngine`, `OptimaFY_SpokeEngine`, `OptimaFY_InsuffEngine`,
`OptimaFY_CaseSlaEngine`, `OptimaFY_NotificationEngine`.

**OptimaWF is the exception** — two scripts, one database, and already the privilege split the six
business logins still owe:

| login | database | roles | used by |
|---|---|---|---|
| `optimafy_workflow` | `OptimaWF_DB` | `db_datareader`, `db_datawriter` | CaseEngine at run time — no DDL at all |
| `optimafy_workflow_deploy` | `OptimaWF_DB` | `db_ddladmin`, `db_datareader`, `db_datawriter` | the migration step only, never configured on a running host |

`OptimaWF_DB` is provisioned with `READ_COMMITTED_SNAPSHOT` on, whose schema (`Elsa`) is created by
Elsa's own migrations rather than by anything in this repository — see
[Workflows › Where the engine lives](06-Workflows-Elsa#where-the-engine-lives).

Notes that bite in practice:

- `db_owner` is only needed because this release may still use `EnsureCreated`. Once migrations exist,
  split it: a deploy identity in `db_ddladmin` and a runtime identity in `db_datareader` +
  `db_datawriter`.
- Connection strings must be complete: `Encrypt=True;TrustServerCertificate=False` in production
  (the committed strings use `Encrypt=False` for the local `sa` account).
- Collation: keep the server default; nothing in the model sets one.
- If SQL is behind a firewall, allow the app tier **and** the build agent (design-time commands in
  Step 4 run from the agent).

**Exit criterion:** `sqlcmd -S <server> -U optimafy_core -d OptimaFY_OptimumCore -Q "SELECT 1"`
succeeds for all six engine logins (the gateway holds no SQL login), and for the workflow pair
`SELECT 1` as `optimafy_workflow` on `OptimaWF_DB` succeeds while `CREATE TABLE dbo.should_fail(x int)`
as that login fails with Msg 262 — that failure is the point.

### Step 4 — Create the schema

This is the one step where the repository and a shared environment disagree, so choose explicitly and
write the choice into the deployment record.

> **OptimaWF is not in that loop.** `OptimaWF_DB` has no context of ours: Elsa ships its own migrations and
> creates the `Elsa` schema with its own history table (`__ElsaMigrationsHistory`). Provision the database
> in Step 3; Elsa's migration path creates the schema when persistence is turned on. Never point
> `EnsureCreated` at it and never add it to the `dotnet ef` loop below — that loop belongs to the six
> business contexts. See [Workflows › Where the engine lives](06-Workflows-Elsa#where-the-engine-lives).

**Option A — migrations (the intended path).** Generate once, commit, then apply on every deploy:

> **R1 addition.** With one shared database, each context needs its own history table
> (`__EFMigrationsHistory_CaseEngine`, …) and `ServiceDbContext` must name the outbox/inbox tables per
> service (T21 in [the gap analysis](12-Target-Architecture-and-Gap-Analysis#a4-technical-debt-register)).
> Without both, the second context to migrate collides on `OutboxMessages`/`InboxMessages`. Because no
> foreign key crosses a table group, the per-context scripts can then be applied in any order.

```bash
for ctx in "src/OptimaFY.CaseEngine CaseDbContext" "src/OptimaFY.SpokeEngine SpokeDbContext" \
           "src/OptimaFY.InsuffEngine InsuffDbContext" "src/OptimaFY.CaseSlaEngine SlaDbContext" \
           "src/OptimaFY.NotificationEngine NotificationDbContext" \
           "src/OptimaFY.OptimumCore OptimumCoreDbContext"; do
  set -- $ctx
  dotnet ef migrations add InitialCreate --project "$1" --context "$2" --output-dir Persistence/Migrations
done
```

Then apply in dependency order — case first, notifications last — from the build agent:

```bash
dotnet ef database update --project src/OptimaFY.CaseEngine       --context CaseDbContext
# … Spoke, Insuff, Sla, Integration, Identity, then Notification
```

and start every host with `Database__EnsureCreated=false`.

**Option B — `EnsureCreated` (what this revision ships).** Leave `Database__EnsureCreated=true`. The
first start of each host creates its own schema from the model; a failure is logged as a warning and
surfaces on `/health/ready` instead of crashing the process.

Consequences to accept in writing:

- There is **no upgrade path**. A schema change needs the database dropped (and the evidence directory
  with it) — the same trap documented in [Operations](08-Operations#schema-creation).
- Rollback means restoring a database backup, not a down-migration.
- `EnsureCreated` and migrations cannot coexist in one database: pick one per environment.

**Exit criterion:** for option A, `SELECT COUNT(*) FROM __EFMigrationsHistory` returns one row per
context. For option B, the count is confirmed only after the first start in Step 8.

### Step 5 — Provision Kafka

Nine topics plus nine dead-letter twins. Auto-creation is off on both sides, so a missing topic is a
producer error at runtime, not a convenience.

```bash
BROKER=kafka-1.prod:9093
for t in fy.case.events fy.spoke.events fy.spoke.commands fy.insuff.events fy.sla.events \
         fy.notification.commands fy.notification.events \
         fy.integration.events fy.identity.events; do
  kafka-topics.sh --bootstrap-server "$BROKER" --create --if-not-exists \
    --topic "$t" --partitions 6 --replication-factor 3 \
    --config min.insync.replicas=2 --config retention.ms=604800000
  kafka-topics.sh --bootstrap-server "$BROKER" --create --if-not-exists \
    --topic "$t.dlq" --partitions 6 --replication-factor 3 \
    --config min.insync.replicas=2 --config retention.ms=1209600000
done
```

- The producer is idempotent with `acks=all`, and messages are keyed by `caseId`, so ordering is
  guaranteed **per case**. Six partitions is a floor, not a target: partitions can grow, they cannot
  shrink.
- Seven days of retention matches the local compose (`KAFKA_LOG_RETENTION_HOURS: 168`). The outbox row
  is the durable queue; Kafka retention is a buffer for consumers, not the record.
- `Messaging:TopicPrefix` exists in configuration but `KafkaEventBus` never applies it. Do not use it
  to isolate environments — use a separate cluster.
- Consumer groups to expect in `kafka-consumer-groups.sh --list`: `fy-case`, `fy-spoke`, `fy-insuff`,
  `fy-insuff-notifications`, `fy-sla`, `fy-notification`, `fy-identity`.

**Exit criterion:** `kafka-topics.sh --describe --topic fy.case.events` shows RF 3 and
`min.insync.replicas=2`; the topic list contains all 18 names.

### Step 6 — Generate the secrets

```bash
openssl rand -base64 48     # Jwt:SigningKey            (must be >= 32 characters)
openssl rand -hex 32        # InternalAuth:ApiKey
openssl rand -base64 36     # optimafy-workflow         (OptimaWF runtime login, >= 16 characters)
openssl rand -base64 36     # optimafy-workflow-deploy  (OptimaWF migration login, must differ)
```

Rules, all enforced by code or by consequence:

- The **same** `Jwt:SigningKey`, `Jwt:Issuer` and `Jwt:Audience` on all seven processes. Every host
  validates tokens locally with the symmetric key; one different value means `401` on that host only,
  which is easy to misread as a routing problem.
- One `InternalAuth:ApiKey` shared by all hosts, and the same value again in `Identity:InternalApiKey`
  and `Workflows:Endpoints:InternalApiKey`.
- `JwtOptions.Validate` runs with `.ValidateOnStart()`: a key shorter than 32 characters aborts startup
  with `Jwt configuration is invalid`. That is intended behaviour, not something to work around.
- Store the values in the secret store and inject them as environment variables. Never bake them into
  the release folder — Step 2 writes that folder to disk in plain form.
- Rotating `Jwt:SigningKey` invalidates every live token immediately (tokens last `Jwt:AccessTokenMinutes`,
  default 60). Rotate in a window, not mid-demo.
- The two `OptimaWF` passwords are **different from each other** and from every engine password:
  `optimafy_workflow` is the runtime identity and cannot create a table, `optimafy_workflow_deploy` is
  used for the migration step only. `create_workflow_logins.sql` refuses to run when they match, when
  either is shorter than 16 characters, or when the runtime login has ended up in `db_owner`/`db_ddladmin`.

### Step 7 — Configure the environment

Precedence is the standard .NET one: `appsettings.json` → `appsettings.{Environment}.json` → environment
variables → command line. Two shapes, both supported:

```bash
# A. one JSON overlay per host, mounted read-only
/etc/optimafy/InsuffEngine/appsettings.Production.json

# B. environment variables in the unit file / container definition
Kafka__Enabled=true
Kafka__BootstrapServers=kafka-1.prod:9093,kafka-2.prod:9093,kafka-3.prod:9093
```

Production overlay for the InsuffEngine (the most configuration-heavy host):

```json
{
  "ConnectionStrings": {
    "InsuffEngine": "Server=sql.prod;Database=OptimaFY_InsuffEngine;User Id=optimafy_insuff;Password=__secret__;Encrypt=True;TrustServerCertificate=False"
  },
  "Database": { "EnsureCreated": false },
  "Kafka": { "Enabled": true, "BootstrapServers": "kafka-1.prod:9093,kafka-2.prod:9093,kafka-3.prod:9093" },
  "Messaging": { "UseInMemory": false },
  "Outbox": { "PollIntervalMs": 500 },
  "Jwt": { "Issuer": "optima-fy-identity", "Audience": "optima-fy", "SigningKey": "__secret__", "AccessTokenMinutes": 60, "RefreshTokenMinutes": 480 },
  "InternalAuth": { "ApiKey": "__secret__" },
  "Identity": { "BaseUrl": "http://10.0.4.17:5087", "InternalApiKey": "__secret__" },
  "Insufficiency": {
    "SweepInterval": "00:00:30",
    "EvidencePath": "/var/lib/optimafy/evidence",
    "EscalationRecipient": "imt-desk@customer.example"
  },
  "WorkingDay": { "TimeZoneId": "Asia/Riyadh", "Holidays": ["2026-02-22", "2026-09-23"] }
}
```

The gateway needs only `ReverseProxy`, `Jwt` and (optionally) `Kafka`. Its cluster addresses are the
setting people forget, because they default to `localhost`:

```json
{
  "ReverseProxy": {
    "Clusters": {
      "case-engine":         { "Destinations": { "primary": { "Address": "http://10.0.4.11:5081/" } } },
      "spoke-engine":        { "Destinations": { "primary": { "Address": "http://10.0.4.12:5082/" } } },
      "insuff-engine":       { "Destinations": { "primary": { "Address": "http://10.0.4.13:5083/" } } },
      "sla-engine":          { "Destinations": { "primary": { "Address": "http://10.0.4.14:5084/" } } },
      "notification-engine": { "Destinations": { "primary": { "Address": "http://10.0.4.15:5085/" } } },
      "optimum-core":        { "Destinations": { "primary": { "Address": "http://10.0.4.17:5087/" } } }
    }
  }
}
```

Cluster ids contain hyphens (`case-engine`), which `bash` rejects in `export`, so use the JSON overlay
above or set them through `env 'ReverseProxy__Clusters__case-engine__Destinations__primary__Address=…'`.
Every destination address must end with `/`: YARP treats it as the base path.

**Settings that must change from the committed default** — anything not listed here can inherit:

| Setting | Committed default | Set it to |
|---|---|---|
| `ConnectionStrings__<Service>` | `localhost,14334` / `sa` | A per-service login on the real server, `Encrypt=True`. Collapses to one `ConnectionStrings__OptimaFY` when R1 consolidates the databases |
| `Database__EnsureCreated` | `true` | `false` once migrations are applied |
| `Kafka__Enabled` | `false` | `true` |
| `Kafka__BootstrapServers` | `localhost:29092` | The broker list (never the localhost listener) |
| `Messaging__UseInMemory` | `true` | `false` (either flag alone forces the in-process bus) |
| `Jwt__SigningKey` | `optimafy-development-signing-key-…` | Step 6 value, identical everywhere |
| `InternalAuth__ApiKey` | `optimafy-development-internal-key` | Step 6 value |
| `OptimumCore__BaseUrl` | `http://localhost:5087` | OptimumCore's address |
| `CaseEngine__BaseUrl` | `http://localhost:5081` | CaseEngine's address — OptimumCore calls it for the retire / orphan / deactivation guards, and fails closed if it cannot be reached |
| `OptimumCore__Bootstrap__Enabled` | `true` | `false` after Step 10 |
| `OptimumCore__Bootstrap__SeedPassword` | `OptimaFY#2026` | Empty, or a secret from the vault — the seeded administrator's sign-in password |
| `OptimumCore__Auth__AllowLegacyEmployeeCodeTokens` | `false` | `false`; `true` only for a demo whose clients have not moved to `/api/v1/core/auth/login` |
| `OptimumCore__Auth__AllowDevOtpResponse` | `true` in the committed development file, `false` in `AuthOptions` | **`false`.** Only a throwaway demo sets `true`: it lets a caller read a one-time code out of the sign-in response |
| `OptimumCore__Auth__OtpExpirySeconds` / `OtpMaxAttempts` | `300` / `5` | The demo defaults; a delivered code (once a channel exists) usually wants 300 s or less |
| `OptimumCore__Auth__AllowApplicantExternalIdTokens` | `true` | `true` while IMS mints applicant tokens |
| `Insufficiency__EvidencePath` | `evidence/insufficiencies` (relative) | Absolute path on the persistent volume |
| `WorkingDay__Holidays` | `[]` | The year's public holidays |
| `ReverseProxy__Clusters__*__Destinations__primary__Address` (gateway) | `http://localhost:508X/` | Each host's real address |
| `ConnectionStrings__Workflows` | `localhost,14334` / `optimafy_workflow` (dev) | `optimafy_workflow` on the real server, `Encrypt=True` — never `sa`, never `optimafy_workflow_deploy` |
| `ConnectionStrings__WorkflowsMigrations` | `localhost,14334` / `optimafy_workflow_deploy` (dev) | The DDL login, and **only** for the one-off migration run below — it is not part of the service's environment file |
| `Workflows__RunMigrations` | `true` (dev `appsettings.json`) | `false`. Elsa's schema is applied as its own release step: the running host connects with a login that cannot create a table, so a `true` here fails at startup with `Msg 262` rather than doing anything useful |
| `Workflows__Enabled` | `false` | `true` only once `ConnectionStrings__Workflows` resolves and the `Elsa` schema exists ([Workflows](06-Workflows-Elsa#where-the-engine-lives)) |
| `Sla__SweepInterval` / `Insufficiency__SweepInterval` | `00:05:00` / `00:00:30` | Your operational cadence |

**Exit criterion:** `env | grep -E '^(Jwt|Kafka|InternalAuth)__'` on the target shows the new values,
and no `optimafy-development-*` string survives in `/etc/optimafy`.

### Step 8 — Start the hosts, in order, behind health gates

Start **Identity first** and the **gateway last**. Consumers may start in any order because the
outbox/inbox pair tolerates a late consumer, but OptimumCore must be reachable before any host that
assigns work (CaseEngine and InsuffEngine call it synchronously), and the gateway must not take traffic
until every host it routes to is ready. OptimumCore also calls **CaseEngine** — for the retire, KAM-orphan
and client-deactivation guards — but only per request: with CaseEngine down, client master reads and edits
keep working while those three operations answer `503 dependency_unavailable` and change nothing.

| Order | Host | Port | Gate |
|---|---|---|---|
| 1 | OptimumCore | 5087 | `/health/ready` Healthy (roster + bootstrap done) |
| 2 | CaseEngine | 5081 | Healthy |
| 3 | SpokeEngine | 5082 | Healthy |
| 4 | InsuffEngine | 5083 | Healthy (evidence volume writable) |
| 5 | CaseSlaEngine | 5084 | Healthy |
| 6 | NotificationEngine | 5085 | Healthy (templates seeded) |
| 7 | Gateway | 5080 | Healthy, `/gateway/routes` lists 11 routes |

A systemd unit per host (repeat with the right name, port and environment file):

```ini
# /etc/systemd/system/optimafy-insuffengine.service
[Unit]
Description=OptimaFY InsuffEngine
After=network-online.target
Wants=network-online.target

[Service]
User=optimafy
WorkingDirectory=/srv/optimafy/current/InsuffEngine
Environment=ASPNETCORE_ENVIRONMENT=Production
Environment=ASPNETCORE_URLS=http://127.0.0.1:5083
EnvironmentFile=/etc/optimafy/InsuffEngine.env
ExecStart=/usr/bin/dotnet /srv/optimafy/current/InsuffEngine/OptimaFY.InsuffEngine.dll
Restart=always
RestartSec=5
ReadWritePaths=/var/lib/optimafy/evidence

[Install]
WantedBy=multi-user.target
```

`WorkingDirectory` matters twice: it is the **content root**, so `appsettings.Production.json` is read
from there and a relative `Insufficiency:EvidencePath` resolves against it. Bind to `127.0.0.1` (or the
private interface) and let the reverse proxy be the only public listener — the hosts speak plain HTTP.

Then wait for readiness before starting the next host:

```bash
until curl -fsS http://127.0.0.1:5083/health/ready | grep -q '"status":"Healthy"'; do sleep 2; done
```

On Windows, run the same DLLs under a supervisor (NSSM), or add
`Microsoft.Extensions.Hosting.WindowsServices` and `builder.Host.UseWindowsService()`; this release has
no Windows-service integration.

**Exit criterion:** all seven `/health/ready` endpoints report `Healthy`, and `journalctl -u 'optimafy-*'`
shows no `schema could not be created`, no `in-memory bus` warning and no
`connection string is not configured`.

### Step 9 — Verify the deployment through the gateway

```bash
GW=https://optimafy.example.com
KEY="<InternalAuth:ApiKey>"

# a) routing table
curl -fsS "$GW/gateway/routes"

# b) tokens through the gateway, then a read that needs the policy
curl -fsS -X POST "$GW/api/auth/applicant-token" -H 'Content-Type: application/json' \
  -d '{"externalId":"APP-1001","email":"verify@example.com","fullName":"Deployment Check"}'

AGENT=$(curl -fsS -X POST "$GW/api/v1/core/auth/login" -H 'Content-Type: application/json' \
  -d '{"userType":"Internal","identifier":"EMP-1001","password":"OptimaFY#2026"}' \
  | python3 -c 'import json,sys;print(json.load(sys.stdin)["data"]["accessToken"])')

curl -fsS -o /dev/null -w '%{http_code}\n' "$GW/api/insufficiencies/?page=1&pageSize=5" \
  -H "Authorization: Bearer $AGENT"                       # expect 200

# c) raise one item with the internal key (the machine path)
INS=$(curl -fsS -X POST "$GW/api/insufficiencies/" \
  -H "X-Internal-Api-Key: $KEY" -H 'Content-Type: application/json' \
  -d '{"caseId":"11111111-1111-1111-1111-111111111111","referenceNumber":"FY-DEPLOY-0001",
       "type":"MissingDocuments","reason":"Deployment verification",
       "applicantEmail":"verify@example.com","applicantName":"Deployment Check"}' \
  | python3 -c 'import json,sys;print(json.load(sys.stdin)["value"]["id"])')

# d) triage plus the append-only trail
curl -fsS -X POST "$GW/api/insufficiencies/$INS/assign" -H "Authorization: Bearer $AGENT" \
  -H 'Content-Type: application/json' -d '{"agentId":"agent.verify","note":"deployment check"}'
curl -fsS -X POST "$GW/api/insufficiencies/$INS/mark" -H "Authorization: Bearer $AGENT" \
  -H 'Content-Type: application/json' -d '{"mark":"Acknowledged","note":"deployment check"}'
curl -fsS "$GW/api/insufficiencies/$INS/detail?auditPageSize=20" -H "Authorization: Bearer $AGENT"
curl -fsS "$GW/api/insufficiencies/$INS/audit?all=true" -H "Authorization: Bearer $AGENT"
```

What a healthy run proves, line by line: the gateway resolves the cluster (a); OptimumCore mints
tokens the other hosts accept (b); InsuffEngine accepts the machine credential **and** a staff token on
the same host (c); the audit trail is written and readable (d) — the trail answers
`{ entries, totalCount, truncated, hasMore, … }`, oldest line first. If (b) returns `401` although the
token endpoint answered, `Jwt:SigningKey` differs between OptimumCore and that host.

Clean up the verification item so it never reaches the operator worklist:

```bash
curl -fsS -X POST "$GW/api/insufficiencies/$INS/resolve" -H "Authorization: Bearer $AGENT"
```

**Exit criterion:** the 200s above, and every `fy-*` consumer group `stable` in
`kafka-consumer-groups.sh --describe --all-groups`.

### Step 10 — Hand over the first administrator

`OptimumCore:Bootstrap` seeds an administrator only while the roster is empty, so this happens once, and
deliberately.

```bash
ADMIN=$(curl -fsS -X POST "$GW/api/v1/core/auth/login" -H 'Content-Type: application/json' \
  -d '{"userType":"Internal","identifier":"EMP-1001","password":"OptimaFY#2026"}' \
  | python3 -c 'import json,sys;print(json.load(sys.stdin)["data"]["accessToken"])')

# registration itself requires the administrator role
for code in EMP-2001 EMP-2002; do
  curl -fsS -X POST "$GW/api/agents/" -H "Authorization: Bearer $ADMIN" \
    -H 'Content-Type: application/json' \
    -d "{\"employeeCode\":\"$code\",\"email\":\"$code@customer.example\",\"fullName\":\"Administrator $code\",\"branch\":\"HQ\",\"roles\":[\"admin\"]}"
done
```

Each new administrator also needs a password, or they cannot sign in at all:

```bash
ID=$(curl -fsS "$GW/api/core/users?search=EMP-2001" -H "Authorization: Bearer $ADMIN" \
  | python3 -c 'import json,sys;print(json.load(sys.stdin)["items"][0]["id"])')

curl -fsS -X PUT "$GW/api/core/users/$ID/password" -H "Authorization: Bearer $ADMIN" \
  -H 'Content-Type: application/json' -d '{"newPassword":"<hand-over-secret>"}'
```

Then, in this order:

1. Confirm each new administrator can sign in (`POST /api/v1/core/auth/login` with their own password).
2. Deactivate the seeded account: `GET /api/agents/?role=admin&includeInactive=true` for its id, then
   `POST /api/agents/{agentId}/deactivate`.
3. Remove `OptimumCore__Bootstrap__SeedPassword` from the environment and set
   `OptimumCore__Bootstrap__Enabled=false`, then restart OptimumCore.

Deactivating the seeded agent is what closes the hole; clearing the seed password and disabling the section
stop a re-seed on an empty roster. Do all three: the password is the one credential whose value is printed in
this wiki.

**Exit criterion:** a token for `EMP-2001` carries `"role": ["admin"]`; `EMP-1001` (or any deactivated
agent) gets `403 forbidden: Agent '…' is deactivated.` from the token endpoint; and OptimumCore
restarts with bootstrap disabled without re-creating the agent.

### Step 11 — Record the deployment

Fill in the deployment record at the top of this page, attach the Step 9 output, and note the secret
versions. Everything a rollback needs is in that table.

## Scaling and restart rules

| Host | Replicas | Why |
|---|---|---|
| Gateway | 1..n | Stateless YARP proxy; the only host that scales freely |
| OptimumCore | 1 | `AccessBootstrap` runs on start; two replicas can race on the empty-roster seed |
| CaseEngine | 1 | `OutboxDispatcher<CaseDbContext>`; two loops drain the same outbox and raise rowversion conflicts |
| InsuffEngine | 1 | `InsufficiencySweeper` publishes `insuff.attempt-due`; two sweepers double the reminders. Also owns the evidence volume |
| CaseSlaEngine | 1 | `SlaSweeper` has no lease: two replicas emit duplicate `sla.breached` events |
| NotificationEngine | 1 | `NotificationTemplateSeeder` plus the dispatch loop |
| SpokeEngine | 1 | Consumer loops over the same partitions |

The pattern is the same everywhere: **the HTTP endpoints are replica-safe, the background loops are
not.** Read-side scale-out belongs in front of the gateway, or waits for a lease (see the
[roadmap](10-Roadmap-and-Known-Gaps)).

Restarts are safe by design: a domain change, its inbox row and its outbox rows commit together, the
outbox is at-least-once and the inbox de-duplicates. A crash between publish and commit resends the
message — which is why a duplicate `insuff.raised` never creates a second item.

Order for a clean restart: gateway down first, then hosts in **reverse** start order; bring the hosts
back up in the Step 8 order and let the gateway return last.

## Backup, retention and the evidence volume

| Asset | Back up | Retention | Restore test |
|---|---|---|---|
| SQL databases — seven today, one `OptimaFY` after R1 | Daily full + 15-minute log; one restore point once consolidated, plus a **baseline** of the two rebuildable stores: `OptimaFY_Analytics` and the client-serving `OptimaCacheDB` | Per customer agreement | Restore monthly into a scratch instance; rebuild `OptimaCacheDB` from the Kafka log once per release, then replay any delivery still open in `WebhookDeliveries` |
| Evidence directory (`Insufficiency:EvidencePath`) | File-level, incremental | Same as the database — a row without its file is a broken link | Restore one file and open it through the API |
| Secret store | Versioned by the provider | Keep at least the previous version | — |
| Kafka | RF 3, `min.insync.replicas=2` | 7 days (`retention.ms=604800000`) | Not a backup: the outbox is the source of truth |

The evidence directory is **not** recreated from the database and is **not** deleted with it. A database
restore that ignores the files produces items with metadata and no attachments.

DLQ topics (`<topic>.dlq`) are a work queue, not an archive: alert on a non-zero offset and replay them
with a scripted tool once the cause is fixed.

## Rollback

Keep the previous release folder and point the unit files at a `current` symlink, so a rollback is a
symlink flip plus a restart. On IIS the equivalent is Step W5: keep the previous artifact folder and run
the installer against it — it rewrites the files and recycles the pools.

1. Stop the gateway (or route the load balancer to a maintenance page).
2. Stop the hosts in reverse order.
3. Repoint `current` to the previous release; restore that release's configuration overlay or env file.
4. Start in the Step 8 order and re-run Step 9 (`a` and `b` are enough).
5. Bring the gateway back last.

What rollback does **not** cover — say it in the change ticket, not during an incident:

- **Schema.** With `EnsureCreated` there is no down-migration: a rollback across a schema change needs
  the database restored from a backup taken before the deploy. Once migrations exist, generate and test
  the `Down` path.
- **Event contracts.** Event type names are stable, so a one-release rollback is safe as long as the
  release did not introduce a consumer for a brand-new event type. Never rename an event; add a
  versioned name instead.
- **Secrets.** Rolling `Jwt:SigningKey` forward and then rolling code back leaves hosts holding tokens
  signed with the old key. Keep the previous key version until the rollback window closes.
- **Data written by the newer release.** Audit rows and triage fields written by the new build are
  ignored by the older build; nothing is lost, but the older worklist may not show the owner.

## Troubleshooting

The symptom→cause table in [Operations](08-Operations) applies unchanged. The entries
that are specific to a first deployment:

| Symptom | Cause | Fix |
|---|---|---|
| Host exits at startup: `Jwt configuration is invalid` | `Jwt:SigningKey` shorter than 32 characters or missing on that host | Use the Step 6 value on all seven hosts |
| `401` from one host only | Different `Jwt:SigningKey`/`Issuer`/`Audience`, or an `InternalAuth:ApiKey` mismatch on an internal call | Compare the env files key by key |
| Everything returns `502` through the gateway | `ReverseProxy:Clusters:*:Destinations:*:Address` still `localhost` | Step 7 overlay |
| Events published, nothing consumes them | `Kafka:Enabled=false` or `Messaging:UseInMemory=true` on the consumer side | Both flags on every host |
| `Unknown topic or partition` in the producer log | Topics not pre-created | Step 5 |
| `/health/ready` unhealthy, host up | SQL unreachable, or `EnsureCreated` failed | Read the startup warning; the failure is never fatal |
| `Invalid column name …` after a deploy | `EnsureCreated` cannot evolve a schema | Drop and recreate (option B) or add migrations (option A) |
| Worklist returns 200 with `truncated: true` | `Insufficiency:MaxWorklistRows` (1000) evaluation cap hit; totals describe the evaluated slice | Narrow the filters, or raise the cap consciously |
| `409 conflict` on assign/mark | Concurrent write (rowversion) or "nothing to clear" | Re-read and retry once; it is a legitimate retriable outcome |
| Evidence upload rejected with `422` (`document_too_large`, `document_type_not_allowed`) | `Insufficiency:MaxEvidenceBytes` (10 MB) or `AllowedEvidenceTypes` | Change the option, not only the proxy limit |
| Reminders never send | `SimulatedNotificationSender` is the only sender in this release | Expected until SMTP/Graph/SMS adapters exist |
| `500.19` or `500.31` on the first request (IIS) | `AspNetCoreModuleV2` is not registered, or the pool is not "No Managed Code" | Install the Hosting Bundle, `iisreset`, set the pool's .NET CLR version to *No Managed Code* |
| `500.30` (in-process start failure) | The host failed to start: bad `appsettings.<Env>.json`, SQL unreachable at boot, or a missing runtime | Event Viewer → Application, or set `stdoutLogEnabled="true"` and read `logs\stdout_*.log` |
| `502` from the gateway for one host only | That host's app pool is stopped or its site is down | `Get-WebAppPoolState -Name OptimaFY-<Host>`; `Start-WebAppPool`, then re-check `/health/ready` |
| `403.14` / a directory listing instead of JSON | The pool is stopped, or `web.config` was lost when files were copied by hand | Re-run the installer — it always rewrites `web.config` |
| Evidence upload rejected with `413` at IIS | `requestLimits.maxAllowedContentLength` is below `Insufficiency:MaxEvidenceBytes` | Raise both, or neither |
| `500` when saving evidence (IIS) | The pool identity has no write ACL on the evidence folder | `icacls <site>\evidence /grant "IIS AppPool\OptimaFY-InsuffEngine:(OI)(CI)M"` |
| Token accepted by one host and `401` on another | `Jwt:SigningKey` differs — someone hand-edited one `appsettings.<Env>.json` | Re-run the installer; per-host configuration drift is the failure mode it exists to prevent |

## Go-live checklist

- [ ] Release commit recorded; build clean; `592` tests passed.
- [ ] Six databases created, one least-privilege login each; connection strings verified from the app tier.
- [ ] Schema decision recorded (migrations applied, **or** `EnsureCreated` accepted with its limits).
- [ ] 18 Kafka topics exist with RF 3 and `min.insync.replicas=2`.
- [ ] `Jwt:SigningKey` and `InternalAuth:ApiKey` generated, stored, identical where required.
- [ ] No `optimafy-development-*` value reachable in the deployed configuration.
- [ ] `OptimumCore__Auth__AllowDevOtpResponse=false` on every host: a sign-in must not be able to read a
      one-time code back out of the response.
- [ ] `Kafka:Enabled=true` and `Messaging:UseInMemory=false` on every host.
- [ ] `ReverseProxy` cluster addresses point at real hosts, each ending with `/`.
- [ ] Evidence volume mounted, writable by the service account, included in the backup job.
- [ ] `WorkingDay` holidays for this year and next loaded; `TimeZoneId` resolves on the host.
- [ ] All seven `/health/ready` Healthy; `/gateway/routes` lists 11 routes.
- [ ] Windows: Hosting Bundle installed, seven sites + pools running ("No Managed Code"), only the gateway port exposed.
- [ ] HTTPS binding on the gateway with a valid certificate; `/swagger` blocked from outside.
- [ ] `_config\secrets.json` backed up into the secret store (signing key + SQL passwords).
- [ ] Step 9 verification passed and its output attached to the change ticket.
- [ ] Real administrators registered; seeded `EMP-1001` deactivated; `OptimumCore:Bootstrap:Enabled=false`.
- [ ] Monitoring covers readiness, DLQ offsets, outbox backlog and evidence volume free space.
- [ ] Rollback release folder kept, previous secret versions kept, one database restore tested.
- [ ] Deployment record filled in and signed.
