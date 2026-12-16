using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Human360.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddGoogleEmailSignIn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_sign_in_codes_PhoneNumber_CreatedAt",
                table: "sign_in_codes");

            // The phone column becomes the generic identifier (phone or e-mail): rename, do not drop, so pending codes survive.
            migrationBuilder.RenameColumn(
                name: "PhoneNumber",
                table: "sign_in_codes",
                newName: "Identifier");

            migrationBuilder.AlterColumn<string>(
                name: "Identifier",
                table: "sign_in_codes",
                type: "character varying(254)",
                maxLength: 254,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16);

            migrationBuilder.AlterColumn<string>(
                name: "PhoneNumber",
                table: "users",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16);

            migrationBuilder.AddColumn<string>(
                name: "ContactPhone",
                table: "users",
                type: "character varying(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Email",
                table: "users",
                type: "character varying(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FullName",
                table: "users",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GoogleSub",
                table: "users",
                type: "character varying(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "sign_in_codes",
                type: "character varying(8)",
                maxLength: 8,
                nullable: false,
                defaultValue: "Phone");

            migrationBuilder.CreateIndex(
                name: "IX_users_Email",
                table: "users",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_users_GoogleSub",
                table: "users",
                column: "GoogleSub",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_sign_in_codes_Identifier_CreatedAt",
                table: "sign_in_codes",
                columns: new[] { "Identifier", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_users_Email",
                table: "users");

            migrationBuilder.DropIndex(
                name: "IX_users_GoogleSub",
                table: "users");

            migrationBuilder.DropIndex(
                name: "IX_sign_in_codes_Identifier_CreatedAt",
                table: "sign_in_codes");

            migrationBuilder.DropColumn(
                name: "ContactPhone",
                table: "users");

            migrationBuilder.DropColumn(
                name: "Email",
                table: "users");

            migrationBuilder.DropColumn(
                name: "FullName",
                table: "users");

            migrationBuilder.DropColumn(
                name: "GoogleSub",
                table: "users");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "sign_in_codes");

            // Rolling back: e-mail codes and users without a phone number cannot exist in the old schema.
            migrationBuilder.Sql("DELETE FROM sign_in_codes WHERE \"Kind\" = 'Email';");
            migrationBuilder.Sql("DELETE FROM users WHERE \"PhoneNumber\" IS NULL;");

            migrationBuilder.AlterColumn<string>(
                name: "PhoneNumber",
                table: "users",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(16)",
                oldMaxLength: 16,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Identifier",
                table: "sign_in_codes",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(254)",
                oldMaxLength: 254);

            migrationBuilder.RenameColumn(
                name: "Identifier",
                table: "sign_in_codes",
                newName: "PhoneNumber");

            migrationBuilder.CreateIndex(
                name: "IX_sign_in_codes_PhoneNumber_CreatedAt",
                table: "sign_in_codes",
                columns: new[] { "PhoneNumber", "CreatedAt" });
        }
    }
}
