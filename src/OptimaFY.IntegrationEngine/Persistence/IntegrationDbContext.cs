using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Persistence;
using OptimaFY.IntegrationEngine.Domain;

namespace OptimaFY.IntegrationEngine.Persistence;

public sealed class IntegrationDbContext : ServiceDbContext
{
    public IntegrationDbContext(DbContextOptions<IntegrationDbContext> options) : base(options)
    {
    }

    public DbSet<CsgHandover> Handovers => Set<CsgHandover>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<CsgHandover>(entity =>
        {
            entity.ToTable("CsgHandovers");
            entity.HasKey(handover => handover.Id);
            entity.Property(handover => handover.ReferenceNumber).HasMaxLength(32).IsRequired();
            entity.Property(handover => handover.Outcome).HasConversion<byte>();
            entity.Property(handover => handover.Status).HasConversion<byte>();
            entity.Property(handover => handover.ExternalId).HasMaxLength(200);
            entity.Property(handover => handover.LastError).HasMaxLength(2000);
            entity.Property(handover => handover.RowVersion).IsRowVersion();
            entity.Ignore(handover => handover.CanRetry);

            // One handover per case: the constraint, not the caller, guarantees idempotency.
            entity.HasIndex(handover => handover.CaseId).IsUnique();
            entity.HasIndex(handover => new { handover.Status, handover.CreatedAt });
        });
    }
}
