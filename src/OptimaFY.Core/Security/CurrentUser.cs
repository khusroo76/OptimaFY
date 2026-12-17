using System.Security.Claims;
using OptimaFY.Core.Domain.Cases;

namespace OptimaFY.Core.Security;

public static class OptimaFyClaims
{
    public const string Subject = "sub";

    public const string Name = "name";

    public const string Role = "role";

    /// <summary>Explicit actor claim; when absent the actor is derived from roles.</summary>
    public const string Actor = "actor";

    public const string Branch = "branch";

    public const string EmployeeCode = "employee_code";

    /// <summary>
    /// The client (customer) code an applicant belongs to. Set only on applicant tokens: it is the second
    /// half of the sign-in identifier (<c>{CLIENTCODE}:{email}</c>), so the portal can show the right client
    /// without asking for the code again.
    /// </summary>
    public const string CustomerId = "customer_id";

    /// <summary>
    /// <c>Internal</c>, <c>Pro</c> or <c>Applicant</c>. A token that omits it is read elsewhere as
    /// <c>Internal</c>, which is why every issuer must set it.
    /// </summary>
    public const string UserType = "user_type";

    /// <summary>Token id (<c>jti</c>): what <c>logout</c> denylists.</summary>
    public const string TokenId = "jti";

    /// <summary>One claim per granted <see cref="Permissions"/> code.</summary>
    public const string Permission = "permission";

    /// <summary>
    /// One claim per corporate permission code (<c>create_case</c>, <c>view_billing</c>, <c>view_all_cases</c>,
    /// <c>manage_users</c>) carried by a corporate user's token. Kept apart from <see cref="Permission"/> so the
    /// platform permission vocabulary and the corporate one can never be confused, and apart from
    /// <see cref="Role"/> because the role stays <c>pro</c> - the role-to-actor map reads roles only.
    /// </summary>
    public const string CorporatePermission = "corporate_permission";
}

public interface ICurrentUser
{
    Guid SubjectId { get; }

    string SubjectName { get; }

    CaseActor Actor { get; }

    IReadOnlyCollection<string> Roles { get; }

    bool IsInRole(string role);

    bool IsAuthenticated { get; }
}

public sealed class SystemCurrentUser : ICurrentUser
{
    public static readonly SystemCurrentUser Instance = new();

    private SystemCurrentUser()
    {
    }

    public Guid SubjectId => Guid.Empty;

    public string SubjectName => "system";

    public CaseActor Actor => CaseActor.System;

    public IReadOnlyCollection<string> Roles { get; } = [Security.Roles.Internal];

    public bool IsInRole(string role) => role == Security.Roles.Internal;

    public bool IsAuthenticated => true;
}

public sealed class HttpCurrentUser : ICurrentUser
{
    public HttpCurrentUser(ClaimsPrincipal? principal)
    {
        Principal = principal ?? new ClaimsPrincipal(new ClaimsIdentity());
    }

    public ClaimsPrincipal Principal { get; }

    public Guid SubjectId
    {
        get
        {
            var raw = Principal.FindFirst(OptimaFyClaims.Subject)?.Value
                      ?? Principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            return Guid.TryParse(raw, out var id) ? id : Guid.Empty;
        }
    }

    public string SubjectName =>
        Principal.FindFirst(OptimaFyClaims.Name)?.Value
        ?? Principal.Identity?.Name
        ?? string.Empty;

    public CaseActor Actor
    {
        get
        {
            var explicitActor = Principal.FindFirst(OptimaFyClaims.Actor)?.Value;
            if (Enum.TryParse<CaseActor>(explicitActor, ignoreCase: true, out var parsed))
            {
                return parsed;
            }

            return CaseActorRoles.ToActor(Roles);
        }
    }

    public IReadOnlyCollection<string> Roles =>
        Principal.FindAll(OptimaFyClaims.Role)
            .Concat(Principal.FindAll(ClaimTypes.Role))
            .Select(claim => claim.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public bool IsInRole(string role) =>
        Roles.Contains(role, StringComparer.OrdinalIgnoreCase);

    public bool IsAuthenticated => Principal.Identity?.IsAuthenticated ?? false;
}
