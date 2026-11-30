/* =============================================================================
   OptimaFY - one login per engine database
   -----------------------------------------------------------------------------
   Step 3 of docs/wiki/11-Deployment.md. Every engine connects as its own login,
   and that login can see only its own database: nobody is a member of
   db_datareader or db_accessadmin and nobody is granted anything outside their
   own database. Because this release still creates its schema from the model
   (Database:EnsureCreated=true), each engine login is db_owner of its own
   database - it needs DDL. When migrations replace EnsureCreated (roadmap R1),
   split it: a deploy identity in db_ddladmin, a runtime identity in
   db_datareader + db_datawriter.

     login                  database                     host
     optimafy_identity      OptimaFY_IdentityEngine      IdentityEngine
     optimafy_case          OptimaFY_CaseEngine          CaseEngine
     optimafy_spoke         OptimaFY_SpokeEngine         SpokeEngine
     optimafy_insuff        OptimaFY_InsuffEngine        InsuffEngine
     optimafy_sla           OptimaFY_CaseSlaEngine       CaseSlaEngine
     optimafy_notification  OptimaFY_NotificationEngine  NotificationEngine

   The gateway holds no SQL login: it proxies HTTP and owns no data.

   Preconditions
     * deploy/sql/create_databases.sql has been applied (the databases exist)
     * run as a login allowed to CREATE LOGIN and ALTER ROLE (the DDL login)

   Usage (passwords come from Key Vault, never from a file):
     sqlcmd -S <server> -b \
            -v IdentityPassword="$(kv optimafy-identity)" \
               CasePassword="$(kv optimafy-case)" \
               SpokePassword="$(kv optimafy-spoke)" \
               InsuffPassword="$(kv optimafy-insuff)" \
               SlaPassword="$(kv optimafy-sla)" \
               NotificationPassword="$(kv optimafy-notification)" \
            -i deploy/sql/create_engine_logins.sql

   Every password is required: sqlcmd substitutes the $(...) variables textually
   and aborts with "'IdentityPassword' scripting variable not defined" when one
   is omitted, so this script can never half-apply with a blank password.

   Idempotent: an existing login keeps its password (rotate it out of band with
   ALTER LOGIN ... WITH PASSWORD = ...); its default database, the user and the
   role membership are re-asserted on every run.
   ============================================================================= */

:on error exit

SET NOCOUNT ON;
GO

DECLARE @logins TABLE
(
    LoginName    sysname       NOT NULL PRIMARY KEY,
    DatabaseName sysname       NOT NULL,
    RoleName     sysname       NOT NULL,
    Password     nvarchar(128) NOT NULL,
    HostName     sysname       NOT NULL
);

INSERT INTO @logins (LoginName, DatabaseName, RoleName, Password, HostName) VALUES
    (N'optimafy_identity',     N'OptimaFY_IdentityEngine',     N'db_owner', N'$(IdentityPassword)',     N'IdentityEngine'),
    (N'optimafy_case',         N'OptimaFY_CaseEngine',         N'db_owner', N'$(CasePassword)',         N'CaseEngine'),
    (N'optimafy_spoke',        N'OptimaFY_SpokeEngine',        N'db_owner', N'$(SpokePassword)',        N'SpokeEngine'),
    (N'optimafy_insuff',       N'OptimaFY_InsuffEngine',       N'db_owner', N'$(InsuffPassword)',       N'InsuffEngine'),
    (N'optimafy_sla',          N'OptimaFY_CaseSlaEngine',      N'db_owner', N'$(SlaPassword)',          N'CaseSlaEngine'),
    (N'optimafy_notification', N'OptimaFY_NotificationEngine', N'db_owner', N'$(NotificationPassword)', N'NotificationEngine');

/* Fail before touching anything: a missing database means create_databases.sql
   was skipped, and a short password means the wrong secret was passed. */
IF EXISTS (SELECT 1 FROM @logins WHERE DB_ID(DatabaseName) IS NULL)
BEGIN
    DECLARE @missing nvarchar(max) =
        (SELECT STRING_AGG(CAST(DatabaseName AS nvarchar(200)), N', ')
         FROM @logins WHERE DB_ID(DatabaseName) IS NULL);

    THROW 50000, @missing, 1;   -- apply deploy/sql/create_databases.sql first
END

IF EXISTS (SELECT 1 FROM @logins WHERE LEN(Password) < 16)
BEGIN
    THROW 50001, N'Every engine password must be at least 16 characters: check the six -v arguments.', 1;
END

DECLARE @login sysname, @database sysname, @role sysname, @password nvarchar(128), @hostName sysname;
DECLARE @created int = 0, @kept int = 0;
DECLARE @sql nvarchar(max);

DECLARE pending CURSOR LOCAL FAST_FORWARD FOR
    SELECT LoginName, DatabaseName, RoleName, Password, HostName
    FROM @logins
    ORDER BY LoginName;

OPEN pending;
FETCH NEXT FROM pending INTO @login, @database, @role, @password, @hostName;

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
        PRINT N'Login created  ' + @login + N'  (' + @hostName + N')';
        SET @created = @created + 1;
    END
    ELSE
    BEGIN
        /* Password stays as it is - rotation is an out-of-band ALTER LOGIN. The
           default database is safe to re-assert and keeps tools that omit
           -d pointed at the right one. */
        SET @sql =
            N'ALTER LOGIN ' + QUOTENAME(@login)
            + N' WITH DEFAULT_DATABASE = ' + QUOTENAME(@database) + N';';

        EXEC (@sql);
        PRINT N'Login exists   ' + @login + N'  (password left as it is)';
        SET @kept = @kept + 1;
    END

    /* USE only applies inside its own batch, so each step is one EXEC batch.
       CREATE USER must run while its database is the current one; ownership is
       per database, which is exactly the isolation this topology relies on. */
    SET @sql =
        N'USE ' + QUOTENAME(@database) + N';'
        + N'IF USER_ID(' + QUOTENAME(@login, '''') + N') IS NULL '
        + N'    CREATE USER ' + QUOTENAME(@login) + N' FOR LOGIN ' + QUOTENAME(@login) + N';';

    EXEC (@sql);

    SET @sql =
        N'USE ' + QUOTENAME(@database) + N';'
        + N'IF IS_ROLEMEMBER(' + QUOTENAME(@role, '''') + N', ' + QUOTENAME(@login, '''') + N') <> 1 '
        + N'    ALTER ROLE ' + QUOTENAME(@role) + N' ADD MEMBER ' + QUOTENAME(@login) + N';';

    EXEC (@sql);

    PRINT N'User granted   ' + @login + N' -> ' + @database + N' (' + @role + N')';

    FETCH NEXT FROM pending INTO @login, @database, @role, @password, @hostName;
END

CLOSE pending;
DEALLOCATE pending;

PRINT N'';
PRINT N'Logins created this run: ' + CAST(@created AS nvarchar(10))
    + N'; already present: ' + CAST(@kept AS nvarchar(10)) + N'.';

/* Verification: one row per login, default database naming its own engine DB. */
SELECT login_name = name,
       default_database = default_database_name,
       is_disabled
FROM sys.server_principals
WHERE name IN (SELECT LoginName FROM @logins)
ORDER BY name;
GO

