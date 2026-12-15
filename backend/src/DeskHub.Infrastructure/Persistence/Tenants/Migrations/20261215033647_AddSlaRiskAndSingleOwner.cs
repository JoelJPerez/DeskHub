using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeskHub.Infrastructure.Persistence.Tenants.Migrations
{
    /// <inheritdoc />
    public partial class AddSlaRiskAndSingleOwner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "Sla_FirstResponseAtRiskAt",
                table: "Tickets",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "Sla_ResolutionAtRiskAt",
                table: "Tickets",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_SingleOwner",
                table: "Users",
                column: "Role",
                unique: true,
                filter: "[Role] = N'Owner'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Users_SingleOwner",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Sla_FirstResponseAtRiskAt",
                table: "Tickets");

            migrationBuilder.DropColumn(
                name: "Sla_ResolutionAtRiskAt",
                table: "Tickets");
        }
    }
}
