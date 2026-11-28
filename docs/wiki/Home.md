# OptimaFY Backend

OptimaFY is the case-management platform behind the IMS portal: an applicant submits a case, three
external "spoke" checks verify education, employment and certification, and the file walks a fixed
lifecycle through validation, sufficiency, CSG handover and QA.

This wiki documents the **backend** solution in this repository: seven ASP.NET Core hosts built on a
shared `OptimaFY.Core` library.

> **Diagrams.** The service map below is a committed image under `.attachments/`; every other diagram
> in this wiki is Mermaid text inside `::: mermaid` / `:::` delimiters, so it renders natively in Azure
> DevOps and stays reviewable in the same pull request as the code it describes.

## Service map

![OptimaFY service map: clients call the gateway, which routes to the seven hosts, Kafka and Elsa](/.attachments/service-map.png)

The boxes in that picture map onto this repository as follows: **API Gateway** → `OptimaFY.Gateway`
(YARP), **OptimaFY Core** → `OptimaFY.CaseEngine` plus the shared `OptimaFY.Core` state machine and
workflows, **Insuff Engine** → `OptimaFY.InsuffEngine`, **CASE SLA Engine** → `OptimaFY.CaseSlaEngine`,
**Notification Module** → `OptimaFY.NotificationEngine`, **OptimaWH** → `OptimaFY.IntegrationEngine`
(CSG handover, OptimaWH push and the signed inbound webhook are one host here).

Two hosts are not drawn because the picture predates them: `OptimaFY.SpokeEngine` (the education,
employment and certification checks) and `OptimaFY.IdentityEngine` (agent roster, token issuance,
assignment lookup). Still target-state only: **OptimaPI** (read-only query API), the **cache / read
query DB**, **Reporting Engine** and **Package Engine** — tracked in
[Roadmap and known gaps](10-Roadmap-and-Known-Gaps#9-read-model-reporting-and-packaging). **SCE Portal**
and **IMS_UI** are front-ends that live outside this repository.

## Pages

| Page | What it answers |
|---|---|
| [Solution architecture](01-Solution-Architecture) | Project layout, layering rules, what `OptimaFY.Core` owns |
| [Getting started](02-Getting-Started) | Prerequisites, docker compose, run order, first smoke test |
| [Case lifecycle](03-Case-Lifecycle) | States, transitions, aggregation rules, insufficiencies, SLA bands |
| [API reference](04-API-Reference) | Every endpoint, its policy and its payload |
| [Messaging and outbox](05-Messaging-and-Outbox) | Topics, event types, inbox/outbox, exactly-once delivery |
| [Workflows (Elsa)](06-Workflows-Elsa) | Optional BPM orchestration, timeline rules, custom activities |
| [Security model](07-Security-Model) | Roles, policies, JWT, internal API key, CSG webhook HMAC |
| [Operations](08-Operations) | Health checks, configuration reference, schema creation, deployment |
| [Testing](09-Testing) | Test inventory, how to run, what is and is not covered |
| [Roadmap and known gaps](10-Roadmap-and-Known-Gaps) | Deliberate shortcuts and the next steps |
| [Deployment](11-Deployment) | Deployment note for the release plus the step-by-step guide for a deployment engineer |

## Status at a glance

| Area | State |
|---|---|
| Build | `dotnet build OptimaFY.slnx` — clean |
| Tests | 184 xUnit tests, all passing |
| Hosts | 7 services + gateway, all start and expose Swagger and health probes |
| Broker | Kafka optional — `Kafka:Enabled=false` falls back to an in-process bus |
| BPM | Elsa optional — `Workflows:Enabled=false` registers a no-op orchestrator |
| Database | SQL Server per service; `Database:EnsureCreated=true` bootstraps a local schema |

## Design rules the code follows

1. **One database per service.** No service reads another service's tables; cross-service data moves
   over HTTP (synchronous, internal key) or Kafka (asynchronous, outbox).
2. **Effects are written once.** A domain change, its inbox row and its outbox rows are committed in
   a single `SaveChanges`, then published by `OutboxDispatcher<TContext>`.
3. **Idempotency lives in the schema.** Unique indexes (`CsgHandover.CaseId`, inbox message ids)
   make duplicate delivery a no-op instead of a code path.
4. **The pipeline is shared.** Validation, ProblemDetails, correlation ids and Swagger come from
   `OptimaFY.Core.Web`, so every host behaves identically.
5. **Optional infrastructure stays optional.** Elsa and Kafka are switches; a laptop with no broker
   and no BPM database can still run the full suite.
