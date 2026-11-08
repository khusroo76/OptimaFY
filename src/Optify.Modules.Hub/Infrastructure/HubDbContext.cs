using Microsoft.EntityFrameworkCore;
using Optify.Modules.Hub.Domain;

namespace Optify.Modules.Hub.Infrastructure;

/// <summary>
/// EF Core context for the Hub module. Owns <c>PersonalData</c> and
/// <c>CaseDocuments</c>.
/// </summary>
public class HubDbContext : DbContext
{
    /// <summary>Initializes a new instance.</summary>
    public HubDbContext(DbContextOptions<HubDbContext> options) : base(options) { }

    /// <summary>Personal data (one row per case).</summary>
    public DbSet<PersonalData> PersonalData => Set<PersonalData>();

    /// <summary>Documents attached to cases.</summary>
    public DbSet<CaseDocument> CaseDocuments => Set<CaseDocument>();

    /// <inheritdoc/>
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
            e.Property(x => x.Alpha3).HasMaxLength(3);
            e.Property(x => x.IdNo).HasMaxLength(50);
            e.Property(x => x.PassportNo).HasMaxLength(50);
        });

        mb.Entity<CaseDocument>(e =>
        {
            e.ToTable("CaseDocuments");
            e.HasKey(x => x.DocumentId);
            e.Property(x => x.FileName).HasMaxLength(300).IsRequired();
            e.Property(x => x.StoragePath).HasMaxLength(500);
            e.Property(x => x.Description).HasMaxLength(500);
            e.HasIndex(x => x.CaseId);
        });
    }
}