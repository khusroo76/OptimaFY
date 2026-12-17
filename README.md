# OptimaFY Backend

Case-management backend for the OptimaFY / IMS programme: seven ASP.NET Core (.NET 10) hosts on a
shared `OptimaFY.Core` library, with Kafka messaging, an outbox/inbox pattern and optional Elsa 3
orchestration.

| Host | Port | Responsibility |
|---|---|---|
| `OptimaFY.Gateway` | 5080 | YARP reverse proxy, `/gateway/routes` |
| `OptimaFY.CaseEngine` | 5081 | Case aggregate, state machine, spoke projection, assignment |
| `OptimaFY.SpokeEngine` | 5082 | Education / employment / certification checks |
| `OptimaFY.InsuffEngine` | 5083 | Insufficient-information loop |
| `OptimaFY.CaseSlaEngine` | 5084 | SLA clocks and breach sweep |
| `OptimaFY.NotificationEngine` | 5085 | Notification persistence and dispatch |

## Quick start

```bash
./scripts/dev-up.sh                                   # SQL Server :14334, Kafka :29092
dotnet build OptimaFY.slnx
dotnet run --project src/OptimaFY.OptimumCore --urls http://localhost:5087
dotnet run --project src/OptimaFY.CaseEngine  --urls http://localhost:5081
./scripts/smoke.sh                                    # full lifecycle
dotnet test tests/OptimaFY.Tests                      # 242 tests
cd frontend && npm install && npm run dev             # SPA http://localhost:5173/login (EMP-1001 / OptimaFY#2026)
```

## Documentation

The wiki (`docs/wiki` in this repository) is the source of truth for the design:

| Page | Content |
|---|---|
| [Solution architecture](docs/wiki/01-Solution-Architecture.md) | Projects, layering, Core responsibilities |
| [Getting started](docs/wiki/02-Getting-Started.md) | Infrastructure, run order, first token, smoke test |
| [Case lifecycle](docs/wiki/03-Case-Lifecycle.md) | Stages, transitions, aggregation, insufficiencies, SLA |
| [API reference](docs/wiki/04-API-Reference.md) | Endpoints, policies, payloads |
| [Messaging and outbox](docs/wiki/05-Messaging-and-Outbox.md) | Topics, event types, exactly-once effects |
| [Workflows (Elsa)](docs/wiki/06-Workflows-Elsa.md) | Optional BPM orchestration and timeline rules |
| [Security model](docs/wiki/07-Security-Model.md) | Roles, policies, JWT, internal key |
| [Operations](docs/wiki/08-Operations.md) | Health probes, configuration, schema creation |
| [Testing](docs/wiki/09-Testing.md) | Coverage, gaps, conventions |
| [Roadmap](docs/wiki/10-Roadmap-and-Known-Gaps.md) | Migrations, live adapters, observability |
| [Deployment](docs/wiki/11-Deployment.md) | Deployment note and the step-by-step guide for a deployment engineer |
| [Target architecture and gap analysis](docs/wiki/12-Target-Architecture-and-Gap-Analysis.md) | Approved target architecture, compliance against the eight decisions, debt register, phased roadmap |
| [OptimumCore](docs/wiki/13-OptimumCore.md) | Roles and permissions as data, the five-level hierarchy, caseload, audit trail, migrations |
| [Implementation guide](docs/wiki/14-Implementation-Guide.md) | Front-end (React) guide: auth, conventions, errors, typed client, then one page per engine with request/response strings |
| [Frontend roadmap](docs/wiki/17-Frontend-Roadmap.md) | OptimaFY back-office SPA (`frontend/`): waves, numbered `FR-*` items per screen and dashboard tile, backend gaps |

## Repository layout

```
src/            seven hosts + OptimaFY.Core
frontend/       OptimaFY back-office SPA (React 18 + Vite + Ant Design, en/ar, see frontend/README.md)
tests/          OptimaFY.Tests (xUnit)
docs/wiki/      wiki pages (published to the Azure DevOps wiki)
deploy/sql/     deployment-time SQL — the engine databases, their logins, the ODS read surface
deploy/windows/ PowerShell: publish-optimafy.ps1 (build machine) + Install-OptimaFY.ps1 (IIS server)
scripts/        dev-up.sh, smoke.sh, release.sh
docker-compose.yml          SQL Server 2022 + Kafka + Kafka UI
docker-compose.arm64.yml    azure-sql-edge override for Apple Silicon
```

## Cutting a release

`scripts/release.sh` builds, tests, publishes and packages in one command:

```bash
./scripts/release.sh                 # framework-dependent, runs the suite
./scripts/release.sh --skip-tests    # publish only
RID=linux-x64 ./scripts/release.sh   # self-contained for a host with no ASP.NET Core runtime
```

It writes `/Users/akmal/Documents/Myworks/Optimum/release/OptimaFY/<version>-build<build>/` with
`publish/<Host>/` for the seven hosts, `db/` (the database and login scripts), `VERSION.txt`,
`RELEASE-NOTES.md`, `SHA256SUMS.txt`, the smoke test under `tools/`, and an `OptimaFY-<version>-build<build>.zip`
next to it. The build number is `git rev-list --count HEAD` and it is stamped into every assembly as
`FileVersion 1.0.0.<build>` and `InformationalVersion 1.0.0+build.<build>` (see `Directory.Build.props`),
so a DLL on a server can be identified exactly; the release commit is tagged `v<version>-build<build>`.
Deployment procedure: [docs/wiki/11-Deployment.md](docs/wiki/11-Deployment.md). On a Windows Server / IIS
UAT host use the two PowerShell scripts instead of the Linux steps:

```powershell
.\deploy\windows\publish-optimafy.ps1 -OutputPath D:\artifacts\OptimaFY      # build machine
.\deploy\windows\Install-OptimaFY.ps1 -SourcePath D:\artifacts\OptimaFY\publish -SqlServer sql01 -CreateDatabases
```


`docs/wiki` is a **code wiki** source folder: it is plain markdown on the branch, so the wiki is
versioned with the code it documents.

1. Azure DevOps → **Project settings** → **Overview** → **Wiki** → **Publish code as wiki**.
2. Repository: `Backend`; branch: `feature/optimafy-microservices`; folder: `/docs/wiki`.
3. Name the wiki `Backend` and publish. Page order comes from `docs/wiki/.order`; `Home.md` is the
   landing page.
4. Later edits made in the wiki UI are committed back to that branch, so a `git pull` keeps the
   working copy in sync.

Diagram syntax is the one Azure DevOps renders natively:

```
::: mermaid
graph LR
    Applicant --> CaseEngine
:::
```

Every diagram in the wiki is Mermaid text except one: the approved architecture picture on `Home.md`,
which the wiki host stores under `docs/wiki/.attachments/` when it is uploaded through the UI. Treat the
Mermaid redraw in
[12-Target-Architecture-and-Gap-Analysis](docs/wiki/12-Target-Architecture-and-Gap-Analysis.md) as the
reviewable copy — if the two disagree, the Mermaid version is the one that gets reviewed and corrected.

## Status

- Build clean, 592 tests passing.
- Schemas are created from the model (`Database:EnsureCreated=true`) — migrations are the next step,
  see the roadmap.
- One **shared** `OptimaFY` database, which is also the operational data store, is the approved target
  (ADR-001). The code still runs one database per host; consolidating it is R1 and needs the migrations
  first — [Target architecture §B4](docs/wiki/12-Target-Architecture-and-Gap-Analysis.md#b4-database-organisation).
- External integrated clients are served from a separate **`OptimaCacheDB`**, written by the new
  **`OptimaQB`** (`OptimaFY.QueryBroker`, R13/R14) from Kafka case-stage events; `OptimaPI` holds no
  `OptimaFY` connection string (ADR-010). `OptimaWH` is reached only by `OptimaQB`'s signed HTTP/HTTPS
  webhooks — it gets no Kafka client, no ODS access and no database login (ADR-011).
- Kafka and Elsa are optional switches; the suite runs without either.
