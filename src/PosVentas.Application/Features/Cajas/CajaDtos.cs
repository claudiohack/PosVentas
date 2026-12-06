using PosVentas.Domain.Enums;

namespace PosVentas.Application.Features.Cajas;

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

/// <summary>Una caja abierta de cualquier usuario del comercio (vista del Administrador).</summary>
public sealed record CajaAbiertaDto(SesionCajaDto Sesion, string Usuario, int CantidadVentas, decimal TotalVendido);

public sealed record TotalPorMedioDto(MedioPago Medio, decimal Total);

/// <summary>
/// Resumen del turno. Mientras está abierto sirve de vista previa del arqueo;
/// cerrado incluye lo contado y la diferencia.
/// </summary>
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
