using Microsoft.EntityFrameworkCore;
using OptimaFY.CaseSlaEngine.Domain;
using OptimaFY.Core.Persistence;

namespace OptimaFY.CaseSlaEngine.Persistence;

public sealed class SlaDbContext : ServiceDbContext
{
    public SlaDbContext(DbContextOptions<SlaDbContext> options) : base(options)
    {
    }

    public DbSet<SlaTimer> Timers => Set<SlaTimer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<SlaTimer>(entity =>
        {
            entity.ToTable("SlaTimers");
            entity.HasKey(timer => timer.Id);
            entity.Property(timer => timer.ReferenceNumber).HasMaxLength(32).IsRequired();
            entity.Property(timer => timer.CustomerId).HasMaxLength(64).IsRequired();
            entity.Property(timer => timer.Kind).HasConversion<byte>();
            entity.Property(timer => timer.State).HasConversion<byte>();
            entity.Property(timer => timer.Band).HasConversion<byte>();

            // The rule snapshot. Every clock carries the numbers it was started under, so two customers can be
            // measured differently in the same table and a later agreement edit cannot rewrite a live clock.
            entity.Property(timer => timer.Unit).HasConversion<byte>();
            entity.Property(timer => timer.WeekCsv).HasMaxLength(80).IsRequired();
            entity.Property(timer => timer.PauseStagesCsv).HasMaxLength(200).IsRequired();

            entity.Property(timer => timer.RowVersion).IsRowVersion();
            entity.Ignore(timer => timer.IsActive);
            entity.Ignore(timer => timer.Thresholds);
            entity.Ignore(timer => timer.Week);
            entity.Ignore(timer => timer.PauseStages);
            entity.Ignore(timer => timer.Rule);
            entity.Ignore(timer => timer.LegacyThresholds);

            // One clock per case and kind: the API and the sweeper always meet the same row.
            entity.HasIndex(timer => new { timer.CaseId, timer.Kind }).IsUnique();
            entity.HasIndex(timer => new { timer.State, timer.LastEvaluatedAt });
            entity.HasIndex(timer => timer.CustomerId);
        });
    }
}
