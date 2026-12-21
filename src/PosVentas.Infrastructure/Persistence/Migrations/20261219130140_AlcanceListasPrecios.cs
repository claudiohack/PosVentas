using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PosVentas.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlcanceListasPrecios : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AplicaATodos",
                table: "ListasPrecios",
                type: "bit",
                nullable: false,
                defaultValue: true); // las listas que ya existen siguen valiendo para todos los artículos

            migrationBuilder.CreateTable(
                name: "ListasPreciosAlcance",
                columns: table => new
                {
                    Tipo = table.Column<int>(type: "int", nullable: false),
                    ReferenciaId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListaPreciosId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListasPreciosAlcance", x => new { x.ListaPreciosId, x.Tipo, x.ReferenciaId });
                    table.ForeignKey(
                        name: "FK_ListasPreciosAlcance_ListasPrecios_ListaPreciosId",
                        column: x => x.ListaPreciosId,
                        principalTable: "ListasPrecios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ListasPreciosAlcance");

            migrationBuilder.DropColumn(
                name: "AplicaATodos",
                table: "ListasPrecios");
        }
    }
}
