using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PosVentas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgregarProveedorEnProducto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Proveedores_TenantId_Cuit",
                table: "Proveedores");

            migrationBuilder.AlterColumn<string>(
                name: "Cuit",
                table: "Proveedores",
                type: "nchar(11)",
                fixedLength: true,
                maxLength: 11,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nchar(11)",
                oldFixedLength: true,
                oldMaxLength: 11);

            migrationBuilder.AddColumn<bool>(
                name: "EsGenerico",
                table: "Proveedores",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "ProveedorId",
                table: "Productos",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            // Cada comercio existente recibe su proveedor general, y todos sus artículos quedan con él
            migrationBuilder.Sql("""
                INSERT INTO Proveedores (Id, TenantId, RazonSocial, Cuit, Telefono, Email, Direccion, EstaActivo, EsGenerico, FechaCreacionUtc, FechaModificacionUtc)
                SELECT NEWID(), c.Id, N'Proveedor general', NULL, NULL, NULL, NULL, 1, 1, SYSUTCDATETIME(), NULL
                FROM Comercios c
                WHERE NOT EXISTS (SELECT 1 FROM Proveedores p WHERE p.TenantId = c.Id AND p.EsGenerico = 1);

                UPDATE pr SET pr.ProveedorId = g.Id
                FROM Productos pr
                JOIN Proveedores g ON g.TenantId = pr.TenantId AND g.EsGenerico = 1;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Proveedores_TenantId_Cuit",
                table: "Proveedores",
                columns: new[] { "TenantId", "Cuit" },
                unique: true,
                filter: "[Cuit] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_Proveedores_Generico",
                table: "Proveedores",
                column: "TenantId",
                unique: true,
                filter: "[EsGenerico] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Productos_ProveedorId",
                table: "Productos",
                column: "ProveedorId");

            migrationBuilder.AddForeignKey(
                name: "FK_Productos_Proveedores_ProveedorId",
                table: "Productos",
                column: "ProveedorId",
                principalTable: "Proveedores",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Productos_Proveedores_ProveedorId",
                table: "Productos");

            // El CUIT vuelve a ser obligatorio: los proveedores generales (sin CUIT) se van
            migrationBuilder.Sql("DELETE FROM Proveedores WHERE EsGenerico = 1;");

            migrationBuilder.DropIndex(
                name: "IX_Proveedores_TenantId_Cuit",
                table: "Proveedores");

            migrationBuilder.DropIndex(
                name: "UX_Proveedores_Generico",
                table: "Proveedores");

            migrationBuilder.DropIndex(
                name: "IX_Productos_ProveedorId",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "EsGenerico",
                table: "Proveedores");

            migrationBuilder.DropColumn(
                name: "ProveedorId",
                table: "Productos");

            migrationBuilder.AlterColumn<string>(
                name: "Cuit",
                table: "Proveedores",
                type: "nchar(11)",
                fixedLength: true,
                maxLength: 11,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nchar(11)",
                oldFixedLength: true,
                oldMaxLength: 11,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Proveedores_TenantId_Cuit",
                table: "Proveedores",
                columns: new[] { "TenantId", "Cuit" },
                unique: true);
        }
    }
}
