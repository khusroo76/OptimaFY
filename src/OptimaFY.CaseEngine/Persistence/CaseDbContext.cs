using Microsoft.EntityFrameworkCore;
using OptimaFY.CaseEngine.Cases;
using OptimaFY.Core.Persistence;
using OptimaFY.Core.Workflows;

namespace OptimaFY.CaseEngine.Persistence;

/// <summary>CaseEngine owns the case aggregate; spoke checks are stored as an owned collection.</summary>
public sealed class CaseDbContext : ServiceDbContext
{
    public CaseDbContext(DbContextOptions<CaseDbContext> options) : base(options)
    {
    }

    public DbSet<CaseFile> Cases => Set<CaseFile>();

    /// <summary>Client → workflow definition binding; the definitions themselves live in OptimaWF_DB.</summary>
    public DbSet<WorkflowBinding> WorkflowBindings => Set<WorkflowBinding>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<WorkflowBinding>(entity =>
        {
            entity.ToTable("WorkflowBindings");
            entity.HasKey(binding => binding.ClientId);
            entity.Property(binding => binding.ClientId).HasMaxLength(64);
            entity.Property(binding => binding.DefinitionId).HasMaxLength(200).IsRequired();
            entity.HasIndex(binding => binding.DefinitionId);
        });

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
