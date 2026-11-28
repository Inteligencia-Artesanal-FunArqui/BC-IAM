using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OsitoPolar.IAM.Service.Migrations
{
    /// <inheritdoc />
    public partial class AddRegistrationSessionId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "registration_session_id",
                table: "users",
                type: "varchar(255)",
                maxLength: 255,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_users_registration_session",
                table: "users",
                column: "registration_session_id",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_users_registration_session",
                table: "users");

            migrationBuilder.DropColumn(
                name: "registration_session_id",
                table: "users");
        }
    }
}
