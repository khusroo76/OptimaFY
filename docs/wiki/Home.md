# OptimaFY Backend

OptimaFY is the case-management platform behind the IMS portal: an applicant submits a case, three
external "spoke" checks verify education, employment and certification, and the file walks a fixed
lifecycle through validation, sufficiency, CSG handover and QA.

This wiki documents the **backend** solution in this repository: seven ASP.NET Core hosts built on a
shared `OptimaFY.Core` library.

> **Diagrams.** Every diagram is Mermaid text inside `::: mermaid` / `:::` delimiters, which Azure
> DevOps renders natively — they stay diffable and need no binary assets. Screenshots and exported
> images, once supplied, belong in `.attachments/` and are referenced as
> `![caption](.attachments/<file>.png)`.

## Service map

::: mermaid
graph TB
    subgraph Clients
        IMS[IMS portal / Postman]
    end

    IMS --> GW[Gateway / YARP · :5080]

    GW --> CE[CaseEngine / :5081]
    GW --> SE[SpokeEngine / :5082]
    GW --> IE[InsuffEngine / :5083]
    GW --> SLA[CaseSlaEngine / :5084]
    GW --> NE[NotificationEngine / :5085]
    GW --> INT[IntegrationEngine / :5086]
    GW --> ID[IdentityEngine / :5087]

    CE -->|auto-assign| ID
    CE -->|commands| K[(Kafka)]
    K --> SE
    K --> IE
    K --> SLA
    K --> NE
    K --> INT
    CE --> BPM[Elsa workflows / optional]
    BPM -->|internal HTTP| CE
    BPM -->|internal HTTP| NE
    BPM -->|internal HTTP| IE
    INT -->|HMAC-signed webhook| CSG[CSG]
:::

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

## Status at a glance

| Area | State |
|---|---|
| Build | `dotnet build OptimaFY.slnx` — clean |
| Tests | 81 xUnit tests, all passing |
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
