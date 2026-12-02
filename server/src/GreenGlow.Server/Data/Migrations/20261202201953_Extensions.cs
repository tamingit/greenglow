using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GreenGlow.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class Extensions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDefault",
                table: "IbmLogins",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ExtensionEnablements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Extension = table.Column<string>(type: "TEXT", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Fingerprint = table.Column<string>(type: "TEXT", nullable: false),
                    EnabledBy = table.Column<string>(type: "TEXT", nullable: false),
                    EnabledAt = table.Column<long>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExtensionEnablements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExtensionEnablements_Connections_ConnectionId",
                        column: x => x.ConnectionId,
                        principalTable: "Connections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ExtensionGrants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    EnablementId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PrincipalType = table.Column<string>(type: "TEXT", nullable: false),
                    PrincipalId = table.Column<string>(type: "TEXT", nullable: false),
                    DisplayName = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExtensionGrants", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExtensionGrants_ExtensionEnablements_EnablementId",
                        column: x => x.EnablementId,
                        principalTable: "ExtensionEnablements",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExtensionEnablements_ConnectionId",
                table: "ExtensionEnablements",
                column: "ConnectionId");

            migrationBuilder.CreateIndex(
                name: "IX_ExtensionEnablements_Extension_ConnectionId",
                table: "ExtensionEnablements",
                columns: new[] { "Extension", "ConnectionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExtensionGrants_EnablementId_PrincipalType_PrincipalId",
                table: "ExtensionGrants",
                columns: new[] { "EnablementId", "PrincipalType", "PrincipalId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExtensionGrants");

            migrationBuilder.DropTable(
                name: "ExtensionEnablements");

            migrationBuilder.DropColumn(
                name: "IsDefault",
                table: "IbmLogins");
        }
    }
}
