MASTER IMPLEMENTATION
============================

OptimaFY – Client-Configurable, Dynamic and API-First PSV Platform
==================================================================

**Organisation:** Optimum-KSA  
**Product:** OptimaFY  
**Business Domain:** Primary Source Verification (PSV)  
**Backend:** Existing OptimaFY codebase  
**Frontend:** IMS_UI (planned, not yet available)  
**API Gateway:** OptimaFY.Gateway (YARP)  
**Workflow Orchestration:** Elsa  
**Messaging:** Apache Kafka  
**Synchronous Communication:** gRPC  
**Database:** SQL Server 2022  
**Deployment Target:** Multiple Virtual Machines  
**Implementation Approach:** Incremental enhancement of the existing solution

* * *

1. YOUR ROLE AND OBJECTIVE
==========================

Act as a Principal Solution Architect, Enterprise Architect, Senior Backend Engineer, Domain-Driven Design specialist, Database Architect and Workflow Automation Architect.
Your responsibility is to inspect, understand, refine and implement the existing OptimaFY platform.
The objective is to build a configurable, extensible and production-ready PSV back-office platform capable of supporting:
*   Multiple clients.
    
*   Multiple agreements and service configurations per client.
    
*   Client-specific business workflows.
    
*   Dynamically defined verification checks.
    
*   JSON-based check definitions and dynamic check data.
    
*   Multilingual check definitions and applicant data.
    
*   Configurable validation rules.
    
*   Record-level validation and verification.
    
*   Parallel verification execution.
    
*   Insufficiency and revalidation management.
    
*   Case-level QA.
    
*   Client review and approval where required.
    
*   Configurable reporting and delivery.
    
*   Appeals and controlled reprocessing.
    
*   Centralised user and permission management.
    
*   API-first backend capabilities.
    
*   Future dynamic IMS_UI integration.
    

Core architectural principles
-----------------------------

1.  Client agreements and service configurations determine applicable business behaviour.
    
2.  Different clients may follow different workflows.
    
3.  The same client may have different workflows for different services or agreements.
    
4.  Check types, names and fields must not be hardcoded.
    
5.  Check definitions must be configurable through JSON.
    
6.  Validation must use reusable developer-implemented rules configured by authorised administrators.
    
7.  Business workflow orchestration must remain under Elsa.
    
8.  Business engines must own their respective domain operations and data.
    
9.  The backend must be independently usable without IMS_UI.
    
10.  Historical cases must preserve the configuration and definition versions under which they were processed.
    
11.  All critical business actions must be auditable.
    
12.  Existing functionality must be reused wherever appropriate.
    
**Treat OptimaFY as a configurable PSV business platform, not as a fixed PSV workflow application.**

* * *

2. FIRST STEP – EXISTING CODEBASE DISCOVERY
===========================================

Before modifying any code, inspect the complete existing solution.
Do not assume that the project is greenfield or that the existing implementation must be replaced.
Inspect the following:

### Application and project structure

*   Existing solution and project structure.
    
*   Project dependencies.
    
*   Existing domain models.
    
*   Existing application and infrastructure layers.
    
*   Existing API implementations.
    
*   Existing coding standards and design patterns.
    

### Architecture

*   Existing API Gateway and YARP configuration.
    
*   Existing business engines.
    
*   Existing component boundaries.
    
*   Existing inter-engine communication.
    
*   Existing authentication and authorisation.
    

### Database

*   Existing SQL Server databases.
    
*   Existing schemas and tables.
    
*   Entity relationships.
    
*   Stored procedures and database logic.
    
*   Existing JSON persistence capabilities.
    
*   Existing migrations and indexing strategies.
    

### Workflow

*   Existing Elsa configuration.
    
*   Existing workflow definitions.
    
*   Workflow persistence.
    
*   Existing workflow activities.
    
*   Existing human-task implementation.
    
*   Existing timers and escalation mechanisms.
    

### Business capabilities

*   Existing case management.
    
*   Existing check management.
    
*   Existing validation logic.
    
*   Existing insufficiency implementation.
    
*   Existing verification implementation.
    
*   Existing assignment mechanisms.
    
*   Existing QA implementation.
    
*   Existing reporting and notification capabilities.
    
*   Existing appeal functionality, if any.
    

### Integration and infrastructure

*   Kafka producers and consumers.
    
*   Existing event contracts.
    
*   gRPC services.
    
*   Existing logging and monitoring.
    
*   Existing document management.
    
*   Existing external integrations.
    
*   Deployment and configuration arrangements.
    

Discovery deliverable
---------------------

Produce a structured discovery report containing:
1.  Existing architecture overview.
    
2.  Solution and project inventory.
    
3.  Existing component responsibilities.
    
4.  Current database and domain model.
    
5.  Current workflow implementation.
    
6.  Current check and validation implementation.
    
7.  Current client/configuration capabilities.
    
8.  Current API and integration capabilities.
    
9.  Existing functionality that can be reused.
    
10.  Architectural gaps.
    
11.  Proposed changes.
    
12.  Database migration impact.
    
13.  API and event-contract impact.
    
14.  Security and operational considerations.
    
15.  Risks and dependencies.
    
16.  Recommended implementation phases.
    
Clearly distinguish:
*   Existing capabilities.
    
*   Proposed modifications.
    
*   New capabilities.
    
*   Assumptions.
    
*   Open business decisions.
    
*   Items requiring approval.
    
**Do not begin major architectural restructuring until the discovery report and proposed implementation approach have been reviewed and approved.**

* * *

3. TARGET ARCHITECTURE – AGREED BASELINE
========================================

The following architecture decisions are the baseline.
Do not change them without explaining the reason and obtaining approval.

3.1 API Gateway
---------------

Component: `OptimaFY.Gateway`
Technology: YARP.
Responsibilities:
*   API routing.
    
*   Gateway-level authentication integration.
    
*   Gateway-level policies.
    
*   Request correlation.
    
*   Appropriate cross-cutting gateway concerns.
    
The Gateway must not contain business logic.

3.2 Workflow Orchestration
--------------------------

Use Elsa as the central workflow orchestration platform.
Elsa is responsible for:
*   Workflow state.
    
*   Workflow progression.
    
*   Workflow branching.
    
*   Workflow timers and deadlines.
    
*   Exception handling.
    
*   Retries.
    
*   Compensation where applicable.
    
*   Human-task orchestration.
    
*   Workflow execution history.
    
**Elsa workflow state remains the authoritative workflow state.**
Business engines own their respective domain data and business operations.
Do not independently duplicate authoritative workflow state in individual engines.

3.3 Business Engines
--------------------

Existing and planned business engines include:
*   CaseEngine.
    
*   Checks Engine (formerly SpokeEngine; use Checks Engine).
    
*   Insufficiency Engine.
    
*   CaseSlaEngine.
    
*   NotificationEngine.
    
*   Package Engine.
    
*   Reporting Engine.
    
A Client Configuration capability must also be introduced.
Initially, consider it a logical module within the existing architecture rather than automatically introducing another independently deployed microservice.
Inspect existing implementations and responsibilities before creating or restructuring engines.

3.4 Communication Model
-----------------------

Use the agreed hybrid communication model.
**Kafka**
*   Asynchronous business events.
    
*   Asynchronous commands where appropriate.
    
*   Event-driven process notifications.
    
*   Integration between independently operating components.
    
**gRPC**
*   Synchronous engine-to-engine communication.
    
*   Operations requiring immediate responses.
    
Implement:
*   Correlation IDs.
    
*   Idempotent processing.
    
*   Event versioning.
    
*   Retry mechanisms.
    
*   Dead-letter handling.
    
*   Reliable event publishing.
    
*   Structured logging.
    
*   Distributed tracing.
    
Do not use Kafka for operations requiring an immediate synchronous response.

3.5 Database
------------

*   SQL Server 2022.
    
*   Shared database and shared schema.
    
*   Logical domain ownership boundaries.
    
*   Analytics database: `OptimaFY_Analytics`.
    
*   Distributed application caching where appropriate.
    
Use relational structures for core transactional entities and JSON structures for configurable and variable business data.
A shared schema must not mean unrestricted cross-engine data access.
Respect logical ownership boundaries.

3.6 Deployment
--------------

Production deployment target: multiple VMs.
Design for:
*   Independent logical responsibilities.
    
*   Operational resilience.
    
*   Maintainability.
    
*   Appropriate scaling.
    
*   Monitoring.
    
*   Recovery.
    
Avoid unnecessary microservice complexity.

* * *

4. BUSINESS DOMAIN HIERARCHY – CLIENT, AGREEMENT, CASE AND CHECKS
=================================================================

This is a foundational requirement.
OptimaFY must support multiple clients with different contractual agreements, services, operating policies and business workflows.
The logical hierarchy is:
OptimaFY Platform  
└── Client  
└── Agreement / Service Configuration  
└── Case  
└── Check Instances  
└── Work Items

4.1 Client
----------

A Client represents an organisation receiving PSV services from Optimum-KSA.
A client should support:
*   Unique client ID.
    
*   Client code.
    
*   Client name.
    
*   Client details.
    
*   Active/inactive status.
    
*   Associated agreements.
    
*   Associated service configurations.
    
*   Configuration versions.
    
*   Applicable check definitions.
    
*   Integration configuration where required.
    
*   Reporting preferences.
    
*   Notification preferences.
    
*   Client-level access scopes.
    
Client data must be accessible only to appropriately authorised users.

4.2 Client Agreements and Service Configurations
------------------------------------------------

A client may have multiple agreements or service configurations.
Different agreements or services under the same client may have different:
*   Applicable checks.
    
*   Validation policies.
    
*   Insufficiency policies.
    
*   Verification policies.
    
*   Assignment rules.
    
*   SLA requirements.
    
*   QA requirements.
    
*   Client review requirements.
    
*   Reporting requirements.
    
*   Notification requirements.
    
*   Workflow definitions.
    
The architecture must support:
**Client → Agreement / Service Configuration → Case.**
Do not assume one permanent workflow configuration per client.
Each agreement/service configuration must be independently identifiable and versioned.

4.3 Case
--------

Every case must belong to one client.
Every case must reference its applicable agreement/service configuration.
A Case represents the complete PSV verification request for an individual.
A case contains:
*   Applicant information.
    
*   Applicant documents.
    
*   Dynamic check instances.
    
*   Validation work items.
    
*   Verification work items.
    
*   Insufficiency records.
    
*   Evidence and findings.
    
*   QA history.
    
*   Reporting information.
    
*   Workflow references.
    
*   Case outcome.
    
*   Audit history.
    

4.4 Check Instances
-------------------

A check instance belongs to one case.
It references:
*   Reusable check definition.
    
*   Check-definition version.
    
*   Dynamic check data.
    
*   Applicable classification.
    
*   Validation history.
    
*   Verification history.
    
*   Evidence.
    
*   Findings.
    
*   Outcomes.
    
*   Work items.
    
A reusable check definition must not be confused with a case-specific check instance.

4.5 Work Items
--------------

Work items represent independently actionable business activities.
They must reference the appropriate case, check instance and workflow context.
Support record-level work-item creation and assignment.

4.6 Relationship Integrity
--------------------------

Enforce appropriate relationships and business constraints.
A check instance must not exist independently of its parent case.
A case must not be processed without an applicable client and agreement/service configuration.
A work item must retain its relationship to the appropriate case and check instance throughout its lifecycle.

* * *

5. CLIENT-SPECIFIC WORKFLOW CONFIGURATION
=========================================

This is a mandatory core architectural capability.
**Different clients and different agreements may follow different PSV workflows.**
Do not hardcode one universal PSV workflow for all clients.
Do not create a completely separate hardcoded application implementation for each client.
Instead, implement reusable workflow capabilities, reusable Elsa activities and governed client-specific workflow configurations.

5.1 Client Workflow Variability
-------------------------------

The system must support configuration of the following areas.

### A. Case Intake

*   Permitted intake channels.
    
*   Case registration requirements.
    
*   Required applicant information.
    
*   Applicable check definitions.
    
*   Mandatory and Additional check selection.
    
*   Service-specific registration rules.
    

### B. Validation and Insufficiency

*   Whether insufficiency is allowed during initial validation.
    
*   Whether insufficiency is permitted during verification.
    
*   Whether supervisor approval is required.
    
*   Whether additional client approval is needed.
    
*   Applicant response requirements.
    
*   Revalidation policies.
    
*   Response deadlines.
    
*   Escalation policies.
    

### C. Verification

*   Permitted verification activities.
    
*   Evidence requirements.
    
*   Assignment rules.
    
*   Verification exception handling.
    
*   Rework policies.
    
*   Escalation policies.
    
*   Permitted business operations.
    

### D. QA

*   Whether QA is mandatory.
    
*   QA approval requirements.
    
*   Supervisor approval requirements.
    
*   QA rework rules.
    
*   Additional client-specific QA requirements.
    

### E. Client Review

*   Whether post-QA client review is required.
    
*   What information must be submitted.
    
*   Whether the client must review, acknowledge or approve.
    
*   Whether client review is mandatory, optional or not applicable.
    
*   Client review response options.
    
*   Review deadlines.
    
*   Escalation policies.
    
*   Handling of client-requested changes.
    

### F. Reporting

*   Whether a report is required.
    
*   Whether a PDF report is required.
    
*   Whether notification only is sufficient.
    
*   Whether both PDF and notification are required.
    
*   Other supported delivery methods.
    
*   Report template.
    
*   Report language.
    
*   Report release conditions.
    
*   Report versioning.
    
*   Delivery history.
    

### G. Notifications and Integrations

*   Notification triggers.
    
*   Notification channels.
    
*   Client-specific webhook/API requirements.
    
*   Payload formats.
    
*   Delivery acknowledgements.
    
*   Retry and failure handling.
    
These are configurable capabilities. Not every client must use every capability.

5.2 Independent Workflow Decisions
----------------------------------

Do not combine the following into one Boolean configuration.
1.  Is QA required?
    
2.  Is post-QA client review required?
    
3.  Is client approval required?
    
4.  Is client acknowledgement sufficient?
    
5.  Is a report required?
    
6.  Is PDF generation required?
    
7.  Is notification required?
    
8.  Can a final report be generated before client review?
    
9.  Can a report be delivered before client approval?
    
10.  Are additional approval steps required?
    
These must be modelled independently.
Support valid combinations, including:
*   QA → Final Report Generation → PDF Delivery.
    
*   QA → Notification Only.
    
*   QA → Client Review → Final Report Generation → PDF Delivery.
    
*   QA → Client Review → Notification Only.
    
*   QA → Client Review → PDF Delivery and Notification.
    
These are examples, not a fixed list of allowed configurations.

5.3 Workflow Selection
----------------------

At case registration:
1.  Identify the client.
    
2.  Identify the applicable agreement/service configuration.
    
3.  Retrieve its published configuration version.
    
4.  Determine the applicable check definitions and versions.
    
5.  Resolve the appropriate workflow definition and version.
    
6.  Evaluate workflow configuration.
    
7.  Start the appropriate Elsa workflow.
    
8.  Associate the case with the configuration and workflow references.
    
Different cases may execute different workflow definitions depending on their applicable configuration.
Use reusable workflow definitions and activities where appropriate.
If different process structures are required, support multiple approved workflow definitions and controlled workflow selection.
Do not create one enormous workflow containing unnecessary conditional branches merely to avoid supporting multiple workflow definitions.
Do not create separate hardcoded workflows for minor configuration differences.

5.4 Workflow Versioning
-----------------------

Every workflow definition must be versioned.
Cases must retain the workflow definition/version under which they started.
Changing a published workflow must not silently change an in-progress case.
Support controlled migration where explicitly permitted.
Preserve workflow history and execution traceability.

5.5 Client Configuration Versioning
-----------------------------------

Client and agreement configurations must be versioned.
Published configurations must be immutable.
When a case is registered, preserve:
*   Client ID.
    
*   Agreement/service configuration ID.
    
*   Configuration version.
    
*   Applicable check-definition versions.
    
*   Workflow definition/version.
    
*   Effective configuration snapshot or immutable references.
    
Changes to agreements must not silently alter existing cases.
Provide a controlled adoption or migration mechanism when business policy permits it.

* * *

6. DYNAMIC JSON-BASED CHECK DEFINITIONS
=======================================

Check definitions must be configuration-driven.
Do not hardcode Education, Employment, Professional Licence, Training or other example check types.
These are examples only.
Adding a new check or field must not require:
*   A new check-specific database schema.
    
*   A new relational table for that check.
    
*   A new database column for every field.
    
*   Check-specific source-code implementation.
    
*   Application redeployment.
    

6.1 Check Definition Capabilities
---------------------------------

A definition must support:
*   Unique check code.
    
*   Multilingual check name.
    
*   Multilingual description.
    
*   Multilingual instructions.
    
*   Dynamic fields.
    
*   Field codes.
    
*   Field data types.
    
*   Required/optional attributes.
    
*   Field constraints.
    
*   Dropdown options.
    
*   Conditional fields.
    
*   Conditional requirements.
    
*   Repeating groups where required.
    
*   Document requirements.
    
*   Reusable validation-rule references.
    
*   Check-level validation configuration.
    
*   Mandatory/Additional classification.
    
*   Definition status.
    
*   Version.
    
*   Effective dates where required.
    
*   Publication history.
    

6.2 Dynamic Field Types
-----------------------

Support a generic field-definition model with appropriate types, including:
*   String.
    
*   Integer.
    
*   Decimal.
    
*   Boolean.
    
*   Date.
    
*   DateTime.
    
*   Email.
    
*   Phone.
    
*   URL.
    
*   Single-select.
    
*   Multi-select.
    
*   Document reference.
    
*   Structured object.
    
*   Repeating group or collection.
    
Each field must support relevant metadata, constraints, labels, descriptions and conditional behaviour.

6.3 Example Check Definition
----------------------------

The following is illustrative only:

    {
      "checkCode": "EDU_VERIFICATION",
      "version": 1,
      "name": {
        "en": "Education Verification",
        "ar": "التحقق من المؤهلات التعليمية"
      },
      "description": {
        "en": "Verify educational qualifications",
        "ar": "التحقق من المؤهلات التعليمية للمتقدم"
      },
      "fields": [
        {
          "code": "institutionName",
          "dataType": "string",
          "required": true,
          "label": {
            "en": "Institution Name",
            "ar": "اسم المؤسسة التعليمية"
          }
        },
        {
          "code": "graduationYear",
          "dataType": "integer",
          "required": true,
          "label": {
            "en": "Graduation Year",
            "ar": "سنة التخرج"
          }
        }
      ],
      "validationRules": []
    }

Do not introduce Education-specific business logic based on this example.

6.4 Client-Specific Check Configuration
---------------------------------------

A client agreement/service configuration must be able to select applicable published check definitions and versions.
The same reusable check definition may be used by multiple clients.
Client-specific applicability and workflow behaviour must remain separate from the generic check definition.
Where clients require different field requirements or rule parameters, support governed configuration profiles or overrides.
Clearly define:
*   Base definition.
    
*   Client-specific profile.
    
*   Configuration inheritance.
    
*   Override precedence.
    
*   Versioning.
    
*   Publication.
    
*   Runtime resolution.
    
Do not silently modify shared published check definitions to accommodate one client.

* * *

7. MULTILINGUAL SUPPORT
=======================

English and Arabic must be supported initially.
The architecture must allow additional languages without source-code changes.
Support multilingual content for:
*   Check names.
    
*   Check descriptions.
    
*   Field labels.
    
*   Help text.
    
*   Instructions.
    
*   Dropdown options.
    
*   Validation messages.
    
*   Client-facing notifications.
    
*   Reports.
    
Preserve applicant-provided values in their original language.
Support Unicode throughout:
*   Database persistence.
    
*   APIs.
    
*   Kafka messages.
    
*   gRPC contracts where applicable.
    
*   Document generation.
    
*   Reporting.
    
Language selection must not change:
*   Check codes.
    
*   Field codes.
    
*   Case identity.
    
*   Workflow identity.
    
*   Business outcomes.
    
Provide a documented language fallback mechanism.

* * *

8. JSON-BASED DATA PERSISTENCE
==============================

Use a hybrid relational and JSON persistence model.

8.1 Relational Persistence
--------------------------

Maintain appropriate relational entities for:
*   Clients.
    
*   Agreements.
    
*   Service configurations.
    
*   Configuration versions.
    
*   Cases.
    
*   Check instances.
    
*   Work items.
    
*   Assignments.
    
*   Workflow references.
    
*   Documents and document references.
    
*   Audit records.
    
*   Report versions.
    
*   Client review records.
    
*   User and organisational references.
    

8.2 JSON Persistence
--------------------

Use JSON for:
*   Check definitions.
    
*   Dynamic field definitions.
    
*   Dynamic case/check data.
    
*   Configurable validation rules.
    
*   Client-specific policy configuration.
    
*   Configurable workflow parameters.
    
*   Notification/payload configuration where appropriate.
    
Do not create separate relational tables or columns for every new check type or configurable field.
Do not store the entire business platform in a single JSON document.

8.3 Query and Performance Considerations
----------------------------------------

Provide suitable indexing, projections and query strategies for dynamic attributes required for:
*   Filtering.
    
*   Searching.
    
*   Work queues.
    
*   Reporting.
    
*   Operational dashboards.
    
*   Business analytics.
    
Do not sacrifice transactional integrity or performance merely to use JSON everywhere.

* * *

9. HYBRID CONFIGURABLE VALIDATION ENGINE – OPTION B
===================================================

Implement a hybrid validation framework.
**Developers implement reusable validation rule types. Authorised administrators configure, combine and parameterise these rule types through JSON without writing code.**
Do not permit unrestricted scripts or executable expressions.

9.1 Reusable Rule Library
-------------------------

Provide a developer-owned library of reusable validation rules, including:
*   REQUIRED.
    
*   DATA_TYPE.
    
*   MIN_LENGTH.
    
*   MAX_LENGTH.
    
*   MIN_VALUE.
    
*   MAX_VALUE.
    
*   VALUE_RANGE.
    
*   DATE_RANGE.
    
*   ALLOWED_VALUES.
    
*   PATTERN.
    
*   EMAIL_FORMAT.
    
*   PHONE_FORMAT.
    
*   CONDITIONAL_REQUIRED.
    
*   CROSS_FIELD_VALIDATION.
    
*   DOCUMENT_REQUIRED.
    
*   DOCUMENT_TYPE_VALIDATION.
    
The rule library must be extensible.
Each rule type must define:
*   Rule code.
    
*   Description.
    
*   Supported data types.
    
*   Required and optional parameters.
    
*   Parameter validation.
    
*   Supported operators.
    
*   Severity behaviour.
    
*   Localisation message codes.
    
*   Implementation version.
    

9.2 Administrator Configuration
-------------------------------

Authorised configuration administrators must be able to:
*   Select reusable rules.
    
*   Apply rules to fields.
    
*   Configure parameters.
    
*   Combine multiple rules.
    
*   Define conditions using approved operators.
    
*   Set Error or Warning severity.
    
*   Configure language-specific messages.
    
*   Enable or disable rules in draft definitions.
    
*   Validate configurations.
    
*   Publish configurations.
    
No source-code change should be required when combining or parameterising an existing rule.
A genuinely new validation algorithm must be introduced by developers through a controlled implementation.

9.3 Safe Condition Evaluation
-----------------------------

Conditions must use a predefined, explicitly supported operator model.
Examples:
*   Equals.
    
*   Not equals.
    
*   Greater than.
    
*   Less than.
    
*   Contains.
    
*   Is empty.
    
*   Is not empty.
    
*   In list.
    
*   Not in list.
    
Support logical combinations where required.
Do not execute arbitrary:
*   C# code.
    
*   JavaScript.
    
*   SQL.
    
*   Shell commands.
    
*   Scripts.
    
*   Unrestricted expressions.
    

9.4 Validation Layers
---------------------

Keep these responsibilities separate.

### A. Definition Validation

Validate:
*   JSON structure.
    
*   Field uniqueness.
    
*   Supported data types.
    
*   Rule availability.
    
*   Parameter validity.
    
*   Field references.
    
*   Condition validity.
    
*   Language metadata.
    
*   Version and publication rules.
    

### B. Application Data Validation

Execute configured rules against submitted case/check data.
Return field-level and record-level results.
Support revalidation after correction.

### C. Business Validation

Enforce domain-specific business conditions that cannot be represented adequately by generic field-validation rules.
Do not turn every business process into a generic validation rule.

9.5 Validation Results
----------------------

Return:
*   Overall validation result.
    
*   Field-level result.
    
*   Rule code and identifier.
    
*   Affected field.
    
*   Severity.
    
*   Language-neutral message code.
    
*   Localised message.
    
*   Relevant parameters.
    
*   Validation timestamp.
    
*   Check-definition version.
    
*   Rule implementation version.
    
Validation must not silently modify submitted data.

* * *

10. CONFIGURATION GOVERNANCE AND VERSIONING
===========================================

Implement controlled lifecycle management for:
*   Client records.
    
*   Client agreements.
    
*   Service configurations.
    
*   Check definitions.
    
*   Validation configurations.
    
*   Workflow definitions.
    
*   Reporting templates.
    
*   Notification configurations.
    
At minimum, support appropriate configuration lifecycle states such as:
*   Draft.
    
*   Validated.
    
*   Published.
    
*   Retired.
    
Published configurations must be immutable.
Changes must create new versions.
Validate before publication.
Maintain audit information for:
*   Creator.
    
*   Modifier.
    
*   Publisher.
    
*   Timestamp.
    
*   Change reason.
    
*   Previous version.
    
*   New version.
    
*   Approval information where required.
    
Prevent unauthorised configuration publication.
Treat configuration as governed business data, not executable code.

* * *

11. PSV BUSINESS LIFECYCLE – AGREED BUSINESS RULES
==================================================

Implement the following established business decisions, subject to the applicable client agreement and service configuration.

11.1 Case Intake
----------------

Support three intake channels:
1.  Co-branded applicant portal.
    
2.  External API integration.
    
3.  Internal data entry through IMS_UI when available.
    
All intake channels must converge on common case registration and downstream processing.

11.2 Mandatory and Additional Checks
------------------------------------

Cases may contain Mandatory and Additional checks.
This classification is metadata, not a separate workflow type.
Both categories follow the same:
*   Validation.
    
*   Verification.
    
*   Assignment.
    
*   Insufficiency.
    
*   QA.
    
*   Reporting.
    
*   Finalisation.
    
*   Locking.
    
All applicable checks participate in case outcome aggregation and must be completed before QA/finalisation, unless a formally approved client/service policy defines an exception.
Do not invent exceptions.
Display classification in relevant queues, case details, QA and reports.

11.3 Record-Level Validation
----------------------------

Validation is performed at record level.
Different Validation Agents may process different records within the same case.
Work items are assigned individually.

11.4 Just-in-Time Verification Task Creation
--------------------------------------------

Create a verification task only after its corresponding validation item becomes Sufficient.
Never create blocked verification tasks during initial case registration.
Unrelated eligible work must continue when another item is Insufficient.

11.5 Insufficiency
------------------

Insufficiency is subject to the applicable client agreement.
The platform must support:
*   Clients/services that permit insufficiency during verification.
    
*   Clients/services that do not permit insufficiency during verification.
    
Do not assume that a Verification Agent can always initiate an insufficiency.
When permitted:
*   Create an insufficiency record.
    
*   Notify the applicant.
    
*   Wait for the response.
    
*   Preserve history.
    
*   Revalidate the affected item.
    
If the item remains Insufficient, create a new insufficiency record and preserve previous history.
If insufficiency is not permitted during verification, follow the configured alternative exception or escalation path.
Do not silently force an insufficiency transition.

11.6 Revalidation During Verification
-------------------------------------

Where the applicable workflow permits it, if a Verification Agent identifies an issue with application data or document completeness/correctness:
*   Reopen the original validation item.
    
*   Suspend the dependent verification task.
    
*   Preserve verification evidence, findings and history.
    
*   Reactivate the same verification task after Sufficient revalidation.
    
*   Do not create a duplicate task.
    
*   Retain original assignment unless a controlled exception is required.
    
If the original agent is unavailable or ineligible, route the task to the Supervisor exception queue.
Reassignment requires a reason and audit history.
Verification findings or authenticity concerns remain within verification.
Do not automatically reopen application validation for verification findings.

11.7 Parallel Verification
--------------------------

Verification tasks execute in parallel.
Different Verification Agents can work on different eligible tasks simultaneously.
Assignment granularity is individual task/work item, not the entire case.

11.8 Business Outcomes
----------------------

The only three agreed verification outcomes are:
*   Positive.
    
*   Negative.
    
*   Unable to Verify (UTV).
    
Do not confuse business outcomes with workflow or task statuses.
A task may be Completed with a UTV outcome.
UTV is a valid completed outcome and does not automatically trigger a retry.

11.9 Case Outcome Aggregation
-----------------------------

Calculate the case outcome when all applicable checks are completed and accepted for aggregation.
Apply this precedence:
1.  Any Negative result → Negative.
    
2.  Otherwise, any UTV result → UTV.
    
3.  Otherwise, all Positive results → Positive.
    
Preserve historical outcomes and report versions.
Recalculate only through authorised business processes.

11.10 Case-Level QA
-------------------

QA is performed at case level.
QA reviews:
*   Complete case information.
    
*   Check results.
    
*   Evidence.
    
*   Findings.
    
*   Applicant information.
    
*   Consistency and completeness.
    
*   Consolidated draft report.
    
*   Accuracy and compliance.
    
QA may return individual tasks for correction.
Only affected tasks should be returned.
Previously accepted unrelated results remain accepted.
Whether QA is mandatory and whether additional approval is required must respect the applicable client/service configuration.

11.11 Post-QA Client Review
---------------------------

The system must support a client review stage after internal QA.
This stage may be:
*   Mandatory.
    
*   Optional.
    
*   Not applicable.
    
The applicable client agreement determines the behaviour.
Support:
*   Submission of case/report information to the client.
    
*   Client review status.
    
*   Client comments.
    
*   Acknowledgement.
    
*   Approval or rejection where contractually applicable.
    
*   Requested corrections.
    
*   Resubmission.
    
*   Review deadlines.
    
*   Escalation.
    
Client review must not automatically change accepted verification outcomes.
Any requested correction must follow an authorised business process with complete audit history.

11.12 Reporting and Final Report Delivery
-----------------------------------------

Separate these capabilities:
1.  Draft report generation.
    
2.  Final report generation.
    
3.  Report approval/release.
    
4.  Report delivery.
    
5.  Notification.
    
6.  Delivery acknowledgement.
    
Support configurable output combinations:
*   PDF report.
    
*   Notification only.
    
*   PDF and notification.
    
*   Other approved delivery methods.
    
The client agreement determines the applicable behaviour.
Do not assume that every client requires a PDF.
Do not assume that notification is always sufficient.
Do not assume that QA approval automatically triggers final report generation.
An authorised user or approved workflow action must trigger final report generation as required by the applicable agreement.
Maintain report versions and delivery history.

11.13 Finalisation and Locking
------------------------------

Keep these stages conceptually distinct:
*   QA Approved.
    
*   Client Review Completed, where applicable.
    
*   Final Report Generated.
    
*   Report Released/Delivered, where applicable.
    
*   Case Finalised.
    
The precise ordering depends on the applicable client workflow.
After finalisation, the original case becomes read-only under its original case number.
Post-finalisation corrections must use an approved controlled correction or linked-case process.
Do not invent a universal correction mechanism.

* * *

12. APPEALS
===========

Appeals must be represented as separate child Appeal Cases linked to the original PSV case.
The original case remains finalised and read-only.
An Appeal Case must contain:
*   Unique appeal identifier.
    
*   Parent case reference.
    
*   Appeal reason.
    
*   Supporting documents.
    
*   Selected check references.
    
*   Its own validation and verification work items where required.
    
*   Evidence and findings.
    
*   Outcomes.
    
*   QA history.
    
*   Appeal report.
    
Appeals are limited to selected verification checks.
Multiple Appeal Cases may exist for an original PSV case, subject to client agreement, eligibility, limits and deadlines.
The same check may be appealed more than once, subject to applicable agreement and eligibility.
Non-appealed results must be carried forward with their original provenance, evidence and approval history.
Do not represent carried-forward results as newly verified.
Apply the same outcome aggregation precedence to Appeal Cases.
Appeal processing and reporting must respect the applicable client agreement.
Do not invent appeal eligibility rules or deadlines.

* * *

13. CASE, WORK ITEM AND WORKFLOW STATUS MANAGEMENT
==================================================

The system must maintain a clear separation between:
1.  Business outcomes.
    
2.  Work-item statuses.
    
3.  Case lifecycle statuses.
    
4.  Workflow execution states.
    
5.  Client review statuses.
    
6.  Report lifecycle statuses.
    
Do not use one status field to represent all of these concepts.
The agreed business outcomes are Positive, Negative and UTV.
Workflow and task statuses may include examples such as:
*   In Progress.
    
*   Suspended.
    
*   Completed.
    
*   QA Returned.
    
*   Pending Assignment.
    
These are examples, not a final approved status catalogue.
Do not assume the exact status transitions are fully finalised.
During discovery, identify existing statuses and propose a complete status-transition model for review.
Every transition must have:
*   Source state.
    
*   Target state.
    
*   Trigger.
    
*   Authorised actor or system component.
    
*   Preconditions.
    
*   Business rules.
    
*   Required audit information.
    
*   Applicable client/service policy.
    
Do not introduce undocumented transitions.

* * *

14. API-FIRST BACKEND – IMS_UI DOES NOT YET EXIST
=================================================

IMS_UI does not currently exist.
Backend development must proceed independently.
Do not make backend development dependent on frontend availability.

14.1 Client Management APIs
---------------------------

Provide capabilities to:
*   Create and manage clients.
    
*   Retrieve client details.
    
*   Retrieve associated agreements.
    
*   Manage client configurations.
    
*   Retrieve client configuration versions.
    
*   Retrieve effective configurations.
    

14.2 Agreement and Service Configuration APIs
---------------------------------------------

Provide capabilities to:
*   Create configuration drafts.
    
*   Update drafts.
    
*   Validate configurations.
    
*   Publish versions.
    
*   Activate and retire configurations.
    
*   Retrieve configuration history.
    
*   Retrieve applicable workflow configuration.
    

14.3 Check Definition APIs
--------------------------

Provide capabilities to:
*   List definitions.
    
*   Retrieve a definition.
    
*   Retrieve a specific version.
    
*   Create/update draft definitions.
    
*   Validate definitions.
    
*   Publish definitions.
    
*   Retire definitions.
    
*   Retrieve multilingual metadata.
    

14.4 Case and Check APIs
------------------------

Provide capabilities to:
*   Create cases.
    
*   Retrieve case details.
    
*   Retrieve client and agreement references.
    
*   Retrieve dynamic check instances.
    
*   Submit and update permitted check data.
    
*   Retrieve documents and evidence references.
    
*   Retrieve case history.
    

14.5 Validation APIs
--------------------

Provide capabilities to:
*   Execute configured validation.
    
*   Retrieve field-level results.
    
*   Retrieve record-level results.
    
*   Retrieve validation history.
    
*   Revalidate corrected data.
    
*   Retrieve applicable validation messages.
    

14.6 Work Item APIs
-------------------

Provide capabilities to:
*   Retrieve assigned work.
    
*   Retrieve eligible unassigned work.
    
*   Retrieve work-item details.
    
*   Assign work.
    
*   Reassign work.
    
*   Execute permitted transitions.
    
*   Retrieve work history.
    

14.7 Workflow and Reporting APIs
--------------------------------

Provide capabilities to:
*   Retrieve case workflow information.
    
*   Trigger permitted business operations.
    
*   Retrieve client review status.
    
*   Retrieve report versions.
    
*   Retrieve delivery history.
    
*   Retrieve appeal cases.
    
*   Retrieve case audit history.
    

14.8 API Standards
------------------

Use:
*   RESTful resource naming.
    
*   Correct HTTP methods and status codes.
    
*   Request and response DTOs.
    
*   API versioning.
    
*   OpenAPI documentation.
    
*   Authentication and authorisation.
    
*   Correlation IDs.
    
*   Consistent error contracts.
    
*   Pagination and filtering.
    
*   Input validation.
    
Inspect existing endpoints before introducing new ones.
Do not expose database entities directly.
The backend remains authoritative for business validation and workflow permissions.

* * *

15. FUTURE IMS_UI AND BFF INTEGRATION
=====================================

When IMS_UI becomes available, use the preferred integration path:
IMS_UI → YARP Gateway → OptimaFY.IMS.BFF → Core APIs and Business Engines.
The BFF may:
*   Aggregate API responses.
    
*   Shape data for UI screens.
    
*   Provide UI-specific queries.
    
*   Reduce frontend orchestration.
    
*   Support efficient workbench operations.
    
The BFF must not:
*   Own business data.
    
*   Duplicate business logic.
    
*   Replace Elsa.
    
*   Replace the backend validation engine.
    
*   Bypass engine-level authorisation.
    
*   Become the source of truth for workflow status.
    
Backend APIs must remain independently usable.

15.1 Dynamic UI Requirements
----------------------------

The future IMS_UI must be capable of:
*   Retrieving client configuration.
    
*   Retrieving the applicable agreement/service configuration.
    
*   Retrieving available check definitions.
    
*   Rendering fields dynamically.
    
*   Displaying multilingual labels and descriptions.
    
*   Supporting English and Arabic.
    
*   Rendering configured field types.
    
*   Displaying dropdown options.
    
*   Applying configured client-specific field profiles.
    
*   Displaying required fields and constraints.
    
*   Submitting dynamic JSON data.
    
*   Executing backend validation.
    
*   Displaying field-level validation feedback.
    
*   Displaying record-level work status.
    
*   Displaying business outcomes separately from workflow statuses.
    
*   Displaying client-specific workflow stages.
    
*   Displaying assigned work and queues.
    
Do not create check-specific frontend components for every new check.
The UI must use metadata and backend APIs to render dynamic check forms.
Frontend validation may improve usability but must never replace backend validation.

* * *

16. OPTIMUM CORE – USER AND ACCESS MANAGEMENT
=============================================

Optimum Core is a shared platform capability, not a PSV business engine.
For the initial release, use a single native organisation model.
Do not introduce unnecessary technical multi-tenancy.
Logical modules should include:
*   Identity integration.
    
*   User management.
    
*   Roles and permissions.
    
*   Departments and teams.
    
*   Authorisation and data scopes.
    
*   Audit.
    
*   Configuration.
    
The identity provider handles:
*   Authentication.
    
*   Password management.
    
*   MFA.
    
*   SSO.
    
*   Identity lifecycle where applicable.
    
Optimum Core manages:
*   Application user profiles.
    
*   Application roles.
    
*   Permissions.
    
*   Department and team relationships.
    
*   Client-level access scopes.
    
*   Application authorisation.
    

16.1 Candidate User Roles
-------------------------

Candidate roles include:
*   System Administrator.
    
*   Client Configuration Administrator.
    
*   Check Configuration Administrator.
    
*   Case Registration Agent.
    
*   Validation Agent.
    
*   Verification Agent.
    
*   Supervisor.
    
*   QA Officer.
    
*   Client Review Coordinator.
    
*   Report Authorised User.
    
*   Reporting User.
    
These are candidate roles, not a final permission matrix.

16.2 Access Control
-------------------

Support:
*   Role-based access control.
    
*   Attribute/data-scope-based access where required.
    
*   Client-level data restrictions.
    
*   Department and team restrictions.
    
*   Work-item assignment restrictions.
    
*   Configuration publication permissions.
    
*   Sensitive data access controls.
    
Enforce authorisation at backend API and business-operation level.
Do not rely exclusively on frontend restrictions.
Audit security-sensitive and business-critical actions.

* * *

17. SECURITY AND CONFIGURATION GOVERNANCE
=========================================

Implement:
*   Authentication.
    
*   Authorisation.
    
*   Least-privilege access.
    
*   Sensitive applicant data protection.
    
*   Secure document access.
    
*   Input validation.
    
*   Output encoding.
    
*   Secure API communication.
    
*   Secrets management.
    
*   Audit trails.
    
*   Data access restrictions.
    
*   Configuration change history.
    
JSON definitions and configurations are data, not executable code.
Never execute arbitrary scripts, SQL or code supplied through:
*   Check definitions.
    
*   Client configurations.
    
*   Validation configurations.
    
*   Workflow parameters.
    
Validate all configurations before publication.
Prevent unauthorised users from changing published definitions, workflow configurations or validation-rule implementations.

* * *

18. OBSERVABILITY AND RELIABILITY
=================================

Implement appropriate:
*   Structured application logging.
    
*   Distributed tracing.
    
*   Correlation IDs.
    
*   Metrics.
    
*   Health checks.
    
*   Error handling.
    
*   Retry policies.
    
*   Dead-letter handling.
    
*   Idempotency.
    
*   Workflow exception monitoring.
    
Track the lifecycle of a case and its work items across business engines.
A user or support team must be able to trace an operation from API request through workflow orchestration and business-engine processing.
Monitor:
*   Failed workflows.
    
*   Unassigned work.
    
*   Overdue work.
    
*   Insufficiency waiting periods.
    
*   Suspended verification tasks.
    
*   Client review delays.
    
*   Report generation failures.
    
*   Report delivery failures.
    
*   Integration failures.
    

* * *

19. TESTING REQUIREMENTS
========================

Implement unit, integration, API and end-to-end tests.

19.1 Dynamic Check Tests
------------------------

*   Create a new check using JSON.
    
*   Add new fields without database schema changes.
    
*   Retrieve definitions in English and Arabic.
    
*   Publish versioned definitions.
    
*   Retrieve historical versions.
    
*   Use the same check definition for different clients.
    
*   Apply client-specific check profiles.
    
*   Preserve existing case-definition references.
    

19.2 Validation Tests
---------------------

*   Execute reusable validation rules.
    
*   Combine multiple rules in one check.
    
*   Configure rule parameters without code changes.
    
*   Execute conditional validation.
    
*   Execute cross-field validation.
    
*   Return field-level errors.
    
*   Return localised validation messages.
    
*   Reject invalid definitions.
    
*   Reject unsupported rule types.
    
*   Reject invalid rule parameters.
    
*   Ensure arbitrary scripts are never executed.
    

19.3 Client Configuration Tests
-------------------------------

*   Create multiple clients.
    
*   Create multiple agreements for one client.
    
*   Assign different service configurations.
    
*   Configure different workflows.
    
*   Configure different insufficiency policies.
    
*   Configure different client review policies.
    
*   Configure PDF-only delivery.
    
*   Configure notification-only delivery.
    
*   Configure PDF and notification delivery.
    
*   Preserve configuration versions.
    
*   Prevent configuration changes from silently altering existing cases.
    
*   Enforce client-level data access.
    

19.4 Workflow Tests
-------------------

*   Select the correct workflow for a client/agreement.
    
*   Process different cases using different workflow definitions.
    
*   Validate workflow version retention.
    
*   Test conditional workflow branching.
    
*   Test post-QA client review.
    
*   Test client approval and acknowledgement.
    
*   Test workflow exception handling.
    
*   Test configuration migration controls.
    

19.5 PSV Lifecycle Tests
------------------------

*   Parallel validation.
    
*   Individual work-item assignment.
    
*   Just-in-time verification task creation.
    
*   Partial insufficiency handling.
    
*   Verification-time insufficiency where permitted.
    
*   Verification-time insufficiency prohibited where configured.
    
*   Revalidation.
    
*   Suspension and reactivation of the same task.
    
*   Supervisor reassignment.
    
*   Parallel verification.
    
*   UTV handling.
    
*   Case outcome aggregation.
    
*   Case-level QA.
    
*   Targeted QA rework.
    
*   Explicit final report generation.
    
*   Configurable client review.
    
*   Finalisation and read-only locking.
    

19.6 Appeals Tests
------------------

*   Create child Appeal Cases.
    
*   Appeal selected checks.
    
*   Carry forward non-appealed outcomes with provenance.
    
*   Support multiple Appeal Cases.
    
*   Support repeated appeal of a check where permitted.
    
*   Preserve the original finalised case.
    
*   Apply outcome aggregation to Appeal Cases.
    
*   Apply the relevant client agreement.
    

19.7 API Tests
--------------

*   Test APIs independently of IMS_UI.
    
*   Validate API authentication and authorisation.
    
*   Validate OpenAPI contracts.
    
*   Test error handling.
    
*   Test concurrency.
    
*   Test pagination and filtering.
    
*   Test client-level access restrictions.
    
*   Test configuration version resolution.
    

* * *

20. IMPLEMENTATION PHASES
=========================

Implement incrementally.
Do not attempt a large, uncontrolled rewrite.

Phase 1 – Discovery and Architecture Validation
-----------------------------------------------

*   Inspect the existing codebase.
    
*   Map existing components.
    
*   Identify reusable functionality.
    
*   Identify architectural gaps.
    
*   Review database structures.
    
*   Document proposed changes.
    
*   Obtain approval.
    

Phase 2 – Core Client and Configuration Foundation
--------------------------------------------------

*   Client management.
    
*   Agreement/service configuration.
    
*   Configuration versioning.
    
*   Configuration lifecycle.
    
*   Client access scopes.
    
*   Effective configuration resolution.
    
*   Client configuration APIs.
    

Phase 3 – Dynamic Check Definition Foundation
---------------------------------------------

*   Check definition model.
    
*   JSON persistence.
    
*   Dynamic field metadata.
    
*   Multilingual definitions.
    
*   Definition validation.
    
*   Versioning and publication.
    
*   Client-specific check profiles.
    
*   Definition APIs.
    

Phase 4 – Reusable Validation Framework
---------------------------------------

*   Rule library.
    
*   Rule metadata.
    
*   Parameter validation.
    
*   Safe condition/operator evaluator.
    
*   Check-level JSON rule configuration.
    
*   Validation execution.
    
*   Structured and multilingual results.
    
*   Validation APIs.
    

Phase 5 – Case and Work Item Integration
----------------------------------------

*   Case/client relationship.
    
*   Agreement/service association.
    
*   Dynamic case check records.
    
*   Record-level validation.
    
*   Just-in-time verification task creation.
    
*   Insufficiency integration.
    
*   Assignment and work-item APIs.
    

Phase 6 – Workflow and Business Process Integration
---------------------------------------------------

*   Elsa integration.
    
*   Client-specific workflow selection.
    
*   Configuration-driven workflow branching.
    
*   Parallel processing.
    
*   Revalidation.
    
*   Task suspension/reactivation.
    
*   Supervisor exceptions.
    
*   Outcome aggregation.
    
*   Case-level QA.
    

Phase 7 – Client Review, Reporting and Appeals
----------------------------------------------

*   Post-QA client review.
    
*   Client acknowledgement and approval.
    
*   Draft and final reports.
    
*   PDF generation.
    
*   Notification-only delivery.
    
*   Combined delivery.
    
*   Explicit report generation.
    
*   Case finalisation and locking.
    
*   Child Appeal Cases.
    
*   Selective appeal processing.
    

Phase 8 – Optimum Core and IMS_UI Readiness
-------------------------------------------

*   User and role integration.
    
*   Permission enforcement.
    
*   API and BFF readiness.
    
*   Dynamic form metadata contracts.
    
*   Client-aware workbench APIs.
    
*   UI integration documentation.
    

Phase 9 – Hardening and Production Readiness
--------------------------------------------

*   Security testing.
    
*   Performance testing.
    
*   Reliability testing.
    
*   Deployment readiness.
    
*   Monitoring.
    
*   Backup and recovery.
    
*   Operational documentation.
    
Phases may be adjusted after discovery, but architectural dependencies and business boundaries must be respected.

* * *

21. CODING AND IMPLEMENTATION RULES
===================================

1.  Do not assume that the existing codebase is incomplete or needs replacement.
    
2.  Do not recreate existing capabilities without justification.
    
3.  Do not introduce duplicate business engines.
    
4.  Do not hardcode client-specific workflow behaviour.
    
5.  Do not hardcode check categories, names or fields.
    
6.  Do not introduce check-specific database schemas.
    
7.  Do not introduce check-specific frontend dependencies.
    
8.  Do not implement unrestricted administrator scripting.
    
9.  Do not bypass Elsa for workflow orchestration.
    
10.  Do not duplicate authoritative workflow state across engines.
    
11.  Do not confuse business outcomes with workflow statuses.
    
12.  Do not create verification tasks before validation is Sufficient.
    
13.  Do not silently reassign suspended work.
    
14.  Do not assume insufficiency is permitted for every client.
    
15.  Do not assume post-QA client review is required for every client.
    
16.  Do not assume every client requires a PDF report.
    
17.  Do not assume notification and report delivery are the same capability.
    
18.  Do not reopen a finalised original case for appeal processing.
    
19.  Do not implement unapproved business assumptions.
    
20.  Preserve existing API and event compatibility wherever required.
    
21.  Follow existing coding standards and project conventions.
    
22.  Write automated tests for new functionality.
    
23.  Update database migrations and API contracts.
    
24.  Maintain backward compatibility where required.
    
25.  Obtain approval before major architectural changes.
    

* * *

22. DEFINITION OF DONE
======================

A capability is complete only when:
*   It follows the agreed architecture.
    
*   It respects logical domain ownership.
    
*   It has appropriate database migrations.
    
*   It has secure APIs.
    
*   It has validation and error handling.
    
*   It has automated tests.
    
*   It has logging and traceability.
    
*   It has technical documentation.
    
*   It does not introduce hardcoded check-specific behaviour.
    
*   It does not introduce hardcoded client-specific workflow behaviour.
    
*   It preserves configuration and definition versions.
    
*   It is independently testable without IMS_UI where applicable.
    

22.1 Dynamic Check Definition Acceptance Criteria
-------------------------------------------------

An authorised administrator must be able to:
1.  Create a new check definition using JSON.
    
2.  Define dynamic fields.
    
3.  Configure multilingual metadata.
    
4.  Select reusable validation rules.
    
5.  Configure parameters and conditions.
    
6.  Validate the definition.
    
7.  Publish a version.
    
8.  Associate the check with a client agreement.
    
9.  Have the backend process the new check without check-specific source-code implementation or database schema changes.
    

22.2 Client Workflow Acceptance Criteria
----------------------------------------

An authorised configuration administrator must be able to:
1.  Create a client.
    
2.  Create multiple agreements/service configurations for that client.
    
3.  Configure applicable checks.
    
4.  Configure insufficiency policies.
    
5.  Configure QA and client review requirements.
    
6.  Configure report and notification requirements.
    
7.  Select an approved workflow definition.
    
8.  Validate and publish the configuration.
    
9.  Register cases against the applicable configuration.
    
10.  Have different cases execute different valid workflows.
    
Existing cases must retain their original applicable configuration unless an authorised migration is performed.

22.3 Validation Acceptance Criteria
-----------------------------------

An authorised administrator must be able to combine existing reusable validation rule types, configure their parameters and conditions, and publish the resulting check configuration without writing code.
A genuinely new validation algorithm remains a developer-controlled extension to the reusable rule library.

* * *

23. FIRST RESPONSE EXPECTED FROM CODING AI
==========================================

Do not start coding immediately.
Your first response must contain:
1.  Existing codebase discovery findings.
    
2.  Existing architecture diagram or component map.
    
3.  Existing database and domain model assessment.
    
4.  Current client and agreement implementation assessment.
    
5.  Current check and validation implementation assessment.
    
6.  Proposed client/agreement configuration architecture.
    
7.  Proposed client-specific workflow architecture.
    
8.  Proposed dynamic JSON check-definition architecture.
    
9.  Proposed JSON persistence model.
    
10.  Proposed reusable validation-rule architecture.
    
11.  Proposed versioning and configuration-governance approach.
    
12.  Proposed API contract outline.
    
13.  Database migration impact.
    
14.  Security and authorisation considerations.
    
15.  Gaps against the agreed PSV business lifecycle.
    
16.  Implementation dependencies.
    
17.  Phased implementation plan.
    
18.  Risks and unresolved business decisions.
    
Clearly separate:
*   Existing capabilities.
    
*   Proposed changes.
    
*   Assumptions.
    
*   Open decisions.
    
*   Items requiring approval.
    
Wait for approval before major implementation.

* * *

24. FINAL ARCHITECTURAL OBJECTIVE
=================================

Deliver an extensible, API-first, client-configurable OptimaFY PSV platform.
The platform must allow:
*   Multiple clients.
    
*   Multiple agreements and service configurations per client.
    
*   Different workflows for different clients and services.
    
*   Dynamic JSON-based check definitions.
    
*   Multilingual check metadata and applicant data.
    
*   Dynamic case check records.
    
*   Reusable developer-implemented validation capabilities.
    
*   Administrator-configurable validation rules.
    
*   Record-level validation and verification.
    
*   Parallel processing.
    
*   Client-specific insufficiency and revalidation policies.
    
*   Case-level QA.
    
*   Optional or mandatory client review.
    
*   Configurable report generation and delivery.
    
*   Controlled finalisation and appeals.
    
*   Future dynamic IMS_UI integration.
    
**The final design must separate platform capabilities from client-specific business agreements.**
The platform should provide reusable engines and business capabilities. Client and agreement configurations should determine which capabilities are used and how the business process executes.
New checks, fields, validation configurations, client agreements and workflow variations should be introduced through governed configuration wherever possible, without requiring check-specific or client-specific application code.
A genuinely new algorithm or business capability may require controlled developer implementation.
**Start with discovery. Understand the existing solution. Propose the target architecture. Obtain approval. Then implement incrementally.**