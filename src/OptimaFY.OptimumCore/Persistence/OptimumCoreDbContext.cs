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

            entity.HasIndex(agent => agent.EmployeeCode).IsUnique();
            entity.HasIndex(agent => agent.Email).IsUnique();
            entity.HasIndex(agent => new { agent.IsActive, agent.OpenCaseload });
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
    }
}
