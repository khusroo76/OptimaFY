/* =============================================================================
   OptimaFY - ODS read login (`optimafy_read`)
   -----------------------------------------------------------------------------
   R8 of docs/wiki/12-Target-Architecture-and-Gap-Analysis.md (section C2,
   "ODS read surface" / section B4, database organisation).

   One login, held by exactly two callers:
     * OptimaFY.ReportingEngine - the analytics ETL (R9)
     * OptimaFY.QueryBroker    - OptimaQB's per-event retrieval and reconcile
   Nobody else. OptimaPI never reads the ODS (ADR-010) and OptimaWH holds no
   database login at all (ADR-011).

   What this grants
     SELECT on the four dbo.vw_* views and nothing else:
       dbo.vw_CaseStatus, dbo.vw_CaseDocumentState,
       dbo.vw_CaseSlaState, dbo.vw_CaseInsufficiencyState
   Not a member of db_datareader or any other role, no DML, no DDL, no EXEC.
   Base tables need no grant and get none: the views and their tables share the
   dbo owner, so ownership chaining resolves the base table inside the view
   while a direct SELECT on dbo.Cases is refused. That refusal is the R8
   acceptance test, not an accident.

   Preconditions
     * the database exists and deploy/sql/ods_read_surface.sql has been applied
     * run as a login allowed to CREATE LOGIN/USER and GRANT (the DDL login)

   Usage (password comes from Key Vault, never from a file):
     sqlcmd -S <server> -d OptimaFY -b \
            -v OdsReadPassword="$(az keyvault secret show --vault-name ... --name optimafy-read --query value -o tsv)" \
            -i deploy/sql/ods_read_login.sql

   Idempotent: an existing login keeps its password (rotate it out of band);
   the user and the grants are re-asserted on every run.
   ============================================================================= */

:on error exit

SET NOCOUNT ON;
GO

/* Required: sqlcmd substitutes $(OdsReadPassword) textually and aborts with
   "'OdsReadPassword' scripting variable not defined" when -v is omitted, so this
   script can never half-apply. The value comes from Key Vault on the command
   line (see the header) - it is never stored in this repository. */
DECLARE @password nvarchar(128) = N'$(OdsReadPassword)';

IF LEN(@password) < 16
BEGIN
    THROW 50000, N'The optimafy_read password must be at least 16 characters.', 1;
END;

IF SUSER_ID(N'optimafy_read') IS NULL
BEGIN
    DECLARE @createLogin nvarchar(max) =
        N'CREATE LOGIN [optimafy_read] WITH PASSWORD = N'''
        + REPLACE(@password, N'''', N'''''')
        + N''', CHECK_POLICY = ON, CHECK_EXPIRATION = OFF;';

    EXEC (@createLogin);
    PRINT N'Login [optimafy_read] created.';
END
ELSE
BEGIN
    PRINT N'Login [optimafy_read] already present; its password is left untouched.';
END;
GO

IF DATABASE_PRINCIPAL_ID(N'optimafy_read') IS NULL
BEGIN
    CREATE USER [optimafy_read] FOR LOGIN [optimafy_read];
    PRINT N'User [optimafy_read] created in this database.';
END;
GO

GRANT SELECT ON dbo.vw_CaseStatus             TO [optimafy_read];
GRANT SELECT ON dbo.vw_CaseDocumentState      TO [optimafy_read];
GRANT SELECT ON dbo.vw_CaseSlaState           TO [optimafy_read];
GRANT SELECT ON dbo.vw_CaseInsufficiencyState TO [optimafy_read];
GO

/* Informational: the reader must hold no role at all. Anything printed here is
   drift to remove by hand - this script never removes a membership, because a
   silent REVOKE on a shared login is a production outage waiting to happen. */
SELECT role.name AS UnexpectedRoleMembership
FROM sys.database_role_members AS membership
INNER JOIN sys.database_principals AS role
        ON role.principal_id = membership.role_principal_id
INNER JOIN sys.database_principals AS member
        ON member.principal_id = membership.member_principal_id
WHERE member.name = N'optimafy_read';
GO

PRINT N'optimafy_read: SELECT on the four ODS views only.';
GO
