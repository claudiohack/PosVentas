using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PosVentas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrigenRegistroUtm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UtmCampaign",
                table: "RegistrosPendientes",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UtmContent",
                table: "RegistrosPendientes",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UtmMedium",
                table: "RegistrosPendientes",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UtmSource",
                table: "RegistrosPendientes",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "UtmTerm",
                table: "RegistrosPendientes",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UtmCampaign",
                table: "RegistrosPendientes");

            migrationBuilder.DropColumn(
                name: "UtmContent",
                table: "RegistrosPendientes");

            migrationBuilder.DropColumn(
                name: "UtmMedium",
                table: "RegistrosPendientes");

            migrationBuilder.DropColumn(
                name: "UtmSource",
                table: "RegistrosPendientes");

            migrationBuilder.DropColumn(
                name: "UtmTerm",
                table: "RegistrosPendientes");
        }
    }
}
