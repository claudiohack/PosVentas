using PosVentas.Domain.Enums;

namespace PosVentas.Application.Features.Reportes;

/// <summary>Período informado (fechas calendario de la Argentina, ambos extremos incluidos).</summary>
public sealed record PeriodoDto(DateOnly Desde, DateOnly Hasta);

public sealed record IngresoPorMedioDto(MedioPago Medio, decimal Total, int Operaciones, decimal Porcentaje);

/// <summary>
/// Resumen financiero del período. Importes en pesos.
/// - TotalVendido incluye IVA; VentaNeta no.
/// - MargenBruto = VentaNeta − CostoEstimado (costo de cada renglón congelado al momento de vender).
/// </summary>
public sealed record DashboardResumenDto(
    PeriodoDto Periodo,
    int CantidadVentas,
    decimal TotalVendido,
    decimal VentaNeta,
    decimal TotalIva,
    decimal CostoEstimado,
    decimal MargenBruto,
    decimal MargenPorcentaje,
    decimal TicketPromedio,
    IReadOnlyList<IngresoPorMedioDto> IngresosPorMedio,
    int ProductosConStockBajo,
    int VentasPendientesDeFacturar,
    int CantidadVentasAnuladas,
    decimal TotalAnulado);

public enum OrdenRanking
{
    Unidades = 1,
    Recaudacion = 2
}

public sealed record TopProductoDto(
    int Posicion,
    Guid ProductoId,
    string Producto,
    string? Sku,
    string? Categoria,
    decimal Unidades,
    decimal Recaudacion,
    decimal VentaNeta,
    decimal Costo,
    decimal Margen,
    int Operaciones);

public sealed record TopProductosDto(PeriodoDto Periodo, OrdenRanking OrdenadoPor, IReadOnlyList<TopProductoDto> Productos);

public sealed record RentabilidadCategoriaDto(
    Guid CategoriaId,
    string Categoria,
    decimal Unidades,
    decimal Recaudacion,
    decimal VentaNeta,
    decimal Costo,
    decimal Margen,
    decimal MargenPorcentaje,
    decimal ParticipacionPorcentaje);

public sealed record RentabilidadPorCategoriaDto(PeriodoDto Periodo, IReadOnlyList<RentabilidadCategoriaDto> Categorias);

public sealed record CierreCajaDto(
    Guid SesionId,
    Guid CajaId,
    string Caja,
    DateTime FechaAperturaUtc,
    DateTime FechaCierreUtc,
    string UsuarioApertura,
    string? UsuarioCierre,
    decimal MontoApertura,
    decimal EfectivoEsperado,
    decimal EfectivoContado,
    decimal Diferencia,
    string Resultado,
    int CantidadVentas,
    decimal TotalVendido,
    decimal TotalPagosProveedores,
    string? Observaciones);

/// <summary>
/// Lo que hizo un usuario en el período, para rendir su caja: ventas vigentes (por medio de pago, con el vuelto
/// descontado del efectivo), cobranzas de cuenta corriente, anulaciones que hizo y el arqueo de las cajas que abrió
/// y se cerraron en el período.
/// </summary>
public sealed record VentasPorUsuarioDto(
    Guid UsuarioId,
    string Usuario,
    int CantidadVentas,
    decimal TotalVendido,
    IReadOnlyList<IngresoPorMedioDto> VentasPorMedio,
    int CantidadCobranzas,
    decimal TotalCobranzas,
    int CantidadAnulaciones,
    decimal TotalDevueltoEnCaja,
    int CajasCerradas,
    decimal Sobrantes,
    decimal Faltantes);

public sealed record ReporteVentasPorUsuarioDto(PeriodoDto Periodo, IReadOnlyList<VentasPorUsuarioDto> Usuarios);

/// <summary>
/// Un cliente del ranking. Total incluye IVA; Margen = venta neta − costo congelado de cada renglón.
/// Participación: porcentaje del total vendido en el período, incluido el consumidor final.
/// </summary>
public sealed record ClienteRankingDto(
    int Posicion,
    Guid ClienteId,
    string Cliente,
    string? Documento,
    int Compras,
    decimal Total,
    decimal VentaNeta,
    decimal Margen,
    decimal ParticipacionPorcentaje,
    DateTime UltimaCompraUtc);

/// <summary>Ranking de clientes identificados; lo vendido al consumidor final sin identificar va aparte.</summary>
public sealed record RankingClientesDto(
    PeriodoDto Periodo,
    IReadOnlyList<ClienteRankingDto> Clientes,
    int ComprasConsumidorFinal,
    decimal TotalConsumidorFinal,
    decimal TotalPeriodo);

/// <summary>Lo que compró un cliente de un artículo en el período. Total incluye IVA.</summary>
public sealed record CompradorDto(
    Guid ClienteId,
    string Cliente,
    string? Documento,
    bool EsConsumidorFinal,
    decimal Unidades,
    decimal Total,
    int Compras,
    DateTime PrimeraCompraUtc,
    DateTime UltimaCompraUtc);

/// <summary>Un renglón vendido del artículo: la venta, el cliente y la cantidad. Total incluye IVA.</summary>
public sealed record CompraDeProductoDto(
    Guid VentaId,
    DateTime FechaUtc,
    Guid ClienteId,
    string Cliente,
    decimal Cantidad,
    decimal PrecioUnitario,
    decimal Total);

/// <summary>Quién compró un artículo: resumen por cliente y detalle por venta (con tope; ver DetalleIncompleto).</summary>
public sealed record CompradoresProductoDto(
    PeriodoDto Periodo,
    Guid ProductoId,
    string Producto,
    string Sku,
    decimal Unidades,
    decimal Total,
    IReadOnlyList<CompradorDto> Clientes,
    IReadOnlyList<CompraDeProductoDto> Operaciones,
    bool DetalleIncompleto);

/// <summary>Auditoría de cajas: turnos cerrados en el período y diferencias de arqueo acumuladas.</summary>
public sealed record ReporteCierresCajaDto(
    PeriodoDto Periodo,
    int CantidadTurnos,
    int TurnosExactos,
    int TurnosConSobrante,
    int TurnosConFaltante,
    decimal TotalSobrantes,
    decimal TotalFaltantes,
    decimal DiferenciaNeta,
    decimal TotalVendido,
    IReadOnlyList<CierreCajaDto> Turnos);
