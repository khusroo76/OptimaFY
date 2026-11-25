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
            entity.Property(timer => timer.Kind).HasConversion<byte>();
            entity.Property(timer => timer.State).HasConversion<byte>();
            entity.Property(timer => timer.Band).HasConversion<byte>();
            entity.Property(timer => timer.RowVersion).IsRowVersion();
            entity.Ignore(timer => timer.IsActive);

            // One clock per case and kind: the API and the sweeper always meet the same row.
            entity.HasIndex(timer => new { timer.CaseId, timer.Kind }).IsUnique();
            entity.HasIndex(timer => new { timer.State, timer.LastEvaluatedAt });
        });
    }
}
