namespace PosVentas.Client.Models;

public enum EstadoPedido
{
    Pendiente = 1,
    Confirmado = 2,
    Cancelado = 3
}

public sealed record ItemPedidoRequest(Guid ProductoId, decimal Cantidad);

public sealed record PedidoRequest(Guid ClienteId, List<ItemPedidoRequest> Items, string? Observaciones, DateOnly? FechaEntrega);

public sealed record PedidoItemDto(Guid ProductoId, string NombreProducto, decimal Cantidad, decimal PrecioEstimado, decimal PorcentajeIva,
    decimal StockActual, bool VenderSinStock);

public sealed record PedidoDto(
    Guid Id, int Numero, DateTime FechaUtc, Guid ClienteId, string Cliente, string? Lista, string TomadoPor,
    string? Observaciones, DateOnly? FechaEntrega, EstadoPedido Estado,
    Guid? VentaId, DateTime? ConfirmadoUtc, DateTime? CanceladoUtc, string? MotivoCancelacion,
    List<PedidoItemDto> Items, decimal TotalEstimado);

public sealed record PedidoResumenDto(
    Guid Id, int Numero, DateTime FechaUtc, string Cliente, int Items, DateOnly? FechaEntrega, EstadoPedido Estado, Guid? VentaId);

public sealed record RenglonNotaEntregaDto(string Producto, decimal Cantidad, decimal PrecioUnitario, decimal Total);

public sealed record NotaEntregaDto(
    EmisorDocumentoDto Emisor, int NumeroPedido, DateTime FechaUtc, ClienteDto Cliente, string? Observaciones, DateOnly? FechaEntrega,
    string Comprobante, List<RenglonNotaEntregaDto> Renglones, decimal Total);

/// <summary>Renglón en edición de un pedido.</summary>
public sealed class RenglonPedido(Guid productoId, string nombre, decimal cantidad, decimal precio, decimal iva, decimal stock, bool venderSinStock)
{
    public Guid ProductoId { get; } = productoId;
    public string Nombre { get; } = nombre;
    public decimal Cantidad { get; set; } = cantidad;
    public decimal Precio { get; set; } = precio;
    public decimal Iva { get; } = iva;
    public decimal Stock { get; } = stock;
    public bool VenderSinStock { get; } = venderSinStock;
    public bool SinStockSuficiente => !VenderSinStock && Cantidad > Stock;
    public decimal TotalEstimado
    {
        get
        {
            var neto = decimal.Round(Cantidad * Precio, 2, MidpointRounding.AwayFromZero);
            return neto + decimal.Round(neto * Iva / 100m, 2, MidpointRounding.AwayFromZero);
        }
    }
}
