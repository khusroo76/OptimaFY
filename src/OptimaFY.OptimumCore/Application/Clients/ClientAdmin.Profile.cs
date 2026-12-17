using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>
/// The profile blocks the IMS Add/Edit Client screen edits (roadmap item 18): identity, service
/// configuration, the reference-based-registration and feedback switches, the descriptions and the branding
/// links. Every member is optional - null keeps the stored value, an empty string clears it.
/// </summary>
public sealed record SetClientProfileRequest(
    string? AliasName = null,
    string? UrlName = null,
    string? ServiceProvider = null,
    string? ServiceType = null,
    string? PaymentGateway = null,
    string? SmsGateway = null,
    string? AuthenticationMethod = null,
    bool? EnableReferenceBasedRegistration = null,
    bool? EnableFeedback = null,
    string? DescriptionEn = null,
    string? DescriptionAr = null,
    string? BaseUrl = null,
    string? HomePageUrl = null,
    string? SupportUrl = null,
    string? AboutUsUrl = null,
    string? PrivacyPolicyUrl = null,
    string? TermsOfUseUrl = null,
    string? PricingUrl = null,
    string? YouTubeUrl = null);

public sealed partial class ClientAdmin
{
    /// <summary>
    /// Writes the profile blocks of the Add/Edit Client screen. Every field is validated before anything is
    /// stored: a text field over its column length or a link that is not an absolute http(s) URL is a
    /// <c>validation_failed</c> naming the field, never a 500. Audited as <c>client.updated</c> and recorded on
    /// the client's timeline, like every other edit of the master.
    /// </summary>
    public async Task<Result<ClientResponse>> SetProfileAsync(
        Guid clientId,
        SetClientProfileRequest request,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return ClientDirectory.NotFound(clientId);
        }

        var errors = ValidateProfile(request);

        if (errors.Count > 0)
        {
            return Result<ClientResponse>.Fail(AppError.Validation(errors));
        }

        client.ConfigureProfile(new ClientProfileFields(
            request.AliasName,
            request.UrlName,
            request.ServiceProvider,
            request.ServiceType,
            request.PaymentGateway,
            request.SmsGateway,
            request.AuthenticationMethod,
            request.EnableReferenceBasedRegistration,
            request.EnableFeedback,
            request.DescriptionEn,
            request.DescriptionAr,
            request.BaseUrl,
            request.HomePageUrl,
            request.SupportUrl,
            request.AboutUsUrl,
            request.PrivacyPolicyUrl,
            request.TermsOfUseUrl,
            request.PricingUrl,
            request.YouTubeUrl), _clock.UtcNow);

        var summary = $"{client.ClientCode} profile updated.";

        _audit.Record(UserAuditActions.ClientUpdated, AuditEntityTypes.Client, client.Id, summary);
        RecordTimeline(client, summary);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientResponse>.Ok((await _directory.ProjectAsync([client], cancellationToken))[0]);
    }

    /// <summary>The field-keyed errors of a profile edit; empty when the request can be stored as sent.</summary>
    internal static Dictionary<string, string[]> ValidateProfile(SetClientProfileRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        void Length(string field, string? value, int maxLength)
        {
            if (value is not null && value.Trim().Length > maxLength)
            {
                errors[field] = [$"Value cannot exceed {maxLength} characters."];
            }
        }

        void Link(string field, string? value)
        {
            var trimmed = (value ?? string.Empty).Trim();

            if (trimmed.Length == 0)
            {
                return;
            }

            if (trimmed.Length > MaxLinkLength)
            {
                errors[field] = [$"A link cannot exceed {MaxLinkLength} characters."];
                return;
            }

            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                errors[field] = ["A link must be an absolute http or https URL."];
            }
        }

        Length("aliasName", request.AliasName, 200);
        Length("urlName", request.UrlName, 100);
        Length("serviceProvider", request.ServiceProvider, 100);
        Length("serviceType", request.ServiceType, 100);
        Length("paymentGateway", request.PaymentGateway, 100);
        Length("smsGateway", request.SmsGateway, 100);
        Length("authenticationMethod", request.AuthenticationMethod, 100);
        Length("descriptionEn", request.DescriptionEn, 2000);
        Length("descriptionAr", request.DescriptionAr, 2000);
        Link("baseUrl", request.BaseUrl);
        Link("homePageUrl", request.HomePageUrl);
        Link("supportUrl", request.SupportUrl);
        Link("aboutUsUrl", request.AboutUsUrl);
        Link("privacyPolicyUrl", request.PrivacyPolicyUrl);
        Link("termsOfUseUrl", request.TermsOfUseUrl);
        Link("pricingUrl", request.PricingUrl);
        Link("youTubeUrl", request.YouTubeUrl);

        return errors;
    }

    private const int MaxLinkLength = 500;
}
