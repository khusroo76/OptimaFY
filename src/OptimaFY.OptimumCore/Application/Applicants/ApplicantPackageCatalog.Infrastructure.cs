using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Validation;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantPackageCatalog
{
    /// <summary>Finds the active frozen definition of one check for the applicant's client, if any.</summary>
    public async Task<ClientCheckDefinition?> FindDefinitionAsync(
        Guid applicantId,
        string checkCode,
        CancellationToken cancellationToken = default)
    {
        var context = await LoadContextAsync(applicantId, cancellationToken);

        if (context.IsFailure)
        {
            return null;
        }

        var normalized = (checkCode ?? string.Empty).Trim().ToUpperInvariant();

        return await _db.ClientCheckDefinitions
            .AsNoTracking()
            .FirstOrDefaultAsync(
                row => row.ClientId == context.Value.Client.Id
                       && row.Status == ConfigurationStatus.Active
                       && row.CheckCode == normalized,
                cancellationToken);
    }

    private async Task<Result<(Applicant Applicant, Client Client)>> LoadContextAsync(
        Guid applicantId,
        CancellationToken cancellationToken)
    {
        var applicant = await _credentials.FindByIdAsync(applicantId, cancellationToken);

        if (applicant is null)
        {
            return Result<(Applicant, Client)>.Fail(
                ErrorCodes.ApplicantNotFound, "No applicant account exists with that id.");
        }

        if (!applicant.IsActive)
        {
            return Result<(Applicant, Client)>.Fail(
                ErrorCodes.ApplicantInactive, "This account is deactivated. Contact your client administrator.");
        }

        if (string.IsNullOrWhiteSpace(applicant.CustomerId))
        {
            return Result<(Applicant, Client)>.Fail(
                ErrorCodes.ClientNotFound, "This applicant is not linked to a client.");
        }

        var folded = Client.Normalize(applicant.CustomerId);

        var client = await _db.Clients
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.ClientCodeNormalized == folded, cancellationToken);

        if (client is null)
        {
            return Result<(Applicant, Client)>.Fail(
                ErrorCodes.ClientNotFound, $"Client '{folded}' does not exist.");
        }

        if (!client.IsActive)
        {
            return Result<(Applicant, Client)>.Fail(
                ErrorCodes.ClientInactive, $"Client '{client.ClientCode}' is deactivated.");
        }

        return Result<(Applicant, Client)>.Ok((applicant, client));
    }

    private static ApplicantPackageResponse ToResponse(
        ClientCheckPackage package,
        IReadOnlyList<ClientCheckDefinition> copies)
    {
        var schema = CheckPackageSchema.Parse(package.DefinitionJson);
        var byCode = copies.ToDictionary(copy => copy.CheckCode, StringComparer.OrdinalIgnoreCase);
        var members = new List<ApplicantPackageMemberResponse>();

        foreach (var member in schema?.Checks ?? [])
        {
            byCode.TryGetValue(member.CheckCode, out var copy);

            members.Add(new ApplicantPackageMemberResponse(
                member.CheckCode,
                copy?.CheckNameEn ?? member.CheckCode,
                copy?.CheckNameAr,
                copy?.Family ?? string.Empty,
                member.IsOptional,
                member.UnitCost,
                copy?.DescriptionEn));
        }

        return new ApplicantPackageResponse(
            package.PackageCode,
            package.PackageNameEn,
            package.PackageNameAr,
            package.DescriptionEn,
            package.DescriptionAr,
            package.Price,
            package.Currency,
            package.IsPriceInclusiveWithTax,
            package.Version,
            members);
    }

    private static ApplicantCheckDetailResponse ToDetail(
        ApplicantPackageMemberResponse member,
        ClientCheckDefinition copy)
    {
        var parsed = CheckDefinitionValidator.ParseStored(copy.DefinitionJson);

        var fields = parsed.IsSuccess
            ? parsed.Value.Fields.Select(field => new ApplicantFieldResponse(
                field.Code,
                field.Label,
                field.LabelAr,
                field.DataType,
                field.Required,
                field.Options?.Select(option => new ApplicantFieldOptionResponse(
                    option.Value, option.LabelEn, option.LabelAr)).ToArray(),
                field.Pattern,
                field.MinLength,
                field.MaxLength,
                field.Min,
                field.Max,
                field.OptionsFrom)).ToArray()
            : [];

        return new ApplicantCheckDetailResponse(
            member.CheckCode,
            member.CheckNameEn,
            member.CheckNameAr,
            member.Family,
            member.IsOptional,
            member.UnitCost,
            copy.SourceVersion,
            copy.DefinitionJson,
            fields,
            CheckOcrHints.ExpectedDocumentTypes(copy.DefinitionJson));
    }

    private async Task<ClientCheckDefinition[]> ActiveChecksAsync(
        Guid clientId,
        CancellationToken cancellationToken) =>
        await _db.ClientCheckDefinitions
            .AsNoTracking()
            .Where(row => row.ClientId == clientId && row.Status == ConfigurationStatus.Active)
            .OrderBy(row => row.CheckCode)
            .ToArrayAsync(cancellationToken);
}
