using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PosVentas.Application.Common.Auditoria;
using PosVentas.Application.Common.Exceptions;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Application.Common.Security;
using PosVentas.Domain.Entities;
using PosVentas.Domain.Seguridad;
using PosVentas.Domain.ValueObjects;

namespace PosVentas.Application.Features.Productos;

/// <summary>
/// Aumento (o rebaja) masiva del COSTO en un porcentaje. Cada artículo conserva su margen, así que el precio de
/// venta acompaña en la misma proporción. Alcance: todo el catálogo (<paramref name="Todos"/>) o los artículos
/// que cumplen los filtros indicados (categoría, proveedor y/o una lista de artículos; si se combinan, deben
/// cumplirse todos). Con <paramref name="Simular"/> devuelve la vista previa sin guardar.
/// Los artículos con costo cero quedan afuera (no hay base sobre la cual aplicar el porcentaje).
/// </summary>
[RequierePermiso(Permisos.ProductosGestionar)]
public sealed record AumentarCostosCommand(
    decimal Porcentaje,
    bool Todos = false,
    Guid? CategoriaId = null,
    Guid? ProveedorId = null,
    IReadOnlyList<Guid>? ProductoIds = null,
    bool IncluirInactivos = false,
    bool Simular = true) : IRequest<ResultadoAumentoCostosDto>;

public sealed record ArticuloAumentoCostoDto(
    Guid Id, string Sku, string Nombre, decimal CostoAnterior, decimal CostoNuevo, decimal PrecioAnterior, decimal PrecioNuevo, decimal PorcentajeGanancia);

/// <param name="Articulos">Hasta <see cref="AumentarCostosCommandHandler.ArticulosMaximosEnRespuesta"/>, por nombre.</param>
public sealed record ResultadoAumentoCostosDto(
    bool Aplicado,
    decimal Porcentaje,
    int Afectados,
    int SinCosto,
    string Alcance,
    IReadOnlyList<ArticuloAumentoCostoDto> Articulos);

public sealed class AumentarCostosCommandValidator : AbstractValidator<AumentarCostosCommand>
{
    public const int ArticulosMaximosPorPedido = 5_000;

    public AumentarCostosCommandValidator()
    {
        RuleFor(x => x.Porcentaje).NotEqual(0).WithMessage("Indicá un porcentaje distinto de cero.")
            .InclusiveBetween(-90, 1_000).WithMessage("El porcentaje debe estar entre -90 % y 1.000 %.")
            .PrecisionScale(7, 2, true).WithMessage("El porcentaje admite hasta 2 decimales.");
        RuleFor(x => x).Must(x => x.Todos || x.CategoriaId.HasValue || x.ProveedorId.HasValue || x.ProductoIds is { Count: > 0 })
            .WithName("Alcance").WithMessage("Elegí a qué artículos aplicar el cambio: todos, una categoría, un proveedor o los marcados.");
        RuleFor(x => x).Must(x => !x.Todos || (!x.CategoriaId.HasValue && !x.ProveedorId.HasValue && x.ProductoIds is not { Count: > 0 }))
            .WithName("Alcance").WithMessage("\"Todos\" no se combina con otros filtros.");
        RuleFor(x => x.ProductoIds).Must(ids => ids is null || ids.Count <= ArticulosMaximosPorPedido)
            .WithMessage($"Se pueden marcar hasta {ArticulosMaximosPorPedido:N0} artículos por vez.");
    }
}

public sealed class AumentarCostosCommandHandler(IApplicationDbContext db, RegistradorAuditoria auditoria)
    : IRequestHandler<AumentarCostosCommand, ResultadoAumentoCostosDto>
{
    public const int ArticulosMaximosEnRespuesta = 500;

    public async Task<ResultadoAumentoCostosDto> Handle(AumentarCostosCommand r, CancellationToken ct)
    {
        var partes = new List<string>();
        var consulta = db.Productos.AsQueryable();
        if (!r.IncluirInactivos)
            consulta = consulta.Where(p => p.EstaActivo);

        // Categoría o proveedor de otro comercio no son visibles por el filtro global: 404.
        if (r.CategoriaId is { } categoriaId)
        {
            var nombre = await db.Categorias.Where(c => c.Id == categoriaId).Select(c => c.Nombre).SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException(nameof(Categoria), categoriaId);
            consulta = consulta.Where(p => p.CategoriaId == categoriaId);
            partes.Add($"categoría '{nombre}'");
        }
        if (r.ProveedorId is { } proveedorId)
        {
            var nombre = await db.Proveedores.Where(p => p.Id == proveedorId).Select(p => p.RazonSocial).SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException(nameof(Proveedor), proveedorId);
            consulta = consulta.Where(p => p.ProveedorId == proveedorId);
            partes.Add($"proveedor '{nombre}'");
        }
        if (r.ProductoIds is { Count: > 0 } ids)
        {
            var distintos = ids.Distinct().ToList();
            consulta = consulta.Where(p => distintos.Contains(p.Id));
            partes.Add($"{distintos.Count} {(distintos.Count == 1 ? "artículo elegido" : "artículos elegidos")}");
        }
        var alcance = partes.Count == 0 ? "todos los artículos" : string.Join(", ", partes);
        if (r.IncluirInactivos)
            alcance += " (incluye dados de baja)";

        var productos = await consulta.OrderBy(p => p.Nombre).ToListAsync(ct);
        var conCosto = productos.Where(p => p.PrecioCompra.Monto > 0).ToList();
        var factor = 1 + r.Porcentaje / 100m;

        var articulos = new List<ArticuloAumentoCostoDto>(conCosto.Count);
        foreach (var p in conCosto)
        {
            var costoAnterior = p.PrecioCompra.Monto;
            var precioAnterior = p.PrecioVenta.Monto;
            var detalleAnterior = ReglasProducto.DescribirPrecios(p);
            // El margen no cambia: el precio de venta se recalcula sobre el costo nuevo.
            p.AsignarPreciosYMargen(Money.Crear(costoAnterior * factor, p.PrecioCompra.Moneda), p.PorcentajeGanancia);
            articulos.Add(new ArticuloAumentoCostoDto(p.Id, p.Sku.Value, p.Nombre, costoAnterior, p.PrecioCompra.Monto,
                precioAnterior, p.PrecioVenta.Monto, p.PorcentajeGanancia));

            if (!r.Simular)
                auditoria.Registrar(AccionesAuditoria.ProductoPrecioModificado, nameof(Producto), p.Id,
                    $"'{p.Nombre}' (SKU {p.Sku}). Cambio masivo de costo {Porcentaje(r.Porcentaje)}. " +
                    $"Antes: {detalleAnterior}. Ahora: {ReglasProducto.DescribirPrecios(p)}.");
        }

        var aplicado = !r.Simular && conCosto.Count > 0;
        if (aplicado)
        {
            auditoria.Registrar(AccionesAuditoria.ProductosCostosModificados, nameof(Producto), null,
                $"Cambio masivo de costo {Porcentaje(r.Porcentaje)} sobre {alcance}: {conCosto.Count} " +
                $"{(conCosto.Count == 1 ? "artículo" : "artículos")} (el precio de venta acompaña, se mantiene el margen)." +
                (productos.Count > conCosto.Count ? $" Sin costo cargado, no se tocaron: {productos.Count - conCosto.Count}." : string.Empty));
            await db.SaveChangesAsync(ct); // todo o nada; si una venta tocó un artículo en el medio, 409
        }

        return new ResultadoAumentoCostosDto(aplicado, r.Porcentaje, conCosto.Count, productos.Count - conCosto.Count, alcance,
            articulos.Take(ArticulosMaximosEnRespuesta).ToList());
    }

    private static string Porcentaje(decimal p) => (p > 0 ? "+" : string.Empty) + RegistradorAuditoria.Cantidad(p) + " %";
}
