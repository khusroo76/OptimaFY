using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>One personal-data field a case for this client must carry.</summary>
public sealed record ClientPersonalDataFieldResponse(
    Guid Id,
    string FieldCode,
    string LabelEn,
    string? LabelAr,
    string FieldType,
    bool IsRequired,
    int Version,
    int DisplayOrder,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

/// <summary>Adding a field. <c>FieldType</c> defaults to <c>Text</c>.</summary>
public sealed record AddPersonalDataFieldRequest(
    string? FieldCode,
    string? LabelEn,
    string? FieldType = null,
    bool IsRequired = true,
    string? LabelAr = null,
    int? DisplayOrder = null);

/// <summary>Editing a field. Omitted members keep their value, and the edit is a new version.</summary>
public sealed record UpdatePersonalDataFieldRequest(
    string? LabelEn,
    string? FieldType = null,
    bool? IsRequired = null,
    string? LabelAr = null,
    int? DisplayOrder = null);
