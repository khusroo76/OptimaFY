using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OptimaFY.OptimumCore.Migrations
{
    /// <inheritdoc />
    public partial class AddCorporateClientBinding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BusinessActivity",
                table: "Corporates",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "City",
                table: "Corporates",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ClientId",
                table: "Corporates",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CountryOfOperation",
                table: "Corporates",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CountryOfRegistration",
                table: "Corporates",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TradeName",
                table: "Corporates",
                type: "nvarchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Website",
                table: "Corporates",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AutoApproveBusinessPartners",
                table: "CoreClients",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "EnableBusinessPartners",
                table: "CoreClients",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Corporates_ClientId",
                table: "Corporates",
                column: "ClientId");

            migrationBuilder.AddForeignKey(
                name: "FK_Corporates_CoreClients_ClientId",
                table: "Corporates",
                column: "ClientId",
                principalTable: "CoreClients",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Corporates_CoreClients_ClientId",
                table: "Corporates");

            migrationBuilder.DropIndex(
                name: "IX_Corporates_ClientId",
                table: "Corporates");

            migrationBuilder.DropColumn(
                name: "BusinessActivity",
                table: "Corporates");

            migrationBuilder.DropColumn(
                name: "City",
                table: "Corporates");

            migrationBuilder.DropColumn(
                name: "ClientId",
                table: "Corporates");

            migrationBuilder.DropColumn(
                name: "CountryOfOperation",
                table: "Corporates");

            migrationBuilder.DropColumn(
                name: "CountryOfRegistration",
                table: "Corporates");

            migrationBuilder.DropColumn(
                name: "TradeName",
                table: "Corporates");

            migrationBuilder.DropColumn(
                name: "Website",
                table: "Corporates");

            migrationBuilder.DropColumn(
                name: "AutoApproveBusinessPartners",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "EnableBusinessPartners",
                table: "CoreClients");
        }
    }
}
