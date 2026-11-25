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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Insufficiency>(entity =>
        {
            entity.ToTable("Insufficiencies");
            entity.HasKey(insufficiency => insufficiency.Id);
            entity.Property(insufficiency => insufficiency.ReferenceNumber).HasMaxLength(32).IsRequired();
            entity.Property(insufficiency => insufficiency.Reason).HasMaxLength(2000).IsRequired();
            entity.Property(insufficiency => insufficiency.Type).HasConversion<byte>();
            entity.Property(insufficiency => insufficiency.Status).HasConversion<byte>();
            entity.Property(insufficiency => insufficiency.SlaBand).HasMaxLength(50);
            entity.Property(insufficiency => insufficiency.RowVersion).IsRowVersion();
            entity.Ignore(insufficiency => insufficiency.IsOpen);

            entity.HasIndex(insufficiency => new { insufficiency.CaseId, insufficiency.Status });
            entity.HasIndex(insufficiency => insufficiency.NextAttemptDueAt);

            entity.HasMany(insufficiency => insufficiency.Attempts)
                .WithOne()
                .HasForeignKey(attempt => attempt.InsufficiencyId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<InsufficiencyAttempt>(entity =>
        {
            entity.ToTable("InsufficiencyAttempts");
            entity.HasKey(attempt => attempt.Id);
            entity.Property(attempt => attempt.Channel).HasConversion<byte>();
            entity.Property(attempt => attempt.Status).HasConversion<byte>();
            entity.Property(attempt => attempt.Outcome).HasConversion<byte>();
            entity.Property(attempt => attempt.PerformedBy).HasMaxLength(100);
            entity.Property(attempt => attempt.Notes).HasMaxLength(2000);
            entity.HasIndex(attempt => new { attempt.InsufficiencyId, attempt.AttemptNumber }).IsUnique();
        });
    }
}
