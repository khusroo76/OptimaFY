using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Application.V1;
using OptimaFY.OptimumCore.Web;

namespace OptimaFY.OptimumCore.Endpoints.V1;

/// <summary>
/// The IMS corporate surface - the "List Corporate" and "CorpPro Users List" screens: the list with its
/// counters, the profile edit, the review decision (<c>corporates.review</c>), the corporate's users
/// (<c>corporates.write</c>), the wallet ledger (<c>corporates.wallet</c> for a top-up) and the demo requests.
/// </summary>
public static class V1CorporateAdminEndpoints
{
    public static IEndpointRouteBuilder MapV1CorporateAdminEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var corporates = endpoints.MapGroup("/api/v1/core/corporates").WithTags("Corporates (v1)");

        corporates.MapGet("/", async (
                string? search,
                string? status,
                string? corporateType,
                string? paymentMethod,
                string? email,
                string? phoneNumber,
                string? clientCode,
                string? corporateName,
                int? pageNumber,
                int? pageSize,
                CorporateAdmin admin,
                CancellationToken cancellationToken) =>
            {
                var page = await admin.ListAsync(
                    new CorporateQuery(
                        search, status, corporateType, paymentMethod, email, phoneNumber, clientCode, corporateName),
                    V1Paging.Normalise(pageNumber, pageSize),
                    cancellationToken);

                return page.Match(
                    result => V1Response.Ok(result.ToV1Page()),
                    error => V1Response.Fail(error));
            })
            .RequirePermission(Permissions.CorporatesRead)
            .WithName("V1ListCorporates");

        corporates.MapGet("/summary", async (CorporateAdmin admin, CancellationToken cancellationToken) =>
                V1Response.Ok(await admin.SummaryAsync(cancellationToken)))
            .RequirePermission(Permissions.CorporatesRead)
            .WithName("V1CorporateSummary");

        corporates.MapGet("/{corporateId:guid}", async (
                Guid corporateId,
                CorporateAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.GetAsync(corporateId, cancellationToken)).Match(
                    profile => V1Response.Ok(profile),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.CorporatesRead)
            .WithName("V1GetCorporate");

        corporates.MapPut("/{corporateId:guid}", async (
                Guid corporateId,
                CorporateProfileUpdateRequest request,
                CorporateAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.UpdateAsync(corporateId, request, cancellationToken)).Match(
                    profile => V1Response.Ok(profile, "Corporate updated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.CorporatesWrite)
            .WithName("V1UpdateCorporate");

        corporates.MapPost("/{corporateId:guid}/review", async (
                Guid corporateId,
                CorporateReviewRequest request,
                CorporateAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ReviewAsync(corporateId, request, cancellationToken)).Match(
                    profile => V1Response.Ok(profile, "Corporate review saved."),
                    error => V1Response.Fail(error, "reviewStatus")))
            .RequirePermission(Permissions.CorporatesReview)
            .WithName("V1ReviewCorporate");

        MapMembers(corporates);
        MapWallet(corporates);
        MapDemoRequests(corporates);
        MapApplications(corporates);
        MapInvoices(corporates);

        return endpoints;
    }

    /// <summary>
    /// The corporate detail screen's Billing tab and the monthly invoice run (roadmap item 19, slice 7):
    /// the invoices, the generation of a period's invoice and Finance marking one paid.
    /// </summary>
    private static void MapInvoices(RouteGroupBuilder corporates)
    {
        corporates.MapGet("/{corporateId:guid}/invoices", async (
                Guid corporateId,
                string? status,
                int? pageNumber,
                int? pageSize,
                CorporateBilling billing,
                CancellationToken cancellationToken) =>
            {
                var page = V1Paging.Normalise(pageNumber, pageSize);

                return (await billing.ListForImsAsync(corporateId, status, page, cancellationToken)).Match(
                    result => V1Response.Ok(result.ToV1Page()),
                    error => V1Response.Fail(error, "status"));
            })
            .RequirePermission(Permissions.CorporatesRead)
            .WithName("V1ListCorporateInvoices");

        corporates.MapGet("/{corporateId:guid}/invoices/{invoiceId:guid}", async (
                Guid corporateId,
                Guid invoiceId,
                CorporateBilling billing,
                CancellationToken cancellationToken) =>
                (await billing.GetForImsAsync(corporateId, invoiceId, cancellationToken)).Match(
                    invoice => V1Response.Ok(invoice),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.CorporatesRead)
            .WithName("V1GetCorporateInvoice");

        corporates.MapPost("/{corporateId:guid}/invoices/generate", async (
                Guid corporateId,
                CorporateInvoiceGenerateRequest? request,
                CorporateBilling billing,
                CancellationToken cancellationToken) =>
                (await billing.GenerateAsync(
                    corporateId,
                    request ?? new CorporateInvoiceGenerateRequest(),
                    cancellationToken)).Match(
                    invoice => V1Response.Created(invoice, $"Invoice {invoice.InvoiceNumber} generated."),
                    error => V1Response.Fail(error, "period")))
            .RequirePermission(Permissions.CorporatesWallet)
            .WithName("V1GenerateCorporateInvoice");

        corporates.MapPost("/{corporateId:guid}/invoices/{invoiceId:guid}/pay", async (
                Guid corporateId,
                Guid invoiceId,
                CorporateInvoicePaymentRequest? request,
                CorporateBilling billing,
                CancellationToken cancellationToken) =>
                (await billing.PayAsync(
                    corporateId,
                    invoiceId,
                    request ?? new CorporateInvoicePaymentRequest(),
                    cancellationToken)).Match(
                    invoice => V1Response.Ok(invoice, "Invoice marked paid."),
                    error => V1Response.Fail(error, "invoice")))
            .RequirePermission(Permissions.CorporatesWallet)
            .WithName("V1PayCorporateInvoice");
    }

    /// <summary>
    /// The corporate detail screen's Applications tab (roadmap item 19, slice 5): the cards, the filtered
    /// rows (submitted by printed) and the paging, read off CaseEngine's by-corporate surface.
    /// </summary>
    private static void MapApplications(RouteGroupBuilder corporates)
    {
        corporates.MapGet("/{corporateId:guid}/applications", async (
                Guid corporateId,
                string? status,
                string? keyword,
                DateTimeOffset? from,
                DateTimeOffset? to,
                int? pageNumber,
                int? pageSize,
                CorporateCases cases,
                CancellationToken cancellationToken) =>
            {
                var page = V1Paging.Normalise(pageNumber, pageSize);

                return (await cases.ListForImsAsync(
                    corporateId,
                    new CorporateCaseQuery(status, keyword, from, to, page.Page, page.PageSize),
                    cancellationToken)).Match(
                    list => V1Response.Ok(list),
                    error => V1Response.Fail(error, "status"));
            })
            .RequirePermission(Permissions.CorporatesRead)
            .WithName("V1CorporateApplications");

        corporates.MapGet("/{corporateId:guid}/applications/summary", async (
                Guid corporateId,
                CorporateCases cases,
                CancellationToken cancellationToken) =>
                (await cases.SummaryForImsAsync(corporateId, cancellationToken)).Match(
                    cards => V1Response.Ok(cards),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.CorporatesRead)
            .WithName("V1CorporateApplicationsSummary");
    }

    private static void MapMembers(RouteGroupBuilder corporates)
    {
        corporates.MapGet("/{corporateId:guid}/users", async (
                Guid corporateId,
                CorporateAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListMembersAsync(corporateId, cancellationToken)).Match(
                    members => V1Response.Ok(members),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.CorporatesRead)
            .WithName("V1ListCorporateUsers");

        corporates.MapPost("/{corporateId:guid}/users", async (
                Guid corporateId,
                CorporateMemberRequest request,
                CorporateAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.AddMemberAsync(corporateId, request, cancellationToken)).Match(
                    member => V1Response.Created(member, $"Corporate user {member.Email} invited."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.CorporatesWrite)
            .WithName("V1AddCorporateUser");

        corporates.MapPut("/{corporateId:guid}/users/{proId:guid}", async (
                Guid corporateId,
                Guid proId,
                CorporateMemberUpdateRequest request,
                CorporateAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.UpdateMemberAsync(corporateId, proId, request, cancellationToken)).Match(
                    member => V1Response.Ok(member, "Corporate user updated."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.CorporatesWrite)
            .WithName("V1UpdateCorporateUser");

        corporates.MapDelete("/{corporateId:guid}/users/{proId:guid}", async (
                Guid corporateId,
                Guid proId,
                CorporateAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.RemoveMemberAsync(corporateId, proId, cancellationToken)).Match(
                    member => V1Response.Ok(member, "Corporate user removed."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.CorporatesWrite)
            .WithName("V1RemoveCorporateUser");

        corporates.MapPost("/{corporateId:guid}/users/{proId:guid}/resend-invite", async (
                Guid corporateId,
                Guid proId,
                CorporateAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ResendInviteAsync(corporateId, proId, cancellationToken)).Match(
                    member => V1Response.Ok(member, "Invitation resent."),
                    error => V1Response.Fail(error)))
            .RequirePermission(Permissions.CorporatesWrite)
            .WithName("V1ResendCorporateUserInvite");
    }

    private static void MapWallet(RouteGroupBuilder corporates)
    {
        corporates.MapGet("/{corporateId:guid}/wallet", async (
                Guid corporateId,
                CorporateDirectory directory,
                CancellationToken cancellationToken) =>
                V1Response.Ok(await directory.ComposeWalletAsync(corporateId, cancellationToken)))
            .RequirePermission(Permissions.CorporatesRead)
            .WithName("V1CorporateWalletLedger");

        corporates.MapPost("/{corporateId:guid}/wallet/top-ups", async (
                Guid corporateId,
                CorporateTopUpRequest request,
                CorporateAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.TopUpAsync(corporateId, request, cancellationToken)).Match(
                    wallet => V1Response.Ok(wallet, "Wallet topped up."),
                    error => V1Response.Fail(error, "amount")))
            .RequirePermission(Permissions.CorporatesWallet)
            .WithName("V1CorporateWalletTopUp");
    }

    private static void MapDemoRequests(RouteGroupBuilder corporates)
    {
        corporates.MapGet("/demo-requests", async (
                string? status,
                int? pageNumber,
                int? pageSize,
                CorporateAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.ListDemoRequestsAsync(
                    status, V1Paging.Normalise(pageNumber, pageSize), cancellationToken)).Match(
                    result => V1Response.Ok(result.ToV1Page()),
                    error => V1Response.Fail(error, "status")))
            .RequirePermission(Permissions.CorporatesRead)
            .WithName("V1ListCorporateDemoRequests");

        corporates.MapPatch("/demo-requests/{demoRequestId:guid}", async (
                Guid demoRequestId,
                CorporateDemoRequestUpdateRequest request,
                CorporateAdmin admin,
                CancellationToken cancellationToken) =>
                (await admin.UpdateDemoRequestAsync(demoRequestId, request, cancellationToken)).Match(
                    updated => V1Response.Ok(updated, "Demo request updated."),
                    error => V1Response.Fail(error, "status")))
            .RequirePermission(Permissions.CorporatesWrite)
            .WithName("V1UpdateCorporateDemoRequest");
    }
}
