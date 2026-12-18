using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PosVentas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PermisoVerCostos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Permiso nuevo "productos.ver-costos": lo recibe el rol de sistema Supervisor (el Administrador tiene todo).
            // Literal a propósito: una migración publicada no cambia si el código cambia.
            migrationBuilder.Sql("""
                INSERT INTO [RolesPermisos] ([RolId], [Codigo])
                SELECT r.[Id], 'productos.ver-costos'
                FROM [Roles] r
                WHERE r.[CodigoSistema] = 'SUPERVISOR'
                  AND NOT EXISTS (SELECT 1 FROM [RolesPermisos] rp WHERE rp.[RolId] = r.[Id] AND rp.[Codigo] = 'productos.ver-costos');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM [RolesPermisos] WHERE [Codigo] = 'productos.ver-costos';");
        }
    }
}
