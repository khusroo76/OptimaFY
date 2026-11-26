using OptimaFY.NotificationEngine.Rendering;
using Xunit;

namespace OptimaFY.Tests.Notifications;

/// <summary>
/// The renderer is the only place a token becomes text, so its rules are pinned here: unknown tokens are
/// blanked (never shown to a recipient), lookups are case-insensitive, and misses are reported.
/// </summary>
public sealed class NotificationTemplateRendererTests
{
    [Fact]
    public void Replaces_known_tokens_in_both_subject_and_body()
    {
        var rendered = NotificationTemplateRenderer.Render(
            "Case {{referenceNumber}} received",
            "Dear {{applicantName}}, we received {{referenceNumber}}.",
            new Dictionary<string, string?>
            {
                ["referenceNumber"] = "FY-260302-0001",
                ["applicantName"] = "Katherine Johnson",
            });

        Assert.Equal("Case FY-260302-0001 received", rendered.Subject);
        Assert.Equal("Dear Katherine Johnson, we received FY-260302-0001.", rendered.Body);
        Assert.Empty(rendered.MissingTokens);
    }

    [Fact]
    public void Token_lookup_ignores_case_and_surrounding_whitespace()
    {
        var rendered = NotificationTemplateRenderer.Render(
            null,
            "Case {{ ReferenceNumber }} is assigned to {{AgentName}}.",
            new Dictionary<string, string?>
            {
                ["referencenumber"] = "FY-260302-0002",
                ["agentname"] = "Agent 7",
            });

        Assert.Equal("Case FY-260302-0002 is assigned to Agent 7.", rendered.Body);
        Assert.Null(rendered.Subject);
        Assert.Empty(rendered.MissingTokens);
    }

    [Fact]
    public void Unknown_tokens_are_blanked_and_reported_once()
    {
        var rendered = NotificationTemplateRenderer.Render(
            "Missing {{applicantName}}",
            "Please provide {{missingDocument}} and {{missingDocument}}.",
            new Dictionary<string, string?> { ["caseId"] = "1" });

        Assert.Equal("Missing ", rendered.Subject);
        Assert.Equal("Please provide  and .", rendered.Body);
        Assert.Equal(new[] { "applicantName", "missingDocument" }, rendered.MissingTokens);
    }

    [Fact]
    public void Empty_values_count_as_missing()
    {
        var rendered = NotificationTemplateRenderer.Render(
            null,
            "Hello {{applicantName}}!",
            new Dictionary<string, string?> { ["applicantName"] = string.Empty });

        Assert.Equal("Hello !", rendered.Body);
        Assert.Equal(new[] { "applicantName" }, rendered.MissingTokens);
    }

    [Fact]
    public void TokensIn_lists_each_placeholder_once_in_order_of_appearance()
    {
        var tokens = NotificationTemplateRenderer.TokensIn(
            "{{referenceNumber}} {{applicantName}} {{referenceNumber}}");

        Assert.Equal(new[] { "referenceNumber", "applicantName" }, tokens);
        Assert.Empty(NotificationTemplateRenderer.TokensIn(null));
        Assert.Empty(NotificationTemplateRenderer.TokensIn(string.Empty));
    }

    [Fact]
    public void Plain_text_without_placeholders_is_returned_unchanged()
    {
        var rendered = NotificationTemplateRenderer.Render("Subject", "Body with {braces} but no tokens", null);

        Assert.Equal("Subject", rendered.Subject);
        Assert.Equal("Body with {braces} but no tokens", rendered.Body);
        Assert.Empty(rendered.MissingTokens);
    }

    [Fact]
    public void Describe_prefixes_the_subject_when_there_is_one()
    {
        var withSubject = NotificationTemplateRenderer.Describe(new RenderedNotification("Subject", "Body", []));
        var withoutSubject = NotificationTemplateRenderer.Describe(new RenderedNotification(null, "Body", []));

        Assert.Equal($"Subject: Subject{Environment.NewLine}{Environment.NewLine}Body", withSubject);
        Assert.Equal("Body", withoutSubject);
    }
}
