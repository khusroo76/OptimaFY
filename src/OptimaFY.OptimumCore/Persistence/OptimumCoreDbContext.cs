using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Persistence;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Persistence;

/// <summary>
/// OptimumCore's own database: the staff roster, its roles and (from the next module) the
/// organisation hierarchy, clients, agreements and check definitions. Definitions themselves stay in
/// each tenant's workflow database; this context only holds business configuration.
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
}
