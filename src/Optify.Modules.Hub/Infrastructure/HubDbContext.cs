using Microsoft.EntityFrameworkCore;
using Optify.Modules.Hub.Domain;

namespace Optify.Modules.Hub.Infrastructure;

public class HubDbContext : DbContext
{
    public HubDbContext(DbContextOptions<HubDbContext> options) : base(options) { }

    public DbSet<PersonalData> PersonalData => Set<PersonalData>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.Entity<PersonalData>(e =>
        {
            e.ToTable("PersonalData");
            e.HasKey(x => x.CaseId);
            e.Property(x => x.ApplicantNameAr).HasMaxLength(200);
            e.Property(x => x.ApplicantNameEn).HasMaxLength(200);
            e.Property(x => x.NationalityNameAr).HasMaxLength(100);
            e.Property(x => x.NationalityNameEn).HasMaxLength(100);
            e.Property(x => x.IdNo).HasMaxLength(50);
            e.Property(x => x.PassportNo).HasMaxLength(50);
        });
    }
}