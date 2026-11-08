using Microsoft.EntityFrameworkCore;
using Optify.Modules.Case.Domain;

namespace Optify.Modules.Case.Infrastructure;

public class CaseDbContext : DbContext
{
    public CaseDbContext(DbContextOptions<CaseDbContext> options) : base(options) { }

    public DbSet<Domain.Case> Cases => Set<Domain.Case>();
    public DbSet<CaseStateHistory> CaseStateHistory => Set<CaseStateHistory>();
    public DbSet<CaseDeficiency> CaseDeficiencies => Set<CaseDeficiency>();
    public DbSet<CaseStates> CaseStates => Set<CaseStates>();
    public DbSet<CaseStateTransitions> CaseStateTransitions => Set<CaseStateTransitions>();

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
        });

        mb.Entity<CaseStateHistory>(e =>
        {
            e.ToTable("CaseStateHistory");
            e.HasKey(x => x.Id);
            e.Property(x => x.ChangedBy).HasMaxLength(100).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasOne(x => x.Case).WithMany(c => c.StateHistory).HasForeignKey(x => x.CaseId);
        });

        mb.Entity<CaseDeficiency>(e =>
        {
            e.ToTable("CaseDeficiencies");
            e.HasKey(x => x.Id);
            e.Property(x => x.FieldName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Reason).HasMaxLength(200).IsRequired();
            e.Property(x => x.Severity).HasMaxLength(20).IsRequired();
            e.Property(x => x.SpokeType).HasMaxLength(50);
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
    }
}