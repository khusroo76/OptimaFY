using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Security;
using OptimaFY.OptimumCore.Application;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Self sign-up: the client must be published, the document type must be one the reference data offers, an
/// email or document number is used once per client and never twice against the same client, and the password
/// is judged by the shared policy whether the applicant typed it or the platform generated a temporary one.
/// </summary>
public sealed class ApplicantRegistrationTests
{
    [Fact]
    public async Task Registration_creates_the_applicant_and_a_credential_keyed_by_client_and_email()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);

        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        Assert.Equal("ACME", applicant.CustomerId);
        Assert.Equal("applicant@example.com", applicant.Email);
        Assert.Equal("ANNA MARIA ERIKSSON", applicant.FullName);
        Assert.Equal("PASSPORT", applicant.IdentityDocumentType);
        Assert.True(applicant.IsActive);

        var credential = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Credentials.SingleAsync(row => row.UserType == UserType.Applicant && row.SubjectId == applicant.Id));

        Assert.Equal("acme:applicant@example.com", credential.Identifier);
        Assert.False(credential.MustSetPassword);
        Assert.NotEqual(ApplicantFixture.Password, credential.PasswordHash);
    }

    [Fact]
    public async Task Registration_writes_an_audit_row_with_the_applicant_as_actor()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);

        var applicant = await ApplicantFixture.RegisteredAsync(harness);

        var entry = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .AuditEntries.SingleAsync(row => row.Action == UserAuditActions.ApplicantRegistered));

        Assert.Equal(applicant.Id, entry.ActorId);
        Assert.Equal(applicant.FullName, entry.ActorName);
        Assert.Equal(AuditEntityTypes.Applicant, entry.EntityType);
        Assert.Contains("ACME", entry.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Registration_queues_the_welcome_email_on_the_notification_outbox()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);

        await ApplicantFixture.RegisteredAsync(harness);

        var outbox = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .OutboxMessages.Where(row => row.Topic == Topics.NotificationCommands).ToArrayAsync());

        Assert.Contains(outbox, row => row.Payload.Contains("auth.applicant-welcome", StringComparison.Ordinal));
        Assert.DoesNotContain(
            outbox, row => row.Payload.Contains("auth.temporary-password", StringComparison.Ordinal));
    }

    [Fact]
    public async Task An_unknown_client_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var result = await ApplicantFixture.RegisterAsync(
            harness, ApplicantFixture.RegisterRequest(customer: "NOPE"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ClientNotFound, result.Error!.Code);
    }

    [Fact]
    public async Task A_draft_client_cannot_take_a_registration()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await harness.CreateClientAsync("DRAFTCO");

        var result = await ApplicantFixture.RegisterAsync(
            harness, ApplicantFixture.RegisterRequest(customer: "DRAFTCO"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ClientNotPublished, result.Error!.Code);
    }

    [Fact]
    public async Task The_same_email_may_register_with_two_clients_but_not_twice_with_one()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        await ApplicantFixture.RegisteredAsync(harness);
        await harness.CreateAdditionalPublishedClientAsync("BETA");

        var other = await ApplicantFixture.RegisterAsync(
            harness, ApplicantFixture.RegisterRequest(customer: "BETA"));

        Assert.True(other.IsSuccess, other.Error?.Message);

        var duplicate = await ApplicantFixture.RegisterAsync(
            harness, ApplicantFixture.RegisterRequest(customer: "BETA", documentNumber: "Y7654321"));

        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorCodes.DuplicateApplicant, duplicate.Error!.Code);
    }

    [Fact]
    public async Task The_same_identity_document_cannot_register_twice_with_one_client()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);
        await ApplicantFixture.RegisteredAsync(harness);

        var duplicate = await ApplicantFixture.RegisterAsync(
            harness, ApplicantFixture.RegisterRequest(email: "second@example.com"));

        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorCodes.DuplicateApplicant, duplicate.Error!.Code);
    }

    [Fact]
    public async Task A_weak_password_answers_one_policy_code_per_unmet_rule()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);

        var result = await ApplicantFixture.RegisterAsync(
            harness, ApplicantFixture.RegisterRequest(password: "short"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.PasswordPolicy, result.Error!.Code);

        var codes = result.Error.FieldCodes!;

        Assert.Contains(PasswordRuleCodes.TooShort, codes);
        Assert.Contains(PasswordRuleCodes.NeedsUpper, codes);
        Assert.Contains(PasswordRuleCodes.NeedsSpecial, codes);
        Assert.DoesNotContain(PasswordRuleCodes.NeedsLower, codes);
    }

    [Fact]
    public async Task An_omitted_password_issues_a_temporary_one_and_forces_a_change()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync(authOptions: ApplicantFixture.DevOptions);
        await ApplicantFixture.PrepareAsync(harness);

        var result = await ApplicantFixture.RegisterAsync(
            harness, ApplicantFixture.RegisterRequest(password: null, isDev: 1));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.True(result.Value.MustChangePassword);
        Assert.NotNull(result.Value.TemporaryPassword);

        var credential = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Credentials.SingleAsync(row => row.SubjectId == result.Value.ApplicantId));

        Assert.True(credential.MustSetPassword);
        Assert.True(PasswordHasher.Verify(result.Value.TemporaryPassword!, credential.PasswordHash));

        var outbox = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .OutboxMessages.ToArrayAsync());

        Assert.Contains(outbox, row => row.Payload.Contains("auth.temporary-password", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_temporary_password_is_echoed_only_when_dev_echo_is_enabled()
    {
        await using var denied = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(denied);

        var refused = await ApplicantFixture.RegisterAsync(
            denied, ApplicantFixture.RegisterRequest(password: null, isDev: 1));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.DevOtpNotEnabled, refused.Error!.Code);

        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);

        var quiet = await ApplicantFixture.RegisterAsync(
            harness, ApplicantFixture.RegisterRequest(password: null));

        Assert.True(quiet.IsSuccess, quiet.Error?.Message);
        Assert.True(quiet.Value.MustChangePassword);
        Assert.Null(quiet.Value.TemporaryPassword);
    }

    [Fact]
    public async Task An_unknown_identity_document_type_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);

        var result = await ApplicantFixture.RegisterAsync(
            harness, ApplicantFixture.RegisterRequest() with { IdentityDocumentType = "PAY_SLIP" });

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.IdentityDocumentTypeNotAllowed, result.Error!.Code);
    }

    [Fact]
    public async Task An_expired_identity_document_is_refused_as_a_field_error()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);

        var result = await ApplicantFixture.RegisterAsync(
            harness, ApplicantFixture.RegisterRequest(expiry: new DateOnly(2020, 1, 1)));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, result.Error!.Code);
        Assert.True(result.Error.ValidationErrors!.ContainsKey("identityDocumentExpiry"));
    }

    [Fact]
    public async Task Missing_fields_answer_one_error_per_field()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var result = await ApplicantFixture.RegisterAsync(harness, new ApplicantRegisterRequest());

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, result.Error!.Code);

        var errors = result.Error.ValidationErrors!;

        Assert.True(errors.ContainsKey("customerId"));
        Assert.True(errors.ContainsKey("email"));
        Assert.True(errors.ContainsKey("firstName"));
        Assert.True(errors.ContainsKey("lastName"));
        Assert.True(errors.ContainsKey("dateOfBirth"));
        Assert.True(errors.ContainsKey("nationality"));
        Assert.True(errors.ContainsKey("identityDocumentType"));
        Assert.True(errors.ContainsKey("identityDocumentNumber"));
        Assert.True(errors.ContainsKey("identityDocumentExpiry"));
    }

    [Fact]
    public async Task A_mrz_that_disagrees_with_the_form_is_a_warning_not_a_refusal()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);

        var result = await ApplicantFixture.RegisterAsync(
            harness,
            ApplicantFixture.RegisterRequest(
                documentNumber: "Z9999999",
                mrzText: ApplicantFixture.OtherPersonsMrz));

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.NotEmpty(result.Value.Warnings);

        var applicant = await harness.ReadAsync(services => services.GetRequiredService<OptimumCoreDbContext>()
            .Applicants.SingleAsync(row => row.Id == result.Value.ApplicantId));

        Assert.NotNull(applicant.MrzText);
    }

    [Fact]
    public async Task An_unreadable_mrz_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await ApplicantFixture.PrepareAsync(harness);

        var result = await ApplicantFixture.RegisterAsync(
            harness, ApplicantFixture.RegisterRequest(mrzText: "not a zone"));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.MrzUnreadable, result.Error!.Code);
    }

    [Fact]
    public void The_audit_summary_is_clamped_to_the_column_length()
    {
        var entry = UserAuditEntry.Record(
            OptimumCoreHarness.Now, Guid.NewGuid(), "someone", "test.action", "applicant", null, new string('x', 1500));

        Assert.Equal(UserAuditEntry.MaxSummaryLength, entry.Summary.Length);
    }
}
