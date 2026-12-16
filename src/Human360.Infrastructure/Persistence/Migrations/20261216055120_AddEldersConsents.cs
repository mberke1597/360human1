using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Human360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddEldersConsents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateOnly>(
                name: "BirthDate",
                table: "elders",
                type: "date",
                nullable: true,
                oldClrType: typeof(DateOnly),
                oldType: "date");

            migrationBuilder.AddColumn<int>(
                name: "BirthYear",
                table: "elders",
                type: "integer",
                nullable: true);

            // Existing elders keep their birth date; the year is derived from it.
            migrationBuilder.Sql("UPDATE elders SET \"BirthYear\" = EXTRACT(YEAR FROM \"BirthDate\")::int WHERE \"BirthDate\" IS NOT NULL;");
            // Elder #1 was seeded with an explicit id: move the identity sequence past existing rows so POST /api/elders works.
            migrationBuilder.Sql("SELECT setval(pg_get_serial_sequence('elders', 'Id'), GREATEST((SELECT COALESCE(MAX(\"Id\"), 1) FROM elders), 1));");

            migrationBuilder.CreateTable(
                name: "consents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ElderId = table.Column<int>(type: "integer", nullable: false),
                    Subject = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    RepresentativeName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    RepresentativeRelation = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    AttestationConfirmed = table.Column<bool>(type: "boolean", nullable: false),
                    NoticeVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NoticeHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PurposesCsv = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    GivenByUserId = table.Column<int>(type: "integer", nullable: false),
                    GivenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    WithdrawnAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    WithdrawnByUserId = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_consents_elders_ElderId",
                        column: x => x.ElderId,
                        principalTable: "elders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_consents_ElderId_Status",
                table: "consents",
                columns: new[] { "ElderId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "consents");

            migrationBuilder.DropColumn(
                name: "BirthYear",
                table: "elders");

            migrationBuilder.AlterColumn<DateOnly>(
                name: "BirthDate",
                table: "elders",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1),
                oldClrType: typeof(DateOnly),
                oldType: "date",
                oldNullable: true);
        }
    }
}
