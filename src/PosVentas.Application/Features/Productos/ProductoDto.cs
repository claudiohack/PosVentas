namespace PosVentas.Application.Features.Productos;

public sealed record ProductoDto(
    Guid Id,
    string Sku,
    string Nombre,
    Guid CategoriaId,
    string? Categoria,
    /// <summary>Null si el usuario no puede ver costos (ver <see cref="VisibilidadCostos"/>).</summary>
    decimal? PrecioCompra,
    decimal? PorcentajeGanancia,
    decimal PrecioVenta,
    string Moneda,
    decimal PorcentajeIva,
    decimal StockActual,
    decimal StockMinimo,
    bool StockBajo,
    bool VenderSinStock,
    bool EstaActivo,
    string? CodigoBarras = null,
    string? Icono = null,
    bool EsFavorito = false,
    Guid? ProveedorId = null);

/// <summary>
/// Quién ve el costo y la ganancia de los artículos: el permiso propio, o tareas que los usan (gestionar productos,
/// registrar compras). El cajero, por defecto, no.
/// </summary>
public static class VisibilidadCostos
{
    public static bool PuedeVer(Common.Interfaces.ICurrentUserService usuario) =>
        usuario.TienePermiso(Domain.Seguridad.Permisos.ProductosVerCostos)
        || usuario.TienePermiso(Domain.Seguridad.Permisos.ProductosGestionar)
        || usuario.TienePermiso(Domain.Seguridad.Permisos.ComprasRegistrar);
}
