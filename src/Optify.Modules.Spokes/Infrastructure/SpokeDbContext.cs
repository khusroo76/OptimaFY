using Microsoft.EntityFrameworkCore;
using Optify.Modules.Spokes.Domain;

namespace Optify.Modules.Spokes.Infrastructure;

/// <summary>
/// EF Core context for the Spokes module. Owns check items, their results,
/// and the check-level audit trail.
/// </summary>
public class SpokeDbContext : DbContext
{
    /// <summary>Initializes a new instance.</summary>
    public SpokeDbContext(DbContextOptions<SpokeDbContext> options) : base(options) { }

    /// <summary>Education claims.</summary>
    public DbSet<EducationalDetail> EducationalDetails => Set<EducationalDetail>();

    /// <summary>Employment claims.</summary>
    public DbSet<ExperienceDetail> ExperienceDetails => Set<ExperienceDetail>();

    /// <summary>Education check attempts.</summary>
    public DbSet<EducationCheckResult> EducationCheckResults => Set<EducationCheckResult>();

    /// <summary>Employment check attempts.</summary>
    public DbSet<EmploymentCheckResult> EmploymentCheckResults => Set<EmploymentCheckResult>();

    /// <summary>Check-level audit trail.</summary>
    public DbSet<CheckStateHistory> CheckStateHistory => Set<CheckStateHistory>();

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.Entity<EducationalDetail>(e =>
        {
            e.ToTable("EducationalDetails");
            e.HasKey(x => x.EducationalDetailId);
            e.HasIndex(x => x.CaseId);
            e.HasIndex(x => new { x.CaseId, x.CurrentStageId });
            e.Property(x => x.InputJson).IsRequired();
        });

        mb.Entity<ExperienceDetail>(e =>
        {
            e.ToTable("ExperienceDetails");
            e.HasKey(x => x.ExperienceDetailId);
            e.HasIndex(x => x.CaseId);
            e.HasIndex(x => new { x.CaseId, x.CurrentStageId });
            e.Property(x => x.InputJson).IsRequired();
        });

        mb.Entity<EducationCheckResult>(e =>
        {
            e.ToTable("EducationCheckResults");
            e.HasKey(x => x.EducationCheckResultId);
            e.HasIndex(x => x.CaseId);
            e.HasIndex(x => x.EducationalDetailId);
            e.HasIndex(x => x.ResultId);
            e.Property(x => x.ResultJson).IsRequired();
            e.HasOne(x => x.EducationalDetail)
                .WithMany()
                .HasForeignKey(x => x.EducationalDetailId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        mb.Entity<EmploymentCheckResult>(e =>
        {
            e.ToTable("EmploymentCheckResults");
            e.HasKey(x => x.EmploymentCheckResultId);
            e.HasIndex(x => x.CaseId);
            e.HasIndex(x => x.ExperienceDetailId);
            e.HasIndex(x => x.ResultId);
            e.Property(x => x.ResultJson).IsRequired();
            e.HasOne(x => x.ExperienceDetail)
                .WithMany()
                .HasForeignKey(x => x.ExperienceDetailId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        mb.Entity<CheckStateHistory>(e =>
        {
            e.ToTable("CheckStateHistory");
            e.HasKey(x => x.Id);
            e.Property(x => x.CheckType).HasMaxLength(50).IsRequired();
            e.Property(x => x.ChangedBy).HasMaxLength(100).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasIndex(x => new { x.CaseId, x.ChangedAt });
            e.HasIndex(x => new { x.CheckType, x.ItemId, x.ChangedAt });
        });
    }
}