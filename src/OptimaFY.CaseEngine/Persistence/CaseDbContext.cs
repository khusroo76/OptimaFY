using Microsoft.EntityFrameworkCore;
using OptimaFY.CaseEngine.Cases;
using OptimaFY.Core.Persistence;

namespace OptimaFY.CaseEngine.Persistence;

/// <summary>CaseEngine owns the case aggregate; spoke checks are stored as an owned collection.</summary>
public sealed class CaseDbContext : ServiceDbContext
{
    public CaseDbContext(DbContextOptions<CaseDbContext> options) : base(options)
    {
    }

    public DbSet<CaseFile> Cases => Set<CaseFile>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<CaseFile>(entity =>
        {
            entity.ToTable("Cases");
            entity.HasKey(file => file.Id);
            entity.Property(file => file.ReferenceNumber).HasMaxLength(32).IsRequired();
            entity.Property(file => file.ApplicantId).HasMaxLength(100).IsRequired();
            entity.Property(file => file.ApplicantName).HasMaxLength(200).IsRequired();
            entity.Property(file => file.ApplicantEmail).HasMaxLength(320).IsRequired();
            entity.Property(file => file.ApplicantPhone).HasMaxLength(32);
            entity.Property(file => file.SubjectName).HasMaxLength(200);
            entity.Property(file => file.CustomerId).HasMaxLength(64);
            entity.Property(file => file.OwnerAgentId).HasMaxLength(100);
            entity.Property(file => file.InsufficiencyReason).HasMaxLength(2000);
            entity.Property(file => file.Stage).HasConversion<byte>().IsRequired();
            entity.Property(file => file.Status).HasConversion<byte>().IsRequired();
            entity.Property(file => file.Outcome).HasConversion<byte>().IsRequired();
            entity.Property(file => file.ReportOutcome).HasConversion<byte>().IsRequired();
            entity.Property(file => file.RowVersion).IsRowVersion();

            // Pending outbox events are transient: they must never be persisted with the aggregate.
            entity.Ignore(file => file.PendingEvents);

            entity.HasIndex(file => file.ReferenceNumber).IsUnique();
            entity.HasIndex(file => new { file.Stage, file.Status });
            entity.HasIndex(file => new { file.OwnerAgentId, file.Stage });
            entity.HasIndex(file => new { file.ApplicantId, file.SubmittedAt });
            entity.HasIndex(file => new { file.CustomerId, file.Stage });

            entity.OwnsMany(file => file.SpokeChecks, checks =>
            {
                checks.ToTable("CaseSpokeChecks");
                checks.WithOwner().HasForeignKey(check => check.CaseId);
                checks.HasKey(check => new { check.CaseId, check.Type });
                checks.Property(check => check.Type).HasConversion<byte>();
                checks.Property(check => check.Stage).HasConversion<byte>();
                checks.Property(check => check.Status).HasConversion<byte>();
                checks.Property(check => check.Result).HasConversion<byte>();
                checks.Property(check => check.MlrGapReason).HasMaxLength(2000);
                checks.Ignore(check => check.IsTerminal);
            });
        });
    }
}
