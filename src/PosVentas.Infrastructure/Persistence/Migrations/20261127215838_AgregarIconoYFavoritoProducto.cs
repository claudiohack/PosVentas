using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PosVentas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarIconoYFavoritoProducto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "EsFavorito",
                table: "Productos",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Icono",
                table: "Productos",
                type: "nvarchar(16)",
                maxLength: 16,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Productos_TenantId_EsFavorito",
                table: "Productos",
                columns: new[] { "TenantId", "EsFavorito" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Productos_TenantId_EsFavorito",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "EsFavorito",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "Icono",
                table: "Productos");
        }
    }
}
