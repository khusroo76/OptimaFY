using Microsoft.EntityFrameworkCore;
using OptimaFY.NotificationEngine.Domain;
using OptimaFY.NotificationEngine.Persistence;
using OptimaFY.NotificationEngine.Rendering;
using OptimaFY.NotificationEngine.Templates;
using Xunit;

namespace OptimaFY.Tests.Notifications;

/// <summary>
/// Seeding is a start-up side effect on production data, so its contract is narrow: fill gaps, never
/// overwrite, and stay idempotent when several instances start at once.
/// </summary>
public sealed class NotificationTemplateCatalogTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);

    private static NotificationDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<NotificationDbContext>()
            .UseInMemoryDatabase($"notification-catalog-{Guid.NewGuid():N}")
            .Options);

    [Fact]
    public async Task Seeding_inserts_every_default_once()
    {
        await using var db = CreateDb();

        var first = await NotificationTemplateCatalog.SeedDefaultsAsync(db, Now);
        var second = await NotificationTemplateCatalog.SeedDefaultsAsync(db, Now);

        Assert.Equal(NotificationTemplateCatalog.Defaults.Count, first);
        Assert.Equal(0, second);
        Assert.Equal(NotificationTemplateCatalog.Defaults.Count, await db.Templates.CountAsync());
    }

    [Fact]
    public async Task Seeding_keeps_operator_edits_and_refills_only_missing_rows()
    {
        await using var db = CreateDb();

        await NotificationTemplateCatalog.SeedDefaultsAsync(db, Now);

        var edited = await db.Templates.FirstAsync(template => template.Key == "case.submitted");
        edited.Update("Operator wording", "Operator body", Now.AddDays(1));

        var removed = await db.Templates.FirstAsync(template => template.Key == "sla.breach");
        db.Templates.Remove(removed);

        await db.SaveChangesAsync();

        var added = await NotificationTemplateCatalog.SeedDefaultsAsync(db, Now.AddDays(2));

        Assert.Equal(1, added);
        Assert.Equal("Operator body", (await db.Templates.FirstAsync(
            template => template.Id == edited.Id)).Body);
        Assert.Equal(NotificationTemplateCatalog.Defaults.Count, await db.Templates.CountAsync());
    }

    [Fact]
    public void Every_shipped_template_is_unique_and_uses_a_normalized_key()
    {
        var duplicates = NotificationTemplateCatalog.Defaults
            .GroupBy(definition => (definition.Key, definition.Channel, definition.Locale))
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToArray();

        Assert.Empty(duplicates);
        Assert.All(NotificationTemplateCatalog.Defaults, definition =>
        {
            Assert.Equal(NotificationTemplate.NormalizeKey(definition.Key), definition.Key);
            Assert.False(string.IsNullOrWhiteSpace(definition.Body));
        });
    }

    [Fact]
    public void Sms_templates_ship_without_a_subject()
    {
        var sms = NotificationTemplateCatalog.Defaults.Where(definition => definition.Channel == NotificationChannel.Sms);

        Assert.NotEmpty(sms);
        Assert.All(sms, definition => Assert.Null(definition.Subject));
    }

    [Fact]
    public void TokensUsed_covers_every_placeholder_the_templates_reference()
    {
        var expected = NotificationTemplateCatalog.Defaults
            .SelectMany(definition => NotificationTemplateRenderer.TokensIn(definition.Subject)
                .Concat(NotificationTemplateRenderer.TokensIn(definition.Body)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase);

        Assert.Equal(expected, NotificationTemplateCatalog.TokensUsed());
    }
}
