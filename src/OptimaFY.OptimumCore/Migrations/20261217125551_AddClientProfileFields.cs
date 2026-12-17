using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OptimaFY.OptimumCore.Migrations
{
    /// <inheritdoc />
    public partial class AddClientProfileFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AboutUsUrl",
                table: "CoreClients",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AliasName",
                table: "CoreClients",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AuthenticationMethod",
                table: "CoreClients",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BaseUrl",
                table: "CoreClients",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescriptionAr",
                table: "CoreClients",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescriptionEn",
                table: "CoreClients",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "EnableFeedback",
                table: "CoreClients",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "EnableReferenceBasedRegistration",
                table: "CoreClients",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "HomePageUrl",
                table: "CoreClients",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentGateway",
                table: "CoreClients",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PricingUrl",
                table: "CoreClients",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrivacyPolicyUrl",
                table: "CoreClients",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServiceProvider",
                table: "CoreClients",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ServiceType",
                table: "CoreClients",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SmsGateway",
                table: "CoreClients",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SupportUrl",
                table: "CoreClients",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TermsOfUseUrl",
                table: "CoreClients",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UrlName",
                table: "CoreClients",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "YouTubeUrl",
                table: "CoreClients",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AboutUsUrl",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "AliasName",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "AuthenticationMethod",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "BaseUrl",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "DescriptionAr",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "DescriptionEn",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "EnableFeedback",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "EnableReferenceBasedRegistration",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "HomePageUrl",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "PaymentGateway",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "PricingUrl",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "PrivacyPolicyUrl",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "ServiceProvider",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "ServiceType",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "SmsGateway",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "SupportUrl",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "TermsOfUseUrl",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "UrlName",
                table: "CoreClients");

            migrationBuilder.DropColumn(
                name: "YouTubeUrl",
                table: "CoreClients");
        }
    }
}
