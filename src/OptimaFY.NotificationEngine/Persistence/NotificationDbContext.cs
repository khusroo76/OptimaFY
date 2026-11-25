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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<NotificationMessage>(entity =>
        {
            entity.ToTable("NotificationMessages");
            entity.HasKey(message => message.Id);
            entity.Property(message => message.Recipient).HasMaxLength(320).IsRequired();
            entity.Property(message => message.RecipientId).HasMaxLength(100);
            entity.Property(message => message.TemplateKey).HasMaxLength(100).IsRequired();
            entity.Property(message => message.Subject).HasMaxLength(300).IsRequired();
            entity.Property(message => message.Body).HasMaxLength(8000).IsRequired();
            entity.Property(message => message.ProviderMessageId).HasMaxLength(200);
            entity.Property(message => message.LastError).HasMaxLength(2000);
            entity.Property(message => message.Channel).HasConversion<byte>();
            entity.Property(message => message.Status).HasConversion<byte>();
            entity.Property(message => message.RowVersion).IsRowVersion();
            entity.Ignore(message => message.CanRetry);

            entity.HasIndex(message => new { message.CaseId, message.CreatedAt });
            entity.HasIndex(message => new { message.Status, message.CreatedAt });
        });
    }
}
