using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PosVentas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RebajasEnVenta : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "PrecioSinRebaja",
                table: "VentaDetalles",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            // Permiso nuevo "ventas.rebajar": lo recibe el rol de sistema Supervisor (el Administrador tiene todo).
            // Literal a propósito: una migración publicada no cambia si el código cambia.
            migrationBuilder.Sql("""
                INSERT INTO [RolesPermisos] ([RolId], [Codigo])
                SELECT r.[Id], 'ventas.rebajar'
                FROM [Roles] r
                WHERE r.[CodigoSistema] = 'SUPERVISOR'
                  AND NOT EXISTS (SELECT 1 FROM [RolesPermisos] rp WHERE rp.[RolId] = r.[Id] AND rp.[Codigo] = 'ventas.rebajar');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM [RolesPermisos] WHERE [Codigo] = 'ventas.rebajar';");

            migrationBuilder.DropColumn(
                name: "PrecioSinRebaja",
                table: "VentaDetalles");
        }
    }
}
