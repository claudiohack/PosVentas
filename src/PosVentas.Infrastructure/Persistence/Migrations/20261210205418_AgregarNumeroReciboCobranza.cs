using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PosVentas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarNumeroReciboCobranza : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Numero",
                table: "RecibosCobranza",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // Los recibos que ya existen se numeran por comercio en orden de fecha (1, 2, 3…), antes del índice único
            migrationBuilder.Sql("""
                WITH numerados AS (
                    SELECT Numero, ROW_NUMBER() OVER (PARTITION BY TenantId ORDER BY FechaUtc, Id) AS Correlativo
                    FROM RecibosCobranza)
                UPDATE numerados SET Numero = Correlativo;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_RecibosCobranza_TenantId_Numero",
                table: "RecibosCobranza",
                columns: new[] { "TenantId", "Numero" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_RecibosCobranza_TenantId_Numero",
                table: "RecibosCobranza");

            migrationBuilder.DropColumn(
                name: "Numero",
                table: "RecibosCobranza");
        }
    }
}
