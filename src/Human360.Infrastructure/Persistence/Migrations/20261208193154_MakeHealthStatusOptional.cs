using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Human360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MakeHealthStatusOptional : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "HealthStatus",
                table: "measurements",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The old schema requires a value: rows saved without one become "Fair" (Orta, the neutral middle) on rollback.
            migrationBuilder.Sql("UPDATE measurements SET \"HealthStatus\" = 'Fair' WHERE \"HealthStatus\" IS NULL;");

            migrationBuilder.AlterColumn<string>(
                name: "HealthStatus",
                table: "measurements",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16,
                oldNullable: true);
        }
    }
}
