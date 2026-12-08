using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace OptimaFY.OptimumCore.Migrations
{
    /// <inheritdoc />
    public partial class Stage1ClientOnboarding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CoreClientCheckPackages_ClientId_PackageCode",
                table: "CoreClientCheckPackages");

            migrationBuilder.DropIndex(
                name: "IX_CoreClientCheckPackages_OneActivePerClient",
                table: "CoreClientCheckPackages");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ApprovedAt",
                table: "CoreClients",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ConfigurationVersion",
                table: "CoreClients",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "CountryCode",
                table: "CoreClients",
                type: "nvarchar(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "OnboardingStatus",
                table: "CoreClients",
                type: "int",
                nullable: false,
                // Existing clients land on Draft (1), the first rung of the ladder - not on 0, which is
                // not a status the enum defines.
                defaultValue: 1);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PublishedAt",
                table: "CoreClients",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PublishedVersion",
                table: "CoreClients",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RejectedAt",
                table: "CoreClients",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RejectionReason",
                table: "CoreClients",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SubmittedAt",
                table: "CoreClients",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "Price",
                table: "CoreClientCheckPackages",
                type: "decimal(19,4)",
                precision: 19,
                scale: 4,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AddColumn<string>(
                name: "DescriptionAr",
                table: "CoreClientCheckPackages",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescriptionEn",
                table: "CoreClientCheckPackages",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPriceInclusiveWithTax",
                table: "CoreClientCheckPackages",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Origin",
                table: "CoreClientCheckPackages",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RetiredAt",
                table: "CoreClientCheckPackages",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UpdatedAt",
                table: "CoreClientCheckPackages",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "CoreClientCheckPackages",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "DescriptionAr",
                table: "CoreClientCheckDefinitions",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescriptionEn",
                table: "CoreClientCheckDefinitions",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Origin",
                table: "CoreClientCheckDefinitions",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RetiredAt",
                table: "CoreClientCheckDefinitions",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UpdatedAt",
                table: "CoreClientCheckDefinitions",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "CoreClientCheckDefinitions",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "CoreClientApprovals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<int>(type: "int", nullable: false),
                    ConfigurationVersion = table.Column<int>(type: "int", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ActorAgentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClientApprovals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoreClientApprovals_CoreClients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "CoreClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CoreClientAudit",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    EntityType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    EntityId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    EntityLabel = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ConfigurationVersion = table.Column<int>(type: "int", nullable: false),
                    Summary = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    DetailJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ActorAgentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClientAudit", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoreClientAudit_CoreClients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "CoreClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CoreClientCheckDefinitionVersions",
                columns: table => new
                {
                    ClientCheckDefinitionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    SnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Origin = table.Column<int>(type: "int", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClientCheckDefinitionVersions", x => new { x.ClientCheckDefinitionId, x.Version });
                    table.ForeignKey(
                        name: "FK_CoreClientCheckDefinitionVersions_CoreClientCheckDefinitions_ClientCheckDefinitionId",
                        column: x => x.ClientCheckDefinitionId,
                        principalTable: "CoreClientCheckDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CoreClientPackagePrices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientPackageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    IsPriceInclusiveWithTax = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClientPackagePrices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoreClientPackagePrices_CoreClientCheckPackages_ClientPackageId",
                        column: x => x.ClientPackageId,
                        principalTable: "CoreClientCheckPackages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CoreClientPersonalDataFields",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FieldCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    FieldCodeNormalized = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    LabelEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    LabelAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    FieldType = table.Column<int>(type: "int", nullable: false),
                    IsRequired = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClientPersonalDataFields", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoreClientPersonalDataFields_CoreClients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "CoreClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CoreClientPublications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PublicationNumber = table.Column<int>(type: "int", nullable: false),
                    ConfigurationVersion = table.Column<int>(type: "int", nullable: false),
                    SnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    PublishedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClientPublications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoreClientPublications_CoreClients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "CoreClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CoreCountries",
                columns: table => new
                {
                    Code = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                    CodeNormalized = table.Column<string>(type: "nvarchar(2)", maxLength: 2, nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    PhoneCode = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreCountries", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "CoreCurrencies",
                columns: table => new
                {
                    Code = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    CodeNormalized = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    NameEn = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    NameAr = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Symbol = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: true),
                    DecimalPlaces = table.Column<byte>(type: "tinyint", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreCurrencies", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "CoreClientPersonalDataFieldVersions",
                columns: table => new
                {
                    ClientPersonalDataFieldId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    SnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClientPersonalDataFieldVersions", x => new { x.ClientPersonalDataFieldId, x.Version });
                    table.ForeignKey(
                        name: "FK_CoreClientPersonalDataFieldVersions_CoreClientPersonalDataFields_ClientPersonalDataFieldId",
                        column: x => x.ClientPersonalDataFieldId,
                        principalTable: "CoreClientPersonalDataFields",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Code", "Area", "Description" },
                values: new object[,]
                {
                    { "clientaudit.read", "clients", "Read the client onboarding audit trail." },
                    { "clients.onboarding.submit", "clients", "Submit a client configuration for review, and resubmit after a rejection." },
                    { "clients.publish", "clients", "Publish an approved client configuration, making it eligible for cases." },
                    { "clients.reports.read", "clients", "Read the onboarding dashboard counters and the publication overview." },
                    { "clients.review", "clients", "Approve or reject a submitted client configuration and read the review screen." },
                    { "lookups.read", "lookups", "Read the country and currency masters and the workflow/check pickers." },
                    { "lookups.write", "lookups", "Maintain the country and currency masters, including a currency's precision." },
                    { "packages.write", "packages", "Author, revise and retire the packages a client offers, and their member checks." },
                    { "personaldata.write", "personaldata", "Maintain the personal-data fields pinned to a case, per client version." },
                    { "prices.write", "packages", "Maintain a package's prices, one per currency it is offered in." }
                });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionCode", "RoleCode" },
                values: new object[,]
                {
                    { "clients.read", "imt_agent" },
                    { "clients.caseflow", "key_account_manager" },
                    { "clients.write", "key_account_manager" },
                    { "checks.read", "team_leader" },
                    { "clients.read", "team_leader" },
                    { "workflows.read", "team_leader" },
                    { "clients.read", "validation_agent" },
                    { "clientaudit.read", "admin" },
                    { "clients.onboarding.submit", "admin" },
                    { "clients.publish", "admin" },
                    { "clients.reports.read", "admin" },
                    { "clients.review", "admin" },
                    { "lookups.read", "admin" },
                    { "lookups.write", "admin" },
                    { "packages.write", "admin" },
                    { "personaldata.write", "admin" },
                    { "prices.write", "admin" },
                    { "lookups.read", "imt_agent" },
                    { "clientaudit.read", "key_account_manager" },
                    { "clients.onboarding.submit", "key_account_manager" },
                    { "clients.publish", "key_account_manager" },
                    { "clients.reports.read", "key_account_manager" },
                    { "clients.review", "key_account_manager" },
                    { "lookups.read", "key_account_manager" },
                    { "packages.write", "key_account_manager" },
                    { "personaldata.write", "key_account_manager" },
                    { "prices.write", "key_account_manager" },
                    { "clientaudit.read", "team_leader" },
                    { "clients.reports.read", "team_leader" },
                    { "clients.review", "team_leader" },
                    { "lookups.read", "team_leader" },
                    { "lookups.read", "validation_agent" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_CoreClients_CountryCode",
                table: "CoreClients",
                column: "CountryCode");

            migrationBuilder.CreateIndex(
                name: "IX_CoreClients_OnboardingStatus",
                table: "CoreClients",
                column: "OnboardingStatus");

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientCheckPackages_ClientId_Status",
                table: "CoreClientCheckPackages",
                columns: new[] { "ClientId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientCheckPackages_OneActivePerCode",
                table: "CoreClientCheckPackages",
                columns: new[] { "ClientId", "PackageCode" },
                unique: true,
                filter: "[Status] = 2");

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientApprovals_Action",
                table: "CoreClientApprovals",
                column: "Action");

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientApprovals_ClientId_OccurredAt",
                table: "CoreClientApprovals",
                columns: new[] { "ClientId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientAudit_Action",
                table: "CoreClientAudit",
                column: "Action");

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientAudit_ClientId_OccurredAt",
                table: "CoreClientAudit",
                columns: new[] { "ClientId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientAudit_EntityType_EntityId",
                table: "CoreClientAudit",
                columns: new[] { "EntityType", "EntityId" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientPackagePrices_ClientPackageId_CurrencyCode",
                table: "CoreClientPackagePrices",
                columns: new[] { "ClientPackageId", "CurrencyCode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientPersonalDataFields_ClientId_Status",
                table: "CoreClientPersonalDataFields",
                columns: new[] { "ClientId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientPersonalDataFields_CodePerClient",
                table: "CoreClientPersonalDataFields",
                columns: new[] { "ClientId", "FieldCodeNormalized" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientPublications_ClientId_PublicationNumber",
                table: "CoreClientPublications",
                columns: new[] { "ClientId", "PublicationNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientPublications_Fingerprint",
                table: "CoreClientPublications",
                column: "Fingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_CoreCountries_CodeNormalized",
                table: "CoreCountries",
                column: "CodeNormalized",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoreCountries_IsActive_NameEn",
                table: "CoreCountries",
                columns: new[] { "IsActive", "NameEn" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreCurrencies_CodeNormalized",
                table: "CoreCurrencies",
                column: "CodeNormalized",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoreCurrencies_IsActive_NameEn",
                table: "CoreCurrencies",
                columns: new[] { "IsActive", "NameEn" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CoreClientApprovals");

            migrationBuilder.DropTable(
                name: "CoreClientAudit");

            migrationBuilder.DropTable(
                name: "CoreClientCheckDefinitionVersions");

            migrationBuilder.DropTable(
                name: "CoreClientPackagePrices");

            migrationBuilder.DropTable(
                name: "CoreClientPersonalDataFieldVersions");

            migrationBuilder.DropTable(
                name: "CoreClientPublications");

            migrationBuilder.DropTable(
                name: "CoreCountries");

            migrationBuilder.DropTable(
                name: "CoreCurrencies");

            migrationBuilder.DropTable(
                name: "CoreClientPersonalDataFields");

            migrationBuilder.DropIndex(
                name: "IX_CoreClients_CountryCode",
                table: "CoreClients");

            migrationBuilder.DropIndex(
                name: "IX_CoreClients_OnboardingStatus",
                table: "CoreClients");

            migrationBuilder.DropIndex(
                name: "IX_CoreClientCheckPackages_ClientId_Status",
                table: "CoreClientCheckPackages");

            migrationBuilder.DropIndex(
                name: "IX_CoreClientCheckPackages_OneActivePerCode",
                table: "CoreClientCheckPackages");

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clientaudit.read", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.onboarding.submit", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.publish", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.reports.read", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.review", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "lookups.read", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "lookups.write", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "packages.write", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "personaldata.write", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "prices.write", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.read", "imt_agent" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "lookups.read", "imt_agent" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clientaudit.read", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.caseflow", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.onboarding.submit", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.publish", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.reports.read", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.review", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.write", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "lookups.read", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "packages.write", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "personaldata.write", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "prices.write", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "checks.read", "team_leader" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clientaudit.read", "team_leader" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.read", "team_leader" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.reports.read", "team_leader" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.review", "team_leader" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "lookups.read", "team_leader" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "workflows.read", "team_leader" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.read", "validation_agent" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "lookups.read", "validation_agent" });

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "clientaudit.read");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "clients.onboarding.submit");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "clients.publish");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "clients.reports.read");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "clients.review");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "lookups.read");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "lookups.write");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "packages.write");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "personaldata.write");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "prices.write");

            migrationBuilder.DropColumn(
                name: "ApprovedAt",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "ConfigurationVersion",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "CountryCode",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "OnboardingStatus",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "PublishedAt",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "PublishedVersion",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "RejectedAt",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "RejectionReason",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "SubmittedAt",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "DescriptionAr",
                table: "CoreClientCheckPackages");

            migrationBuilder.DropColumn(
                name: "DescriptionEn",
                table: "CoreClientCheckPackages");

            migrationBuilder.DropColumn(
                name: "IsPriceInclusiveWithTax",
                table: "CoreClientCheckPackages");

            migrationBuilder.DropColumn(
                name: "Origin",
                table: "CoreClientCheckPackages");

            migrationBuilder.DropColumn(
                name: "RetiredAt",
                table: "CoreClientCheckPackages");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "CoreClientCheckPackages");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "CoreClientCheckPackages");

            migrationBuilder.DropColumn(
                name: "DescriptionAr",
                table: "CoreClientCheckDefinitions");

            migrationBuilder.DropColumn(
                name: "DescriptionEn",
                table: "CoreClientCheckDefinitions");

            migrationBuilder.DropColumn(
                name: "Origin",
                table: "CoreClientCheckDefinitions");

            migrationBuilder.DropColumn(
                name: "RetiredAt",
                table: "CoreClientCheckDefinitions");

            migrationBuilder.DropColumn(
                name: "UpdatedAt",
                table: "CoreClientCheckDefinitions");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "CoreClientCheckDefinitions");

            migrationBuilder.AlterColumn<decimal>(
                name: "Price",
                table: "CoreClientCheckPackages",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(19,4)",
                oldPrecision: 19,
                oldScale: 4);

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientCheckPackages_ClientId_PackageCode",
                table: "CoreClientCheckPackages",
                columns: new[] { "ClientId", "PackageCode" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientCheckPackages_OneActivePerClient",
                table: "CoreClientCheckPackages",
                column: "ClientId",
                unique: true,
                filter: "[Status] = 2");
        }
    }
}
