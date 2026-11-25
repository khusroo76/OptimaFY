# Roadmap and known gaps

Everything here is a deliberate stopping point, not an oversight. Each item lists the reason it was
left and what "done" looks like.

## 1. EF migrations

**Now:** schemas are created with `Database:EnsureCreated=true`.

**Why it is fine today:** local only — it is the fastest way to get a working database without
checked-in migration history.

**Done when:** every service context has an `InitialCreate` migration, the deployment pipeline runs
`dotnet ef database update` before starting hosts, and `Database:EnsureCreated` is `false` outside
development. Elsa's persistence context needs its own migrations when
`Workflows:UseEntityFrameworkPersistence=true`.

## 2. Elsa runtime never exercised

**Now:** registration is asserted at descriptor level; the engine has never actually run a case.

**Why:** booting Elsa requires the `WorkflowDb` database and its schema.

**Done when:** `Workflows:Enabled=true` runs one `optimafy-case-lifecycle` instance from
`case.activated` to CSG handover, with the HTTP activities calling the services back over the
internal key, and the timeline delays proven against the working-day calendar.

## 3. Channel adapters are seams

| Seam | Current behaviour | Needed |
|---|---|---|
| `IEmailSender` | `LoggingEmailSender` writes the message to the log | SMTP or Microsoft Graph |
| CSG gateway | Simulated when `Csg:BaseUrl` is empty | Real endpoint + shared `Csg:WebhookSecret` |
| OptimaWH push | Command defined, adapter not implemented | Endpoint contract and retry policy |

**Done when:** a notification is delivered by a real provider, and a handover reaches CSG and is
acknowledged through the signed webhook.

## 4. End-to-end automation

**Now:** `scripts/smoke.sh` covers the lifecycle against real SQL Server; cross-service flows need
Kafka running.

**Done when:** a compose profile starts the hosts with Kafka enabled, the smoke script asserts the
CSG handover row, notification rows and published outbox events, and the same scenario runs in CI.

## 5. Container images

**Now:** only infrastructure is containerised; `.dockerignore` exists but there is no `Dockerfile`.

**Done when:** each host has a multi-stage image, `docker-compose.yml` gains a profile for the
services, and `/health/ready` is the compose health check.

## 6. Observability

**Now:** structured console logs, correlation ids and health probes.

**Done when:** OpenTelemetry traces span HTTP → outbox → Kafka → consumer with the same correlation
id, plus metrics for outbox lag, DLQ depth and SLA breaches.

## 7. First-run credentials

**Now:** `Identity:Bootstrap` seeds `EMP-1001` as an administrator so the roster can be created at
all; development keys are committed in `appsettings.json`.

**Done when:** a deployment seeds the first administrator from a secret store, `Identity:Bootstrap`
is disabled, and every key in `appsettings.json` is a placeholder overridden by configuration.

## 8. Gateway hardening

**Now:** YARP forwards everything, including the internal API key header; nothing rate-limits.

**Done when:** the gateway strips `X-Internal-Api-Key` from inbound public traffic, enforces TLS,
applies rate limits per client and exposes only the routes a portal needs.

## Priority order

1. Migrations (blocks any real deployment)
2. End-to-end automation with Kafka (proves the cross-service design)
3. Live CSG + email adapters (proves the business outcome)
4. Elsa runtime (proves the BPM orchestration)
5. Observability, containers, credential rotation (production readiness)
