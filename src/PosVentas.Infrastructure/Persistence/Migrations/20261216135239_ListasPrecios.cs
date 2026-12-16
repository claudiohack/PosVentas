using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PosVentas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ListasPrecios : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ListaPreciosId",
                table: "Ventas",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NombreListaPrecios",
                table: "Ventas",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ListaPreciosId",
                table: "Clientes",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ListasPrecios",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Nombre = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    PorcentajeGanancia = table.Column<decimal>(type: "decimal(7,2)", precision: 7, scale: 2, nullable: false),
                    EstaActivo = table.Column<bool>(type: "bit", nullable: false),
                    FechaCreacionUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FechaModificacionUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListasPrecios", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ListasPrecios_Comercios_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Comercios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Ventas_ListaPreciosId",
                table: "Ventas",
                column: "ListaPreciosId");

            migrationBuilder.CreateIndex(
                name: "IX_Clientes_ListaPreciosId",
                table: "Clientes",
                column: "ListaPreciosId");

            migrationBuilder.CreateIndex(
                name: "IX_ListasPrecios_TenantId_Nombre",
                table: "ListasPrecios",
                columns: new[] { "TenantId", "Nombre" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Clientes_ListasPrecios_ListaPreciosId",
                table: "Clientes",
                column: "ListaPreciosId",
                principalTable: "ListasPrecios",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Ventas_ListasPrecios_ListaPreciosId",
                table: "Ventas",
                column: "ListaPreciosId",
                principalTable: "ListasPrecios",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // Permiso nuevo "ventas.elegir-lista": lo recibe el rol de sistema Supervisor (el Administrador tiene todo).
            // Literal a propósito: una migración publicada no cambia si el código cambia.
            migrationBuilder.Sql("""
                INSERT INTO [RolesPermisos] ([RolId], [Codigo])
                SELECT r.[Id], 'ventas.elegir-lista'
                FROM [Roles] r
                WHERE r.[CodigoSistema] = 'SUPERVISOR'
                  AND NOT EXISTS (SELECT 1 FROM [RolesPermisos] rp WHERE rp.[RolId] = r.[Id] AND rp.[Codigo] = 'ventas.elegir-lista');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM [RolesPermisos] WHERE [Codigo] = 'ventas.elegir-lista';");

            migrationBuilder.DropForeignKey(
                name: "FK_Clientes_ListasPrecios_ListaPreciosId",
                table: "Clientes");

            migrationBuilder.DropForeignKey(
                name: "FK_Ventas_ListasPrecios_ListaPreciosId",
                table: "Ventas");

            migrationBuilder.DropTable(
                name: "ListasPrecios");

            migrationBuilder.DropIndex(
                name: "IX_Ventas_ListaPreciosId",
                table: "Ventas");

            migrationBuilder.DropIndex(
                name: "IX_Clientes_ListaPreciosId",
                table: "Clientes");

            migrationBuilder.DropColumn(
                name: "ListaPreciosId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "NombreListaPrecios",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "ListaPreciosId",
                table: "Clientes");
        }
    }
}
