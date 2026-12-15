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

    /// <summary>Year-scoped reference counter behind <c>MMYYYY-{SHORT}-{000001}</c>.</summary>
    public DbSet<CaseReferenceCounter> CaseReferenceCounters => Set<CaseReferenceCounter>();

    /// <summary>Intake evidence: metadata and content hashes of the documents an applicant submitted.</summary>
    public DbSet<CaseDocument> CaseDocuments => Set<CaseDocument>();

    /// <summary>Intake data: the normalised values validated against each check's frozen schema.</summary>
    public DbSet<CaseCheckSubmission> CaseCheckSubmissions => Set<CaseCheckSubmission>();

    /// <summary>Client → workflow definition binding; the definitions themselves live in OptimaWF_DB.</summary>
    public DbSet<WorkflowBinding> WorkflowBindings => Set<WorkflowBinding>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<CaseReferenceCounter>(entity =>
        {
            entity.ToTable("CaseReferenceCounters");
            entity.HasKey(counter => counter.Year);
            entity.Property(counter => counter.Year).ValueGeneratedNever();
            entity.Property(counter => counter.RowVersion).IsRowVersion();
        });

        modelBuilder.Entity<CaseDocument>(entity =>
        {
            entity.ToTable("CaseDocuments");
            entity.HasKey(document => document.Id);
            entity.Property(document => document.CheckCode).HasMaxLength(64).IsRequired();
            entity.Property(document => document.FileName).HasMaxLength(255).IsRequired();
            entity.Property(document => document.ContentType).HasMaxLength(100).IsRequired();
            entity.Property(document => document.Sha256).HasMaxLength(64).IsRequired();

            entity.HasOne<CaseFile>().WithMany().HasForeignKey(document => document.CaseId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(document => new { document.CaseId, document.CheckCode });
        });

        modelBuilder.Entity<CaseCheckSubmission>(entity =>
        {
            entity.ToTable("CaseCheckSubmissions");
            entity.HasKey(submission => submission.Id);
            entity.Property(submission => submission.CheckCode).HasMaxLength(64).IsRequired();

            entity.HasOne<CaseFile>().WithMany().HasForeignKey(submission => submission.CaseId)
                .OnDelete(DeleteBehavior.Cascade);

            // One submission per check per case: a redelivered intake replaces nothing, it is refused earlier.
            entity.HasIndex(submission => new { submission.CaseId, submission.CheckCode }).IsUnique();
        });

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
            entity.Property(file => file.CancelledReason).HasMaxLength(2000);

            // The configuration the case was pinned to at activation. The definition id and version are
            // projected out of the snapshot so the retire guard can be answered without parsing JSON.
            entity.Property(file => file.ConfigurationDefinitionId).HasMaxLength(100);
            entity.Property(file => file.ConfigurationFingerprint).HasMaxLength(64);
            entity.Ignore(file => file.Configuration);
            entity.Ignore(file => file.IsConfigurationPinned);
            entity.Ignore(file => file.ChecksToRun);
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

            entity.OwnsMany(file => file.Checks, checks =>
            {
                checks.ToTable("CaseChecks");

                // The check code is the key: a case runs as many checks as its configuration pinned, and a
                // family may repeat (two education checks are two rows).
                checks.WithOwner().HasForeignKey(check => check.CaseId);
                checks.HasKey(check => new { check.CaseId, check.CheckCode });
                checks.Property(check => check.CheckCode).HasMaxLength(64).IsRequired();
                checks.Property(check => check.Family).HasMaxLength(64).IsRequired();
                checks.Property(check => check.Stage).HasConversion<byte>();
                checks.Property(check => check.Status).HasConversion<byte>();
                checks.Property(check => check.Result).HasConversion<byte>();
                checks.Property(check => check.MlrGapReason).HasMaxLength(2000);
                checks.HasIndex(check => check.Family);
                checks.Ignore(check => check.IsTerminal);
            });
        });
    }
}
