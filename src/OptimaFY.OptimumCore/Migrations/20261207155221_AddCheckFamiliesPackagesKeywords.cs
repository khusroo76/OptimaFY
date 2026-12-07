using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OptimaFY.OptimumCore.Migrations
{
    /// <inheritdoc />
    public partial class AddCheckFamiliesPackagesKeywords : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Family",
                table: "CoreClientCheckDefinitions",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Family",
                table: "CoreCheckDefinitionVersions",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Family",
                table: "CoreCheckDefinitions",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CoreCheckPackages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PackageCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    PackageCodeNormalized = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    PackageNameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PackageNameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DescriptionEn = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    DescriptionAr = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CurrentPrice = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    CurrentCurrency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    CurrentCheckCount = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CurrentVersion = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreCheckPackages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CoreClientCheckKeywords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CheckCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Keyword = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    KeywordNormalized = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Language = table.Column<string>(type: "nvarchar(5)", maxLength: 5, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClientCheckKeywords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoreClientCheckKeywords_CoreClients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "CoreClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CoreClientCheckPackages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourcePackageDefinitionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceVersion = table.Column<int>(type: "int", nullable: false),
                    PackageCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    PackageNameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PackageNameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DefinitionJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClientCheckPackages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoreClientCheckPackages_CoreClients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "CoreClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CoreCheckPackageVersions",
                columns: table => new
                {
                    PackageDefinitionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    DefinitionJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CheckCount = table.Column<int>(type: "int", nullable: false),
                    Price = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PublishedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreCheckPackageVersions", x => new { x.PackageDefinitionId, x.Version });
                    table.ForeignKey(
                        name: "FK_CoreCheckPackageVersions_CoreCheckPackages_PackageDefinitionId",
                        column: x => x.PackageDefinitionId,
                        principalTable: "CoreCheckPackages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CoreCheckPackages_PackageCodeNormalized",
                table: "CoreCheckPackages",
                column: "PackageCodeNormalized",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoreCheckPackages_Status",
                table: "CoreCheckPackages",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_CoreCheckPackageVersions_Fingerprint",
                table: "CoreCheckPackageVersions",
                column: "Fingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientCheckKeywords_ClientId_CheckCode",
                table: "CoreClientCheckKeywords",
                columns: new[] { "ClientId", "CheckCode" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientCheckKeywords_ClientId_KeywordNormalized",
                table: "CoreClientCheckKeywords",
                columns: new[] { "ClientId", "KeywordNormalized" },
                unique: true);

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

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CoreCheckPackageVersions");

            migrationBuilder.DropTable(
                name: "CoreClientCheckKeywords");

            migrationBuilder.DropTable(
                name: "CoreClientCheckPackages");

            migrationBuilder.DropTable(
                name: "CoreCheckPackages");

            migrationBuilder.DropColumn(
                name: "Family",
                table: "CoreClientCheckDefinitions");

            migrationBuilder.DropColumn(
                name: "Family",
                table: "CoreCheckDefinitionVersions");

            migrationBuilder.DropColumn(
                name: "Family",
                table: "CoreCheckDefinitions");
        }
    }
}
