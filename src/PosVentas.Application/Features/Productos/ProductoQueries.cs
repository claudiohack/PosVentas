using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PosVentas.Application.Common.Exceptions;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Domain.Entities;
using PosVentas.Domain.ValueObjects;

namespace PosVentas.Application.Features.Productos;

// ---------- Listado ----------

public sealed record ObtenerProductosQuery(string? Buscar, bool IncluirInactivos = false)
    : IRequest<IReadOnlyList<ProductoDto>>;

public sealed class ObtenerProductosQueryValidator : AbstractValidator<ObtenerProductosQuery>
{
    public ObtenerProductosQueryValidator()
    {
        RuleFor(x => x.Buscar).MaximumLength(Producto.LongitudMaximaNombre);
    }
}

public sealed class ObtenerProductosQueryHandler(IApplicationDbContext db, ICurrentUserService usuario)
    : IRequestHandler<ObtenerProductosQuery, IReadOnlyList<ProductoDto>>
{
    private const int LimiteResultados = 200;

    public async Task<IReadOnlyList<ProductoDto>> Handle(ObtenerProductosQuery request, CancellationToken cancellationToken)
    {
        // El filtro global de EF Core ya restringe al comercio actual.
        var query = db.Productos.AsNoTracking();

        if (!request.IncluirInactivos)
            query = query.Where(p => p.EstaActivo);

        if (!string.IsNullOrWhiteSpace(request.Buscar))
        {
            // Nombre parcial, o SKU / código de barras exactos (lo que manda un lector de códigos).
            var termino = request.Buscar.Trim();
            var codigo = termino.ToUpperInvariant();
            Sku? sku = null;
            try { sku = Sku.Crear(termino); } catch (Domain.Common.DomainException) { /* no es un SKU válido */ }
            query = sku is null
                ? query.Where(p => p.Nombre.Contains(termino) || p.CodigoBarras == codigo)
                : query.Where(p => p.Nombre.Contains(termino) || p.CodigoBarras == codigo || p.Sku == sku);
        }

        var productos = await query
            .OrderBy(p => p.Nombre)
            .Take(LimiteResultados)
            .Include(p => p.Categoria)
            .ToListAsync(cancellationToken);

        var conCostos = VisibilidadCostos.PuedeVer(usuario);
        return productos.Select(p => ProductoMapper.ToDto(p, conCostos)).ToList();
    }
}

// ---------- Detalle ----------

public sealed record ObtenerProductoPorIdQuery(Guid Id) : IRequest<ProductoDto>;

public sealed class ObtenerProductoPorIdQueryHandler(IApplicationDbContext db, ICurrentUserService usuario)
    : IRequestHandler<ObtenerProductoPorIdQuery, ProductoDto>
{
    public async Task<ProductoDto> Handle(ObtenerProductoPorIdQuery request, CancellationToken cancellationToken)
    {
        var producto = await db.Productos
            .AsNoTracking()
            .Include(p => p.Categoria)
            .SingleOrDefaultAsync(p => p.Id == request.Id, cancellationToken)
            ?? throw new NotFoundException(nameof(Producto), request.Id);

        return ProductoMapper.ToDto(producto, VisibilidadCostos.PuedeVer(usuario));
    }
}

internal static class ProductoMapper
{
    /// <param name="conCostos">False: costo y % de ganancia van en null (usuario sin permiso para verlos).</param>
    public static ProductoDto ToDto(Producto p, bool conCostos) => new(
        p.Id,
        p.Sku.Value,
        p.Nombre,
        p.CategoriaId,
        p.Categoria?.Nombre,
        conCostos ? p.PrecioCompra.Monto : null,
        conCostos ? p.PorcentajeGanancia : null,
        p.PrecioVenta.Monto,
        p.PrecioVenta.Moneda,
        p.PorcentajeIva,
        p.StockActual,
        p.StockMinimo,
        p.TieneStockBajo,
        p.VenderSinStock,
        p.EstaActivo,
        p.CodigoBarras,
        p.Icono,
        p.EsFavorito,
        p.ProveedorId);
}

// ---------- Proveedores para elegir en el artículo ----------

public sealed record ProveedorOpcionDto(Guid Id, string RazonSocial, bool EsGenerico);

/// <summary>Proveedores activos, el general primero.</summary>
public sealed record ObtenerProveedoresParaProductosQuery : IRequest<IReadOnlyList<ProveedorOpcionDto>>;

public sealed class ObtenerProveedoresParaProductosQueryHandler(IApplicationDbContext db)
    : IRequestHandler<ObtenerProveedoresParaProductosQuery, IReadOnlyList<ProveedorOpcionDto>>
{
    public async Task<IReadOnlyList<ProveedorOpcionDto>> Handle(ObtenerProveedoresParaProductosQuery request, CancellationToken ct) =>
        await db.Proveedores.AsNoTracking().Where(p => p.EstaActivo)
            .OrderByDescending(p => p.EsGenerico).ThenBy(p => p.RazonSocial)
            .Select(p => new ProveedorOpcionDto(p.Id, p.RazonSocial, p.EsGenerico))
            .ToListAsync(ct);
}

// ---------- Acceso rápido del mostrador ----------

/// <summary>Favoritos activos del comercio para la grilla del mostrador (marcados a mano en el ABM).</summary>
public sealed record ObtenerProductosFavoritosQuery : IRequest<IReadOnlyList<ProductoDto>>;

public sealed class ObtenerProductosFavoritosQueryHandler(IApplicationDbContext db, ICurrentUserService usuario)
    : IRequestHandler<ObtenerProductosFavoritosQuery, IReadOnlyList<ProductoDto>>
{
    public const int Maximo = 24;

    public async Task<IReadOnlyList<ProductoDto>> Handle(ObtenerProductosFavoritosQuery request, CancellationToken ct)
    {
        var favoritos = await db.Productos.AsNoTracking().Include(p => p.Categoria)
            .Where(p => p.EstaActivo && p.EsFavorito)
            .OrderBy(p => p.Nombre)
            .Take(Maximo)
            .ToListAsync(ct);
        var conCostos = VisibilidadCostos.PuedeVer(usuario);
        return favoritos.Select(p => ProductoMapper.ToDto(p, conCostos)).ToList();
    }
}
