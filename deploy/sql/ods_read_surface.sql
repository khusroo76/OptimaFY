/* =============================================================================
   OptimaFY - ODS read surface
   -----------------------------------------------------------------------------
   R8 of docs/wiki/12-Target-Architecture-and-Gap-Analysis.md (section C2,
   "ODS read surface"). This is the sanctioned, read-only way to read the
   operational data store: the shared `OptimaFY` database is the ODS (D2), the
   reporting ETL and OptimaQB are its only readers, and they read views - never
   base tables.

   What this file creates
     dbo.vw_CaseStatus             one row per case: stage, status, portal
                                   status, key timestamps, last-change watermark
     dbo.vw_CaseDocumentState      one row per stored document (follow-up
                                   evidence metadata)
     dbo.vw_CaseSlaState           one row per SLA clock
     dbo.vw_CaseInsufficiencyState one row per insufficiency
     + four covering indexes for the per-event point lookup, the reconcile
       watermark scan and the reporting ETL

   Rules this surface obeys
     1. Views only. The tables belong to the engines' own DbContexts; this script
        never creates, alters or drops a table.
     2. Read-only. No INSERT/UPDATE/DELETE and no write path of any kind.
     3. The numeric Id columns are authoritative - they are the byte values the
        engines persist and the enums must never be renumbered. The *Name
        columns are a convenience projection of those same values for readers
        that should not carry an enum table; if an enum gains a member, add the
        CASE arm here in the same commit.
     4. No applicant contact data (name, email, phone, locale) and no
        StoragePath in any view: the client-facing cache must never carry PII
        (Q14), and an internal file path is not part of a read contract.
     5. Not schema-bound, so an engine can still evolve its own tables.
     6. Every view exposes a LastChangedAt watermark so the OptimaQB reconcile
        can sweep "what changed since" without scanning base tables.
     7. Stage 6 is Finalised (formerly SentToCsg) and status 31 is
        AwaitingFinalisation (formerly AwaitingCsgAck). C0 removed the CSG
        handover but kept every numeric value, so no stored row is renumbered
        and no historical report changes meaning.

   Preconditions
     * the shared `OptimaFY` database exists and every engine has created its
       tables (R1 - one database). On today's per-service dev databases the five
       source tables do not live together and this script stops.
     * run as a login allowed to CREATE VIEW and CREATE INDEX (the DDL login).

   Idempotent: safe to re-run. Views are CREATE OR ALTER; indexes are guarded.
   Apply with:
     sqlcmd -S <server> -d OptimaFY -b -i deploy/sql/ods_read_surface.sql
   Grant the reader afterwards with deploy/sql/ods_read_login.sql.
   ============================================================================= */

:on error exit

SET NOCOUNT ON;
GO

IF OBJECT_ID(N'dbo.Cases', N'U') IS NULL
   OR OBJECT_ID(N'dbo.Insufficiencies', N'U') IS NULL
   OR OBJECT_ID(N'dbo.InsufficiencyAttempts', N'U') IS NULL
   OR OBJECT_ID(N'dbo.InsufficiencyFollowUpEvidence', N'U') IS NULL
   OR OBJECT_ID(N'dbo.SlaTimers', N'U') IS NULL
BEGIN
    THROW 50000, N'The ODS read surface needs dbo.Cases, dbo.Insufficiencies, dbo.InsufficiencyAttempts, dbo.InsufficiencyFollowUpEvidence and dbo.SlaTimers in ONE database (R1). The per-service dev databases keep them apart - point every engine at the shared database first, or apply this script where all five tables exist.', 1;
END;
GO

/* -----------------------------------------------------------------------------
   dbo.vw_CaseStatus - the case exactly as its owner engine persists it.
   PortalStatusId is the value the IMS portal shows
   (CaseStatusCatalog.ToPortalStatus): Pending -> 2 (Pending Action Required),
   Finalised / HandedToQa -> 3 (Closed), everything else -> 1 (In Progress).
   -------------------------------------------------------------------------- */
CREATE OR ALTER VIEW dbo.vw_CaseStatus
AS
SELECT
    cases.Id                                            AS CaseId,
    cases.ReferenceNumber,
    cases.CustomerId,
    cases.ApplicantId,
    cases.Stage                                         AS StageId,
    CAST(CASE cases.Stage
             WHEN 1 THEN N'Submitted'
             WHEN 2 THEN N'InProgress'
             WHEN 3 THEN N'Pending'
             WHEN 4 THEN N'UnderReview'
             WHEN 5 THEN N'Sufficient'
             WHEN 6 THEN N'Finalised'
             WHEN 7 THEN N'HandedToQa'
         END AS nvarchar(40))                           AS StageName,
    cases.Status                                        AS StatusId,
    CAST(CASE cases.Status
             WHEN 0  THEN N'None'
             WHEN 1  THEN N'AgentReview'
             WHEN 2  THEN N'ParallelChecksRunning'
             WHEN 3  THEN N'AggregationPending'
             WHEN 4  THEN N'Aggregated'
             WHEN 11 THEN N'InsufficiencyIdentified'
             WHEN 12 THEN N'RaisedToApplicant'
             WHEN 13 THEN N'FollowUp1Issued'
             WHEN 14 THEN N'FollowUp2Issued'
             WHEN 15 THEN N'ResponseReceived'
             WHEN 16 THEN N'Resolved'
             WHEN 17 THEN N'Returned'
             WHEN 18 THEN N'FulfilmentUnsuccessful'
             WHEN 21 THEN N'CorrectionsReceived'
             WHEN 31 THEN N'AwaitingFinalisation'
         END AS nvarchar(40))                           AS StatusName,
    CAST(CASE
             WHEN cases.Stage IN (6, 7) THEN 3
             WHEN cases.Stage = 3       THEN 2
             ELSE 1
         END AS tinyint)                                AS PortalStatusId,
    CAST(CASE
             WHEN cases.Stage IN (6, 7) THEN N'Closed'
             WHEN cases.Stage = 3       THEN N'PendingActionRequired'
             ELSE N'ApplicationInProgress'
         END AS nvarchar(40))                           AS PortalStatusName,
    cases.Outcome                                       AS ValidationOutcomeId,
    cases.ReportOutcome                                 AS ReportOutcomeId,
    cases.OwnerAgentId,
    cases.SubmittedAt,
    cases.ActivatedAt,
    cases.ChecksStartedAt,
    cases.LastTransitionAt,
    cases.ClosedAt,
    cases.InsufficiencyRaisedAt,
    cases.LastTransitionAt                              AS LastChangedAt
FROM dbo.Cases AS cases;
GO


/* -----------------------------------------------------------------------------
   dbo.vw_CaseDocumentState - the document state of a case.
   A "document" today is a file kept against a follow-up attempt
   (Insufficiency:EvidencePath on disk, metadata in the row); the case itself
   carries no document collection yet. StoragePath is deliberately absent: it is
   an internal filesystem path, not something a reader outside the engine needs.
   One row per document; a case with five files appears five times.
   -------------------------------------------------------------------------- */
CREATE OR ALTER VIEW dbo.vw_CaseDocumentState
AS
SELECT
    insuff.CaseId                                      AS CaseId,
    evidence.Id                                        AS DocumentId,
    evidence.InsufficiencyId,
    evidence.AttemptId,
    attempts.AttemptNumber,
    attempts.Channel                                   AS AttemptChannelId,
    evidence.FileName,
    evidence.ContentType,
    evidence.SizeBytes,
    CAST(CASE WHEN evidence.ContentType LIKE N'image/%' THEN 1 ELSE 0 END AS bit) AS IsImage,
    evidence.UploadedBy,
    evidence.UploadedAt,
    insuff.Status                                      AS InsufficiencyStatusId,
    insuff.ReferenceNumber,
    evidence.UploadedAt                                AS LastChangedAt
FROM dbo.InsufficiencyFollowUpEvidence AS evidence
INNER JOIN dbo.Insufficiencies AS insuff
        ON insuff.Id = evidence.InsufficiencyId
LEFT JOIN dbo.InsufficiencyAttempts AS attempts
       ON attempts.Id = evidence.AttemptId;
GO

/* -----------------------------------------------------------------------------
   dbo.vw_CaseSlaState - one row per SLA clock (validation in working hours,
   insufficiency in working days).
   Elapsed time is NOT computed here: it needs the working-day calendar
   (IWorkingDayCalendar), so the raw clock fields are exposed and the reader
   derives elapsed/remaining with the same arithmetic the engines use.
   -------------------------------------------------------------------------- */
CREATE OR ALTER VIEW dbo.vw_CaseSlaState
AS
SELECT
    timers.CaseId                                      AS CaseId,
    timers.Id                                          AS SlaTimerId,
    timers.ReferenceNumber,
    timers.Kind                                        AS SlaKindId,
    CAST(CASE timers.Kind
             WHEN 1 THEN N'Validation'
             WHEN 2 THEN N'Insufficiency'
         END AS nvarchar(40))                          AS SlaKindName,
    timers.State                                       AS ClockStateId,
    CAST(CASE timers.State
             WHEN 1 THEN N'Running'
             WHEN 2 THEN N'Paused'
             WHEN 3 THEN N'Expired'
             WHEN 4 THEN N'Closed'
         END AS nvarchar(40))                          AS ClockStateName,
    timers.Band                                        AS BandId,
    CAST(CASE timers.Band
             WHEN 0 THEN N'Green'
             WHEN 1 THEN N'Amber'
             WHEN 2 THEN N'Red'
             WHEN 3 THEN N'Purple'
             WHEN 4 THEN N'Black'
         END AS nvarchar(40))                          AS BandName,
    timers.StartedAt,
    timers.ConsumedMinutes,
    timers.RunningSince,
    timers.PausedAt,
    timers.ExpiredAt,
    timers.ClosedAt,
    timers.LastEvaluatedAt,
    timers.LastEvaluatedAt                             AS LastChangedAt
FROM dbo.SlaTimers AS timers;
GO

/* -----------------------------------------------------------------------------
   dbo.vw_CaseInsufficiencyState - one row per insufficiency, including the
   eight-status lifecycle, the response window and the traffic-light band.
   Reason is exposed because the worklist and the reporting ETL filter on it;
   OptimaQB does not copy it into the client-facing cache.
   -------------------------------------------------------------------------- */
CREATE OR ALTER VIEW dbo.vw_CaseInsufficiencyState
AS
SELECT
    insuff.CaseId                                      AS CaseId,
    insuff.Id                                          AS InsufficiencyId,
    insuff.ReferenceNumber,
    insuff.CustomerId,
    insuff.Type                                        AS InsufficiencyTypeId,
    CAST(CASE insuff.Type
             WHEN 1 THEN N'MissingDocuments'
             WHEN 2 THEN N'MissingData'
             WHEN 3 THEN N'MissingDocumentAndData'
         END AS nvarchar(40))                          AS InsufficiencyTypeName,
    insuff.Status                                      AS StatusId,
    CAST(CASE insuff.Status
             WHEN 1 THEN N'Identified'
             WHEN 2 THEN N'RaisedToApplicant'
             WHEN 3 THEN N'FollowUp1Issued'
             WHEN 4 THEN N'FollowUp2Issued'
             WHEN 5 THEN N'ResponseReceived'
             WHEN 6 THEN N'Resolved'
             WHEN 7 THEN N'Returned'
             WHEN 8 THEN N'FulfilmentUnsuccessful'
             WHEN 9 THEN N'HandedToQa'
         END AS nvarchar(40))                          AS StatusName,
    insuff.Reason,
    insuff.RaisedAt,
    insuff.WindowStartedAt,
    insuff.WindowEndsAt,
    insuff.ResolvedAt,
    insuff.Band                                        AS BandId,
    CAST(CASE insuff.Band
             WHEN 0 THEN N'Green'
             WHEN 1 THEN N'Amber'
             WHEN 2 THEN N'Red'
             WHEN 3 THEN N'Purple'
             WHEN 4 THEN N'Black'
         END AS nvarchar(40))                          AS BandName,
    insuff.ClockState                                  AS ClockStateId,
    CAST(CASE insuff.ClockState
             WHEN 1 THEN N'Running'
             WHEN 2 THEN N'Paused'
             WHEN 3 THEN N'Expired'
             WHEN 4 THEN N'Closed'
         END AS nvarchar(40))                          AS ClockStateName,
    insuff.AttemptCount,
    insuff.NextAttemptDueAt,
    insuff.SlaProfileName,
    insuff.ResponseWindowWorkingDays,
    insuff.AssignedTo,
    insuff.Mark                                        AS MarkId,
    insuff.RaisedAt                                    AS FirstChangedAt,
    insuff.LastEvaluatedAt                             AS LastChangedAt
FROM dbo.Insufficiencies AS insuff;
GO

/* -----------------------------------------------------------------------------
   Covering indexes for the three documented read shapes:
     * per-event retrieval - a point lookup by CaseId (already the clustered
       key of every table above)
     * the reconcile sweep  - "rows whose watermark moved after @since"
     * the reporting ETL    - one ordered pass per subject area
   Guarded by name, so re-running the script is free and an engine migration
   that already created an equivalent index is left alone.
   -------------------------------------------------------------------------- */
IF NOT EXISTS (SELECT 1 FROM sys.indexes
                WHERE name = N'IX_Cases_LastTransitionAt'
                  AND object_id = OBJECT_ID(N'dbo.Cases'))
    CREATE NONCLUSTERED INDEX IX_Cases_LastTransitionAt
        ON dbo.Cases (LastTransitionAt)
        INCLUDE (ReferenceNumber, CustomerId, Stage, Status, ClosedAt);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes
                WHERE name = N'IX_Insufficiencies_LastEvaluatedAt'
                  AND object_id = OBJECT_ID(N'dbo.Insufficiencies'))
    CREATE NONCLUSTERED INDEX IX_Insufficiencies_LastEvaluatedAt
        ON dbo.Insufficiencies (LastEvaluatedAt)
        INCLUDE (CaseId, Status, Band, ResolvedAt, WindowEndsAt);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes
                WHERE name = N'IX_InsufficiencyFollowUpEvidence_UploadedAt'
                  AND object_id = OBJECT_ID(N'dbo.InsufficiencyFollowUpEvidence'))
    CREATE NONCLUSTERED INDEX IX_InsufficiencyFollowUpEvidence_UploadedAt
        ON dbo.InsufficiencyFollowUpEvidence (UploadedAt)
        INCLUDE (InsufficiencyId, AttemptId, ContentType, SizeBytes);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes
                WHERE name = N'IX_SlaTimers_LastEvaluatedAt'
                  AND object_id = OBJECT_ID(N'dbo.SlaTimers'))
    CREATE NONCLUSTERED INDEX IX_SlaTimers_LastEvaluatedAt
        ON dbo.SlaTimers (LastEvaluatedAt)
        INCLUDE (CaseId, Kind, State, Band);
GO

