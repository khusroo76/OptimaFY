using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Persistence;
using OptimaFY.SpokeEngine.Domain;

namespace OptimaFY.SpokeEngine.Persistence;

public sealed class SpokeDbContext : ServiceDbContext
{
    public SpokeDbContext(DbContextOptions<SpokeDbContext> options) : base(options)
    {
    }

    public DbSet<SpokeCheckRecord> Checks => Set<SpokeCheckRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<SpokeCheckRecord>(entity =>
        {
            entity.ToTable("SpokeChecks");

            // One row per check of a case, keyed by the check code: a case may run any number of checks and
            // the same family twice, so the family cannot be part of the identity.
            entity.HasKey(check => new { check.CaseId, check.CheckCode });
            entity.Property(check => check.ReferenceNumber).HasMaxLength(32).IsRequired();
            entity.Property(check => check.CheckCode).HasMaxLength(64).IsRequired();
            entity.Property(check => check.Family).HasMaxLength(64).IsRequired();
            entity.Property(check => check.Stage).HasConversion<byte>();
            entity.Property(check => check.Status).HasConversion<byte>();
            entity.Property(check => check.Result).HasConversion<byte>();
            entity.Property(check => check.MlrGapReason).HasMaxLength(2000);
            entity.Property(check => check.RowVersion).IsRowVersion();
            entity.Ignore(check => check.IsTerminal);
            entity.HasIndex(check => new { check.Stage, check.LastUpdatedAt });
            entity.HasIndex(check => new { check.Family, check.Stage });
        });
    }
}
