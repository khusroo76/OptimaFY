using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Persistence;
using OptimaFY.NotificationEngine.Domain;

namespace OptimaFY.NotificationEngine.Persistence;

public sealed class NotificationDbContext : ServiceDbContext
{
    public NotificationDbContext(DbContextOptions<NotificationDbContext> options) : base(options)
    {
    }

    public DbSet<NotificationMessage> Messages => Set<NotificationMessage>();

    public DbSet<NotificationTemplate> Templates => Set<NotificationTemplate>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<NotificationMessage>(entity =>
        {
            entity.ToTable("NotificationMessages");
            entity.HasKey(message => message.Id);
            entity.Property(message => message.Recipient).HasMaxLength(320).IsRequired();
            entity.Property(message => message.RecipientId).HasMaxLength(100);
            entity.Property(message => message.TemplateKey).HasMaxLength(NotificationTemplate.MaxKeyLength).IsRequired();
            entity.Property(message => message.Subject).HasMaxLength(NotificationTemplate.MaxSubjectLength);
            entity.Property(message => message.Body).HasMaxLength(NotificationTemplate.MaxBodyLength).IsRequired();
            entity.Property(message => message.ProviderMessageId).HasMaxLength(200);
            entity.Property(message => message.LastError).HasMaxLength(2000);
            entity.Property(message => message.Channel).HasConversion<byte>();
            entity.Property(message => message.Status).HasConversion<byte>();
            entity.Property(message => message.RowVersion).IsRowVersion();
            entity.Ignore(message => message.CanRetry);

            entity.HasIndex(message => new { message.CaseId, message.CreatedAt });
            entity.HasIndex(message => new { message.Status, message.CreatedAt });
            entity.HasIndex(message => message.TemplateId);
        });

        modelBuilder.Entity<NotificationTemplate>(entity =>
        {
            entity.ToTable("NotificationTemplates");
            entity.HasKey(template => template.Id);
            entity.Property(template => template.Key).HasMaxLength(NotificationTemplate.MaxKeyLength).IsRequired();
            entity.Property(template => template.Locale).HasMaxLength(NotificationTemplate.MaxLocaleLength).IsRequired();
            entity.Property(template => template.Subject).HasMaxLength(NotificationTemplate.MaxSubjectLength);
            entity.Property(template => template.Body).HasMaxLength(NotificationTemplate.MaxBodyLength).IsRequired();
            entity.Property(template => template.Channel).HasConversion<byte>();
            entity.Property(template => template.RowVersion).IsRowVersion();

            // One wording per type, channel and locale: the send path resolves exactly one row.
            entity.HasIndex(template => new { template.Key, template.Channel, template.Locale }).IsUnique();
            entity.HasIndex(template => new { template.IsActive, template.Key });
        });
    }
}
