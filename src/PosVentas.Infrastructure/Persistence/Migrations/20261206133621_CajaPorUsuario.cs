using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PosVentas.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Caja por usuario: de "un turno abierto por caja" a "una caja abierta por usuario". No mueve datos: un turno
    /// abierto queda de quien lo abrió (UsuarioAperturaId). Cajas.EstaAbierta se elimina (se deduce de los turnos).
    /// Down: falla si hay dos turnos abiertos en la misma caja (cerrarlos antes, o restaurar el backup previo).
    /// </summary>
    public partial class CajaPorUsuario : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CajaSesiones_UsuarioAperturaId",
                table: "CajaSesiones");

            migrationBuilder.DropIndex(
                name: "UX_CajaSesiones_CajaId_EnCurso",
                table: "CajaSesiones");

            migrationBuilder.DropColumn(
                name: "EstaAbierta",
                table: "Cajas");

            migrationBuilder.CreateIndex(
                name: "IX_CajaSesiones_CajaId",
                table: "CajaSesiones",
                column: "CajaId");

            migrationBuilder.CreateIndex(
                name: "UX_CajaSesiones_UsuarioAperturaId_EnCurso",
                table: "CajaSesiones",
                column: "UsuarioAperturaId",
                unique: true,
                filter: "[EnCurso] = 1");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CajaSesiones_CajaId",
                table: "CajaSesiones");

            migrationBuilder.DropIndex(
                name: "UX_CajaSesiones_UsuarioAperturaId_EnCurso",
                table: "CajaSesiones");

            migrationBuilder.AddColumn<bool>(
                name: "EstaAbierta",
                table: "Cajas",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.Sql(
                "UPDATE c SET EstaAbierta = 1 FROM Cajas c WHERE EXISTS (SELECT 1 FROM CajaSesiones s WHERE s.CajaId = c.Id AND s.EnCurso = 1);");

            migrationBuilder.CreateIndex(
                name: "IX_CajaSesiones_UsuarioAperturaId",
                table: "CajaSesiones",
                column: "UsuarioAperturaId");

            migrationBuilder.CreateIndex(
                name: "UX_CajaSesiones_CajaId_EnCurso",
                table: "CajaSesiones",
                column: "CajaId",
                unique: true,
                filter: "[EnCurso] = 1");
        }
    }
}
