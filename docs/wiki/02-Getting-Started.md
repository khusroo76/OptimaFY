# Getting started

## Prerequisites

| Tool | Version | Notes |
|---|---|---|
| .NET SDK | 10.0 | pinned by `global.json` |
| Docker | any recent | SQL Server (or `azure-sql-edge` on Apple Silicon) |
| Bash + curl + python3 | — | used by `scripts/dev-up.sh` and `scripts/smoke.sh` |

No Kafka installation is required for local work: `Kafka:Enabled=false` runs the suite on an
in-process bus (see the caveat below).

## 1. Infrastructure

```bash
./scripts/dev-up.sh                 # SQL Server on localhost,14334 + Kafka on localhost:29092
./scripts/dev-up.sh --down          # stop, keep volumes
./scripts/dev-up.sh --reset         # stop and delete volumes
```

The script picks `docker-compose.arm64.yml` automatically on Apple Silicon. Doing it by hand:

```bash
docker compose up -d
docker compose -f docker-compose.yml -f docker-compose.arm64.yml up -d   # arm64
```

| Endpoint | Value |
|---|---|
| SQL Server | `Server=localhost,14334` — `sa` / `OptimaFY!2026` |
| Kafka (host listener) | `localhost:29092` |
| Kafka UI | <http://localhost:8090> |

The password can be overridden with `OPTIMAFY_SA_PASSWORD`; if you do, update the
`ConnectionStrings` in the service `appsettings.json` files too.

### Running `sqlcmd` when the image has none

`azure-sql-edge` (the Apple Silicon image) ships no `sqlcmd`, and a Mac usually has none either.
`scripts/sqlcmd.sh` takes the same arguments as `sqlcmd` and picks a client it can run: a local install
when there is one, otherwise the SQL Server 2022 image attached to the compose network, with the
repository mounted so `-i deploy/sql/…` resolves:

```bash
./scripts/sqlcmd.sh -Q "SELECT @@VERSION"
./scripts/sqlcmd.sh -b -i deploy/sql/create_workflow_database.sql
```

> **One port, two Docker daemons.** Docker Desktop and Colima both publish `14334`. Only one gets the
> IPv4 listener; the other keeps IPv6 — and an application connecting to `localhost,14334` takes IPv4.
> If `sqlcmd` and the hosts disagree about what is in a database, they are on different daemons:
> `lsof -nP -iTCP:14334 -sTCP:LISTEN` names the owner, and `DOCKER_CONTEXT=colima ./scripts/sqlcmd.sh …`
> points the tooling at the other one. Keep both provisioning and the hosts on the same daemon.

## 2. Run the hosts

```bash
dotnet build OptimaFY.slnx

dotnet run --project src/OptimaFY.OptimumCore       --urls http://localhost:5087
dotnet run --project src/OptimaFY.CaseEngine        --urls http://localhost:5081
dotnet run --project src/OptimaFY.SpokeEngine       --urls http://localhost:5082
dotnet run --project src/OptimaFY.InsuffEngine      --urls http://localhost:5083
dotnet run --project src/OptimaFY.CaseSlaEngine     --urls http://localhost:5084
dotnet run --project src/OptimaFY.NotificationEngine --urls http://localhost:5085
dotnet run --project src/OptimaFY.Gateway           --urls http://localhost:5080
```

Pass `--urls` explicitly: a port may already be taken on a developer laptop (for example another
app listening on 5081). Every host also honours `ASPNETCORE_URLS`.

| Service | Port | Swagger |
|---|---|---|
| Gateway | 5080 | `/swagger/v1/swagger.json` (routes at `/gateway/routes`) |
| CaseEngine | 5081 | `/swagger` |
| SpokeEngine | 5082 | `/swagger` |
| InsuffEngine | 5083 | `/swagger` |
| CaseSlaEngine | 5084 | `/swagger` |
| NotificationEngine | 5085 | `/swagger` |
| OptimumCore | 5087 | `/swagger` |

### Back-office SPA (`frontend/`)

The OptimaFY staff console is a Vite + React SPA in `frontend/` (roadmap: [17 · Frontend Roadmap](17-Frontend-Roadmap.md)).
With OptimumCore (`:5087`) and the Gateway (`:5080`) running:

```bash
cd frontend
npm install
npm run dev          # http://localhost:5173/login
```

The dev server proxies `/api` to the gateway, so no CORS configuration is needed. Sign in with the
seeded administrator `EMP-1001` / `OptimaFY#2026`. Set `VITE_DEV_OTP_STEP=true` (and
`OptimumCore:Auth:AllowDevOtpResponse=true` on the host) to exercise the optional second sign-in step;
the one-time code is never shown in the UI. Details: [`frontend/README.md`](../../frontend/README.md).

## 3. Database schemas

`Database:EnsureCreated=true` (the default in `appsettings.json`) makes each host create its schema
on startup through `DatabaseInitializer<TContext>`. A failure never stops the host: it is logged as a
warning and `/health/ready` reports the database check as unhealthy.

OptimumCore is the exception and the pattern to follow: it sets `EnsureCreated=false` and
`Migrate=true`, so the host applies its EF migrations on startup and a schema change actually reaches
an existing database. Its CLI is pinned in the repository tool manifest:

```bash
dotnet tool restore
dotnet tool run dotnet-ef migrations add <Name> --project src/OptimaFY.OptimumCore --output-dir Migrations
```

A database that an earlier `EnsureCreated` release created has no `__EFMigrationsHistory`; drop it once
before the first migrated start (`OptimaFY_OptimumCore` only). See [OptimumCore](13-OptimumCore).

- This is a **local convenience only** for the other hosts. A deployed environment must run EF
  migrations instead — see [Operations](08-Operations#schema-creation).

## 4. First token

The roster starts empty and registering agents requires the administrator role, so
OptimumCore seeds one administrator (`OptimumCore:Bootstrap`), including a sign-in password so the first
`/api/v1/core/auth/login` works:

```json
"OptimumCore": {
  "Auth": {
    "AllowLegacyEmployeeCodeTokens": false,
    "AllowApplicantExternalIdTokens": false,
    "AllowDevOtpResponse": true,
    "OtpExpirySeconds": 300,
    "OtpMaxAttempts": 5,
    "MaxFailedAttempts": 5,
    "LockoutDuration": "00:15:00",
    "MinPasswordLength": 10
  },
  "Bootstrap": {
    "Enabled": true,
    "EmployeeCode": "EMP-1001",
    "Email": "admin@optimafy.local",
    "FullName": "OptimaFY Administrator",
    "Branch": "HQ",
    "SeedPassword": "OptimaFY#2026"
  }
}
```

```bash
curl -s -X POST http://localhost:5087/api/v1/core/auth/login \
  -H 'Content-Type: application/json' \
  -d '{"userType":"Internal","identifier":"EMP-1001","password":"OptimaFY#2026"}'
```

The response is `{ "success": true, "message": "Authentication successful.", "data": { "accessToken": "...", "user": { "roleCodes": ["admin"], … } } }`
— the v1 envelope, not the `{ success, status, value }` one the other endpoints use. `SeedPassword` only
seeds a credential when the administrator has none, so restarting never resets a changed password. Disable
the section once real staff are registered, and change the seeded password on the first run:
`PUT /api/v1/core/users/{userId}/password`.

### Exercising the second step

The development `appsettings.json` sets `AllowDevOtpResponse: true`, so a sign-in may ask for the code it
just issued. The challenge is real — hashed, expiring, single use — the flag only decides whether the
caller is allowed to see it:

```bash
# 1. sign in and opt into the echo
curl -s -X POST http://localhost:5087/api/v1/core/auth/login \
  -H 'Content-Type: application/json' \
  -d '{"userType":"Internal","identifier":"EMP-1001","password":"OptimaFY#2026","isDev":1}'
# → data.otp = { "challengeId": "otp_dfcbed61", "code": "659057", "expiresAt": "…", "expiresInSeconds": 300 }

# 2. redeem it for the token
curl -s -X POST http://localhost:5087/api/v1/core/auth/verify-otp \
  -H 'Content-Type: application/json' \
  -d '{"challengeId":"otp_dfcbed61","otp":"659057"}'

# 3. the same code a second time is refused
#    → 400 { "success": false, "errors": [{ "field": "otp", "code": "otp_already_used", … }] }
```

Without `isDev` the sign-in response has **no** `otp` field at all. A host that keeps
`AllowDevOtpResponse` off answers **403 `dev_otp_not_enabled`** to a caller who asks for the echo.


## 5. Smoke test

With OptimumCore and CaseEngine running:

```bash
./scripts/smoke.sh                              # default ports
CASE=http://localhost:5099 ./scripts/smoke.sh   # alternate port
```

The script walks the whole lifecycle: applicant token → submit → activate → three spoke results →
aggregate → `MarkSufficient` → `Finalise` (and the SLA engine closes the validation clock).

> **In-memory bus caveat.** With `Kafka:Enabled=false` (or `Messaging:UseInMemory=true`) the bus is
> process-local, so commands addressed to another service (for example the spoke check command that
> CaseEngine publishes for SpokeEngine) never arrive. Every host logs a warning at startup.
> Run Kafka and set `Kafka:Enabled=true` to exercise cross-service flows end to end.

## 6. Tests

```bash
dotnet test tests/OptimaFY.Tests
```

Expected today: **606 passed**. See [Testing](09-Testing).
