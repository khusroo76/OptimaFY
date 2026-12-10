using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace OptimaFY.OptimumCore.Migrations
{
    /// <inheritdoc />
    public partial class AddOrgStructureTeamsAndCalendars : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CityName",
                table: "OrgUnits",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CountryCode",
                table: "OrgUnits",
                type: "nvarchar(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GmtOffsetMinutes",
                table: "OrgUnits",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "WorkdayEndTime",
                table: "OrgUnits",
                type: "time",
                nullable: true);

            migrationBuilder.AddColumn<TimeOnly>(
                name: "WorkdayStartTime",
                table: "OrgUnits",
                type: "time",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkingDaysCsv",
                table: "OrgUnits",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AgentTeamMemberships",
                columns: table => new
                {
                    AgentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeamOrgUnitId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeamRole = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ReportsToAgentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IsPrimary = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentTeamMemberships", x => new { x.AgentId, x.TeamOrgUnitId });
                    table.ForeignKey(
                        name: "FK_AgentTeamMemberships_Agents_AgentId",
                        column: x => x.AgentId,
                        principalTable: "Agents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AgentTeamMemberships_Agents_ReportsToAgentId",
                        column: x => x.ReportsToAgentId,
                        principalTable: "Agents",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AgentTeamMemberships_OrgUnits_TeamOrgUnitId",
                        column: x => x.TeamOrgUnitId,
                        principalTable: "OrgUnits",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Code", "Area", "Description" },
                values: new object[,]
                {
                    { "org.calendar", "org", "Set an office's country, city, working week, working day and GMT offset." },
                    { "teams.read", "teams", "Read who belongs to a team, in what hierarchy role and reporting to whom." },
                    { "teams.write", "teams", "Place staff in teams, set their hierarchy role and their reporting line." }
                });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionCode", "RoleCode" },
                values: new object[,]
                {
                    { "org.calendar", "admin" },
                    { "teams.read", "admin" },
                    { "teams.write", "admin" },
                    { "org.calendar", "team_leader" },
                    { "teams.read", "team_leader" },
                    { "teams.write", "team_leader" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrgUnits_CountryCode",
                table: "OrgUnits",
                column: "CountryCode");

            migrationBuilder.CreateIndex(
                name: "IX_OrgUnits_Level_CountryCode",
                table: "OrgUnits",
                columns: new[] { "Level", "CountryCode" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentTeamMemberships_ReportsToAgentId",
                table: "AgentTeamMemberships",
                column: "ReportsToAgentId");

            migrationBuilder.CreateIndex(
                name: "IX_AgentTeamMemberships_TeamOrgUnitId",
                table: "AgentTeamMemberships",
                column: "TeamOrgUnitId");

            migrationBuilder.AddForeignKey(
                name: "FK_OrgUnits_CoreCountries_CountryCode",
                table: "OrgUnits",
                column: "CountryCode",
                principalTable: "CoreCountries",
                principalColumn: "Code",
                onDelete: ReferentialAction.Restrict);

            // The hierarchy went from five levels to four: Organization=1, Department=2, Unit=3, Team=4.
            // Ordinals 1-4 therefore keep their value, but a tree that already used levels 1-5 is not
            // re-levelled by a silent UPDATE: this guard aborts the migration so the operator re-shapes the
            // tree deliberately (move the branches, then deactivate the leftovers). A database holding only
            // the bootstrap root - the case for every environment that has not built an org chart yet -
            // passes untouched, and OrgStructureSeeder lays the standard tree down on the next start.
            migrationBuilder.Sql(
                """
                IF EXISTS (SELECT 1 FROM [OrgUnits] WHERE [Level] NOT IN (1, 2, 3, 4))
                BEGIN
                    THROW 51000, 'OrgUnits contains a five-level hierarchy. Re-shape it to Organization(1) -> Department(2) -> Unit(3) -> Team(4) before applying this migration.', 1;
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OrgUnits_CoreCountries_CountryCode",
                table: "OrgUnits");

            migrationBuilder.DropTable(
                name: "AgentTeamMemberships");

            migrationBuilder.DropIndex(
                name: "IX_OrgUnits_CountryCode",
                table: "OrgUnits");

            migrationBuilder.DropIndex(
                name: "IX_OrgUnits_Level_CountryCode",
                table: "OrgUnits");

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "org.calendar", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "teams.read", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "teams.write", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "org.calendar", "team_leader" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "teams.read", "team_leader" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "teams.write", "team_leader" });

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "org.calendar");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "teams.read");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "teams.write");

            migrationBuilder.DropColumn(
                name: "CityName",
                table: "OrgUnits");

            migrationBuilder.DropColumn(
                name: "CountryCode",
                table: "OrgUnits");

            migrationBuilder.DropColumn(
                name: "GmtOffsetMinutes",
                table: "OrgUnits");

            migrationBuilder.DropColumn(
                name: "WorkdayEndTime",
                table: "OrgUnits");

            migrationBuilder.DropColumn(
                name: "WorkdayStartTime",
                table: "OrgUnits");

            migrationBuilder.DropColumn(
                name: "WorkingDaysCsv",
                table: "OrgUnits");
        }
    }
}
