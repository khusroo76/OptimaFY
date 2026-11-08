using Microsoft.EntityFrameworkCore;
using Optify.Modules.Spokes.Domain;

namespace Optify.Modules.Spokes.Infrastructure;

public class SpokeDbContext : DbContext
{
    public SpokeDbContext(DbContextOptions<SpokeDbContext> options) : base(options) { }

    public DbSet<SpokeExecution> SpokeExecutions => Set<SpokeExecution>();
    public DbSet<EducationCheckResult> EducationCheckResults => Set<EducationCheckResult>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.Entity<SpokeExecution>(e =>
        {
            e.ToTable("SpokeExecutions");
            e.HasKey(x => x.Id);
            e.Property(x => x.SpokeType).HasMaxLength(50).IsRequired();
        });

        mb.Entity<EducationCheckResult>(e =>
        {
            e.ToTable("EducationCheckResults");
            e.HasKey(x => x.Id);
            e.Property(x => x.InstitutionName).HasMaxLength(200);
            e.Property(x => x.ResultJson).IsRequired();
        });
    }
}