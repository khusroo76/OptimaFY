OptimaFY – Business Process Document
====================================

| Document Attribute | Value |
| --- | --- |
| Organisation | Optimum-KSA |
| Product | OptimaFY |
| Business Domain | Professional Services Verification (PSV) |
| Document Type | Business Process Document |
| Version | 1.0 |
| Status | Draft – Pending Business Review |
| Owner | Optimum-KSA |
| Last Updated | 29 November 2026 |

* * *

Document Purpose
----------------

This document defines the end-to-end business processes of OptimaFY, a back-office platform designed to manage Professional Services Verification (PSV).
It establishes the business lifecycle of a PSV application, including application intake, validation, insufficiency management, verification execution, quality assurance, report generation, case finalisation and appeals.
This document is intended for business stakeholders, operations teams, supervisors, business analysts, solution architects and development teams.

> **Review notice:** This is a working business-process specification. Business stakeholders are requested to review the processes, validate the assumptions and provide comments before formal approval.

Table of Contents
-----------------

[[_TOC_]]

* * *

1. Business Objectives
======================

OptimaFY aims to provide a structured and controlled environment for PSV operations.
The primary objectives are:
1.  Standardise PSV application processing across different intake channels.
    
2.  Enable independent validation and verification of individual records.
    
3.  Support parallel execution of verification activities.
    
4.  Enable workload-based automatic assignment and manual allocation.
    
5.  Manage applicant insufficiencies and document corrections.
    
6.  Maintain complete verification evidence and audit history.
    
7.  Establish case-level quality assurance.
    
8.  Generate consolidated PSV reports.
    
9.  Support controlled case finalisation and read-only access.
    
10.  Support appeals through linked child cases.
    

2. Business Scope
=================

The OptimaFY business process includes the following capabilities:
1.  Case Intake and Registration.
    
2.  Application and Record Validation.
    
3.  Insufficiency Management.
    
4.  Verification Work Management.
    
5.  Evidence and Findings Management.
    
6.  Case-level Quality Assurance.
    
7.  Draft and Final Report Management.
    
8.  Case Finalisation.
    
9.  Appeal Management.
    
10.  Work Assignment and Operational Management.
    
11.  Notifications and Communication.
    
12.  Case History and Audit Management.
    

3. Core Business Concepts
=========================

3.1 PSV Case
------------

A PSV Case represents a complete verification request for an individual.
It contains applicant information, submitted documents, verification requirements, work items, evidence, findings, QA decisions and reports.
A case is the primary business container in OptimaFY.

3.2 Verification Category
-------------------------

A verification category groups related verification requirements.
Examples:
*   Education.
    
*   Employment.
    
*   Professional Registration.
    
*   Medical Logbook.
    
*   Character Certificate.
    
*   Other profession-specific verification categories.
    
Categories provide logical grouping for navigation, reporting and operational visibility.

3.3 Verification Check
----------------------

A Verification Check represents an independently verifiable record within a verification category.
Examples:
| Category | Individual verification checks |
| --- | --- |
| Education | Bachelor's Degree, Master's Degree |
| Employment | Hospital A, Hospital B, Hospital C |
| Professional | Registration 1, Registration 2 |
| Logbook | Individual logbook record |
| Character | Character Certificate |
Each independently verifiable record is processed separately.

3.4 Work Item
-------------

A Work Item represents an actionable unit of operational work.
Validation and verification activities are managed independently at record level.
Each work item maintains its own:
*   Unique identifier.
    
*   Parent case reference.
    
*   Verification check reference.
    
*   Assignment.
    
*   Workflow status.
    
*   Activity history.
    
*   Supporting evidence, where applicable.
    

3.5 Evidence and Findings
-------------------------

Evidence represents information collected to support a verification activity.
Findings represent the conclusions recorded by the Verification Agent based on the collected evidence.
Evidence and findings must remain traceable to their respective verification checks and tasks.

4. Case Intake and Registration
===============================

4.1 Intake Channels
-------------------

OptimaFY supports three application intake channels.

### A. Co-branded Applicant Portal

Applicants directly submit their PSV applications through the co-branded portal.

### B. API Integration

External integrated systems submit PSV applications through the published integration APIs.

### C. Internal Data Entry

Authorised internal agents or corporate users create applications through IMS_UI.

4.2 Common Case Registration
----------------------------

Regardless of the intake channel, all applications must enter a common case registration process.
The system must:
1.  Receive the application.
    
2.  Capture applicant information.
    
3.  Capture submitted documents.
    
4.  Identify the applicable verification categories.
    
5.  Identify individual verification checks.
    
6.  Classify checks as Mandatory or Additional.
    
7.  Register the PSV Case.
    
8.  Create the corresponding validation work items.
    
All intake channels must produce a consistent business case structure.

5. Verification Check Classification
====================================

Each verification check must be classified as one of the following:
| Classification | Description |
| --- | --- |
| Mandatory | A verification check required as part of the application requirements |
| Additional | An additional verification check requested by the client or business |

5.1 Common Processing Rules
---------------------------

Mandatory and Additional checks follow exactly the same business lifecycle.
The classification is used for:
*   Business identification.
    
*   Case visibility.
    
*   Operational dashboards.
    
*   Work queues.
    
*   Reporting.
    
*   Client-specific reporting requirements.
    
The classification does not change:
*   Validation rules.
    
*   Work assignment.
    
*   Verification execution.
    
*   Insufficiency management.
    
*   QA processing.
    
*   Case outcome calculation.
    
*   Finalisation and locking.
    
All checks must complete their applicable processing before the case proceeds to case-level QA.

6. Application Validation
=========================

6.1 Validation Objective
------------------------

Validation ensures that each submitted verification record contains the necessary information and supporting documents required to initiate verification.
Validation is performed independently for each verification check.

6.2 Validation Work Item Creation
---------------------------------

During case registration, the system creates a separate Validation Work Item for every independently verifiable record.
Example:
An application containing:
*   Bachelor's Degree.
    
*   Master's Degree.
    
*   Employment at Hospital A.
    
*   Employment at Hospital B.
    
*   Professional Registration.
    
Will generate five independent Validation Work Items.

6.3 Validation Assignment
-------------------------

Validation assignment operates at individual work-item level.
Different Validation Agents may validate different records within the same PSV Case.
The system supports:
*   Automatic assignment.
    
*   Manual assignment.
    
*   Reassignment by authorised supervisory users.
    
*   Workload monitoring.
    
*   Assignment history.
    

6.4 Validation Outcomes
-----------------------

A Validation Work Item can produce one of two validation decisions.

### Sufficient

The submitted information and documents satisfy the applicable validation requirements.
When sufficient:
1.  The validation result is recorded.
    
2.  The validation item is marked Sufficient.
    
3.  The system automatically creates the corresponding Verification Task.
    
4.  The Verification Task becomes eligible for assignment.
    

### Insufficient

The submitted information or documents require correction or additional information.
When insufficient:
1.  The validation item is marked Insufficient.
    
2.  A new Insufficiency Record is created.
    
3.  The applicant is notified.
    
4.  The affected validation item waits for the applicant's response.
    
5.  Upon receiving a response, the item enters revalidation.
    

6.5 Partial Validation Progression
----------------------------------

Validation must support partial progression.
An insufficiency affecting one record must not unnecessarily block other independent records.
Example:
| Verification check | Validation result | Next action |
| --- | --- | --- |
| Bachelor's Degree | Sufficient | Create verification task |
| Master's Degree | Insufficient | Applicant correction |
| Hospital A | Sufficient | Create verification task |
| Hospital B | Sufficient | Create verification task |
| Professional Registration | Insufficient | Applicant correction |
The sufficient records can continue to verification while the other records remain in the insufficiency process.

7. Insufficiency Management
===========================

7.1 Definition
--------------

An Insufficiency represents a specific deficiency identified during validation that requires applicant action.
Each insufficiency must be maintained as a separate business record.

7.2 Insufficiency Creation
--------------------------

Whenever a Validation Work Item is marked Insufficient, the system creates a new Insufficiency Record.
An insufficiency record should capture:
*   Insufficiency identifier.
    
*   Parent case.
    
*   Affected verification check.
    
*   Related validation work item.
    
*   Insufficiency reason.
    
*   Description.
    
*   Required correction.
    
*   Supporting documents.
    
*   Creation timestamp.
    
*   Applicant communication history.
    
*   Resolution outcome.
    

7.3 Multiple Insufficiencies
----------------------------

A single validation work item may have multiple insufficiency records over its lifecycle.
If a record becomes Insufficient again after revalidation, the system creates a new insufficiency record rather than reopening or overwriting the previous record.
Previous insufficiencies remain available for historical reference and audit.

7.4 Applicant Response and Revalidation
---------------------------------------

When the applicant submits the requested correction:
1.  The response is associated with the relevant insufficiency.
    
2.  Submitted documents and information are recorded.
    
3.  The affected Validation Work Item returns for revalidation.
    
4.  The Validation Agent evaluates the new submission.
    
5.  The item is marked Sufficient or Insufficient.
    
The process may repeat until the validation requirement is satisfied or the case reaches an applicable business exception.

8. Verification Management
==========================

8.1 Verification Task Creation
------------------------------

A Verification Task is created only after its corresponding Validation Work Item has been marked Sufficient.
Verification tasks must not be created during initial case registration.
Each Verification Task has a direct relationship with its corresponding verification check and validation work item.

8.2 Parallel Verification Execution
-----------------------------------

Verification tasks operate independently.
Different Verification Agents may process different tasks within the same case simultaneously.
The system must support:
*   Independent assignment.
    
*   Independent execution.
    
*   Independent evidence collection.
    
*   Independent findings.
    
*   Independent submission.
    
*   Independent QA rework.
    
Completion of one verification task must not require other unrelated tasks to finish.

8.3 Verification Activities
---------------------------

Verification activities may include:
*   Educational institution verification.
    
*   Professional registration verification.
    
*   Employment verification.
    
*   Logbook verification.
    
*   Character certificate verification.
    
*   Other applicable professional checks.
    
The Verification Agent performs the applicable verification activities and records supporting evidence and findings.

8.4 Verification Outcomes
-------------------------

Every completed verification check must have one of three business outcomes.
| Outcome | Meaning |
| --- | --- |
| Positive | Verification was successfully established |
| Negative | Verification produced an adverse result |
| Unable to Verify (UTV) | Verification could not establish a conclusive result |
These three outcomes are the standard business result values for both individual checks and the overall case.

8.5 UTV Handling
----------------

UTV is a valid and completed verification outcome.
When a Verification Agent records UTV:
1.  The agent records the reason.
    
2.  Supporting evidence is retained.
    
3.  The verification task is marked Completed.
    
4.  The UTV outcome participates in case-level outcome aggregation.
    
5.  The case may proceed to QA once all checks have completed their required processing.
    
UTV does not automatically trigger another verification attempt.

9. Revalidation During Verification
===================================

9.1 Revalidation Trigger
------------------------

A Verification Agent may identify an issue indicating that the original application information or supporting documents require correction.
When this happens, the original validation must be reopened.

9.2 Business Process
--------------------

1.  The Verification Agent identifies the issue.
    
2.  The related Validation Work Item is reopened.
    
3.  The dependent Verification Task is suspended.
    
4.  The validation item returns for revalidation.
    
5.  If necessary, a new Insufficiency Record is created.
    
6.  The applicant provides the requested correction.
    
7.  The Validation Agent revalidates the record.
    
8.  Once the item becomes Sufficient, the existing Verification Task is reactivated.
    

9.3 Evidence Preservation
-------------------------

Previously collected verification evidence must be retained.
The system must preserve:
*   Existing evidence.
    
*   Existing findings.
    
*   Previous verification activities.
    
*   Original assignment.
    
*   Task history.
    
Retained evidence is not automatically considered valid after revalidation.
The Verification Agent must reassess its validity and relevance before continuing.

9.4 Assignment Continuity
-------------------------

When the suspended task becomes eligible again, it returns to the original Verification Agent.
If the original agent is unavailable or no longer eligible:
*   The task enters a Supervisor exception queue.
    
*   A Supervisor may reassign it.
    
*   The reassignment reason must be recorded.
    
*   Full assignment history must be preserved.
    
The system must not silently allocate the task to another agent.

10. Case-Level Status Aggregation
=================================

10.1 Aggregation Principle
--------------------------

Individual validation and verification activities are tracked at work-item level.
The overall case lifecycle is determined through aggregation of the individual work-item states and applicable business conditions.
The system must not assume that the latest work-item status represents the overall case status.

10.2 Case Readiness for QA
--------------------------

The case becomes eligible for QA only when all verification checks have completed their required processing.
This applies equally to:
*   Mandatory checks.
    
*   Additional checks.
    
A case must not proceed to QA while any required validation, verification, insufficiency or verification rework activity remains outstanding.

11. Case Outcome Calculation
============================

11.1 Outcome Model
------------------

The overall case outcome is automatically calculated by the system.
The three possible case outcomes are:
*   Positive.
    
*   Negative.
    
*   Unable to Verify (UTV).
    

11.2 Outcome Aggregation Priority
---------------------------------

The agreed precedence is:
1.  **Negative:** If at least one check has a Negative outcome, the overall case outcome is Negative.
    
2.  **UTV:** If no check is Negative, but at least one check has a UTV outcome, the overall case outcome is UTV.
    
3.  **Positive:** The overall case outcome is Positive only when all checks have Positive outcomes.
    

11.3 Examples
-------------

| Individual check outcomes | Overall case outcome |
| --- | --- |
| Positive, Positive, Positive | Positive |
| Positive, UTV, Positive | UTV |
| Positive, Negative, Positive | Negative |
| Negative, UTV, Positive | Negative |
All Mandatory and Additional checks participate equally in this calculation.

11.4 Separation of Business Dimensions
--------------------------------------

The following concepts must remain separate:
| Dimension | Purpose | Examples |
| --- | --- | --- |
| Work status | Tracks operational progress | Assigned, In Progress, Suspended, Completed |
| Verification outcome | Tracks verification result | Positive, Negative, UTV |
| Case status | Tracks overall case lifecycle | Validation, Verification, QA, Finalised |
| Case outcome | Tracks consolidated result | Positive, Negative, UTV |
| Report status | Tracks report lifecycle | Draft, QA Approved, Final |

12. Quality Assurance – Case Level
==================================

12.1 QA Objective
-----------------

Quality Assurance is performed at the complete PSV Case level.
QA is responsible for reviewing both:
*   The verification checks and their supporting evidence.
    
*   The consolidated PSV report.
    
QA is not limited to checking individual Verification Agent submissions.

12.2 QA Entry Conditions
------------------------

A case becomes eligible for QA when:
1.  All verification checks have completed their required processing.
    
2.  All relevant verification outcomes have been recorded.
    
3.  All required evidence and findings are available.
    
4.  No outstanding validation or verification rework is preventing case progression.
    

12.3 Draft Report Preparation
-----------------------------

Once the case becomes eligible for QA:
1.  The system aggregates the verification outcomes.
    
2.  The consolidated draft report is prepared.
    
3.  The case and draft report are made available to QA.
    

12.4 QA Review Activities
-------------------------

QA reviews:
*   Applicant and case information.
    
*   All verification checks.
    
*   Verification outcomes.
    
*   Supporting evidence.
    
*   Findings and conclusions.
    
*   Consistency between evidence and outcomes.
    
*   Completeness and accuracy of the draft report.
    
*   Compliance with applicable business requirements.
    

12.5 QA Decisions
-----------------

QA may take one of two actions.

### Approve

The complete case and draft report are accepted.
The case becomes eligible for final report generation.

### Return for Correction

QA identifies one or more issues requiring correction.
The case returns for targeted rework.

12.6 Targeted QA Rework
-----------------------

QA operates at case level, but its findings can target individual verification tasks.
Example:
| Verification task | QA decision |
| --- | --- |
| Bachelor's Degree | Approved |
| Master's Degree | Approved |
| Hospital A | Returned |
| Hospital B | Approved |
| Professional Registration | Approved |
Only the Hospital A task returns for correction.
The other approved verification results remain approved and are not unnecessarily repeated.

12.7 QA Rework Assignment
-------------------------

Returned verification tasks go back to their original Verification Agents by default.
The original agent:
1.  Reviews the QA findings.
    
2.  Corrects the identified issues.
    
3.  Updates evidence or findings.
    
4.  Resubmits the task.
    
After rework, the system regenerates the consolidated draft report and submits the case for another QA review.
Previously approved tasks retain their approval history.

13. Final Report Generation and Case Finalisation
=================================================

13.1 Final Report Generation
----------------------------

QA approval does not automatically generate the final report.
Following QA approval, an authorised user explicitly initiates final report generation.

13.2 Finalisation Process
-------------------------

1.  QA approves the complete case and draft report.
    
2.  The case becomes eligible for final report generation.
    
3.  An authorised user initiates final report generation.
    
4.  The final report is produced under the original PSV Case number.
    
5.  The system records the finalisation details.
    
6.  The entire PSV Case becomes read-only.
    

13.3 Read-only Case
-------------------

After successful finalisation, the entire case is locked.
This includes:
*   Applicant information.
    
*   Verification categories and checks.
    
*   Validation records.
    
*   Insufficiency records.
    
*   Verification tasks.
    
*   Evidence.
    
*   Findings.
    
*   Assignments.
    
*   QA reviews.
    
*   Reports.
    
*   Case history.
    
The original case number remains unchanged.
The finalised case and its report remain available for reference and audit.

13.4 Post-finalisation Corrections
----------------------------------

Post-finalisation corrections are handled according to the applicable client agreement.
Depending on the agreement, the business may choose:
*   Controlled correction of the original case.
    
*   Creation of a new linked case.
    
*   Another agreed report amendment process.
    
The original report and audit history must remain preserved.

14. Appeal Management
=====================

14.1 Appeal Concept
-------------------

An Appeal Case is a child case created under an original PSV Case.
It allows an applicant or client to challenge one or more specific verification check outcomes.
Appeals are not processed by reopening the original finalised case.
The original case remains read-only.

14.2 Parent-Child Relationship
------------------------------

Each Appeal Case must maintain a relationship with its original PSV Case.
Illustrative example:
*   Original PSV Case: PSV-1001
    
*   Appeal 01: PSV-1001-APL-01
    
*   Appeal 02: PSV-1001-APL-02
    
*   Appeal 03: PSV-1001-APL-03
    
The appeal identifiers are illustrative. The final numbering convention will be established during detailed design.

14.3 Multiple Appeals
---------------------

OptimaFY must support multiple Appeal Cases under one original PSV Case.
However, the actual eligibility and permitted number of appeals depend on the applicable client agreement.
The system must preserve every appeal and its outcome independently.

14.4 Appeal Scope
-----------------

Appeals operate at individual verification check level.
An Appeal Case must identify one or more specific checks being challenged.
The entire PSV Case is not appealed as one undifferentiated unit.

14.5 Repeated Appeals
---------------------

The same verification check may be appealed more than once, subject to client agreement and applicable appeal eligibility rules.
Each appeal must have its own:
*   Appeal reference.
    
*   Appeal reason.
    
*   Supporting evidence.
    
*   Assessment.
    
*   Revalidation activities.
    
*   Verification outcomes.
    
*   QA decision.
    
*   Appeal report.
    
*   Appeal history.
    
Previous appeal decisions must never be overwritten.

14.6 Selective Revalidation
---------------------------

Only the checks included in the appeal are processed again.
Other original verification results are carried forward into the appeal's consolidated report.
Example:
| Original verification check | Original result | Appeal treatment |
| --- | --- | --- |
| Bachelor's Degree | Positive | Carry forward |
| Master's Degree | Negative | Revalidate |
| Hospital A | Positive | Carry forward |
| Hospital B | UTV | Revalidate |
| Professional Registration | Positive | Carry forward |

14.7 Carried-forward Results
----------------------------

Carried-forward verification results must retain their original provenance.
This includes:
*   Original verification task reference.
    
*   Original outcome.
    
*   Original evidence.
    
*   Original findings.
    
*   Original QA approval history.
    
They must not be represented as newly performed verification activities.

14.8 Appeal Processing
----------------------

The Appeal Case follows the applicable business lifecycle for its selected checks.
The process includes:
1.  Appeal registration.
    
2.  Appeal eligibility assessment.
    
3.  Identification of appealed checks.
    
4.  Validation and revalidation, where required.
    
5.  Verification execution.
    
6.  Evidence and findings management.
    
7.  Case-level QA.
    
8.  Appeal report generation.
    
9.  Appeal finalisation.
    
The same three verification outcomes and case-level aggregation rules apply to Appeal Cases, using the appealed results together with carried-forward results.

15. Work Assignment and Allocation
==================================

15.1 Assignment Granularity
---------------------------

Automatic assignment operates at individual task/work-item level.
The system does not require an entire case to be allocated to one agent.

15.2 Automatic Assignment
-------------------------

The assignment capability should consider:
*   Agent eligibility.
    
*   Required skills.
    
*   Team membership.
    
*   Availability.
    
*   Current workload.
    
*   Capacity.
    
*   Priority and SLA.
    
*   Continuity of ownership.
    
For the initial implementation, a simple least-loaded eligible-agent strategy is a reasonable starting point.

15.3 Manual Assignment
----------------------

Authorised supervisory users may:
*   View unassigned work.
    
*   View agent workloads.
    
*   Assign individual work items.
    
*   Reassign existing work.
    
*   Override automatic allocation.
    
*   Manage exceptions.
    
Manual reassignment must record the reason and assignment history.

15.4 Ownership Continuity
-------------------------

For suspended verification tasks and QA rework, the original Verification Agent remains the default owner.
Reassignment is handled through an explicit supervisory exception process.

16. Notifications and Communication
===================================

Notifications are generated in response to relevant business events.
Examples include:
*   Case registration.
    
*   Insufficiency raised.
    
*   Applicant response received.
    
*   Insufficiency resolved.
    
*   Verification activity updates, where applicable.
    
*   QA return.
    
*   QA approval.
    
*   Final report availability.
    
*   Appeal registration.
    
*   Appeal outcome.
    
Notification management should maintain separate records for:
*   Notification event.
    
*   Notification record.
    
*   Delivery attempt.
    
*   Delivery status.
    
The system should support configurable notification channels and delivery retry handling.

17. Audit and Business History
==============================

OptimaFY must maintain a traceable history of business activities.
Audit history should include:
*   Case creation and updates.
    
*   Validation decisions.
    
*   Insufficiency creation and resolution.
    
*   Applicant responses.
    
*   Verification activities.
    
*   Evidence submissions.
    
*   Findings.
    
*   Work assignments and reassignments.
    
*   QA reviews and decisions.
    
*   Report generation.
    
*   Finalisation.
    
*   Appeals and appeal outcomes.
    
Historical records must remain available according to the applicable retention and access policies.

18. Business Process Principles
===============================

The following principles govern the OptimaFY business process:
1.  A PSV Case is the primary business container.
    
2.  Every independently verifiable record is represented separately.
    
3.  Validation is performed at record level.
    
4.  Verification is performed at record level.
    
5.  Verification execution supports parallel processing.
    
6.  Verification tasks are created only after validation becomes Sufficient.
    
7.  Insufficiencies affect only relevant records and dependent activities.
    
8.  Every insufficiency occurrence creates a new insufficiency record.
    
9.  Revalidation suspends the dependent verification task.
    
10.  Existing verification evidence is retained and reassessed.
    
11.  Original Verification Agent ownership is preserved by default.
    
12.  QA is performed at case level.
    
13.  QA findings can target individual verification tasks.
    
14.  Final report generation requires QA approval and an explicit authorised action.
    
15.  Finalisation locks the complete case.
    
16.  Appeals are independent child cases.
    
17.  Appeals are limited to specific verification checks.
    
18.  Previous reports and appeal histories remain preserved.
    
19.  Mandatory and Additional checks follow the same lifecycle.
    
20.  Case outcome is calculated using the agreed outcome precedence.
    

19. Confirmed Business Decisions
================================

| No. | Business area | Confirmed decision |
| --- | --- | --- |
| 1 | Work-item granularity | Record-level |
| 2 | Validation execution | Record-level |
| 3 | Validation assignment | Item-level |
| 4 | Verification execution | Parallel |
| 5 | Verification task creation | Only after validation is Sufficient |
| 6 | Insufficiency handling | Partial progression |
| 7 | Revalidation after verification discovery | Reopen original validation item |
| 8 | Repeated insufficiency | Create a new insufficiency record |
| 9 | Verification during revalidation | Suspend dependent task |
| 10 | Evidence during suspension | Retain existing evidence |
| 11 | Verification reactivation | Reuse existing task |
| 12 | Verification ownership | Original agent by default |
| 13 | QA review | Case-level |
| 14 | QA findings | Task-level |
| 15 | QA rework | Only affected tasks |
| 16 | QA rework assignment | Original Verification Agent |
| 17 | Verification outcomes | Positive, Negative, UTV |
| 18 | UTV handling | Valid completed outcome |
| 19 | Case outcome | System-calculated |
| 20 | Outcome precedence | Negative → UTV → Positive |
| 21 | Check classification | Mandatory and Additional |
| 22 | Classification impact | Visibility and reporting only |
| 23 | Final report | Explicit authorised generation after QA approval |
| 24 | Finalised case | Entire case read-only |
| 25 | Post-finalisation correction | Based on client agreement |
| 26 | Appeal structure | Child case under original PSV Case |
| 27 | Multiple appeals | Supported, subject to client agreement |
| 28 | Appeal scope | Specific verification checks |
| 29 | Repeated appeal of same check | Supported, subject to client agreement |
| 30 | Non-appealed checks | Carry forward original results |

20. Items Requiring Further Business Definition
===============================================

The following areas require additional business review and decisions before this document becomes the final approved business specification.
| ID | Subject | Required business clarification |
| --- | --- | --- |
| BP-001 | Case registration | How are applicable verification checks determined from profession, package and client requirements? |
| BP-002 | Status transitions | What are the complete statuses and permitted transitions for cases, validation, insufficiency, verification, QA and appeals? |
| BP-003 | Verification outcomes | What are the detailed business rules and evidence requirements for Positive, Negative and UTV? |
| BP-004 | Appeal eligibility | What are the eligibility conditions, deadlines, limits and client-specific rules? |
| BP-005 | Case cancellation | How should cases be cancelled or withdrawn at different processing stages? |
| BP-006 | Applicant non-response | What are the response deadlines, reminders, escalation rules and final treatment of unresponsive cases? |
| BP-007 | Assignment exceptions | What are the agent availability, workload, capacity and supervisor escalation rules? |
| BP-008 | Reporting | What are the report templates, content, versioning and delivery requirements? |
| BP-009 | Post-finalisation correction | What controlled correction mechanisms are permitted under each client agreement? |
| BP-010 | Roles and permissions | What roles, responsibilities, approval powers and data access scopes are required? |

21. Business Review and Approval
================================

21.1 Review Instructions
------------------------

Business reviewers are requested to:
1.  Review the end-to-end process.
    
2.  Validate that the described workflow reflects actual PSV operations.
    
3.  Confirm that the business rules are correct.
    
4.  Identify missing scenarios and exceptions.
    
5.  Review the confirmed decisions.
    
6.  Provide answers or recommendations for the open items.
    
7.  Identify any client-specific variations.
    

21.2 Review Log
---------------

| Review ID | Section / Topic | Reviewer Comment | Proposed Change | Status | Owner |
| --- | --- | --- | --- | --- | --- |
| REV-001 |  |  |  | Open |  |
| REV-002 |  |  |  | Open |  |
| REV-003 |  |  |  | Open |  |
| REV-004 |  |  |  | Open |  |
Suggested review statuses: Open, Under Discussion, Accepted, Rejected, Incorporated.

21.3 Approval Record
--------------------

| Role | Name | Decision | Date | Comments |
| --- | --- | --- | --- | --- |
| Business Owner |  | Pending |  |  |
| Operations Representative |  | Pending |  |  |
| PSV Subject Matter Expert |  | Pending |  |  |
| Product Owner |  | Pending |  |  |

21.4 Change History
-------------------

| Version | Date | Description | Author |
| --- | --- | --- | --- |
| 1.0 | 29-Nov-2026 | Initial consolidated business process document for business review | Optimum-KSA |

* * *

**Document End**