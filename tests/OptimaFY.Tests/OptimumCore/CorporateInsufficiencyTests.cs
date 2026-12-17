using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Application.Corporates;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The corporate side of an insufficiency (roadmap item 19, slice 10): a PRO attaches a document to the open
/// insufficiency of a case the corporate submitted, on the applicant's behalf - refused without an open
/// insufficiency, refused for a check the case does not run, refused to a member who cannot see the case -
/// and the confirmation email goes to the uploader, never to the applicant. The notification log returns the
/// signed-in user's own history.
/// </summary>
public sealed class CorporateInsufficiencyTests
{
    private const string Package = ApplicantCasePortalFixture.PackageCode;

    private static async Task<(OptimumCoreHarness Harness, Corporate Corporate, Guid OwnerId)> ApprovedAsync()
    {
        var harness = await OptimumCoreHarness.CreateAsync(authOptions: CorporateFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);
        await CorporateFixture.PrepareClientAsync(harness, ApplicantCasePortalFixture.ClientCode);

        var corporate = await CorporateFixture.ApprovedAsync(
            harness,
            CorporateFixture.RegisterRequest(clientCode: ApplicantCasePortalFixture.ClientCode),
            "monthly_invoice");
        var ownerId = await CorporateFixture.OwnerIdAsync(harness, corporate.Id);

        return (harness, corporate, ownerId);
    }

    private static ApplicantCaseDocumentUploadRequest Upload() => new(
        null,
        null,
        null,
        "bank-statement.pdf",
        "application/pdf",
        Convert.ToBase64String(ApplicantCasePortalFixture.SamplePdf));

    private static ApplicantCaseDetail Detail(
        Guid applicantId,
        string reference,
        string? insufficiencyReason) =>
        ApplicantCaseViewTests.Detail(applicantId, reference, insufficiencyReason) with
        {
            ApplicantEmail = "huda@example.com",
        };

    [Fact]
    public async Task A_corporate_user_uploads_an_insufficiency_document_on_the_applicants_behalf()
    {
        var (harness, corporate, ownerId) = await ApprovedAsync();
        await using var _ = harness;

        var submitted = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, new CorporateCaseSubmitRequest(
                "Huda Nasser", "huda@example.com", "966500000333", PackageCode: Package)));

        Assert.True(submitted.IsSuccess, submitted.Error?.Message);
        var reference = submitted.Value.Case!.ReferenceNumber;

        var applicant = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Applicants.SingleAsync(row => row.Email == "huda@example.com"));

        harness.CorporateCases.Detail = Detail(applicant.Id, reference, insufficiencyReason: null);

        var missingInsufficiency = await harness.WriteAsync(services => services
            .GetRequiredService<CorporateCases>()
            .UploadInsufficiencyDocumentAsync(ownerId, reference, "SALARY", Upload()));

        Assert.True(missingInsufficiency.IsFailure);
        Assert.Equal(ErrorCodes.InsufficiencyNotFound, missingInsufficiency.Error!.Code);

        harness.CorporateCases.Detail = Detail(applicant.Id, reference, insufficiencyReason: "Missing bank statement");

        var wrongCheck = await harness.WriteAsync(services => services
            .GetRequiredService<CorporateCases>()
            .UploadInsufficiencyDocumentAsync(ownerId, reference, "EDUCATION", Upload()));

        Assert.True(wrongCheck.IsFailure);
        Assert.Equal(ErrorCodes.IntakeCheckUnresolved, wrongCheck.Error!.Code);

        var uploaded = await harness.WriteAsync(services => services
            .GetRequiredService<CorporateCases>()
            .UploadInsufficiencyDocumentAsync(ownerId, reference, "salary", Upload()));

        Assert.True(uploaded.IsSuccess, uploaded.Error?.Message);
        Assert.Equal("Insufficiency", uploaded.Value.Purpose);
        Assert.Equal(reference, uploaded.Value.CaseReference);
        Assert.Equal(reference, uploaded.Value.ApplicationNumber);
        Assert.Equal("INSUFF-SALARY", uploaded.Value.CheckReference);
        Assert.Equal("SALARY", uploaded.Value.CheckCode);

        var stored = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .ApplicantActivities.Where(row => row.ApplicantId == applicant.Id).ToArrayAsync());

        Assert.Contains(
            stored,
            row => row.Action == ApplicantActivityActions.DocumentUploaded && row.CaseReference == reference);

        var outbox = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .OutboxMessages.ToArrayAsync());

        var confirmation = Assert.Single(
            outbox,
            message => message.Payload.Contains(
                CorporateNotifications.InsufficiencyDocumentTemplate, StringComparison.Ordinal));

        // The uploader is told, not the applicant whose case it is.
        Assert.Contains(CorporateFixture.Email, confirmation.Payload, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("huda@example.com", confirmation.Payload, StringComparison.OrdinalIgnoreCase);

        var audit = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.SingleAsync(
                row => row.Action == UserAuditActions.CorporateInsufficiencyDocumentUploaded));

        Assert.Equal(corporate.Id, audit.EntityId);
        Assert.Contains(reference, audit.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_upload_is_refused_to_a_member_who_cannot_see_the_case_and_without_create_case()
    {
        var (harness, corporate, ownerId) = await ApprovedAsync();
        await using var _ = harness;

        var submitted = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .SubmitAsync(ownerId, new CorporateCaseSubmitRequest(
                "Huda Nasser", "huda@example.com", PackageCode: Package)));

        Assert.True(submitted.IsSuccess, submitted.Error?.Message);
        var reference = submitted.Value.Case!.ReferenceNumber;

        var applicant = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Applicants.SingleAsync(row => row.Email == "huda@example.com"));

        harness.CorporateCases.Detail = Detail(applicant.Id, reference, insufficiencyReason: "Missing bank statement");

        var otherMember = await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .AddAsync(corporate.Id, new CorporateMemberRequest(
                "Sara Nabil", "sara@alnoor.example", Permissions: [CorporatePermissions.CreateCase])));

        Assert.True(otherMember.IsSuccess, otherMember.Error?.Message);

        // A member without view_all_cases may not reach a case they did not submit themselves.
        var hidden = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .UploadInsufficiencyDocumentAsync(otherMember.Value.ProId, reference, "SALARY", Upload()));

        Assert.True(hidden.IsFailure);
        Assert.Equal(ErrorCodes.NotFound, hidden.Error!.Code);

        var billing = await harness.WriteAsync(services => services.GetRequiredService<CorporateMembers>()
            .AddAsync(corporate.Id, new CorporateMemberRequest(
                "Noura Saad", "noura@alnoor.example", Permissions: [CorporatePermissions.ViewBilling])));

        Assert.True(billing.IsSuccess, billing.Error?.Message);

        var denied = await harness.WriteAsync(services => services.GetRequiredService<CorporateCases>()
            .UploadInsufficiencyDocumentAsync(billing.Value.ProId, reference, "SALARY", Upload()));

        Assert.True(denied.IsFailure);
        Assert.Equal(ErrorCodes.CorporatePermissionDenied, denied.Error!.Code);

        // Nothing was stored and no confirmation was queued for the refused attempts.
        var documents = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .ApplicantCaseDocuments.CountAsync());
        var confirmations = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .OutboxMessages.CountAsync(message => message.Payload.Contains(
                CorporateNotifications.InsufficiencyDocumentTemplate, StringComparison.Ordinal)));

        Assert.Equal(0, documents);
        Assert.Equal(0, confirmations);
    }

    [Fact]
    public async Task The_notification_log_returns_the_signed_in_users_own_history()
    {
        var (harness, _, ownerId) = await ApprovedAsync();
        await using var _ = harness;
        var now = OptimumCoreHarness.Now;

        harness.Notifications.Records.AddRange(
        [
            new ApplicantNotificationRecord(
                Guid.NewGuid(), null, CorporateFixture.Email, "Email",
                CorporateNotifications.OtpTemplate, "Your code", "OTP 123456",
                "Sent", 1, now, now, null),
            new ApplicantNotificationRecord(
                Guid.NewGuid(), null, "someone@else.example", "Email",
                CorporateNotifications.OtpTemplate, "Your code", "OTP 999999",
                "Sent", 1, now, now, null),
        ]);

        var inbox = await harness.WriteAsync(services => services.GetRequiredService<CorporateInbox>()
            .ListAsync(ownerId));

        Assert.True(inbox.IsSuccess, inbox.Error?.Message);
        var record = Assert.Single(inbox.Value);
        Assert.Equal(CorporateFixture.Email, record.Recipient);
        Assert.Equal(CorporateNotifications.OtpTemplate, record.TemplateKey);
        Assert.Equal("Delivered", record.DeliveryStatus);
    }
}
