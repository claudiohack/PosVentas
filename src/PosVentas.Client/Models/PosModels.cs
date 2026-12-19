namespace PosVentas.Client.Models;

public enum MedioPago
{
    Efectivo = 1,
    Tarjeta = 2,
    Transferencia = 3,
    QR = 4,
    CuentaCorriente = 5
}

public enum TipoMovimientoCuentaCorriente
{
    Cargo = 1,
    Abono = 2
}

public enum CondicionIva
{
    ConsumidorFinal = 1,
    ResponsableInscripto = 2,
    Monotributista = 3,
    Exento = 4
}

/// <param name="PorcentajeGanancia">Null si el usuario no ve costos.</param>
public sealed record ListaPreciosDto(Guid Id, string Nombre, decimal? PorcentajeGanancia, bool EstaActivo, int Clientes,
    bool AplicaATodos = true, List<Guid>? CategoriaIds = null, List<Guid>? ProveedorIds = null, List<ArticuloAlcanceDto>? Productos = null);

public sealed record ArticuloAlcanceDto(Guid Id, string Nombre, string Sku);

/// <summary>A qué artículos se aplica una lista: todos, o las categorías, proveedores y artículos elegidos.</summary>
public sealed record AlcanceListaFormulario(bool AplicaATodos, IReadOnlyList<Guid> CategoriaIds, IReadOnlyList<Guid> ProveedorIds, IReadOnlyList<Guid> ProductoIds);

public sealed record PrecioEnListaDto(Guid ProductoId, decimal PrecioVenta);

public sealed record ArticuloVistaListaDto(Guid Id, string Nombre, decimal PrecioPropio, decimal PrecioLista, decimal PorcentajeGananciaPropio);

public sealed record VistaPreviaListaDto(
    decimal PorcentajeGanancia, int ConCosto, int Bajan, int Suben, int Iguales, int SinCosto, List<ArticuloVistaListaDto> EjemplosQueBajan,
    int FueraDeLista = 0);

public sealed record ClienteDto(
    Guid Id,
    string RazonSocial,
    string? Documento,
    CondicionIva CondicionIva,
    string? Telefono,
    string? Email,
    string? Direccion,
    bool PermiteCuentaCorriente,
    decimal LimiteCredito,
    decimal SaldoActual,
    decimal CreditoDisponible,
    bool EsConsumidorFinal,
    bool EstaActivo,
    Guid? ListaPreciosId = null);

public sealed record MovimientoCuentaCorrienteDto(
    Guid Id,
    DateTime FechaUtc,
    TipoMovimientoCuentaCorriente Tipo,
    decimal Monto,
    decimal SaldoResultante,
    Guid? VentaId,
    Guid? ReciboCobranzaId,
    string Descripcion);

public sealed record CuentaCorrienteDto(ClienteDto Cliente, IReadOnlyList<MovimientoCuentaCorrienteDto> Movimientos);

public sealed record EmisorDocumentoDto(string Nombre, string? Cuit, string? CondicionIva, string? Domicilio);

public sealed record ResumenCuentaDto(
    EmisorDocumentoDto Emisor,
    ClienteDto Cliente,
    DateOnly Desde,
    DateOnly Hasta,
    decimal SaldoAnterior,
    decimal SaldoAlCierre,
    IReadOnlyList<MovimientoCuentaCorrienteDto> Movimientos,
    bool Truncado,
    DateTime EmitidoUtc);

public sealed record ReciboImpresionDto(
    Guid Id,
    int Numero,
    DateTime FechaUtc,
    EmisorDocumentoDto Emisor,
    Guid ClienteId,
    string Cliente,
    string? DocumentoCliente,
    string? TelefonoCliente,
    MedioPago Medio,
    decimal Monto,
    decimal SaldoAnterior,
    decimal SaldoResultante,
    string RegistradoPor,
    string? Observaciones)
{
    public string NumeroFormateado => Numero.ToString("00000000");
}

public sealed record ReciboCobranzaDto(
    Guid Id,
    Guid ClienteId,
    string Cliente,
    Guid CajaSesionId,
    MedioPago Medio,
    decimal Monto,
    decimal SaldoAnterior,
    decimal SaldoResultante,
    DateTime FechaUtc,
    int Numero);

public sealed class NuevoClienteRequest
{
    [System.ComponentModel.DataAnnotations.Required(ErrorMessage = "La razón social es obligatoria.")]
    [System.ComponentModel.DataAnnotations.StringLength(150)]
    public string RazonSocial { get; set; } = string.Empty;

    [System.ComponentModel.DataAnnotations.StringLength(20)]
    public string? Documento { get; set; }

    public CondicionIva CondicionIva { get; set; } = CondicionIva.ConsumidorFinal;

    [System.ComponentModel.DataAnnotations.StringLength(30)]
    public string? Telefono { get; set; }

    [System.ComponentModel.DataAnnotations.EmailAddress(ErrorMessage = "El email no es válido.")]
    public string? Email { get; set; }

    [System.ComponentModel.DataAnnotations.StringLength(200)]
    public string? Direccion { get; set; }

    public bool PermiteCuentaCorriente { get; set; }

    [System.ComponentModel.DataAnnotations.Range(0, 1_000_000_000, ErrorMessage = "El límite no puede ser negativo.")]
    public decimal LimiteCredito { get; set; }
}

public static class Etiquetas
{
    public static string Medio(MedioPago medio) => medio switch
    {
        MedioPago.CuentaCorriente => "Cuenta corriente",
        _ => medio.ToString()
    };

    public static readonly MedioPago[] MediosCobranza = [MedioPago.Efectivo, MedioPago.Transferencia, MedioPago.QR];
}

public sealed record SesionCajaDto(
    Guid Id,
    Guid CajaId,
    string Caja,
    Guid UsuarioAperturaId,
    DateTime FechaAperturaUtc,
    decimal MontoApertura,
    bool EnCurso);

/// <summary>La caja abierta del usuario actual; null si no tiene una abierta.</summary>
public sealed record MiCajaDto(SesionCajaDto? Sesion);

/// <summary>Una caja abierta de cualquier usuario (vista de quien supervisa cajas).</summary>
public sealed record CajaAbiertaDto(SesionCajaDto Sesion, string Usuario, int CantidadVentas, decimal TotalVendido);

public sealed record TotalPorMedioDto(MedioPago Medio, decimal Total);

public sealed record ResumenSesionDto(
    Guid SesionId,
    Guid CajaId,
    string Caja,
    bool EnCurso,
    DateTime FechaAperturaUtc,
    DateTime? FechaCierreUtc,
    decimal MontoApertura,
    int CantidadVentas,
    decimal TotalVendido,
    decimal TotalVentasCuentaCorriente,
    int CantidadCobranzas,
    decimal TotalCobranzas,
    int CantidadPagosProveedores,
    decimal TotalPagosProveedores,
    int CantidadDevoluciones,
    decimal TotalDevoluciones,
    IReadOnlyList<TotalPorMedioDto> TotalesPorMedio,
    decimal EfectivoEsperado,
    decimal? MontoCierreReal,
    decimal? DiferenciaArqueo,
    string? ResultadoArqueo,
    string? Observaciones);

/// <param name="PrecioUnitario">Precio neto rebajado; null = el que corresponde.</param>
public sealed record ItemVentaRequest(Guid ProductoId, decimal Cantidad, decimal? PrecioUnitario = null);

public sealed record PagoRequest(MedioPago Medio, decimal Monto);

public sealed record RegistrarVentaRequest(
    Guid CajaSesionId,
    Guid? ClienteId,
    string TipoComprobante,
    IReadOnlyList<ItemVentaRequest> Items,
    IReadOnlyList<PagoRequest> Pagos,
    Guid? ListaPreciosId = null,
    Guid? PedidoId = null)
{
    /// <summary>Explícito para la API: true cuando se pide factura electrónica.</summary>
    public bool EsFacturaAfip => TipoComprobante != Comprobantes.Ticket;
}

public sealed record VentaDetalleDto(
    Guid ProductoId,
    string NombreProducto,
    decimal Cantidad,
    decimal PrecioUnitario,
    decimal PorcentajeIva,
    decimal Subtotal,
    decimal MontoIva,
    decimal Total,
    decimal? PrecioSinRebaja = null);

public sealed record VentaPagoDto(MedioPago Medio, decimal Monto);

public sealed record VentaDto(
    Guid Id,
    DateTime FechaUtc,
    Guid CajaSesionId,
    Guid ClienteId,
    string Cliente,
    Guid UsuarioId,
    string TipoComprobante,
    decimal TotalNetoGravado,
    decimal TotalNetoNoGravado,
    decimal TotalIva,
    decimal TotalGeneral,
    decimal TotalPagado,
    decimal Vuelto,
    IReadOnlyList<VentaDetalleDto> Detalles,
    IReadOnlyList<VentaPagoDto> Pagos,
    EstadoFacturacion EstadoFacturacion,
    int? PuntoVenta,
    long? NumeroComprobante,
    string? Cae,
    DateTime? VencimientoCae,
    EstadoVenta Estado = EstadoVenta.Activa,
    string? ListaPrecios = null)
{
    public string? NumeroFormateado => NumeroComprobante is { } n ? $"{PuntoVenta:00000}-{n:00000000}" : null;
}

/// <summary>Renglón del carrito en pantalla (antes de cobrar).</summary>
public sealed class RenglonCarrito(ProductoDto producto)
{
    public ProductoDto Producto { get; } = producto;
    public decimal Cantidad { get; set; } = 1;

    /// <summary>Precio que corresponde: el propio del artículo o el de la lista elegida (lo calcula la API).</summary>
    public decimal PrecioBase { get; private set; } = producto.PrecioVenta;

    /// <summary>Precio neto del renglón: el que corresponde o uno rebajado (permiso "ventas.rebajar").</summary>
    public decimal PrecioUnitario { get; set; } = producto.PrecioVenta;

    public bool TieneRebaja => PrecioUnitario != PrecioBase;

    /// <summary>Cambia el precio que corresponde (otra lista) y descarta la rebaja.</summary>
    public void FijarPrecioBase(decimal precio)
    {
        PrecioBase = precio;
        PrecioUnitario = precio;
    }

    /// <summary>Costo conocido (solo si el usuario ve costos) y el renglón por debajo de él.</summary>
    public bool BajoCosto => Producto.PrecioCompra is { } costo && PrecioUnitario < costo;

    /// <summary>Ganancia neta del renglón; null si el usuario no ve costos.</summary>
    public decimal? Ganancia => Producto.PrecioCompra is { } costo ? decimal.Round((PrecioUnitario - costo) * Cantidad, 2, MidpointRounding.AwayFromZero) : null;

    // Mismo redondeo que el dominio (2 decimales, alejándose de cero)
    public decimal Subtotal => decimal.Round(Cantidad * PrecioUnitario, 2, MidpointRounding.AwayFromZero);
    public decimal Iva => decimal.Round(Subtotal * Producto.PorcentajeIva / 100m, 2, MidpointRounding.AwayFromZero);
    public decimal Total => Subtotal + Iva;
}

/// <summary>Pago cargado en pantalla.</summary>
public sealed class PagoEnPantalla
{
    public MedioPago Medio { get; set; } = MedioPago.Efectivo;
    public decimal Monto { get; set; }
}
