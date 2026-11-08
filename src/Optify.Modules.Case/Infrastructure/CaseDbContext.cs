using Microsoft.EntityFrameworkCore;
using Optify.Modules.Case.Domain;
using Optify.Shared.States;

namespace Optify.Modules.Case.Infrastructure;

/// <summary>
/// EF Core context for the Case module. Owns <c>Cases</c>,
/// <c>CaseStateHistory</c>, <c>CaseDeficiencies</c>, and the lookup tables.
/// </summary>
public class CaseDbContext : DbContext
{
    /// <summary>Initializes a new instance.</summary>
    public CaseDbContext(DbContextOptions<CaseDbContext> options) : base(options) { }

    /// <summary>Case header table.</summary>
    public DbSet<Domain.Case> Cases => Set<Domain.Case>();

    /// <summary>Case-level audit trail.</summary>
    public DbSet<CaseStateHistory> CaseStateHistory => Set<CaseStateHistory>();

    /// <summary>Data validation deficiencies.</summary>
    public DbSet<CaseDeficiency> CaseDeficiencies => Set<CaseDeficiency>();

    /// <summary>Stage lookup.</summary>
    public DbSet<CaseStates> CaseStates => Set<CaseStates>();

    /// <summary>Allowed transition lookup.</summary>
    public DbSet<CaseStateTransitions> CaseStateTransitions => Set<CaseStateTransitions>();

    /// <summary>Status lookup.</summary>
    public DbSet<CheckStatuses> CheckStatuses => Set<CheckStatuses>();

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.Entity<Domain.Case>(e =>
        {
            e.ToTable("Cases");
            e.HasKey(x => x.CaseId);
            e.Property(x => x.JoinRequestId).HasMaxLength(50).IsRequired();
            e.Property(x => x.RegulatoryName).HasMaxLength(100).IsRequired();
            e.Property(x => x.ReportUrl).HasMaxLength(500);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasIndex(x => x.CurrentStateId);
            e.HasIndex(x => x.CurrentResultId);
        });

        mb.Entity<CaseStateHistory>(e =>
        {
            e.ToTable("CaseStateHistory");
            e.HasKey(x => x.Id);
            e.Property(x => x.ChangedBy).HasMaxLength(100).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasIndex(x => new { x.CaseId, x.ChangedAt });
            e.HasOne(x => x.Case).WithMany(c => c.StateHistory)
                .HasForeignKey(x => x.CaseId);
        });

        mb.Entity<CaseDeficiency>(e =>
        {
            e.ToTable("CaseDeficiencies");
            e.HasKey(x => x.Id);
            e.Property(x => x.FieldName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(200).IsRequired();
            e.Property(x => x.Severity).HasMaxLength(20).IsRequired();
            e.Property(x => x.SpokeType).HasMaxLength(50);
            e.HasIndex(x => x.CaseId);
        });

        mb.Entity<CaseStates>(e =>
        {
            e.ToTable("CaseStates");
            e.HasKey(x => x.StateId);
            e.Property(x => x.StateId).ValueGeneratedNever();
            e.Property(x => x.StateCode).HasMaxLength(30).IsRequired();
            e.Property(x => x.DisplayNameEn).HasMaxLength(100).IsRequired();
            e.Property(x => x.DisplayNameAr).HasMaxLength(100).IsRequired();
            e.Property(x => x.Level).HasMaxLength(10).IsRequired();
        });

        mb.Entity<CaseStateTransitions>(e =>
        {
            e.ToTable("CaseStateTransitions");
            e.HasKey(x => new { x.FromStateId, x.ToStateId });
        });

        mb.Entity<CheckStatuses>(e =>
        {
            e.ToTable("CheckStatuses");
            e.HasKey(x => x.StatusId);
            e.Property(x => x.StatusId).ValueGeneratedNever();
            e.Property(x => x.StatusCode).HasMaxLength(40).IsRequired();
            e.Property(x => x.DisplayNameEn).HasMaxLength(100).IsRequired();
            e.Property(x => x.DisplayNameAr).HasMaxLength(100).IsRequired();
            e.HasIndex(x => x.StageId);
        });
    }
}