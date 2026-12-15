namespace PosVentas.Client.Models;

public sealed record PeriodoDto(DateOnly Desde, DateOnly Hasta);

public sealed record IngresoPorMedioDto(MedioPago Medio, decimal Total, int Operaciones, decimal Porcentaje);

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
    int CantidadVentasAnuladas = 0,
    decimal TotalAnulado = 0);

public sealed record TopProductoDto(
    int Posicion, Guid ProductoId, string Producto, string? Sku, string? Categoria,
    decimal Unidades, decimal Recaudacion, decimal VentaNeta, decimal Costo, decimal Margen, int Operaciones);

public sealed record TopProductosDto(PeriodoDto Periodo, string OrdenadoPor, IReadOnlyList<TopProductoDto> Productos);

public sealed record RentabilidadCategoriaDto(
    Guid CategoriaId, string Categoria, decimal Unidades, decimal Recaudacion, decimal VentaNeta,
    decimal Costo, decimal Margen, decimal MargenPorcentaje, decimal ParticipacionPorcentaje);

public sealed record RentabilidadPorCategoriaDto(PeriodoDto Periodo, IReadOnlyList<RentabilidadCategoriaDto> Categorias);

public sealed record CierreCajaDto(
    Guid SesionId, Guid CajaId, string Caja, DateTime FechaAperturaUtc, DateTime FechaCierreUtc,
    string UsuarioApertura, string? UsuarioCierre, decimal MontoApertura, decimal EfectivoEsperado,
    decimal EfectivoContado, decimal Diferencia, string Resultado, int CantidadVentas, decimal TotalVendido,
    decimal TotalPagosProveedores, string? Observaciones);

public sealed record ReporteCierresCajaDto(
    PeriodoDto Periodo, int CantidadTurnos, int TurnosExactos, int TurnosConSobrante, int TurnosConFaltante,
    decimal TotalSobrantes, decimal TotalFaltantes, decimal DiferenciaNeta, decimal TotalVendido,
    IReadOnlyList<CierreCajaDto> Turnos);

public sealed record VentasPorUsuarioDto(
    Guid UsuarioId, string Usuario, int CantidadVentas, decimal TotalVendido, IReadOnlyList<IngresoPorMedioDto> VentasPorMedio,
    int CantidadCobranzas, decimal TotalCobranzas, int CantidadAnulaciones, decimal TotalDevueltoEnCaja,
    int CajasCerradas, decimal Sobrantes, decimal Faltantes);

public sealed record ReporteVentasPorUsuarioDto(PeriodoDto Periodo, IReadOnlyList<VentasPorUsuarioDto> Usuarios);

public sealed record ClienteRankingDto(
    int Posicion, Guid ClienteId, string Cliente, string? Documento, int Compras, decimal Total, decimal VentaNeta,
    decimal Margen, decimal ParticipacionPorcentaje, DateTime UltimaCompraUtc);

public sealed record RankingClientesDto(
    PeriodoDto Periodo, IReadOnlyList<ClienteRankingDto> Clientes, int ComprasConsumidorFinal, decimal TotalConsumidorFinal,
    decimal TotalPeriodo);

public sealed record CompradorDto(
    Guid ClienteId, string Cliente, string? Documento, bool EsConsumidorFinal, decimal Unidades, decimal Total, int Compras,
    DateTime PrimeraCompraUtc, DateTime UltimaCompraUtc);

public sealed record CompraDeProductoDto(
    Guid VentaId, DateTime FechaUtc, Guid ClienteId, string Cliente, decimal Cantidad, decimal PrecioUnitario, decimal Total);

public sealed record CompradoresProductoDto(
    PeriodoDto Periodo, Guid ProductoId, string Producto, string Sku, decimal Unidades, decimal Total,
    IReadOnlyList<CompradorDto> Clientes, IReadOnlyList<CompraDeProductoDto> Operaciones, bool DetalleIncompleto);

/// <summary>Rangos rápidos del selector de período del dashboard.</summary>
public enum RangoRapido
{
    Hoy,
    EstaSemana,
    EsteMes,
    Personalizado
}
