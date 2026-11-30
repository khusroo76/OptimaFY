/* =============================================================================
   OptimaFY - engine databases (one database per service)
   -----------------------------------------------------------------------------
   Step 3 of docs/wiki/11-Deployment.md ("Provision SQL Server"). This release
   keeps the per-service topology: every engine owns its own database and no
   service reads another service's tables, so the isolation boundary is the
   database itself. The approved one-database topology (R1, shared `OptimaFY`
   database as the ODS) is not what this build runs - see
   docs/wiki/12-Target-Architecture-and-Gap-Analysis.md section B4.

   What this file creates
     OptimaFY_OptimumCore        users, roles, org units, clients, agreements, checks
     OptimaFY_CaseEngine          the case aggregate and its spoke projection
     OptimaFY_SpokeEngine         education / employment / certification checks
     OptimaFY_InsuffEngine        insufficiencies, attempts, evidence metadata, audit
     OptimaFY_CaseSlaEngine       SLA clocks
     OptimaFY_NotificationEngine  notification messages and templates

   What it does NOT create
     * tables - each engine's EF Core model owns them. Every host runs with
       Database:EnsureCreated=true in this release, so the first start of each
       host creates its own schema (see deploy/sql/README.md, "Deliberately not
       here"). The logins in create_engine_logins.sql therefore need DDL rights.
     * logins - deploy/sql/create_engine_logins.sql
     * the ODS read surface - deploy/sql/ods_read_surface.sql, which needs the
       shared database R1 has not shipped yet.

   Idempotent: an existing database is left exactly as it is (never altered,
   never dropped, never re-collated). Safe to re-run before every deployment.

   Preconditions
     * run as a login allowed to CREATE DATABASE (server-level dbcreator)

   Usage
     sqlcmd -S <server> -b -i deploy/sql/create_databases.sql

   Exit criterion (printed at the end): six rows, every one ONLINE.
   ============================================================================= */

:on error exit

SET NOCOUNT ON;
GO

DECLARE @databases TABLE
(
    Name    sysname        NOT NULL PRIMARY KEY,
    Purpose nvarchar(120)  NOT NULL
);

INSERT INTO @databases (Name, Purpose) VALUES
    (N'OptimaFY_OptimumCore',        N'Users, roles, org units, clients, agreements, checks'),
    (N'OptimaFY_CaseEngine',         N'Case aggregate and spoke projection'),
    (N'OptimaFY_SpokeEngine',        N'Education / employment / certification checks'),
    (N'OptimaFY_InsuffEngine',       N'Insufficiencies, attempts, evidence, audit'),
    (N'OptimaFY_CaseSlaEngine',      N'SLA clocks'),
    (N'OptimaFY_NotificationEngine', N'Notification messages and templates');

DECLARE @name sysname, @purpose nvarchar(120), @created int = 0, @existing int = 0;
DECLARE @sql nvarchar(400);

DECLARE pending CURSOR LOCAL FAST_FORWARD FOR
    SELECT Name, Purpose FROM @databases ORDER BY Name;

OPEN pending;
FETCH NEXT FROM pending INTO @name, @purpose;

WHILE @@FETCH_STATUS = 0
BEGIN
    IF DB_ID(@name) IS NULL
    BEGIN
        /* CREATE DATABASE cannot run inside a transaction, so it goes through
           EXEC - this also keeps the identifier quoted exactly once. EXEC takes a
           variable or a literal, not an expression: a QUOTENAME() call inside
           EXEC (...) is a syntax error (Msg 102), so build the statement first. */
        SET @sql = N'CREATE DATABASE ' + QUOTENAME(@name) + N';';
        EXEC (@sql);
        PRINT N'Created  ' + @name + N'  (' + @purpose + N')';
        SET @created = @created + 1;
    END
    ELSE
    BEGIN
        PRINT N'Exists   ' + @name + N'  (left untouched)';
        SET @existing = @existing + 1;
    END

    FETCH NEXT FROM pending INTO @name, @purpose;
END

CLOSE pending;
DEALLOCATE pending;

PRINT N'';
PRINT N'Databases created this run: ' + CAST(@created AS nvarchar(10))
    + N'; already present: ' + CAST(@existing AS nvarchar(10)) + N'.';

/* Verification: six rows, each ONLINE. Collation is the server default - nothing
   in the model sets one, so do not change it after the fact. */
SELECT name,
       state_desc,
       recovery_model_desc,
       collation_name
FROM sys.databases
WHERE name IN (SELECT Name FROM @databases)
   OR name LIKE N'OptimaFY[_]%'
ORDER BY name;
GO
