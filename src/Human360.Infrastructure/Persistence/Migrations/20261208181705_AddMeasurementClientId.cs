using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Human360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMeasurementClientId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ClientId",
                table: "measurements",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_measurements_ElderId_ClientId",
                table: "measurements",
                columns: new[] { "ElderId", "ClientId" },
                unique: true,
                filter: "\"ClientId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_measurements_ElderId_ClientId",
                table: "measurements");

            migrationBuilder.DropColumn(
                name: "ClientId",
                table: "measurements");
        }
    }
}
