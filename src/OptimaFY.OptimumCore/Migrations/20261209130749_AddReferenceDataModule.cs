using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OptimaFY.OptimumCore.Migrations
{
    /// <inheritdoc />
    public partial class AddReferenceDataModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CoreCurrencyRates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CurrencyCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    BaseCurrencyCode = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(19,8)", precision: 19, scale: 8, nullable: false),
                    EffectiveFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreCurrencyRates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CoreReferenceDataItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SetCode = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Code = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CodeNormalized = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    LabelEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    LabelAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    DisplayOrder = table.Column<int>(type: "int", nullable: false),
                    AttributesJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    IsSeeded = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreReferenceDataItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CoreReferenceDataUsages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SetCode = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ItemCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    UsedByType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    UsedById = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UsedByLabel = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    SnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreReferenceDataUsages", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CoreCurrencyRates_CurrencyCode_BaseCurrencyCode_EffectiveFrom",
                table: "CoreCurrencyRates",
                columns: new[] { "CurrencyCode", "BaseCurrencyCode", "EffectiveFrom" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoreReferenceDataItems_SetCode_CodeNormalized",
                table: "CoreReferenceDataItems",
                columns: new[] { "SetCode", "CodeNormalized" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoreReferenceDataItems_SetCode_IsActive_DisplayOrder",
                table: "CoreReferenceDataItems",
                columns: new[] { "SetCode", "IsActive", "DisplayOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreReferenceDataUsages_SetCode_ItemCode",
                table: "CoreReferenceDataUsages",
                columns: new[] { "SetCode", "ItemCode" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreReferenceDataUsages_SetCode_ItemCode_UsedByType_UsedById",
                table: "CoreReferenceDataUsages",
                columns: new[] { "SetCode", "ItemCode", "UsedByType", "UsedById" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CoreCurrencyRates");

            migrationBuilder.DropTable(
                name: "CoreReferenceDataItems");

            migrationBuilder.DropTable(
                name: "CoreReferenceDataUsages");
        }
    }
}
