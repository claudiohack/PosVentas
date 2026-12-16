using PosVentas.Domain.Common;

namespace PosVentas.Domain.Entities;

/// <summary>
/// Renglón de una venta. Congela nombre, precio, IVA y costo del producto al momento de vender.
/// </summary>
public sealed class VentaDetalle : TenantEntity
{
    public Guid VentaId { get; private set; }
    public Guid ProductoId { get; private set; }
    public string NombreProducto { get; private set; } = string.Empty;
    public decimal Cantidad { get; private set; }
    public decimal PrecioUnitario { get; private set; }
    public decimal PorcentajeIva { get; private set; }
    public decimal Subtotal { get; private set; }
    public decimal MontoIva { get; private set; }

    /// <summary>
    /// Costo unitario del producto al vender (promedio ponderado vigente). Base del margen bruto:
    /// no se recalcula aunque el costo del producto cambie después con nuevas compras.
    /// </summary>
    public decimal CostoUnitario { get; private set; }

    /// <summary>Precio que correspondía (propio o de la lista) cuando el renglón tiene una rebaja; null si no la tiene.</summary>
    public decimal? PrecioSinRebaja { get; private set; }

    public bool TieneRebaja => PrecioSinRebaja.HasValue;

    public decimal TotalConIva => Subtotal + MontoIva;

    private VentaDetalle(Guid id) : base(id) { }

    // Requerido por EF Core
    private VentaDetalle() { }

    internal static VentaDetalle Crear(Guid ventaId, Producto producto, decimal cantidad, decimal precioUnitario, decimal? precioSinRebaja = null)
    {
        if (cantidad <= 0)
            throw new DomainException("La cantidad debe ser mayor a cero.");
        if (precioUnitario < 0)
            throw new DomainException("El precio no puede ser negativo.");

        var subtotal = decimal.Round(cantidad * precioUnitario, 2, MidpointRounding.AwayFromZero);
        var iva = decimal.Round(subtotal * producto.PorcentajeIva / 100m, 2, MidpointRounding.AwayFromZero);

        return new VentaDetalle(Guid.NewGuid())
        {
            VentaId = ventaId,
            ProductoId = producto.Id,
            NombreProducto = producto.Nombre,
            Cantidad = cantidad,
            PrecioUnitario = precioUnitario,
            PorcentajeIva = producto.PorcentajeIva,
            Subtotal = subtotal,
            MontoIva = iva,
            CostoUnitario = producto.PrecioCompra.Monto,
            PrecioSinRebaja = precioSinRebaja
        };
    }
}
