using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Persistence;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Persistence;

/// <summary>
/// OptimumCore's own database: the staff roster, its roles, the organisation hierarchy, the client
/// master and the global design catalogues (workflow and check definitions) with the frozen
/// per-client copies taken from them. Definitions are <em>documents</em> here - OptimumCore never
/// executes them and never writes to a tenant's Elsa tables; that projection belongs to CaseEngine.
/// </summary>
public sealed class OptimumCoreDbContext : ServiceDbContext
{
    public OptimumCoreDbContext(DbContextOptions<OptimumCoreDbContext> options) : base(options)
    {
    }

    public DbSet<Agent> Agents => Set<Agent>();

    public DbSet<Applicant> Applicants => Set<Applicant>();

    public DbSet<ApplicantDocument> ApplicantDocuments => Set<ApplicantDocument>();

    // Applicant case-creation portal: drafts, per-check document bytes + OCR, payments, activity log.
    public DbSet<ApplicantDraft> ApplicantDrafts => Set<ApplicantDraft>();

    public DbSet<ApplicantCaseDocument> ApplicantCaseDocuments => Set<ApplicantCaseDocument>();

    public DbSet<ApplicantPayment> ApplicantPayments => Set<ApplicantPayment>();

    public DbSet<ApplicantActivity> ApplicantActivities => Set<ApplicantActivity>();

    public DbSet<ApplicantDraftCounter> ApplicantDraftCounters => Set<ApplicantDraftCounter>();

    public DbSet<Role> Roles => Set<Role>();

    public DbSet<Permission> Permissions => Set<Permission>();

    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();

    public DbSet<UserRole> UserRoles => Set<UserRole>();

    /// <summary>Staff ↔ team edges, each carrying the hierarchy role and the reporting edge (H14-H16).</summary>
    public DbSet<AgentTeamMembership> TeamMemberships => Set<AgentTeamMembership>();

    public DbSet<OrgUnit> OrgUnits => Set<OrgUnit>();

    public DbSet<CaseloadEntry> CaseloadEntries => Set<CaseloadEntry>();

    public DbSet<UserAuditEntry> AuditEntries => Set<UserAuditEntry>();

    public DbSet<CoreCredential> Credentials => Set<CoreCredential>();

    public DbSet<CoreOtpChallenge> OtpChallenges => Set<CoreOtpChallenge>();

    /// <summary>The external PRO register: a partner officer, never a member of staff.</summary>
    public DbSet<Pro> Pros => Set<Pro>();

    /// <summary>Corporates (the PRO / business-partner portal), their wallet ledger and the demo requests.</summary>
    public DbSet<Corporate> Corporates => Set<Corporate>();

    public DbSet<CorporateWalletEntry> CorporateWalletEntries => Set<CorporateWalletEntry>();

    public DbSet<CorporateDemoRequest> CorporateDemoRequests => Set<CorporateDemoRequest>();

    public DbSet<CorporateCharge> CorporateCharges => Set<CorporateCharge>();

    public DbSet<CorporatePendingSubmission> CorporatePendingSubmissions => Set<CorporatePendingSubmission>();

    public DbSet<CorporateInvoice> CorporateInvoices => Set<CorporateInvoice>();

    public DbSet<CorporateInvoiceLine> CorporateInvoiceLines => Set<CorporateInvoiceLine>();

    public DbSet<CorporateInvoiceCounter> CorporateInvoiceCounters => Set<CorporateInvoiceCounter>();

    /// <summary>One row per sign-in: the refresh token (hashed) and its revocation stamp.</summary>
    public DbSet<CoreUserSession> UserSessions => Set<CoreUserSession>();

    /// <summary>Revoked access tokens, by jti, until the token would have expired anyway.</summary>
    public DbSet<CoreTokenDenylist> TokenDenylist => Set<CoreTokenDenylist>();

    public DbSet<Client> Clients => Set<Client>();

    public DbSet<ClientCaseflow> ClientCaseflows => Set<ClientCaseflow>();

    public DbSet<ClientCheckDefinition> ClientCheckDefinitions => Set<ClientCheckDefinition>();

    public DbSet<ClientCheckPackage> ClientCheckPackages => Set<ClientCheckPackage>();

    public DbSet<ClientCheckKeyword> ClientCheckKeywords => Set<ClientCheckKeyword>();

    /// <summary>Registration codes a client issues to its business partners (roadmap item 18).</summary>
    public DbSet<ClientReferenceCode> ClientReferenceCodes => Set<ClientReferenceCode>();

    /// <summary>Feedback the partner portal collected for a client while its feedback switch was on.</summary>
    public DbSet<ClientFeedback> ClientFeedback => Set<ClientFeedback>();

    public DbSet<ClientConfigurationHistory> ConfigurationHistory => Set<ClientConfigurationHistory>();

    public DbSet<CoreWorkflowDefinition> WorkflowDefinitions => Set<CoreWorkflowDefinition>();

    public DbSet<CoreWorkflowDefinitionVersion> WorkflowDefinitionVersions => Set<CoreWorkflowDefinitionVersion>();

    public DbSet<CoreCheckDefinition> CheckDefinitions => Set<CoreCheckDefinition>();

    public DbSet<CoreCheckDefinitionVersion> CheckDefinitionVersions => Set<CoreCheckDefinitionVersion>();

    public DbSet<CoreCheckPackage> CheckPackages => Set<CoreCheckPackage>();

    public DbSet<CoreCheckPackageVersion> CheckPackageVersions => Set<CoreCheckPackageVersion>();

    // Reference data (admin-maintained) and the client onboarding record
    public DbSet<Country> Countries => Set<Country>();

    public DbSet<Currency> Currencies => Set<Currency>();

    public DbSet<ReferenceDataItem> ReferenceDataItems => Set<ReferenceDataItem>();

    public DbSet<ReferenceDataUsage> ReferenceDataUsages => Set<ReferenceDataUsage>();

    public DbSet<CurrencyRate> CurrencyRates => Set<CurrencyRate>();

    public DbSet<ClientApproval> ClientApprovals => Set<ClientApproval>();

    public DbSet<ClientPublication> ClientPublications => Set<ClientPublication>();

    public DbSet<ClientAuditEntry> ClientAudit => Set<ClientAuditEntry>();

    public DbSet<ClientPackagePrice> ClientPackagePrices => Set<ClientPackagePrice>();

    public DbSet<ClientPersonalDataField> ClientPersonalDataFields => Set<ClientPersonalDataField>();

    public DbSet<ClientPersonalDataFieldVersion> ClientPersonalDataFieldVersions => Set<ClientPersonalDataFieldVersion>();

    public DbSet<ClientTatAgreement> ClientTatAgreements => Set<ClientTatAgreement>();

    public DbSet<ClientCheckDefinitionVersion> ClientCheckDefinitionVersions => Set<ClientCheckDefinitionVersion>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Agent>(entity =>
        {
            entity.ToTable("Agents");
            entity.HasKey(agent => agent.Id);
            entity.Property(agent => agent.EmployeeCode).HasMaxLength(50).IsRequired();
            entity.Property(agent => agent.Email).HasMaxLength(320).IsRequired();
            entity.Property(agent => agent.FullName).HasMaxLength(200).IsRequired();
            entity.Property(agent => agent.Branch).HasMaxLength(100);
            entity.Property(agent => agent.Gender).HasMaxLength(1);
            entity.Property(agent => agent.RolesCsv).HasMaxLength(300).IsRequired();
            entity.Property(agent => agent.RowVersion).IsRowVersion();
            entity.Ignore(agent => agent.Roles);

            entity.HasOne<OrgUnit>()
                .WithMany()
                .HasForeignKey(agent => agent.OrgUnitId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(agent => agent.EmployeeCode).IsUnique();
            entity.HasIndex(agent => agent.Email).IsUnique();
            entity.HasIndex(agent => new { agent.IsActive, agent.OpenCaseload });
            entity.HasIndex(agent => agent.OrgUnitId);
        });

        modelBuilder.Entity<Applicant>(entity =>
        {
            entity.ToTable("Applicants");
            entity.HasKey(applicant => applicant.Id);
            entity.Property(applicant => applicant.ExternalId).HasMaxLength(340).IsRequired();
            entity.Property(applicant => applicant.Email).HasMaxLength(320).IsRequired();
            entity.Property(applicant => applicant.FullName).HasMaxLength(200).IsRequired();
            entity.Property(applicant => applicant.CustomerId).HasMaxLength(10);
            entity.Property(applicant => applicant.PhoneNumber).HasMaxLength(32);
            entity.Property(applicant => applicant.FirstName).HasMaxLength(100);
            entity.Property(applicant => applicant.LastName).HasMaxLength(100);
            entity.Property(applicant => applicant.FatherName).HasMaxLength(100);
            entity.Property(applicant => applicant.Gender).HasMaxLength(1);
            entity.Property(applicant => applicant.Nationality).HasMaxLength(3);
            entity.Property(applicant => applicant.IdentityDocumentType).HasMaxLength(50);
            entity.Property(applicant => applicant.IdentityDocumentNumber).HasMaxLength(50);
            entity.Property(applicant => applicant.MrzText).HasMaxLength(200);
            entity.Property(applicant => applicant.RowVersion).IsRowVersion();
            entity.HasIndex(applicant => applicant.ExternalId).IsUnique();
            entity.HasIndex(applicant => new { applicant.CustomerId, applicant.Email });
            entity.HasIndex(applicant => new { applicant.CustomerId, applicant.IdentityDocumentNumber });
        });

        modelBuilder.Entity<ApplicantDocument>(entity =>
        {
            entity.ToTable("ApplicantDocuments");
            entity.HasKey(document => document.Id);
            entity.Property(document => document.DocumentType).HasMaxLength(50).IsRequired();
            entity.Property(document => document.FileName).HasMaxLength(200).IsRequired();
            entity.Property(document => document.ContentType).HasMaxLength(100).IsRequired();
            entity.Property(document => document.Sha256).HasMaxLength(64).IsRequired();
            entity.Property(document => document.Content).HasColumnType("varbinary(max)").IsRequired();
            entity.Property(document => document.RowVersion).IsRowVersion();
            entity.HasIndex(document => new { document.ApplicantId, document.DocumentType });
            entity.HasOne<Applicant>()
                .WithMany()
                .HasForeignKey(document => document.ApplicantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        ConfigureApplicantCasePortal(modelBuilder);
        ConfigureAccess(modelBuilder);
        ConfigureOrganisation(modelBuilder);
        ConfigureCredentials(modelBuilder);
        ConfigureOtpChallenges(modelBuilder);
        ConfigurePros(modelBuilder);
        ConfigureCorporates(modelBuilder);
        ConfigureCorporateBilling(modelBuilder);
        ConfigureSessions(modelBuilder);
        ConfigureClients(modelBuilder);
        ConfigureDefinitions(modelBuilder);
        ConfigureLookups(modelBuilder);
        ConfigureReferenceData(modelBuilder);
        ConfigureOnboarding(modelBuilder);
    }

    /// <summary>
    /// The second-factor store. Only the salted hash of a code is kept, so this table is safe to back
    /// up and safe to read: it cannot be used to complete a sign-in.
    /// </summary>
    /// <summary>
    /// The corporate's charges and the pay-on-submit submissions held until paid (roadmap item 19, slice 6).
    /// Amounts are decimal(18,2) like the wallet; the payment reference is indexed because a reference may
    /// only settle one charge.
    /// </summary>
    private static void ConfigureCorporateBilling(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CorporateCharge>(entity =>
        {
            entity.ToTable("CorporateCharges");
            entity.HasKey(charge => charge.Id);
            entity.Property(charge => charge.Amount).HasColumnType("decimal(18,2)");
            entity.Property(charge => charge.Currency).HasMaxLength(3).IsRequired();
            entity.Property(charge => charge.Status).HasConversion<string>().HasMaxLength(30);
            entity.Property(charge => charge.CaseReference).HasMaxLength(100);
            entity.Property(charge => charge.PaymentReference).HasMaxLength(100);
            entity.Property(charge => charge.RowVersion).IsRowVersion();

            entity.HasOne<Corporate>()
                .WithMany()
                .HasForeignKey(charge => charge.CorporateId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(charge => new { charge.CorporateId, charge.Status });
            entity.HasIndex(charge => charge.CaseReference);
            entity.HasIndex(charge => charge.PaymentReference);
        });

        modelBuilder.Entity<CorporatePendingSubmission>(entity =>
        {
            entity.ToTable("CorporatePendingSubmissions");
            entity.HasKey(submission => submission.Id);
            entity.Property(submission => submission.Amount).HasColumnType("decimal(18,2)");
            entity.Property(submission => submission.Currency).HasMaxLength(3).IsRequired();
            entity.Property(submission => submission.CaseReference).HasMaxLength(100);
            entity.Property(submission => submission.RowVersion).IsRowVersion();

            entity.HasOne<Corporate>()
                .WithMany()
                .HasForeignKey(submission => submission.CorporateId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(submission => new { submission.CorporateId, submission.CreatedAt });
        });

        modelBuilder.Entity<CorporateInvoice>(entity =>
        {
            entity.ToTable("CorporateInvoices");
            entity.HasKey(invoice => invoice.Id);
            entity.Property(invoice => invoice.InvoiceNumber).HasMaxLength(30).IsRequired();
            entity.Property(invoice => invoice.Period).HasMaxLength(7).IsRequired();
            entity.Property(invoice => invoice.Currency).HasMaxLength(3).IsRequired();
            entity.Property(invoice => invoice.Total).HasColumnType("decimal(18,2)");
            entity.Property(invoice => invoice.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(invoice => invoice.PaymentReference).HasMaxLength(100);
            entity.Property(invoice => invoice.Notes).HasMaxLength(1000);
            entity.Property(invoice => invoice.RowVersion).IsRowVersion();

            entity.HasOne<Corporate>()
                .WithMany()
                .HasForeignKey(invoice => invoice.CorporateId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(invoice => invoice.InvoiceNumber).IsUnique();
            entity.HasIndex(invoice => new { invoice.CorporateId, invoice.Period });
        });

        modelBuilder.Entity<CorporateInvoiceLine>(entity =>
        {
            entity.ToTable("CorporateInvoiceLines");
            entity.HasKey(line => line.Id);
            entity.Property(line => line.CaseReference).HasMaxLength(100);
            entity.Property(line => line.Description).HasMaxLength(500).IsRequired();
            entity.Property(line => line.Amount).HasColumnType("decimal(18,2)");

            entity.HasOne<CorporateInvoice>()
                .WithMany()
                .HasForeignKey(line => line.InvoiceId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(line => line.InvoiceId);
        });

        modelBuilder.Entity<CorporateInvoiceCounter>(entity =>
        {
            entity.ToTable("CorporateInvoiceCounters");
            entity.HasKey(counter => new { counter.Year, counter.Month });
            entity.Property(counter => counter.NextNumber);
        });
    }

    private static void ConfigureOtpChallenges(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CoreOtpChallenge>(entity =>
        {
            entity.ToTable("CoreOtpChallenges");
            entity.HasKey(challenge => challenge.Id);
            entity.Property(challenge => challenge.ChallengeId).HasMaxLength(40).IsRequired();
            entity.Property(challenge => challenge.UserType).HasConversion<string>().HasMaxLength(20);
            entity.Property(challenge => challenge.Purpose).HasConversion<string>().HasMaxLength(20);
            entity.Property(challenge => challenge.Salt).HasMaxLength(64).IsRequired();
            entity.Property(challenge => challenge.CodeHash).HasMaxLength(128).IsRequired();
            entity.Property(challenge => challenge.RowVersion).IsRowVersion();

            entity.HasIndex(challenge => challenge.ChallengeId).IsUnique();
            entity.HasIndex(challenge => challenge.ExpiresAt);
            entity.HasIndex(challenge => new { challenge.UserType, challenge.SubjectId });
        });
    }

    /// <summary>
    /// The external register. The code is unique after the domain upper-cases it, and the email is unique
    /// across Pros and Agents by the service, because one mailbox must not resolve to two principals.
    /// </summary>
    private static void ConfigurePros(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Pro>(entity =>
        {
            entity.ToTable("Pros");
            entity.HasKey(pro => pro.Id);
            entity.Property(pro => pro.ProCode).HasMaxLength(20).IsRequired();
            entity.Property(pro => pro.FullName).HasMaxLength(255).IsRequired();
            entity.Property(pro => pro.Email).HasMaxLength(100).IsRequired();
            entity.Property(pro => pro.PhoneNumber).HasMaxLength(20);
            entity.Property(pro => pro.Gender).HasMaxLength(1);

            // Slice 4: the corporate permission flags are stored as the integer flag value (None = 0).
            entity.Property(pro => pro.Permissions).HasConversion<int>().HasDefaultValue(CorporatePermission.None);

            entity.HasIndex(pro => pro.ProCode).IsUnique();
            entity.HasIndex(pro => pro.Email).IsUnique();
            entity.HasIndex(pro => pro.IsActive);

            // Q20: a corporate's users are PRO rows that belong to a corporate; a standalone PRO has none.
            entity.HasOne<Corporate>()
                .WithMany()
                .HasForeignKey(pro => pro.CorporateId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(pro => pro.CorporateId);
        });
    }

    /// <summary>
    /// Corporates, their wallet ledger and the demo requests (roadmap item 19). The email is unique because it
    /// is the credential identifier of a corporate's user, and the corporate code is unique because it is the
    /// display identifier the screens search on.
    /// </summary>
    private static void ConfigureCorporates(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Corporate>(entity =>
        {
            entity.ToTable("Corporates");
            entity.HasKey(corporate => corporate.Id);
            entity.Property(corporate => corporate.CorporateCode).HasMaxLength(20).IsRequired();
            entity.Property(corporate => corporate.CorporateName).HasMaxLength(255).IsRequired();
            entity.Property(corporate => corporate.CorporateRegistrationId).HasMaxLength(100);
            entity.Property(corporate => corporate.CorporateType).HasMaxLength(50);
            entity.Property(corporate => corporate.TradeName).HasMaxLength(255);
            entity.Property(corporate => corporate.BusinessActivity).HasMaxLength(100);
            entity.Property(corporate => corporate.Website).HasMaxLength(500);
            entity.Property(corporate => corporate.CountryOfRegistration).HasMaxLength(100);
            entity.Property(corporate => corporate.CountryOfOperation).HasMaxLength(100);
            entity.Property(corporate => corporate.City).HasMaxLength(100);
            entity.Property(corporate => corporate.Sponsor).HasMaxLength(255);
            entity.Property(corporate => corporate.LogoUrl).HasMaxLength(500);
            entity.Property(corporate => corporate.ContactName).HasMaxLength(255).IsRequired();
            entity.Property(corporate => corporate.Email).HasMaxLength(320).IsRequired();
            entity.Property(corporate => corporate.PhoneNumber).HasMaxLength(32);
            entity.Property(corporate => corporate.ContactType).HasMaxLength(50);
            entity.Property(corporate => corporate.Address).HasMaxLength(500);
            entity.Property(corporate => corporate.PaymentMethod).HasConversion<string>().HasMaxLength(30);
            entity.Property(corporate => corporate.ReviewStatus).HasConversion<string>().HasMaxLength(20);
            entity.Property(corporate => corporate.Remarks).HasMaxLength(1000);
            entity.Property(corporate => corporate.RowVersion).IsRowVersion();
            entity.Ignore(corporate => corporate.IsActive);

            entity.HasIndex(corporate => corporate.CorporateCode).IsUnique();
            entity.HasIndex(corporate => corporate.Email).IsUnique();
            entity.HasIndex(corporate => corporate.ReviewStatus);
            entity.HasIndex(corporate => corporate.PaymentMethod);

            // Roadmap item 18: the client the corporate registered against. Nullable so a corporate registered
            // before the binding existed - or seeded outside the portal - survives the migration; the IMS can
            // attach one. Restricted so deleting a client never deletes its partners.
            entity.HasOne<Client>()
                .WithMany()
                .HasForeignKey(corporate => corporate.ClientId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(corporate => corporate.ClientId);
        });

        modelBuilder.Entity<CorporateWalletEntry>(entity =>
        {
            entity.ToTable("CorporateWalletEntries");
            entity.HasKey(entry => entry.Id);
            entity.Property(entry => entry.EntryType).HasConversion<string>().HasMaxLength(20);
            entity.Property(entry => entry.SignedAmount).HasColumnType("decimal(18,2)");
            entity.Property(entry => entry.Currency).HasMaxLength(3).IsRequired();
            entity.Property(entry => entry.Reference).HasMaxLength(100);
            entity.Property(entry => entry.Note).HasMaxLength(500);
            entity.Property(entry => entry.RowVersion).IsRowVersion();

            entity.HasOne<Corporate>()
                .WithMany()
                .HasForeignKey(entry => entry.CorporateId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(entry => new { entry.CorporateId, entry.OccurredAt });
        });

        modelBuilder.Entity<CorporateDemoRequest>(entity =>
        {
            entity.ToTable("CorporateDemoRequests");
            entity.HasKey(request => request.Id);
            entity.Property(request => request.FullName).HasMaxLength(255).IsRequired();
            entity.Property(request => request.Email).HasMaxLength(320).IsRequired();
            entity.Property(request => request.PhoneNumber).HasMaxLength(32);
            entity.Property(request => request.CorporateName).HasMaxLength(255);
            entity.Property(request => request.Message).HasMaxLength(1000);
            entity.Property(request => request.Status).HasConversion<string>().HasMaxLength(20);
            entity.Property(request => request.Notes).HasMaxLength(1000);

            entity.HasIndex(request => request.Status);
            entity.HasIndex(request => request.CreatedAt);
        });
    }

    /// <summary>
    /// Sessions and the jti denylist. Both are pruned by expiry rather than kept forever: a session row is
    /// useful only while its refresh token could still be presented, and a denylist row only until the
    /// access token it kills would have expired.
    /// </summary>
    private static void ConfigureSessions(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CoreUserSession>(entity =>
        {
            entity.ToTable("CoreUserSessions");
            entity.HasKey(session => session.Id);
            entity.Property(session => session.SessionId).HasMaxLength(40).IsRequired();
            entity.Property(session => session.UserType).HasConversion<string>().HasMaxLength(20);
            entity.Property(session => session.RefreshTokenHash).HasMaxLength(128).IsRequired();
            entity.Property(session => session.RevokedReason).HasMaxLength(40);
            entity.Property(session => session.ReplacedBySessionId).HasMaxLength(40);
            entity.Property(session => session.RowVersion).IsRowVersion();

            entity.HasIndex(session => session.SessionId).IsUnique();
            entity.HasIndex(session => new { session.UserType, session.SubjectId });
            entity.HasIndex(session => session.ExpiresAt);
        });

        modelBuilder.Entity<CoreTokenDenylist>(entity =>
        {
            entity.ToTable("CoreTokenDenylist");
            entity.HasKey(entry => entry.TokenId);
            entity.Property(entry => entry.TokenId).HasMaxLength(64);
            entity.Property(entry => entry.UserType).HasConversion<string>().HasMaxLength(20);
            entity.Property(entry => entry.Reason).HasMaxLength(40).IsRequired();

            entity.HasIndex(entry => entry.ExpiresAt);
        });
    }

    /// <summary>
    /// The sign-in store. One row per principal, keyed by the pair the v1 contract uses, with the
    /// identifier unique inside its own namespace so an employee code can never collide with a PRO code.
    /// </summary>
    private static void ConfigureCredentials(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CoreCredential>(entity =>
        {
            entity.ToTable("CoreCredentials");
            entity.HasKey(credential => credential.Id);
            entity.Property(credential => credential.UserType).HasConversion<string>().HasMaxLength(20);
            entity.Property(credential => credential.Identifier).HasMaxLength(320).IsRequired();
            entity.Property(credential => credential.PasswordHash).HasMaxLength(400).IsRequired();
            entity.Property(credential => credential.RowVersion).IsRowVersion();

            entity.HasIndex(credential => new { credential.UserType, credential.SubjectId }).IsUnique();
            entity.HasIndex(credential => new { credential.UserType, credential.Identifier }).IsUnique();
            entity.HasIndex(credential => credential.LockedUntil);
        });
    }

    /// <summary>Roles, permissions and grants, with the catalogue seeded as model data.</summary>
    private static void ConfigureAccess(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Role>(entity =>
        {
            entity.ToTable("Roles");
            entity.HasKey(role => role.Code);
            entity.Property(role => role.Code).HasMaxLength(50);
            entity.Property(role => role.Name).HasMaxLength(100).IsRequired();
            entity.Property(role => role.Description).HasMaxLength(500).IsRequired();
        });

        modelBuilder.Entity<Permission>(entity =>
        {
            entity.ToTable("Permissions");
            entity.HasKey(permission => permission.Code);
            entity.Property(permission => permission.Code).HasMaxLength(100);
            entity.Property(permission => permission.Area).HasMaxLength(50).IsRequired();
            entity.Property(permission => permission.Description).HasMaxLength(500).IsRequired();
        });

        modelBuilder.Entity<RolePermission>(entity =>
        {
            entity.ToTable("RolePermissions");
            entity.HasKey(grant => new { grant.RoleCode, grant.PermissionCode });
            entity.Property(grant => grant.RoleCode).HasMaxLength(50);
            entity.Property(grant => grant.PermissionCode).HasMaxLength(100);

            entity.HasOne<Role>().WithMany().HasForeignKey(grant => grant.RoleCode)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Permission>().WithMany().HasForeignKey(grant => grant.PermissionCode)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UserRole>(entity =>
        {
            entity.ToTable("UserRoles");
            entity.HasKey(userRole => new { userRole.AgentId, userRole.RoleCode });
            entity.Property(userRole => userRole.RoleCode).HasMaxLength(50);

            entity.HasOne<Agent>().WithMany().HasForeignKey(userRole => userRole.AgentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Role>().WithMany().HasForeignKey(userRole => userRole.RoleCode)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(userRole => userRole.RoleCode);
        });

        modelBuilder.Entity<Role>().HasData(AccessCatalog.RoleDefinitions.Select(role => new
        {
            role.Code,
            role.Name,
            role.Description,
            IsSystem = true,
        }));

        modelBuilder.Entity<Permission>().HasData(AccessCatalog.PermissionDefinitions.Select(permission => new
        {
            permission.Code,
            permission.Area,
            permission.Description,
        }));

        modelBuilder.Entity<RolePermission>().HasData(AccessCatalog.Grants
            .SelectMany(grant => grant.Permissions.Select(permission => new
            {
                grant.RoleCode,
                PermissionCode = permission,
            }))
            .ToArray());
    }

    private static void ConfigureOrganisation(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OrgUnit>(entity =>
        {
            entity.ToTable("OrgUnits");
            entity.HasKey(unit => unit.Id);
            entity.Property(unit => unit.Code).HasMaxLength(50).IsRequired();
            entity.Property(unit => unit.Name).HasMaxLength(200).IsRequired();
            entity.Property(unit => unit.Path).HasMaxLength(500).IsRequired();
            entity.Property(unit => unit.Level).HasConversion<int>();

            // U1: the office calendar. Nullable because only a Unit carries one, and because a tree that
            // predates the calendar must migrate without a backfill; OrgUnitService enforces presence.
            entity.Property(unit => unit.CountryCode).HasMaxLength(2);
            entity.Property(unit => unit.CityName).HasMaxLength(100);
            entity.Property(unit => unit.WorkingDaysCsv).HasMaxLength(100);
            entity.Property(unit => unit.WorkdayStartTime);
            entity.Property(unit => unit.WorkdayEndTime);
            entity.Property(unit => unit.GmtOffsetMinutes);

            entity.HasOne<OrgUnit>().WithMany().HasForeignKey(unit => unit.ParentId)
                .OnDelete(DeleteBehavior.Restrict);

            // R3: the office's country is a master row, so a retired market cannot be assigned silently.
            entity.HasOne<Country>().WithMany().HasForeignKey(unit => unit.CountryCode)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(unit => unit.Code).IsUnique();
            entity.HasIndex(unit => unit.Path);
            entity.HasIndex(unit => new { unit.ParentId, unit.IsActive });
            entity.HasIndex(unit => unit.LeaderAgentId);
            entity.HasIndex(unit => new { unit.Level, unit.CountryCode });
        });

        modelBuilder.Entity<AgentTeamMembership>(entity =>
        {
            entity.ToTable("AgentTeamMemberships");
            entity.HasKey(membership => new { membership.AgentId, membership.TeamOrgUnitId });
            entity.Property(membership => membership.TeamRole).HasMaxLength(50).IsRequired();

            entity.HasOne<Agent>().WithMany().HasForeignKey(membership => membership.AgentId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<OrgUnit>().WithMany().HasForeignKey(membership => membership.TeamOrgUnitId)
                .OnDelete(DeleteBehavior.Restrict);

            // H15: the reporting edge is another member, never a cascading delete.
            entity.HasOne<Agent>().WithMany().HasForeignKey(membership => membership.ReportsToAgentId)
                .OnDelete(DeleteBehavior.NoAction);

            entity.HasIndex(membership => membership.TeamOrgUnitId);
            entity.HasIndex(membership => membership.ReportsToAgentId);
        });


        modelBuilder.Entity<CaseloadEntry>(entity =>
        {
            entity.ToTable("CaseloadEntries");
            entity.HasKey(entry => entry.CaseId);
            entity.Property(entry => entry.AgentId).HasMaxLength(100).IsRequired();
            entity.HasIndex(entry => new { entry.AgentId, entry.ClosedAt });
        });

        modelBuilder.Entity<UserAuditEntry>(entity =>
        {
            entity.ToTable("UserAudit");
            entity.HasKey(entry => entry.Id);
            entity.Property(entry => entry.ActorName).HasMaxLength(200).IsRequired();
            entity.Property(entry => entry.Action).HasMaxLength(100).IsRequired();
            entity.Property(entry => entry.EntityType).HasMaxLength(50).IsRequired();
            entity.Property(entry => entry.Summary).HasMaxLength(1000).IsRequired();
            entity.HasIndex(entry => entry.OccurredAt);
            entity.HasIndex(entry => new { entry.EntityType, entry.EntityId });
        });
    }

    /// <summary>
    /// The client master and the frozen copies it owns. The filtered unique indexes are what make the
    /// invariants real in the database: one active case flow per client, one active copy per check code.
    /// SQL Server enforces the filters; the InMemory provider ignores them, so the services enforce the
    /// same rules in code and the tests exercise that path.
    /// </summary>
    private static void ConfigureClients(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Client>(entity =>
        {
            entity.ToTable("CoreClients");
            entity.HasKey(client => client.Id);
            entity.Property(client => client.ClientCode).HasMaxLength(10).IsRequired();
            entity.Property(client => client.ClientCodeNormalized).HasMaxLength(10).IsRequired();
            entity.Property(client => client.ClientNameEn).HasMaxLength(200).IsRequired();
            entity.Property(client => client.ClientNameAr).HasMaxLength(200);
            entity.Property(client => client.ClientAddressEn).HasMaxLength(400).IsRequired();
            entity.Property(client => client.ClientAddressAr).HasMaxLength(400);
            entity.Property(client => client.CountryCode).HasMaxLength(2);
            entity.Property(client => client.PaymentType).HasMaxLength(3).HasDefaultValue(PaymentTypes.B2B);
            entity.Property(client => client.AliasName).HasMaxLength(200);
            entity.Property(client => client.UrlName).HasMaxLength(100);
            entity.Property(client => client.ServiceProvider).HasMaxLength(100);
            entity.Property(client => client.ServiceType).HasMaxLength(100);
            entity.Property(client => client.PaymentGateway).HasMaxLength(100);
            entity.Property(client => client.SmsGateway).HasMaxLength(100);
            entity.Property(client => client.AuthenticationMethod).HasMaxLength(100);
            entity.Property(client => client.DescriptionEn).HasMaxLength(2000);
            entity.Property(client => client.DescriptionAr).HasMaxLength(2000);
            entity.Property(client => client.BaseUrl).HasMaxLength(500);
            entity.Property(client => client.HomePageUrl).HasMaxLength(500);
            entity.Property(client => client.SupportUrl).HasMaxLength(500);
            entity.Property(client => client.AboutUsUrl).HasMaxLength(500);
            entity.Property(client => client.PrivacyPolicyUrl).HasMaxLength(500);
            entity.Property(client => client.TermsOfUseUrl).HasMaxLength(500);
            entity.Property(client => client.PricingUrl).HasMaxLength(500);
            entity.Property(client => client.YouTubeUrl).HasMaxLength(500);

            // The country as it read when the client was placed in it. A snapshot, not a foreign key: the master
            // row may be renamed or retired, and the client's address block must not follow it.
            entity.Property(client => client.CountrySnapshotJson).HasMaxLength(1000);
            entity.Property(client => client.Status).HasConversion<int>();
            entity.Property(client => client.OnboardingStatus).HasConversion<int>();
            entity.Property(client => client.RejectionReason).HasMaxLength(1000);
            entity.Property(client => client.RowVersion).IsRowVersion();
            entity.Ignore(client => client.IsActive);
            entity.Ignore(client => client.IsPublished);
            entity.Ignore(client => client.HasUnpublishedChanges);

            entity.HasOne<Agent>()
                .WithMany()
                .HasForeignKey(client => client.KamAgentId)
                .OnDelete(DeleteBehavior.Restrict);

            entity.HasIndex(client => client.ClientCodeNormalized).IsUnique();
            entity.HasIndex(client => new { client.KamAgentId, client.Status });
            entity.HasIndex(client => client.Status);
            entity.HasIndex(client => client.OnboardingStatus);
            entity.HasIndex(client => client.CountryCode);
        });

        modelBuilder.Entity<ClientCaseflow>(entity =>
        {
            entity.ToTable("CoreClientCaseflows");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.SourceDefinitionId).HasMaxLength(100).IsRequired();
            entity.Property(row => row.Description).HasMaxLength(300).IsRequired();
            entity.Property(row => row.CreatedBy).HasMaxLength(200).IsRequired();
            entity.Property(row => row.Status).HasConversion<int>();
            entity.Property(row => row.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(row => row.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(row => new { row.ClientId, row.Status });
            entity.HasIndex(row => row.ClientId)
                .IsUnique()
                .HasFilter("[Status] = 2")
                .HasDatabaseName("IX_CoreClientCaseflows_OneActivePerClient");
        });

        modelBuilder.Entity<ClientCheckDefinition>(entity =>
        {
            entity.ToTable("CoreClientCheckDefinitions");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.CheckCode).HasMaxLength(50).IsRequired();
            entity.Property(row => row.CheckNameEn).HasMaxLength(200).IsRequired();
            entity.Property(row => row.CheckNameAr).HasMaxLength(200);
            entity.Property(row => row.DescriptionEn).HasMaxLength(1000);
            entity.Property(row => row.DescriptionAr).HasMaxLength(1000);
            entity.Property(row => row.Family).HasMaxLength(64).IsRequired();
            entity.Property(row => row.Origin).HasConversion<int>();
            entity.Property(row => row.CreatedBy).HasMaxLength(200).IsRequired();
            entity.Property(row => row.Status).HasConversion<int>();
            entity.Property(row => row.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(row => row.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(row => new { row.ClientId, row.CheckCode })
                .IsUnique()
                .HasFilter("[Status] = 2")
                .HasDatabaseName("IX_CoreClientCheckDefinitions_OneActivePerCode");
        });

        modelBuilder.Entity<ClientCheckPackage>(entity =>
        {
            entity.ToTable("CoreClientCheckPackages");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.PackageCode).HasMaxLength(50).IsRequired();
            entity.Property(row => row.PackageNameEn).HasMaxLength(200).IsRequired();
            entity.Property(row => row.PackageNameAr).HasMaxLength(200);
            entity.Property(row => row.DescriptionEn).HasMaxLength(1000);
            entity.Property(row => row.DescriptionAr).HasMaxLength(1000);
            entity.Property(row => row.Price).HasPrecision(19, 4);
            entity.Property(row => row.Currency).HasMaxLength(3).IsRequired();
            entity.Property(row => row.Origin).HasConversion<int>();
            entity.Property(row => row.CreatedBy).HasMaxLength(200).IsRequired();
            entity.Property(row => row.Status).HasConversion<int>();
            entity.Property(row => row.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(row => row.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            // Decision 4: a client offers as many packages as it sells, and a case picks exactly one of
            // them. What must stay unique is the *pair*: one active version per package code per client.
            // The old "one active package per client" filter is dropped by the accompanying migration.
            entity.HasIndex(row => new { row.ClientId, row.PackageCode })
                .IsUnique()
                .HasFilter("[Status] = 2")
                .HasDatabaseName("IX_CoreClientCheckPackages_OneActivePerCode");

            entity.HasIndex(row => new { row.ClientId, row.Status });
        });

        modelBuilder.Entity<ClientCheckKeyword>(entity =>
        {
            entity.ToTable("CoreClientCheckKeywords");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.CheckCode).HasMaxLength(50).IsRequired();
            entity.Property(row => row.Keyword).HasMaxLength(100).IsRequired();
            entity.Property(row => row.KeywordNormalized).HasMaxLength(100).IsRequired();
            entity.Property(row => row.Language).HasMaxLength(5).IsRequired();
            entity.Property(row => row.CreatedBy).HasMaxLength(200).IsRequired();
            entity.Property(row => row.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(row => row.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            // D5: a keyword is unique inside its client, never across the platform.
            entity.HasIndex(row => new { row.ClientId, row.KeywordNormalized }).IsUnique();
            entity.HasIndex(row => new { row.ClientId, row.CheckCode });
        });

        modelBuilder.Entity<ClientReferenceCode>(entity =>
        {
            entity.ToTable("CoreClientReferenceCodes");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Code).HasMaxLength(ClientReferenceCode.MaxCodeLength).IsRequired();
            entity.Property(row => row.Label).HasMaxLength(ClientReferenceCode.MaxLabelLength);
            entity.Property(row => row.CreatedBy).HasMaxLength(200).IsRequired();
            entity.Property(row => row.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(row => row.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            // The code is what answers "which client?" on the registration form, so it is unique platform-wide.
            entity.HasIndex(row => row.Code).IsUnique();
            entity.HasIndex(row => new { row.ClientId, row.IsActive });
        });

        modelBuilder.Entity<ClientFeedback>(entity =>
        {
            entity.ToTable("CoreClientFeedback");
            entity.HasKey(row => row.Id);
            entity.Property(row => row.Comment).HasMaxLength(Domain.ClientFeedback.MaxCommentLength);
            entity.Property(row => row.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(row => row.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(row => new { row.ClientId, row.SubmittedAt });
        });

        modelBuilder.Entity<ClientConfigurationHistory>(entity =>
        {
            entity.ToTable("CoreClientConfigurationHistory");
            entity.HasKey(entry => entry.Id);
            entity.Property(entry => entry.ConfigurationType).HasMaxLength(20).IsRequired();
            entity.Property(entry => entry.ReferenceCode).HasMaxLength(100).IsRequired();
            entity.Property(entry => entry.ChangeType).HasConversion<int>();
            entity.Property(entry => entry.ChangedBy).HasMaxLength(200).IsRequired();

            entity.HasOne<Client>().WithMany().HasForeignKey(entry => entry.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(entry => new { entry.ClientId, entry.ChangedAt });
            entity.HasIndex(entry => new { entry.ConfigurationType, entry.ReferenceCode });
        });
    }

    /// <summary>
    /// The global design catalogues. These are the <em>documents</em>; a tenant-wide Elsa table is a
    /// rebuildable projection of them, which is why nothing here carries a tenant column.
    /// </summary>
    private static void ConfigureDefinitions(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CoreWorkflowDefinition>(entity =>
        {
            entity.ToTable("CoreWorkflowDefinitions");
            entity.HasKey(definition => definition.DefinitionId);
            entity.Property(definition => definition.DefinitionId).HasMaxLength(100);
            entity.Property(definition => definition.WorkflowName).HasMaxLength(200).IsRequired();
            entity.Property(definition => definition.Description).HasMaxLength(1000).IsRequired();
            entity.Property(definition => definition.Status).HasConversion<int>();
            entity.Property(definition => definition.RowVersion).IsRowVersion();
            entity.HasIndex(definition => definition.Status);
        });

        modelBuilder.Entity<CoreWorkflowDefinitionVersion>(entity =>
        {
            entity.ToTable("CoreWorkflowDefinitionVersions");
            entity.HasKey(version => new { version.DefinitionId, version.Version });
            entity.Property(version => version.DefinitionId).HasMaxLength(100);
            entity.Property(version => version.Fingerprint).HasMaxLength(64).IsRequired();
            entity.Property(version => version.PublishedBy).HasMaxLength(200).IsRequired();

            entity.HasOne<CoreWorkflowDefinition>()
                .WithMany()
                .HasForeignKey(version => version.DefinitionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(version => version.Fingerprint);
        });

        modelBuilder.Entity<CoreCheckDefinition>(entity =>
        {
            entity.ToTable("CoreCheckDefinitions");
            entity.HasKey(check => check.Id);
            entity.Property(check => check.CheckCode).HasMaxLength(50).IsRequired();
            entity.Property(check => check.CheckCodeNormalized).HasMaxLength(50).IsRequired();
            entity.Property(check => check.CheckNameEn).HasMaxLength(200).IsRequired();
            entity.Property(check => check.CheckNameAr).HasMaxLength(200);
            entity.Property(check => check.DescriptionEn).HasMaxLength(1000).IsRequired();
            entity.Property(check => check.DescriptionAr).HasMaxLength(1000);
            entity.Property(check => check.Family).HasMaxLength(64);
            entity.Property(check => check.Status).HasConversion<int>();
            entity.Property(check => check.RowVersion).IsRowVersion();

            entity.HasIndex(check => check.CheckCodeNormalized).IsUnique();
            entity.HasIndex(check => check.Status);
        });

        modelBuilder.Entity<CoreCheckDefinitionVersion>(entity =>
        {
            entity.ToTable("CoreCheckDefinitionVersions");
            entity.HasKey(version => new { version.CheckDefinitionId, version.Version });
            entity.Property(version => version.Fingerprint).HasMaxLength(64).IsRequired();
            entity.Property(version => version.Family).HasMaxLength(64).IsRequired();
            entity.Property(version => version.PublishedBy).HasMaxLength(200).IsRequired();

            entity.HasOne<CoreCheckDefinition>()
                .WithMany()
                .HasForeignKey(version => version.CheckDefinitionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(version => version.Fingerprint);
        });

        modelBuilder.Entity<CoreCheckPackage>(entity =>
        {
            entity.ToTable("CoreCheckPackages");
            entity.HasKey(package => package.Id);
            entity.Property(package => package.PackageCode).HasMaxLength(50).IsRequired();
            entity.Property(package => package.PackageCodeNormalized).HasMaxLength(50).IsRequired();
            entity.Property(package => package.PackageNameEn).HasMaxLength(200).IsRequired();
            entity.Property(package => package.PackageNameAr).HasMaxLength(200);
            entity.Property(package => package.DescriptionEn).HasMaxLength(1000).IsRequired();
            entity.Property(package => package.DescriptionAr).HasMaxLength(1000);
            entity.Property(package => package.CurrentPrice).HasPrecision(18, 2);
            entity.Property(package => package.CurrentCurrency).HasMaxLength(3).IsRequired();
            entity.Property(package => package.Status).HasConversion<int>();
            entity.Property(package => package.RowVersion).IsRowVersion();

            entity.HasIndex(package => package.PackageCodeNormalized).IsUnique();
            entity.HasIndex(package => package.Status);
        });

        modelBuilder.Entity<CoreCheckPackageVersion>(entity =>
        {
            entity.ToTable("CoreCheckPackageVersions");
            entity.HasKey(version => new { version.PackageDefinitionId, version.Version });
            entity.Property(version => version.Fingerprint).HasMaxLength(64).IsRequired();
            entity.Property(version => version.Price).HasPrecision(18, 2);
            entity.Property(version => version.Currency).HasMaxLength(3).IsRequired();
            entity.Property(version => version.PublishedBy).HasMaxLength(200).IsRequired();

            entity.HasOne<CoreCheckPackage>()
                .WithMany()
                .HasForeignKey(version => version.PackageDefinitionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(version => version.Fingerprint);
        });
    }

    /// <summary>
    /// The reference data an administrator maintains (decision 11): countries and currencies live in their
    /// own tables with their own routes, because they are platform vocabulary - a client points at a
    /// country, a price points at a currency, and neither may be created by the client's author.
    /// </summary>
    private static void ConfigureLookups(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Country>(entity =>
        {
            entity.ToTable("CoreCountries");
            entity.HasKey(country => country.Code);
            entity.Property(country => country.Code).HasMaxLength(2);
            entity.Property(country => country.CodeNormalized).HasMaxLength(2).IsRequired();
            entity.Property(country => country.NameEn).HasMaxLength(120).IsRequired();
            entity.Property(country => country.NameAr).HasMaxLength(120);
            entity.Property(country => country.PhoneCode).HasMaxLength(8);
            entity.Property(country => country.RowVersion).IsRowVersion();

            entity.HasIndex(country => country.CodeNormalized).IsUnique();
            entity.HasIndex(country => new { country.IsActive, country.NameEn });
        });

        modelBuilder.Entity<Currency>(entity =>
        {
            entity.ToTable("CoreCurrencies");
            entity.HasKey(currency => currency.Code);
            entity.Property(currency => currency.Code).HasMaxLength(3);
            entity.Property(currency => currency.CodeNormalized).HasMaxLength(3).IsRequired();
            entity.Property(currency => currency.NameEn).HasMaxLength(120).IsRequired();
            entity.Property(currency => currency.NameAr).HasMaxLength(120);
            entity.Property(currency => currency.Symbol).HasMaxLength(12);
            entity.Property(currency => currency.RowVersion).IsRowVersion();

            entity.HasIndex(currency => currency.CodeNormalized).IsUnique();
            entity.HasIndex(currency => new { currency.IsActive, currency.NameEn });
        });
    }

    /// <summary>
    /// The generic half of the reference data, the usage rows that turn delete into a decision rather than a
    /// guess, and the currency-rate history. A document type is data an administrator maintains, so it lives
    /// in a table - but it carries no invariants of its own, so it shares one table with the other flat sets
    /// and is keyed by the pair (set, code) that callers actually store.
    /// </summary>
    private static void ConfigureReferenceData(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ReferenceDataItem>(entity =>
        {
            entity.ToTable("CoreReferenceDataItems");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.SetCode).HasMaxLength(40).IsRequired();
            entity.Property(item => item.Code).HasMaxLength(ReferenceDataItem.MaxCodeLength).IsRequired();
            entity.Property(item => item.CodeNormalized).HasMaxLength(ReferenceDataItem.MaxCodeLength).IsRequired();
            entity.Property(item => item.LabelEn).HasMaxLength(ReferenceDataItem.MaxLabelLength).IsRequired();
            entity.Property(item => item.LabelAr).HasMaxLength(ReferenceDataItem.MaxLabelLength);
            entity.Property(item => item.Description).HasMaxLength(500);
            entity.Property(item => item.CreatedBy).HasMaxLength(200);
            entity.Property(item => item.RowVersion).IsRowVersion();

            entity.HasIndex(item => new { item.SetCode, item.CodeNormalized }).IsUnique();
            entity.HasIndex(item => new { item.SetCode, item.IsActive, item.DisplayOrder });
        });

        modelBuilder.Entity<ReferenceDataUsage>(entity =>
        {
            entity.ToTable("CoreReferenceDataUsages");
            entity.HasKey(usage => usage.Id);
            entity.Property(usage => usage.SetCode).HasMaxLength(40).IsRequired();
            entity.Property(usage => usage.ItemCode).HasMaxLength(ReferenceDataItem.MaxCodeLength).IsRequired();
            entity.Property(usage => usage.UsedByType).HasMaxLength(40).IsRequired();
            entity.Property(usage => usage.UsedByLabel).HasMaxLength(200).IsRequired();
            entity.Property(usage => usage.RecordedBy).HasMaxLength(200);

            entity.HasIndex(usage => new { usage.SetCode, usage.ItemCode });
            entity.HasIndex(usage => new { usage.SetCode, usage.ItemCode, usage.UsedByType, usage.UsedById })
                .IsUnique();
        });

        modelBuilder.Entity<CurrencyRate>(entity =>
        {
            entity.ToTable("CoreCurrencyRates");
            entity.HasKey(rate => rate.Id);
            entity.Property(rate => rate.CurrencyCode).HasMaxLength(3).IsRequired();
            entity.Property(rate => rate.BaseCurrencyCode).HasMaxLength(3).IsRequired();
            entity.Property(rate => rate.Rate).HasPrecision(19, CurrencyRate.MaxRateDecimals);
            entity.Property(rate => rate.RecordedBy).HasMaxLength(200);
            entity.Property(rate => rate.RowVersion).IsRowVersion();

            entity.HasIndex(rate => new { rate.CurrencyCode, rate.BaseCurrencyCode, rate.EffectiveFrom })
                .IsUnique();
        });
    }

    /// <summary>
    /// The onboarding record: decisions, releases and the client's own audit log. These tables are
    /// append-mostly by design - a decision is a row, a release is a row - so "what did this client look
    /// like when it was approved?" is answered by reading, never by reconstructing.
    /// </summary>
    private static void ConfigureOnboarding(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ClientApproval>(entity =>
        {
            entity.ToTable("CoreClientApprovals");
            entity.HasKey(approval => approval.Id);
            entity.Property(approval => approval.Action).HasConversion<int>();
            entity.Property(approval => approval.Reason).HasMaxLength(1000);
            entity.Property(approval => approval.ActorName).HasMaxLength(200).IsRequired();
            entity.Property(approval => approval.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(approval => approval.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(approval => new { approval.ClientId, approval.OccurredAt });
            entity.HasIndex(approval => approval.Action);
        });

        modelBuilder.Entity<ClientPublication>(entity =>
        {
            entity.ToTable("CoreClientPublications");
            entity.HasKey(publication => publication.Id);
            entity.Property(publication => publication.SnapshotJson).IsRequired();
            entity.Property(publication => publication.Fingerprint).HasMaxLength(64).IsRequired();
            entity.Property(publication => publication.PublishedBy).HasMaxLength(200).IsRequired();
            entity.Property(publication => publication.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(publication => publication.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(publication => new { publication.ClientId, publication.PublicationNumber })
                .IsUnique();
            entity.HasIndex(publication => publication.Fingerprint);
        });

        modelBuilder.Entity<ClientAuditEntry>(entity =>
        {
            entity.ToTable("CoreClientAudit");
            entity.HasKey(entry => entry.Id);
            entity.Property(entry => entry.Action).HasMaxLength(100).IsRequired();
            entity.Property(entry => entry.EntityType).HasMaxLength(50).IsRequired();
            entity.Property(entry => entry.EntityId).HasMaxLength(100);
            entity.Property(entry => entry.EntityLabel).HasMaxLength(200);
            entity.Property(entry => entry.Summary).HasMaxLength(1000).IsRequired();
            entity.Property(entry => entry.ActorName).HasMaxLength(200).IsRequired();

            entity.HasOne<Client>().WithMany().HasForeignKey(entry => entry.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(entry => new { entry.ClientId, entry.OccurredAt });
            entity.HasIndex(entry => new { entry.EntityType, entry.EntityId });
            entity.HasIndex(entry => entry.Action);
        });

        ConfigureClientConfigurationTables(modelBuilder);
        ConfigureTatTables(modelBuilder);
    }

    /// <summary>
    /// The TAT agreement: one document per client. It is a document rather than twenty columns because the
    /// clocks read it whole and the publication snapshot stores it whole; the fingerprint makes two versions
    /// comparable by value.
    /// </summary>
    private static void ConfigureTatTables(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ClientTatAgreement>(entity =>
        {
            entity.ToTable("CoreClientTatAgreements");
            entity.HasKey(agreement => agreement.Id);
            entity.Property(agreement => agreement.AgreementJson).IsRequired();
            entity.Property(agreement => agreement.Fingerprint).HasMaxLength(64).IsRequired();
            entity.Property(agreement => agreement.UpdatedBy).HasMaxLength(200).IsRequired();
            entity.Property(agreement => agreement.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(agreement => agreement.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            // One live agreement per client: a second PUT replaces it, it never forks.
            entity.HasIndex(agreement => agreement.ClientId).IsUnique();
        });
    }

    /// <summary>Prices, personal-data fields and the frozen per-client check versions.</summary>
    private static void ConfigureClientConfigurationTables(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ClientPackagePrice>(entity =>
        {
            entity.ToTable("CoreClientPackagePrices");
            entity.HasKey(price => price.Id);
            entity.Property(price => price.CurrencyCode).HasMaxLength(3).IsRequired();
            entity.Property(price => price.Amount).HasPrecision(19, 4);
            entity.Property(price => price.CreatedBy).HasMaxLength(200).IsRequired();
            entity.Property(price => price.RowVersion).IsRowVersion();

            entity.HasOne<ClientCheckPackage>().WithMany().HasForeignKey(price => price.ClientPackageId)
                .OnDelete(DeleteBehavior.Cascade);

            // One amount per currency per package version: re-pricing updates the row and adding a
            // currency adds one, so a quote for KWD can never accidentally answer with the SAR amount.
            entity.HasIndex(price => new { price.ClientPackageId, price.CurrencyCode }).IsUnique();
        });

        modelBuilder.Entity<ClientPersonalDataField>(entity =>
        {
            entity.ToTable("CoreClientPersonalDataFields");
            entity.HasKey(field => field.Id);
            entity.Property(field => field.FieldCode).HasMaxLength(50).IsRequired();
            entity.Property(field => field.FieldCodeNormalized).HasMaxLength(50).IsRequired();
            entity.Property(field => field.LabelEn).HasMaxLength(200).IsRequired();
            entity.Property(field => field.LabelAr).HasMaxLength(200);
            entity.Property(field => field.FieldType).HasConversion<int>();
            entity.Property(field => field.Status).HasConversion<int>();
            entity.Property(field => field.CreatedBy).HasMaxLength(200).IsRequired();
            entity.Property(field => field.RowVersion).IsRowVersion();

            entity.HasOne<Client>().WithMany().HasForeignKey(field => field.ClientId)
                .OnDelete(DeleteBehavior.Cascade);

            // A code is unique inside its client, never across the platform.
            entity.HasIndex(field => new { field.ClientId, field.FieldCodeNormalized })
                .IsUnique()
                .HasDatabaseName("IX_CoreClientPersonalDataFields_CodePerClient");

            entity.HasIndex(field => new { field.ClientId, field.Status });
        });

        modelBuilder.Entity<ClientPersonalDataFieldVersion>(entity =>
        {
            entity.ToTable("CoreClientPersonalDataFieldVersions");
            entity.HasKey(version => new { version.ClientPersonalDataFieldId, version.Version });
            entity.Property(version => version.SnapshotJson).IsRequired();
            entity.Property(version => version.Fingerprint).HasMaxLength(64).IsRequired();
            entity.Property(version => version.RecordedBy).HasMaxLength(200).IsRequired();

            entity.HasOne<ClientPersonalDataField>()
                .WithMany()
                .HasForeignKey(version => version.ClientPersonalDataFieldId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ClientCheckDefinitionVersion>(entity =>
        {
            entity.ToTable("CoreClientCheckDefinitionVersions");
            entity.HasKey(version => new { version.ClientCheckDefinitionId, version.Version });
            entity.Property(version => version.SnapshotJson).IsRequired();
            entity.Property(version => version.Fingerprint).HasMaxLength(64).IsRequired();
            entity.Property(version => version.Origin).HasConversion<int>();
            entity.Property(version => version.RecordedBy).HasMaxLength(200).IsRequired();

            entity.HasOne<ClientCheckDefinition>()
                .WithMany()
                .HasForeignKey(version => version.ClientCheckDefinitionId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// The applicant case-creation portal: drafts (and their year-scoped counter), the per-check document
    /// bytes with their OCR answer, payment records and the append-only activity log.
    /// </summary>
    private static void ConfigureApplicantCasePortal(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ApplicantDraft>(entity =>
        {
            entity.ToTable("ApplicantDrafts");
            entity.HasKey(draft => draft.Id);
            entity.Property(draft => draft.DraftNumber).HasMaxLength(40).IsRequired();
            entity.Property(draft => draft.CustomerId).HasMaxLength(10).IsRequired();
            entity.Property(draft => draft.PackageCode).HasMaxLength(50).IsRequired();
            entity.Property(draft => draft.CaseReference).HasMaxLength(32);
            entity.Property(draft => draft.SignerName).HasMaxLength(200);
            entity.Property(draft => draft.SignatureContentType).HasMaxLength(50);
            entity.Property(draft => draft.LoaPdfSha256).HasMaxLength(64);
            entity.Property(draft => draft.Status).HasConversion<byte>();
            entity.Property(draft => draft.RowVersion).IsRowVersion();
            entity.HasIndex(draft => draft.DraftNumber).IsUnique();
            entity.HasIndex(draft => new { draft.ApplicantId, draft.Status, draft.UpdatedAt });
            entity.HasOne<Applicant>()
                .WithMany()
                .HasForeignKey(draft => draft.ApplicantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApplicantCaseDocument>(entity =>
        {
            entity.ToTable("ApplicantCaseDocuments");
            entity.HasKey(document => document.Id);
            entity.Property(document => document.ApplicationNumber).HasMaxLength(40).IsRequired();
            entity.Property(document => document.CheckReference).HasMaxLength(64).IsRequired();
            entity.Property(document => document.CheckCode).HasMaxLength(64).IsRequired();
            entity.Property(document => document.FileName).HasMaxLength(200).IsRequired();
            entity.Property(document => document.ContentType).HasMaxLength(100).IsRequired();
            entity.Property(document => document.Sha256).HasMaxLength(64).IsRequired();
            entity.Property(document => document.Content).HasColumnType("varbinary(max)").IsRequired();
            entity.Property(document => document.Purpose).HasConversion<byte>();
            entity.Property(document => document.DetectedDocumentType).HasMaxLength(50);
            entity.Property(document => document.ExpectedDocumentType).HasMaxLength(50);
            entity.Property(document => document.CaseReference).HasMaxLength(32);
            entity.Property(document => document.RowVersion).IsRowVersion();
            entity.HasIndex(document => new { document.ApplicantId, document.ApplicationNumber, document.CheckReference });
            entity.HasIndex(document => new { document.ApplicantId, document.CheckCode });
            entity.HasOne<Applicant>()
                .WithMany()
                .HasForeignKey(document => document.ApplicantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApplicantPayment>(entity =>
        {
            entity.ToTable("ApplicantPayments");
            entity.HasKey(payment => payment.Id);
            entity.Property(payment => payment.CustomerId).HasMaxLength(10).IsRequired();
            entity.Property(payment => payment.DraftNumber).HasMaxLength(40).IsRequired();
            entity.Property(payment => payment.CaseReference).HasMaxLength(32);
            entity.Property(payment => payment.PaymentType).HasMaxLength(3).IsRequired();
            entity.Property(payment => payment.PaymentReference).HasMaxLength(120).IsRequired();
            entity.Property(payment => payment.Currency).HasMaxLength(3).IsRequired();
            entity.Property(payment => payment.PackageCode).HasMaxLength(50);
            entity.Property(payment => payment.Amount).HasPrecision(18, 2);
            entity.Property(payment => payment.PackageCost).HasPrecision(18, 2);
            entity.Property(payment => payment.Total).HasPrecision(18, 2);
            entity.Property(payment => payment.Status).HasConversion<byte>();
            entity.Property(payment => payment.Actor).HasMaxLength(100).IsRequired();
            entity.Property(payment => payment.CorrelationId).HasMaxLength(100);
            entity.Property(payment => payment.RejectionReason).HasMaxLength(1000);
            entity.Property(payment => payment.RowVersion).IsRowVersion();
            entity.HasIndex(payment => payment.PaymentReference).IsUnique();
            entity.HasIndex(payment => new { payment.ApplicantId, payment.Status });
            entity.HasOne<Applicant>()
                .WithMany()
                .HasForeignKey(payment => payment.ApplicantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApplicantActivity>(entity =>
        {
            entity.ToTable("ApplicantActivities");
            entity.HasKey(activity => activity.Id);
            entity.Property(activity => activity.Action).HasMaxLength(100).IsRequired();
            entity.Property(activity => activity.EntityType).HasMaxLength(64).IsRequired();
            entity.Property(activity => activity.EntityId).HasMaxLength(100).IsRequired();
            entity.Property(activity => activity.ApplicationNumber).HasMaxLength(40);
            entity.Property(activity => activity.CaseReference).HasMaxLength(32);
            entity.Property(activity => activity.Summary).HasMaxLength(1000).IsRequired();
            entity.Property(activity => activity.Actor).HasMaxLength(100).IsRequired();
            entity.Property(activity => activity.CorrelationId).HasMaxLength(100);
            entity.Property(activity => activity.PreviousHash).HasMaxLength(64).IsRequired();
            entity.Property(activity => activity.Hash).HasMaxLength(64).IsRequired();
            entity.HasIndex(activity => new { activity.ApplicantId, activity.Sequence }).IsUnique();
            entity.HasOne<Applicant>()
                .WithMany()
                .HasForeignKey(activity => activity.ApplicantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ApplicantDraftCounter>(entity =>
        {
            entity.ToTable("ApplicantDraftCounters");
            entity.HasKey(counter => counter.Year);
            entity.Property(counter => counter.Year).ValueGeneratedNever();
            entity.Property(counter => counter.RowVersion).IsRowVersion();
        });
    }
}
