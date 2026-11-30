/* =============================================================================
   OptimaWF - the workflow engine database
   -----------------------------------------------------------------------------
   Step 3 of docs/wiki/11-Deployment.md, right after create_databases.sql.
   OptimaWF (Elsa 3.10.2) is hosted by CaseEngine and keeps its state in its own
   database, OptimaWF_DB - deliberately separate from the six OptimaFY_*Engine
   databases. Workflow history grows with every timer, bookmark and activity
   execution, so it gets its own backup schedule and restore point instead of
   sharing a fate with case data. The decision and the reasoning are recorded in
   docs/wiki/06-Workflows-Elsa.md ("Where the engine lives").

   What this script does
     * creates OptimaWF_DB if it does not exist, and never alters an existing one
     * turns on READ_COMMITTED_SNAPSHOT so the designer's listings and the
       case-facing "what is this case doing" query read a consistent snapshot
       instead of blocking on the workflow writer

   What this script deliberately does not do
     * create a table. The Elsa schema belongs to Elsa's own migrations
       (Elsa.Persistence.EFCore). A CREATE TABLE here would fork the schema -
       see deploy/sql/README.md, "Deliberately not here".
     * create a login. Run create_workflow_logins.sql next.

   Preconditions
     * the caller may CREATE DATABASE and ALTER DATABASE
     * the host is not running yet (see the READ_COMMITTED_SNAPSHOT note below)

   Usage
     sqlcmd -S <server> -b -i deploy/sql/create_workflow_database.sql

   Idempotent: a second run prints "Exists" and changes nothing. If the database
   already exists with READ_COMMITTED_SNAPSHOT off and someone is connected, the
   script stops with the session count instead of dropping those sessions.

   Exit criterion: one row, state ONLINE, is_read_committed_snapshot_on = 1, and
   a collation equal to the other OptimaFY databases (the server default - the
   model sets none, so do not change it after the fact).
   ============================================================================= */

:on error exit

SET NOCOUNT ON;
GO

DECLARE @database sysname = N'OptimaWF_DB';
DECLARE @sql nvarchar(400);

IF DB_ID(@database) IS NULL
BEGIN
    /* CREATE DATABASE cannot run inside a transaction, so it goes through EXEC -
       this also keeps the identifier quoted exactly once. EXEC takes a variable or
       a literal, not an expression: QUOTENAME() inside EXEC (...) is Msg 102. */
    SET @sql = N'CREATE DATABASE ' + QUOTENAME(@database) + N';';
    EXEC (@sql);
    PRINT N'Created  ' + @database + N'  (OptimaWF workflow engine)';
END
ELSE
BEGIN
    PRINT N'Exists   ' + @database + N'  (left untouched)';
END
GO

/* READ_COMMITTED_SNAPSHOT needs its own batch and, on a database with sessions
   connected, a moment alone. Provisioning happens before the host starts, so in
   practice this is instant; when it is not, say so rather than kill sessions. */
DECLARE @database sysname = N'OptimaWF_DB';
DECLARE @sql nvarchar(400);

IF NOT EXISTS (SELECT 1 FROM sys.databases
               WHERE name = @database
                 AND is_read_committed_snapshot_on = 1)
BEGIN
    DECLARE @sessions int =
        (SELECT COUNT(*)
         FROM sys.dm_exec_sessions
         WHERE database_id = DB_ID(@database)
           AND session_id <> @@SPID);

    IF @sessions > 0
    BEGIN
        DECLARE @message nvarchar(400) =
            N'OptimaWF_DB has ' + CAST(@sessions AS nvarchar(10)) + N' session(s) connected and '
            + N'READ_COMMITTED_SNAPSHOT is still off. Stop the host (or run ALTER DATABASE '
            + N'OptimaWF_DB SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE yourself) and '
            + N'run this script again.';

        THROW 50010, @message, 1;
    END

    SET @sql = N'ALTER DATABASE ' + QUOTENAME(@database) + N' SET READ_COMMITTED_SNAPSHOT ON;';
    EXEC (@sql);
    PRINT N'Enabled  READ_COMMITTED_SNAPSHOT on ' + @database;
END
ELSE
BEGIN
    PRINT N'Enabled  READ_COMMITTED_SNAPSHOT already on ' + @database;
END
GO

/* Verification: one row. */
SELECT name,
       state_desc,
       recovery_model_desc,
       collation_name,
       is_read_committed_snapshot_on,
       compatibility_level
FROM sys.databases
WHERE name = N'OptimaWF_DB';

/* Informational: how many objects Elsa's migrations have already created in the
   Elsa schema. Zero on a fresh server means the host has not started yet, which
   is expected - this script never creates them. */
SELECT elsa_schema_objects = COUNT(*)
FROM OptimaWF_DB.sys.objects AS o
JOIN OptimaWF_DB.sys.schemas AS s ON s.schema_id = o.schema_id
WHERE s.name = N'Elsa';
GO
