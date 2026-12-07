using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace OptimaFY.OptimumCore.Migrations
{
    /// <inheritdoc />
    public partial class AddClientConfiguration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CoreCheckDefinitions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CheckCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CheckCodeNormalized = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CheckNameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CheckNameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DescriptionEn = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    DescriptionAr = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CurrentVersion = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreCheckDefinitions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CoreClients",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientCode = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ClientCodeNormalized = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    ClientNameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ClientNameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ClientAddressEn = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    ClientAddressAr = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    KamAgentId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    DeactivatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ActivatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClients", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoreClients_Agents_KamAgentId",
                        column: x => x.KamAgentId,
                        principalTable: "Agents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CoreWorkflowDefinitions",
                columns: table => new
                {
                    DefinitionId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    WorkflowName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CurrentVersion = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreWorkflowDefinitions", x => x.DefinitionId);
                });

            migrationBuilder.CreateTable(
                name: "CoreCheckDefinitionVersions",
                columns: table => new
                {
                    CheckDefinitionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    DefinitionJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    FieldCount = table.Column<int>(type: "int", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PublishedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreCheckDefinitionVersions", x => new { x.CheckDefinitionId, x.Version });
                    table.ForeignKey(
                        name: "FK_CoreCheckDefinitionVersions_CoreCheckDefinitions_CheckDefinitionId",
                        column: x => x.CheckDefinitionId,
                        principalTable: "CoreCheckDefinitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CoreClientCaseflows",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceDefinitionId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    SourceVersion = table.Column<int>(type: "int", nullable: false),
                    WorkflowJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    EffectiveFrom = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RetiredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClientCaseflows", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoreClientCaseflows_CoreClients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "CoreClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CoreClientCheckDefinitions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceCheckDefinitionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceVersion = table.Column<int>(type: "int", nullable: false),
                    CheckCode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    CheckNameEn = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CheckNameAr = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    DefinitionJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClientCheckDefinitions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoreClientCheckDefinitions_CoreClients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "CoreClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CoreClientConfigurationHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ConfigurationType = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ConfigurationReferenceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ReferenceCode = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    FromVersion = table.Column<int>(type: "int", nullable: false),
                    ToVersion = table.Column<int>(type: "int", nullable: false),
                    ChangeType = table.Column<int>(type: "int", nullable: false),
                    SnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ChangedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ChangedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreClientConfigurationHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoreClientConfigurationHistory_CoreClients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "CoreClients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CoreWorkflowDefinitionVersions",
                columns: table => new
                {
                    DefinitionId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false),
                    WorkflowJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ActivityCount = table.Column<int>(type: "int", nullable: false),
                    PublishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PublishedBy = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoreWorkflowDefinitionVersions", x => new { x.DefinitionId, x.Version });
                    table.ForeignKey(
                        name: "FK_CoreWorkflowDefinitionVersions_CoreWorkflowDefinitions_DefinitionId",
                        column: x => x.DefinitionId,
                        principalTable: "CoreWorkflowDefinitions",
                        principalColumn: "DefinitionId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "Permissions",
                columns: new[] { "Code", "Area", "Description" },
                values: new object[,]
                {
                    { "checks.read", "checks", "Read the global check definition catalogue and client check copies." },
                    { "checks.write", "checks", "Author and publish global check definition versions, and validate check data." },
                    { "clients.caseflow", "clients", "Bind a client to a published workflow and migrate it to another version." },
                    { "clients.deactivate", "clients", "Deactivate a client." },
                    { "clients.kam", "clients", "Change a client's key account manager and read the KAM lookup." },
                    { "clients.read", "clients", "Read the client master, its workflow binding and its check definitions." },
                    { "clients.write", "clients", "Register and update clients." },
                    { "workflows.read", "workflows", "Read the global workflow design catalogue." },
                    { "workflows.write", "workflows", "Author and publish global workflow definition versions." }
                });

            migrationBuilder.InsertData(
                table: "Roles",
                columns: new[] { "Code", "Description", "IsSystem", "Name" },
                values: new object[] { "key_account_manager", "Read-only client owner: sees the cases of the clients it is assigned to and nothing else.", true, "Key Account Manager" });

            migrationBuilder.InsertData(
                table: "RolePermissions",
                columns: new[] { "PermissionCode", "RoleCode" },
                values: new object[,]
                {
                    { "checks.read", "admin" },
                    { "checks.write", "admin" },
                    { "clients.caseflow", "admin" },
                    { "clients.deactivate", "admin" },
                    { "clients.kam", "admin" },
                    { "clients.read", "admin" },
                    { "clients.write", "admin" },
                    { "workflows.read", "admin" },
                    { "workflows.write", "admin" },
                    { "checks.read", "key_account_manager" },
                    { "clients.read", "key_account_manager" },
                    { "workflows.read", "key_account_manager" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_CoreCheckDefinitions_CheckCodeNormalized",
                table: "CoreCheckDefinitions",
                column: "CheckCodeNormalized",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoreCheckDefinitions_Status",
                table: "CoreCheckDefinitions",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_CoreCheckDefinitionVersions_Fingerprint",
                table: "CoreCheckDefinitionVersions",
                column: "Fingerprint");

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientCaseflows_ClientId_Status",
                table: "CoreClientCaseflows",
                columns: new[] { "ClientId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientCaseflows_OneActivePerClient",
                table: "CoreClientCaseflows",
                column: "ClientId",
                unique: true,
                filter: "[Status] = 2");

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientCheckDefinitions_OneActivePerCode",
                table: "CoreClientCheckDefinitions",
                columns: new[] { "ClientId", "CheckCode" },
                unique: true,
                filter: "[Status] = 2");

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientConfigurationHistory_ClientId_ChangedAt",
                table: "CoreClientConfigurationHistory",
                columns: new[] { "ClientId", "ChangedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreClientConfigurationHistory_ConfigurationType_ReferenceCode",
                table: "CoreClientConfigurationHistory",
                columns: new[] { "ConfigurationType", "ReferenceCode" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreClients_ClientCodeNormalized",
                table: "CoreClients",
                column: "ClientCodeNormalized",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CoreClients_KamAgentId_Status",
                table: "CoreClients",
                columns: new[] { "KamAgentId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CoreClients_Status",
                table: "CoreClients",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_CoreWorkflowDefinitions_Status",
                table: "CoreWorkflowDefinitions",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_CoreWorkflowDefinitionVersions_Fingerprint",
                table: "CoreWorkflowDefinitionVersions",
                column: "Fingerprint");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CoreCheckDefinitionVersions");

            migrationBuilder.DropTable(
                name: "CoreClientCaseflows");

            migrationBuilder.DropTable(
                name: "CoreClientCheckDefinitions");

            migrationBuilder.DropTable(
                name: "CoreClientConfigurationHistory");

            migrationBuilder.DropTable(
                name: "CoreWorkflowDefinitionVersions");

            migrationBuilder.DropTable(
                name: "CoreCheckDefinitions");

            migrationBuilder.DropTable(
                name: "CoreClients");

            migrationBuilder.DropTable(
                name: "CoreWorkflowDefinitions");

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "checks.read", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "checks.write", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.caseflow", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.deactivate", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.kam", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.read", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.write", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "workflows.read", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "workflows.write", "admin" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "checks.read", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "clients.read", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "RolePermissions",
                keyColumns: new[] { "PermissionCode", "RoleCode" },
                keyValues: new object[] { "workflows.read", "key_account_manager" });

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "checks.read");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "checks.write");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "clients.caseflow");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "clients.deactivate");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "clients.kam");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "clients.read");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "clients.write");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "workflows.read");

            migrationBuilder.DeleteData(
                table: "Permissions",
                keyColumn: "Code",
                keyValue: "workflows.write");

            migrationBuilder.DeleteData(
                table: "Roles",
                keyColumn: "Code",
                keyValue: "key_account_manager");
        }
    }
}
