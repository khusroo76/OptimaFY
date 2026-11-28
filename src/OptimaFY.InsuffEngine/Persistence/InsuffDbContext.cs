using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Persistence;
using OptimaFY.InsuffEngine.Domain;

namespace OptimaFY.InsuffEngine.Persistence;

public sealed class InsuffDbContext : ServiceDbContext
{
    public InsuffDbContext(DbContextOptions<InsuffDbContext> options) : base(options)
    {
    }

    public DbSet<Insufficiency> Insufficiencies => Set<Insufficiency>();

    /// <summary>Per-customer service levels; the house default lives in configuration, not here.</summary>
    public DbSet<InsufficiencySlaProfile> SlaProfiles => Set<InsufficiencySlaProfile>();

    /// <summary>Evidence kept against a follow-up attempt (metadata only; the bytes live on disk).</summary>
    public DbSet<FollowUpEvidence> FollowUpEvidence => Set<FollowUpEvidence>();

    /// <summary>Append-only audit trail; one row per state change, attempt, mark or assignment.</summary>
    public DbSet<InsufficiencyAuditEntry> AuditTrail => Set<InsufficiencyAuditEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Insufficiency>(entity =>
        {
            entity.ToTable("Insufficiencies");
            entity.HasKey(insufficiency => insufficiency.Id);
            // Keys are assigned by the domain (Guid.NewGuid) so a new attempt added to a tracked
            // aggregate is recognised as an insert, not as an update of a row that does not exist.
            entity.Property(insufficiency => insufficiency.Id).ValueGeneratedNever();
            entity.Property(insufficiency => insufficiency.ReferenceNumber).HasMaxLength(32).IsRequired();
            entity.Property(insufficiency => insufficiency.CustomerId).HasMaxLength(64);
            entity.Property(insufficiency => insufficiency.Reason).HasMaxLength(2000).IsRequired();
            entity.Property(insufficiency => insufficiency.Type).HasConversion<byte>();
            entity.Property(insufficiency => insufficiency.Status).HasConversion<byte>();
            entity.Property(insufficiency => insufficiency.Band).HasConversion<byte>();
            entity.Property(insufficiency => insufficiency.ClockState).HasConversion<byte>();
            entity.Property(insufficiency => insufficiency.SlaProfileName).HasMaxLength(100).IsRequired();
            entity.Property(insufficiency => insufficiency.ApplicantEmail).HasMaxLength(320);
            entity.Property(insufficiency => insufficiency.ApplicantName).HasMaxLength(200);
            entity.Property(insufficiency => insufficiency.ApplicantPhone).HasMaxLength(32);
            entity.Property(insufficiency => insufficiency.Locale).HasMaxLength(10);
            entity.Property(insufficiency => insufficiency.FollowUpChannelPlan).HasMaxLength(200).IsRequired();
            entity.Property(insufficiency => insufficiency.AssignedTo).HasMaxLength(Insufficiency.MaxActorLength);
            entity.Property(insufficiency => insufficiency.AssignedBy).HasMaxLength(Insufficiency.MaxActorLength);
            entity.Property(insufficiency => insufficiency.Mark).HasConversion<byte>();
            entity.Property(insufficiency => insufficiency.MarkedBy).HasMaxLength(Insufficiency.MaxActorLength);
            entity.Property(insufficiency => insufficiency.MarkNote).HasMaxLength(Insufficiency.MaxNoteLength);
            entity.Property(insufficiency => insufficiency.RowVersion).IsRowVersion();

            // Derived values: computed from the clock, never persisted.
            entity.Ignore(insufficiency => insufficiency.IsOpen);
            entity.Ignore(insufficiency => insufficiency.IsDefaultProfile);
            entity.Ignore(insufficiency => insufficiency.Thresholds);
            entity.Ignore(insufficiency => insufficiency.NextAttemptNumber);
            entity.Ignore(insufficiency => insufficiency.AttemptsRemaining);
            entity.Ignore(insufficiency => insufficiency.FollowUpChannels);
            entity.Ignore(insufficiency => insufficiency.NextAttemptPlan);
            entity.Ignore(insufficiency => insufficiency.EvidenceCount);
            entity.Ignore(insufficiency => insufficiency.Contact);

            entity.HasIndex(insufficiency => new { insufficiency.CaseId, insufficiency.Status });
            entity.HasIndex(insufficiency => insufficiency.NextAttemptDueAt);
            entity.HasIndex(insufficiency => insufficiency.WindowEndsAt);
            entity.HasIndex(insufficiency => new { insufficiency.CustomerId, insufficiency.ResolvedAt });
            entity.HasIndex(insufficiency => new { insufficiency.AssignedTo, insufficiency.ResolvedAt });
            entity.HasIndex(insufficiency => new { insufficiency.Mark, insufficiency.ResolvedAt });

            entity.HasMany(insufficiency => insufficiency.Attempts)
                .WithOne()
                .HasForeignKey(attempt => attempt.InsufficiencyId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(insufficiency => insufficiency.AuditEntries)
                .WithOne()
                .HasForeignKey(entry => entry.InsufficiencyId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<InsufficiencyAuditEntry>(entity =>
        {
            entity.ToTable("InsufficiencyAuditTrail");
            entity.HasKey(entry => entry.Id);
            entity.Property(entry => entry.Id).ValueGeneratedNever();
            entity.Property(entry => entry.Action).HasMaxLength(64).IsRequired();
            entity.Property(entry => entry.FromStatus).HasConversion<byte>();
            entity.Property(entry => entry.ToStatus).HasConversion<byte>();
            entity.Property(entry => entry.Actor).HasMaxLength(Insufficiency.MaxActorLength).IsRequired();
            entity.Property(entry => entry.Note).HasMaxLength(Insufficiency.MaxNoteLength);
            // The trail is read oldest-first per insufficiency and filtered by case for the case view.
            entity.HasIndex(entry => new { entry.InsufficiencyId, entry.OccurredAt, entry.Id });
            entity.HasIndex(entry => new { entry.CaseId, entry.OccurredAt });
            entity.HasIndex(entry => entry.Action);
        });

        modelBuilder.Entity<InsufficiencyAttempt>(entity =>
        {
            entity.ToTable("InsufficiencyAttempts");
            entity.HasKey(attempt => attempt.Id);
            entity.Property(attempt => attempt.Id).ValueGeneratedNever();
            entity.Property(attempt => attempt.Channel).HasConversion<byte>();
            entity.Property(attempt => attempt.Status).HasConversion<byte>();
            entity.Property(attempt => attempt.Outcome).HasConversion<byte>();
            entity.Property(attempt => attempt.PerformedBy).HasMaxLength(100);
            entity.Property(attempt => attempt.Notes).HasMaxLength(2000);
            entity.Property(attempt => attempt.Recipient).HasMaxLength(320);
            entity.Property(attempt => attempt.TemplateKey).HasMaxLength(100);
            entity.Property(attempt => attempt.ProviderMessageId).HasMaxLength(200);
            entity.Property(attempt => attempt.CalledNumber).HasMaxLength(32);
            entity.Ignore(attempt => attempt.IsPerformed);
            entity.HasIndex(attempt => new { attempt.InsufficiencyId, attempt.AttemptNumber }).IsUnique();
            entity.HasIndex(attempt => attempt.NotificationId);

            entity.HasMany(attempt => attempt.Evidence)
                .WithOne()
                .HasForeignKey(evidence => evidence.AttemptId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<FollowUpEvidence>(entity =>
        {
            entity.ToTable("InsufficiencyFollowUpEvidence");
            entity.HasKey(evidence => evidence.Id);
            entity.Property(evidence => evidence.Id).ValueGeneratedNever();
            entity.Property(evidence => evidence.FileName).HasMaxLength(260).IsRequired();
            entity.Property(evidence => evidence.ContentType).HasMaxLength(100).IsRequired();
            entity.Property(evidence => evidence.StoragePath).HasMaxLength(400).IsRequired();
            entity.Property(evidence => evidence.Notes).HasMaxLength(1000);
            entity.Property(evidence => evidence.UploadedBy).HasMaxLength(100);
            entity.Ignore(evidence => evidence.IsImage);
            entity.HasIndex(evidence => evidence.InsufficiencyId);
        });

        modelBuilder.Entity<InsufficiencySlaProfile>(entity =>
        {
            entity.ToTable("InsufficiencySlaProfiles");
            entity.HasKey(profile => profile.Id);
            entity.Property(profile => profile.Id).ValueGeneratedNever();
            entity.Property(profile => profile.CustomerId).HasMaxLength(64).IsRequired();
            entity.Property(profile => profile.Name).HasMaxLength(200).IsRequired();
            entity.Property(profile => profile.FollowUpChannelPlan).HasMaxLength(200).IsRequired();
            entity.Property(profile => profile.RowVersion).IsRowVersion();
            entity.Ignore(profile => profile.Thresholds);
            entity.HasIndex(profile => profile.CustomerId).IsUnique();
        });
    }
}
