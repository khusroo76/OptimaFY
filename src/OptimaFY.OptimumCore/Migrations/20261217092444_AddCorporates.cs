using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace OptimaFY.OptimumCore.Migrations
{
    /// <inheritdoc />
    public partial class AddCorporates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "CorporateId",
                table: "Pros",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsPrimaryOwner",
                table: "Pros",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "CorporateDemoRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FullName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    PhoneNumber = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    CorporateName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    Message = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    HandledBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CorporateDemoRequests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Corporates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CorporateCode = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CorporateName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    CorporateRegistrationId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CorporateType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Sponsor = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: true),
                    LogoUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ContactName = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(320)", maxLength: 320, nullable: false),
                    PhoneNumber = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    ContactType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Address = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PaymentMethod = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    ReviewStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Remarks = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReviewedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Corporates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CorporateWalletEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CorporateId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EntryType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    SignedAmount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CorporateWalletEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CorporateWalletEntries_Corporates_CorporateId",
                        column: x => x.CorporateId,
                        principalTable: "Corporates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Code", "Area", "Description" },
                values: new object[,]
                {
                    { "corporates.read", "corporates", "Read corporates, their member users, their wallets and the demo-request list." },
                    { "corporates.review", "corporates", "Decide a corporate's review: status, payment method and remarks." },
                    { "corporates.wallet", "corporates", "Record a manual wallet top-up for a corporate." },
                    { "corporates.write", "corporates", "Register, edit and deactivate a corporate and manage its member users." }
                });

            migrationBuilder.InsertData(
                table: "Roles",
                columns: new[] { "Code", "Description", "IsSystem", "Name" },
                values: new object[] { "finance", "Reviews a corporate's payment method and records wallet top-ups.", true, "Finance" });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionCode", "RoleCode" },
                values: new object[,]
                {
                    { "corporates.read", "admin" },
                    { "corporates.review", "admin" },
                    { "corporates.wallet", "admin" },
                    { "corporates.write", "admin" },
                    { "clients.read", "finance" },
                    { "corporates.read", "finance" },
                    { "corporates.review", "finance" },
                    { "corporates.wallet", "finance" },
                    { "lookups.read", "finance" },
                    { "corporates.read", "key_account_manager" },
                    { "corporates.review", "key_account_manager" },
                    { "corporates.write", "key_account_manager" },
                    { "corporates.read", "team_leader" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Pros_CorporateId",
                table: "Pros",
                column: "CorporateId");

            migrationBuilder.CreateIndex(
                name: "IX_CorporateDemoRequests_CreatedAt",
                table: "CorporateDemoRequests",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_CorporateDemoRequests_Status",
                table: "CorporateDemoRequests",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_Corporates_CorporateCode",
                table: "Corporates",
                column: "CorporateCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Corporates_Email",
                table: "Corporates",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Corporates_PaymentMethod",
                table: "Corporates",
                column: "PaymentMethod");

            migrationBuilder.CreateIndex(
                name: "IX_Corporates_ReviewStatus",
                table: "Corporates",
                column: "ReviewStatus");

            migrationBuilder.CreateIndex(
                name: "IX_CorporateWalletEntries_CorporateId_OccurredAt",
                table: "CorporateWalletEntries",
                columns: new[] { "CorporateId", "OccurredAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_Pros_Corporates_CorporateId",
                table: "Pros",
                column: "CorporateId",
                principalTable: "Corporates",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Pros_Corporates_CorporateId",
                table: "Pros");

            migrationBuilder.DropTable(
                name: "CorporateDemoRequests");

            migrationBuilder.DropTable(
                name: "CorporateWalletEntries");

            migrationBuilder.DropTable(
                name: "Corporates");

            migrationBuilder.DropIndex(
                name: "IX_Pros_CorporateId",
                table: "Pros");

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "corporates.read", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "corporates.review", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "corporates.wallet", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "corporates.write", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.read", "finance" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "corporates.read", "finance" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "corporates.review", "finance" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "corporates.wallet", "finance" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "lookups.read", "finance" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "corporates.read", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "corporates.review", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "corporates.write", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "corporates.read", "team_leader" });

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "corporates.read");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "corporates.review");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "corporates.wallet");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "corporates.write");

            migrationBuilder.DeleteData(
                table: "Roles",
                keyColumn: "Code",
                keyValue: "finance");

            migrationBuilder.DropColumn(
                name: "CorporateId",
                table: "Pros");

            migrationBuilder.DropColumn(
                name: "IsPrimaryOwner",
                table: "Pros");
        }
    }
}
