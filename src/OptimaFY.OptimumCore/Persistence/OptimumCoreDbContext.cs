using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Persistence;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Persistence;

/// <summary>
/// OptimumCore's own database: the staff roster, its roles, the organisation hierarchy, the client
/// master and the global design catalogues (workflow and check definitions) with the frozen
/// per-client copies taken from them. Definitions are <em>documents</em> here - OptimumCore never
/// executes them and never writes to a tenant's Elsa tables; that projection belongs to CaseEngine.
/// </summary>
public sealed class OptimumCoreDbContext : ServiceDbContext
{
    public OptimumCoreDbContext(DbContextOptions<OptimumCoreDbContext> options) : base(options)
    {
    }

    public DbSet<Agent> Agents => Set<Agent>();

    public DbSet<Applicant> Applicants => Set<Applicant>();

    public DbSet<Role> Roles => Set<Role>();

    public DbSet<Permission> Permissions => Set<Permission>();

    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    public DbSet<UserRole> UserRoles => Set<UserRole>();

    public DbSet<OrgUnit> OrgUnits => Set<OrgUnit>();

    public DbSet<CaseloadEntry> CaseloadEntries => Set<CaseloadEntry>();

    public DbSet<UserAuditEntry> AuditEntries => Set<UserAuditEntry>();

    public DbSet<CoreCredential> Credentials => Set<CoreCredential>();

    public DbSet<CoreOtpChallenge> OtpChallenges => Set<CoreOtpChallenge>();

    public DbSet<Client> Clients => Set<Client>();

    public DbSet<ClientCaseflow> ClientCaseflows => Set<ClientCaseflow>();

    public DbSet<ClientCheckDefinition> ClientCheckDefinitions => Set<ClientCheckDefinition>();

    public DbSet<ClientCheckPackage> ClientCheckPackages => Set<ClientCheckPackage>();

    public DbSet<ClientCheckKeyword> ClientCheckKeywords => Set<ClientCheckKeyword>();

    public DbSet<ClientConfigurationHistory> ConfigurationHistory => Set<ClientConfigurationHistory>();

    public DbSet<CoreWorkflowDefinition> WorkflowDefinitions => Set<CoreWorkflowDefinition>();

    public DbSet<CoreWorkflowDefinitionVersion> WorkflowDefinitionVersions => Set<CoreWorkflowDefinitionVersion>();

    public DbSet<CoreCheckDefinition> CheckDefinitions => Set<CoreCheckDefinition>();

    public DbSet<CoreCheckDefinitionVersion> CheckDefinitionVersions => Set<CoreCheckDefinitionVersion>();

    public DbSet<CoreCheckPackage> CheckPackages => Set<CoreCheckPackage>();

    public DbSet<CoreCheckPackageVersion> CheckPackageVersions => Set<CoreCheckPackageVersion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Agent>(entity =>
        {
            entity.ToTable("Agents");
            entity.HasKey(agent => agent.Id);
            entity.Property(agent => agent.EmployeeCode).HasMaxLength(50).IsRequired();
            entity.Property(agent => agent.Email).HasMaxLength(320).IsRequired();
            entity.Property(agent => agent.FullName).HasMaxLength(200).IsRequired();
            entity.Property(agent => agent.Branch).HasMaxLength(100);
            entity.Property(agent => agent.Gender).HasMaxLength(1);
            entity.Property(agent => agent.RolesCsv).HasMaxLength(300).IsRequired();
            entity.Property(agent => agent.RowVersion).IsRowVersion();
            entity.Ignore(agent => agent.Roles);

            entity.HasOne<OrgUnit>()
                .WithMany()
                .HasForeignKey(agent => agent.OrgUnitId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(agent => agent.EmployeeCode).IsUnique();
            entity.HasIndex(agent => agent.Email).IsUnique();
            entity.HasIndex(agent => new { agent.IsActive, agent.OpenCaseload });
            entity.HasIndex(agent => agent.OrgUnitId);
        });

        modelBuilder.Entity<Applicant>(entity =>
        {
            entity.ToTable("Applicants");
            entity.HasKey(applicant => applicant.Id);
            entity.Property(applicant => applicant.ExternalId).HasMaxLength(100).IsRequired();
            entity.Property(applicant => applicant.Email).HasMaxLength(320).IsRequired();
            entity.Property(applicant => applicant.FullName).HasMaxLength(200).IsRequired();
            entity.HasIndex(applicant => applicant.ExternalId).IsUnique();
        });

        ConfigureAccess(modelBuilder);
        ConfigureOrganisation(modelBuilder);
        ConfigureCredentials(modelBuilder);
        ConfigureOtpChallenges(modelBuilder);
        ConfigureClients(modelBuilder);
        ConfigureDefinitions(modelBuilder);
    }

    /// <summary>
    /// The second-factor store. Only the salted hash of a code is kept, so this table is safe to back
    /// up and safe to read: it cannot be used to complete a sign-in.
    /// </summary>
    private static void ConfigureOtpChallenges(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CoreOtpChallenge>(entity =>
        {
            entity.ToTable("CoreOtpChallenges");
            entity.HasKey(challenge => challenge.Id);
            entity.Property(challenge => challenge.ChallengeId).HasMaxLength(40).IsRequired();
            entity.Property(challenge => challenge.UserType).HasConversion<string>().HasMaxLength(20);
            entity.Property(challenge => challenge.Purpose).HasConversion<string>().HasMaxLength(20);
            entity.Property(challenge => challenge.Salt).HasMaxLength(64).IsRequired();
            entity.Property(challenge => challenge.CodeHash).HasMaxLength(128).IsRequired();
            entity.Property(challenge => challenge.RowVersion).IsRowVersion();

            entity.HasIndex(challenge => challenge.ChallengeId).IsUnique();
            entity.HasIndex(challenge => challenge.ExpiresAt);
            entity.HasIndex(challenge => new { challenge.UserType, challenge.SubjectId });
        });
    }

    /// <summary>
    /// The sign-in store. One row per principal, keyed by the pair the v1 contract uses, with the
    /// identifier unique inside its own namespace so an employee code can never collide with a PRO code.
    /// </summary>
    private static void ConfigureCredentials(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CoreCredential>(entity =>
        {
            entity.ToTable("CoreCredentials");
            entity.HasKey(credential => credential.Id);
            entity.Property(credential => credential.UserType).HasConversion<string>().HasMaxLength(20);
            entity.Property(credential => credential.Identifier).HasMaxLength(320).IsRequired();
            entity.Property(credential => credential.PasswordHash).HasMaxLength(400).IsRequired();
            entity.Property(credential => credential.RowVersion).IsRowVersion();

            entity.HasIndex(credential => new { credential.UserType, credential.SubjectId }).IsUnique();
            entity.HasIndex(credential => new { credential.UserType, credential.Identifier }).IsUnique();
            entity.HasIndex(credential => credential.LockedUntil);
        });
    }

    /// <summary>Roles, permissions and grants, with the catalogue seeded as model data.</summary>
    private static void ConfigureAccess(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Role>(entity =>
        {
            entity.ToTable("Roles");
            entity.HasKey(role => role.Code);
            entity.Property(role => role.Code).HasMaxLength(50);
            entity.Property(role => role.Name).HasMaxLength(100).IsRequired();
            entity.Property(role => role.Description).HasMaxLength(500).IsRequired();
        });

        modelBuilder.Entity<Permission>(entity =>
        {
            entity.ToTable("Permissions");
            entity.HasKey(permission => permission.Code);
            entity.Property(permission => permission.Code).HasMaxLength(100);
            entity.Property(permission => permission.Area).HasMaxLength(50).IsRequired();
            entity.Property(permission => permission.Description).HasMaxLength(500).IsRequired();
        });

        modelBuilder.Entity<RolePermission>(entity =>
        {
            entity.ToTable("RolePermissions");
            entity.HasKey(grant => new { grant.RoleCode, grant.PermissionCode });
            entity.Property(grant => grant.RoleCode).HasMaxLength(50);
            entity.Property(grant => grant.PermissionCode).HasMaxLength(100);

            entity.HasOne<Role>().WithMany().HasForeignKey(grant => grant.RoleCode)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Permission>().WithMany().HasForeignKey(grant => grant.PermissionCode)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserRole>(entity =>
        {
            entity.ToTable("UserRoles");
            entity.HasKey(userRole => new { userRole.AgentId, userRole.RoleCode });
            entity.Property(userRole => userRole.RoleCode).HasMaxLength(50);

            entity.HasOne<Agent>().WithMany().HasForeignKey(userRole => userRole.AgentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Role>().WithMany().HasForeignKey(userRole => userRole.RoleCode)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(userRole => userRole.RoleCode);
        });

        modelBuilder.Entity<Role>().HasData(AccessCatalog.RoleDefinitions.Select(role => new
        {
            role.Code,
            role.Name,
            role.Description,
            IsSystem = true,
        }));

        modelBuilder.Entity<Permission>().HasData(AccessCatalog.PermissionDefinitions.Select(permission => new
        {
            permission.Code,
            permission.Area,
            permission.Description,
        }));

        modelBuilder.Entity<RolePermission>().HasData(AccessCatalog.Grants
            .SelectMany(grant => grant.Permissions.Select(permission => new
            {
                grant.RoleCode,
                PermissionCode = permission,
            }))
            .ToArray());
    }

    private static void ConfigureOrganisation(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OrgUnit>(entity =>
        {
            entity.ToTable("OrgUnits");
            entity.HasKey(unit => unit.Id);
            entity.Property(unit => unit.Code).HasMaxLength(50).IsRequired();
            entity.Property(unit => unit.Name).HasMaxLength(200).IsRequired();
            entity.Property(unit => unit.Path).HasMaxLength(500).IsRequired();
            entity.Property(unit => unit.Level).HasConversion<int>();

            entity.HasOne<OrgUnit>().WithMany().HasForeignKey(unit => unit.ParentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(unit => unit.Code).IsUnique();
            entity.HasIndex(unit => unit.Path);
            entity.HasIndex(unit => new { unit.ParentId, unit.IsActive });
            entity.HasIndex(unit => unit.LeaderAgentId);
        });

        modelBuilder.Entity<CaseloadEntry>(entity =>
        {
            entity.ToTable("CaseloadEntries");
            entity.HasKey(entry => entry.CaseId);
            entity.Property(entry => entry.AgentId).HasMaxLength(100).IsRequired();
            entity.HasIndex(entry => new { entry.AgentId, entry.ClosedAt });
        });

        modelBuilder.Entity<UserAuditEntry>(entity =>
        {
            entity.ToTable("UserAudit");
            entity.HasKey(entry => entry.Id);
            entity.Property(entry => entry.ActorName).HasMaxLength(200).IsRequired();
            entity.Property(entry => entry.Action).HasMaxLength(100).IsRequired();
            entity.Property(entry => entry.EntityType).HasMaxLength(50).IsRequired();
            entity.Property(entry => entry.Summary).HasMaxLength(1000).IsRequired();
            entity.HasIndex(entry => entry.OccurredAt);
            entity.HasIndex(entry => new { entry.EntityType, entry.EntityId });
        });
    }

    /// <summary>
    /// The client master and the frozen copies it owns. The filtered unique indexes are what make the
    /// invariants real in the database: one active case flow per client, one active copy per check code.
    /// SQL Server enforces the filters; the InMemory provider ignores them, so the services enforce the
    /// same rules in code and the tests exercise that path.
    /// </summary>
    private static void ConfigureClients(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Client>(entity =>
        {
            entity.ToTable("CoreClients");
            entity.HasKey(client => client.Id);
            entity.Property(client => client.ClientCode).HasMaxLength(10).IsRequired();
            entity.Property(client => client.ClientCodeNormalized).HasMaxLength(10).IsRequired();
            entity.Property(client => client.ClientNameEn).HasMaxLength(200).IsRequired();
            entity.Property(client => client.ClientNameAr).HasMaxLength(200);
            entity.Property(client => client.ClientAddressEn).HasMaxLength(400).IsRequired();
            entity.Property(client => client.ClientAddressAr).HasMaxLength(400);
            entity.Property(client => client.Status).HasConversion<int>();
            entity.Property(client => client.RowVersion).IsRowVersion();
            entity.Ignore(client => client.IsActive);

            entity.HasOne<Agent>()
                .WithMany()
                .HasForeignKey(client => client.KamAgentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(client => client.ClientCodeNormalized).IsUnique();
            entity.HasIndex(client => new { client.KamAgentId, client.Status });
            entity.HasIndex(client => client.Status);
        });

        modelBuilder.Entity<ClientCaseflow>(entity =>
        {
            entity.ToTable("CoreClientCaseflows");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.SourceDefinitionId).HasMaxLength(100).IsRequired();
            entity.Property(row => row.Description).HasMaxLength(300).IsRequired();
            entity.Property(row => row.CreatedBy).HasMaxLength(200).IsRequired();
            entity.Property(row => row.Status).HasConversion<int>();
            entity.Property(row => row.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(row => row.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(row => new { row.ClientId, row.Status });
            entity.HasIndex(row => row.ClientId)
                .IsUnique()
                .HasFilter("[Status] = 2")
                .HasDatabaseName("IX_CoreClientCaseflows_OneActivePerClient");
        });

        modelBuilder.Entity<ClientCheckDefinition>(entity =>
        {
            entity.ToTable("CoreClientCheckDefinitions");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.CheckCode).HasMaxLength(50).IsRequired();
            entity.Property(row => row.CheckNameEn).HasMaxLength(200).IsRequired();
            entity.Property(row => row.CheckNameAr).HasMaxLength(200);
            entity.Property(row => row.Family).HasMaxLength(64).IsRequired();
            entity.Property(row => row.CreatedBy).HasMaxLength(200).IsRequired();
            entity.Property(row => row.Status).HasConversion<int>();
            entity.Property(row => row.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(row => row.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(row => new { row.ClientId, row.CheckCode })
                .IsUnique()
                .HasFilter("[Status] = 2")
                .HasDatabaseName("IX_CoreClientCheckDefinitions_OneActivePerCode");
        });

        modelBuilder.Entity<ClientCheckPackage>(entity =>
        {
            entity.ToTable("CoreClientCheckPackages");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.PackageCode).HasMaxLength(50).IsRequired();
            entity.Property(row => row.PackageNameEn).HasMaxLength(200).IsRequired();
            entity.Property(row => row.PackageNameAr).HasMaxLength(200);
            entity.Property(row => row.Price).HasPrecision(18, 2);
            entity.Property(row => row.Currency).HasMaxLength(3).IsRequired();
            entity.Property(row => row.CreatedBy).HasMaxLength(200).IsRequired();
            entity.Property(row => row.Status).HasConversion<int>();
            entity.Property(row => row.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(row => row.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            // One active package per client (D6): a client subscribes to one package, and extras are checks.
            entity.HasIndex(row => row.ClientId)
                .IsUnique()
                .HasFilter("[Status] = 2")
                .HasDatabaseName("IX_CoreClientCheckPackages_OneActivePerClient");

            entity.HasIndex(row => new { row.ClientId, row.PackageCode });
        });

        modelBuilder.Entity<ClientCheckKeyword>(entity =>
        {
            entity.ToTable("CoreClientCheckKeywords");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.CheckCode).HasMaxLength(50).IsRequired();
            entity.Property(row => row.Keyword).HasMaxLength(100).IsRequired();
            entity.Property(row => row.KeywordNormalized).HasMaxLength(100).IsRequired();
            entity.Property(row => row.Language).HasMaxLength(5).IsRequired();
            entity.Property(row => row.CreatedBy).HasMaxLength(200).IsRequired();
            entity.Property(row => row.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(row => row.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            // D5: a keyword is unique inside its client, never across the platform.
            entity.HasIndex(row => new { row.ClientId, row.KeywordNormalized }).IsUnique();
            entity.HasIndex(row => new { row.ClientId, row.CheckCode });
        });

        modelBuilder.Entity<ClientConfigurationHistory>(entity =>
        {
            entity.ToTable("CoreClientConfigurationHistory");
            entity.HasKey(entry => entry.Id);
            entity.Property(entry => entry.ConfigurationType).HasMaxLength(20).IsRequired();
            entity.Property(entry => entry.ReferenceCode).HasMaxLength(100).IsRequired();
            entity.Property(entry => entry.ChangeType).HasConversion<int>();
            entity.Property(entry => entry.ChangedBy).HasMaxLength(200).IsRequired();

            entity.HasOne<Client>().WithMany().HasForeignKey(entry => entry.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(entry => new { entry.ClientId, entry.ChangedAt });
            entity.HasIndex(entry => new { entry.ConfigurationType, entry.ReferenceCode });
        });
    }

    /// <summary>
    /// The global design catalogues. These are the <em>documents</em>; a tenant-wide Elsa table is a
    /// rebuildable projection of them, which is why nothing here carries a tenant column.
    /// </summary>
    private static void ConfigureDefinitions(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CoreWorkflowDefinition>(entity =>
        {
            entity.ToTable("CoreWorkflowDefinitions");
            entity.HasKey(definition => definition.DefinitionId);
            entity.Property(definition => definition.DefinitionId).HasMaxLength(100);
            entity.Property(definition => definition.WorkflowName).HasMaxLength(200).IsRequired();
            entity.Property(definition => definition.Description).HasMaxLength(1000).IsRequired();
            entity.Property(definition => definition.Status).HasConversion<int>();
            entity.Property(definition => definition.RowVersion).IsRowVersion();
            entity.HasIndex(definition => definition.Status);
        });

        modelBuilder.Entity<CoreWorkflowDefinitionVersion>(entity =>
        {
            entity.ToTable("CoreWorkflowDefinitionVersions");
            entity.HasKey(version => new { version.DefinitionId, version.Version });
            entity.Property(version => version.DefinitionId).HasMaxLength(100);
            entity.Property(version => version.Fingerprint).HasMaxLength(64).IsRequired();
            entity.Property(version => version.PublishedBy).HasMaxLength(200).IsRequired();

            entity.HasOne<CoreWorkflowDefinition>()
                .WithMany()
                .HasForeignKey(version => version.DefinitionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(version => version.Fingerprint);
        });

        modelBuilder.Entity<CoreCheckDefinition>(entity =>
        {
            entity.ToTable("CoreCheckDefinitions");
            entity.HasKey(check => check.Id);
            entity.Property(check => check.CheckCode).HasMaxLength(50).IsRequired();
            entity.Property(check => check.CheckCodeNormalized).HasMaxLength(50).IsRequired();
            entity.Property(check => check.CheckNameEn).HasMaxLength(200).IsRequired();
            entity.Property(check => check.CheckNameAr).HasMaxLength(200);
            entity.Property(check => check.DescriptionEn).HasMaxLength(1000).IsRequired();
            entity.Property(check => check.DescriptionAr).HasMaxLength(1000);
            entity.Property(check => check.Family).HasMaxLength(64);
            entity.Property(check => check.Status).HasConversion<int>();
            entity.Property(check => check.RowVersion).IsRowVersion();

            entity.HasIndex(check => check.CheckCodeNormalized).IsUnique();
            entity.HasIndex(check => check.Status);
        });

        modelBuilder.Entity<CoreCheckDefinitionVersion>(entity =>
        {
            entity.ToTable("CoreCheckDefinitionVersions");
            entity.HasKey(version => new { version.CheckDefinitionId, version.Version });
            entity.Property(version => version.Fingerprint).HasMaxLength(64).IsRequired();
            entity.Property(version => version.Family).HasMaxLength(64).IsRequired();
            entity.Property(version => version.PublishedBy).HasMaxLength(200).IsRequired();

            entity.HasOne<CoreCheckDefinition>()
                .WithMany()
                .HasForeignKey(version => version.CheckDefinitionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(version => version.Fingerprint);
        });

        modelBuilder.Entity<CoreCheckPackage>(entity =>
        {
            entity.ToTable("CoreCheckPackages");
            entity.HasKey(package => package.Id);
            entity.Property(package => package.PackageCode).HasMaxLength(50).IsRequired();
            entity.Property(package => package.PackageCodeNormalized).HasMaxLength(50).IsRequired();
            entity.Property(package => package.PackageNameEn).HasMaxLength(200).IsRequired();
            entity.Property(package => package.PackageNameAr).HasMaxLength(200);
            entity.Property(package => package.DescriptionEn).HasMaxLength(1000).IsRequired();
            entity.Property(package => package.DescriptionAr).HasMaxLength(1000);
            entity.Property(package => package.CurrentPrice).HasPrecision(18, 2);
            entity.Property(package => package.CurrentCurrency).HasMaxLength(3).IsRequired();
            entity.Property(package => package.Status).HasConversion<int>();
            entity.Property(package => package.RowVersion).IsRowVersion();

            entity.HasIndex(package => package.PackageCodeNormalized).IsUnique();
            entity.HasIndex(package => package.Status);
        });

        modelBuilder.Entity<CoreCheckPackageVersion>(entity =>
        {
            entity.ToTable("CoreCheckPackageVersions");
            entity.HasKey(version => new { version.PackageDefinitionId, version.Version });
            entity.Property(version => version.Fingerprint).HasMaxLength(64).IsRequired();
            entity.Property(version => version.Price).HasPrecision(18, 2);
            entity.Property(version => version.Currency).HasMaxLength(3).IsRequired();
            entity.Property(version => version.PublishedBy).HasMaxLength(200).IsRequired();

            entity.HasOne<CoreCheckPackage>()
                .WithMany()
                .HasForeignKey(version => version.PackageDefinitionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(version => version.Fingerprint);
        });
    }
}
