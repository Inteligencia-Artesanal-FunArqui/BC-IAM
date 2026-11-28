using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OsitoPolar.IAM.Service.Migrations
{
    /// <inheritdoc />
    public partial class AddTwoFactorSetupPending : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "two_factor_setup_pending",
                table: "users",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "two_factor_setup_pending",
                table: "users");
        }
    }
}
