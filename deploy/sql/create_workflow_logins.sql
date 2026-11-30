/* =============================================================================
   OptimaWF - two logins into OptimaWF_DB, neither of them an owner
   -----------------------------------------------------------------------------
   Step 3 of docs/wiki/11-Deployment.md, right after create_workflow_database.sql.

       login                       roles in OptimaWF_DB                used by
       optimafy_workflow           db_datareader, db_datawriter        CaseEngine at run time
       optimafy_workflow_deploy    db_ddladmin, db_datareader,         the migration step only
                                   db_datawriter                       (Step 4)

   This is the split the six engine logins still owe (they stay db_owner because
   this release creates their schema from the model). OptimaWF gets it now, because
   its schema is created by Elsa's own migrations and the host that runs in
   production should never be able to create a table:

     * optimafy_workflow reads and writes workflow definitions, instances,
       bookmarks and execution records - and nothing else. It cannot drop a
       table, alter a column or read the six OptimaFY_*Engine databases.
     * optimafy_workflow_deploy is used once per deployment, with
       ConnectionStrings__Workflows pointing at it, to apply Elsa's migrations.
       It is never configured on the running host.

   Preconditions
     * deploy/sql/create_workflow_database.sql has been applied (OptimaWF_DB exists)
     * run as a login allowed to CREATE LOGIN and ALTER ROLE (the DDL login)

   Usage (passwords come from Key Vault, never from a file - and they differ):
     sqlcmd -S <server> -b \
            -v WorkflowPassword="$(kv optimafy-workflow)" \
               WorkflowDeployPassword="$(kv optimafy-workflow-deploy)" \
            -i deploy/sql/create_workflow_logins.sql

   Every password is required: sqlcmd substitutes $(...) textually and aborts with
   "'WorkflowPassword' scripting variable not defined" when one is omitted, so this
   script can never half-apply with a blank password.

   Idempotent: an existing login keeps its password (rotate it out of band with
   ALTER LOGIN ... WITH PASSWORD = ...); the default database, the user and the
   role membership are re-asserted on every run. The script also refuses to leave a
   workflow login in db_owner, db_ddladmin (runtime) or sysadmin.

   Exit criterion: two logins, five role rows, and
     sqlcmd -S <server> -U optimafy_workflow -d OptimaWF_DB -Q "SELECT 1"
   succeeds while
     sqlcmd -S <server> -U optimafy_workflow -d OptimaWF_DB -Q "CREATE TABLE dbo.should_fail(x int)"
   fails with Msg 262 (CREATE TABLE permission denied).
   ============================================================================= */

:on error exit

SET NOCOUNT ON;
GO

DECLARE @database sysname = N'OptimaWF_DB';

IF DB_ID(@database) IS NULL
    THROW 50000, N'OptimaWF_DB does not exist: apply deploy/sql/create_workflow_database.sql first.', 1;

DECLARE @workflowPassword       nvarchar(128) = N'$(WorkflowPassword)';
DECLARE @workflowDeployPassword nvarchar(128) = N'$(WorkflowDeployPassword)';

/* Fail before touching anything: a short password means the wrong secret was
   passed, and one password for both identities defeats the split. */
IF LEN(@workflowPassword) < 16 OR LEN(@workflowDeployPassword) < 16
    THROW 50001, N'Both workflow passwords must be at least 16 characters: check the two -v arguments.', 1;

IF @workflowPassword = @workflowDeployPassword
    THROW 50002, N'optimafy_workflow and optimafy_workflow_deploy must not share a password.', 1;

DECLARE @logins TABLE
(
    LoginName sysname       NOT NULL PRIMARY KEY,
    Password  nvarchar(128) NOT NULL,
    Purpose   nvarchar(64)  NOT NULL
);

INSERT INTO @logins (LoginName, Password, Purpose) VALUES
    (N'optimafy_workflow',        @workflowPassword,       N'CaseEngine runtime'),
    (N'optimafy_workflow_deploy', @workflowDeployPassword, N'migration step only');

DECLARE @grants TABLE
(
    LoginName sysname NOT NULL,
    RoleName  sysname NOT NULL,
    PRIMARY KEY (LoginName, RoleName)
);

INSERT INTO @grants (LoginName, RoleName) VALUES
    (N'optimafy_workflow',        N'db_datareader'),
    (N'optimafy_workflow',        N'db_datawriter'),
    (N'optimafy_workflow_deploy', N'db_ddladmin'),
    (N'optimafy_workflow_deploy', N'db_datareader'),
    (N'optimafy_workflow_deploy', N'db_datawriter');

DECLARE @login sysname, @password nvarchar(128), @purpose nvarchar(64);
DECLARE @role sysname;
DECLARE @created int = 0, @kept int = 0;
DECLARE @sql nvarchar(max);

DECLARE pending CURSOR LOCAL FAST_FORWARD FOR
    SELECT LoginName, Password, Purpose FROM @logins ORDER BY LoginName;

OPEN pending;
FETCH NEXT FROM pending INTO @login, @password, @purpose;

WHILE @@FETCH_STATUS = 0
BEGIN
    IF SUSER_ID(@login) IS NULL
    BEGIN
        SET @sql =
            N'CREATE LOGIN ' + QUOTENAME(@login)
            + N' WITH PASSWORD = N''' + REPLACE(@password, N'''', N'''''')
            + N''', CHECK_POLICY = ON, CHECK_EXPIRATION = OFF,'
            + N' DEFAULT_DATABASE = ' + QUOTENAME(@database) + N';';

        EXEC (@sql);
        PRINT N'Login created  ' + @login + N'  (' + @purpose + N')';
        SET @created = @created + 1;
    END
    ELSE
    BEGIN
        /* Password stays as it is - rotation is an out-of-band ALTER LOGIN. The
           default database is safe to re-assert. */
        SET @sql =
            N'ALTER LOGIN ' + QUOTENAME(@login)
            + N' WITH DEFAULT_DATABASE = ' + QUOTENAME(@database) + N';';

        EXEC (@sql);
        PRINT N'Login exists   ' + @login + N'  (password left as it is)';
        SET @kept = @kept + 1;
    END

    /* USE only applies inside its own batch, so each step is one EXEC batch.
       CREATE USER must run while its database is the current one. */
    SET @sql =
        N'USE ' + QUOTENAME(@database) + N';'
        + N'IF USER_ID(' + QUOTENAME(@login, '''') + N') IS NULL '
        + N'    CREATE USER ' + QUOTENAME(@login) + N' FOR LOGIN ' + QUOTENAME(@login) + N';';

    EXEC (@sql);

    FETCH NEXT FROM pending INTO @login, @password, @purpose;
END

CLOSE pending;
DEALLOCATE pending;

DECLARE grants_pending CURSOR LOCAL FAST_FORWARD FOR
    SELECT LoginName, RoleName FROM @grants ORDER BY LoginName, RoleName;

OPEN grants_pending;
FETCH NEXT FROM grants_pending INTO @login, @role;

WHILE @@FETCH_STATUS = 0
BEGIN
    SET @sql =
        N'USE ' + QUOTENAME(@database) + N';'
        + N'IF IS_ROLEMEMBER(' + QUOTENAME(@role, '''') + N', ' + QUOTENAME(@login, '''') + N') <> 1 '
        + N'    ALTER ROLE ' + QUOTENAME(@role) + N' ADD MEMBER ' + QUOTENAME(@login) + N';';

    EXEC (@sql);
    PRINT N'Role granted   ' + @login + N' -> ' + @role;

    FETCH NEXT FROM grants_pending INTO @login, @role;
END

CLOSE grants_pending;
DEALLOCATE grants_pending;

PRINT N'';
PRINT N'Logins created this run: ' + CAST(@created AS nvarchar(10))
    + N'; already present: ' + CAST(@kept AS nvarchar(10)) + N'.';
GO

/* The two assertions that make this safe to re-run in an audit. A workflow login
   that is a server-wide admin, or a runtime identity that kept DDL, is the exact
   failure mode the split exists to prevent - so fail loudly, not silently. */
IF EXISTS (SELECT 1
           FROM sys.server_role_members AS rm
           JOIN sys.server_principals AS r ON r.principal_id = rm.role_principal_id
           JOIN sys.server_principals AS m ON m.principal_id = rm.member_principal_id
           WHERE r.name IN (N'sysadmin', N'securityadmin')
             AND m.name IN (N'optimafy_workflow', N'optimafy_workflow_deploy'))
BEGIN
    THROW 50003, N'A workflow login is a member of sysadmin or securityadmin: remove it and re-run.', 1;
END
GO

DECLARE @database sysname = N'OptimaWF_DB';
DECLARE @sql nvarchar(max) =
    N'USE ' + QUOTENAME(@database) + N';'
    + N'IF IS_ROLEMEMBER(N''db_owner'', N''optimafy_workflow'') = 1 '
    + N'    THROW 50004, N''optimafy_workflow is db_owner: the runtime identity must not own its database.'', 1;'
    + N'IF IS_ROLEMEMBER(N''db_ddladmin'', N''optimafy_workflow'') = 1 '
    + N'    THROW 50005, N''optimafy_workflow is db_ddladmin: DDL belongs to optimafy_workflow_deploy.'', 1;';

EXEC (@sql);

/* Verification: two login rows, five role rows. */
SELECT login_name = name,
       default_database = default_database_name,
       is_disabled
FROM sys.server_principals
WHERE name IN (N'optimafy_workflow', N'optimafy_workflow_deploy')
ORDER BY name;

SET @sql =
    N'USE ' + QUOTENAME(@database) + N';'
    + N'SELECT login_name = dp.name, role_name = r.name'
    + N' FROM sys.database_principals AS dp'
    + N' JOIN sys.database_role_members AS rm ON rm.member_principal_id = dp.principal_id'
    + N' JOIN sys.database_principals AS r ON r.principal_id = rm.role_principal_id'
    + N' WHERE dp.name IN (N''optimafy_workflow'', N''optimafy_workflow_deploy'')'
    + N' ORDER BY dp.name, r.name;';

EXEC (@sql);
GO
