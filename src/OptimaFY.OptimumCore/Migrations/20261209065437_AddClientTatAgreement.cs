using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace OptimaFY.OptimumCore.Migrations
{
    /// <inheritdoc />
    public partial class AddClientTatAgreement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CoreClientTatAgreements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AgreementJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ConfigurationVersion = table.Column<int>(type: "int", nullable: false),
                    UpdatedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClientTatAgreements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoreClientTatAgreements_CoreClients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "CoreClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Code", "Area", "Description" },
                values: new object[] { "clients.tat", "clients", "Maintain a client's TAT agreement: targets, units, working week, bands, pause stages and the follow-up plan." });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionCode", "RoleCode" },
                values: new object[,]
                {
                    { "clients.tat", "admin" },
                    { "clients.tat", "key_account_manager" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientTatAgreements_ClientId",
                table: "CoreClientTatAgreements",
                column: "ClientId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CoreClientTatAgreements");

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.tat", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.tat", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "clients.tat");
        }
    }
}
