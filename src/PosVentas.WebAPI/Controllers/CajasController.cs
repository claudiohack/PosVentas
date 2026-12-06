using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PosVentas.Application.Common.Security;
using PosVentas.Application.Features.Cajas;
using PosVentas.Application.Features.Ventas;
using PosVentas.Domain.Seguridad;
using PosVentas.WebAPI.Security;

namespace PosVentas.WebAPI.Controllers;

/// <summary>
/// Caja por usuario: cada usuario abre, opera y cierra su propia caja. Quien tiene "Supervisar cajas"
/// (caja.cerrar; el Administrador siempre) ve las abiertas de todos y puede cerrarlas.
/// </summary>
[ApiController]
[Route("api/cajas")]
public sealed class CajasController(ISender mediator) : ControllerBase
{
    /// <summary>La caja abierta del usuario actual (Sesion = null si no tiene una abierta).</summary>
    [HttpGet("mi-caja")]
    [AutorizarPermiso(Permisos.CajaOperar)]
    [ProducesResponseType<MiCajaDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<MiCajaDto>> MiCaja(CancellationToken ct)
        => Ok(await mediator.Send(new ObtenerMiCajaQuery(), ct));

    /// <summary>Cajas abiertas de todos los usuarios del comercio.</summary>
    [HttpGet("abiertas")]
    [AutorizarPermiso(Permisos.CajaCerrar)]
    [ProducesResponseType<IReadOnlyList<CajaAbiertaDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<CajaAbiertaDto>>> Abiertas(CancellationToken ct)
        => Ok(await mediator.Send(new ObtenerCajasAbiertasQuery(), ct));

    /// <summary>El usuario actual abre su caja con el fondo inicial indicado.</summary>
    [HttpPost("apertura")]
    [AutorizarPermiso(Permisos.CajaOperar)]
    [ProducesResponseType<SesionCajaDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<SesionCajaDto>> Abrir(AperturaRequest request, CancellationToken ct)
    {
        var sesion = await mediator.Send(new AbrirCajaCommand(request.MontoApertura), ct);
        return CreatedAtAction(nameof(Resumen), new { sesionId = sesion.Id }, sesion);
    }

    /// <summary>Resumen de la caja: ventas, totales por medio de pago y efectivo esperado.</summary>
    [HttpGet("sesiones/{sesionId:guid}/resumen")]
    [AutorizarPermiso(Permisos.CajaOperar, Permisos.CajaCerrar)]
    [ProducesResponseType<ResumenSesionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ResumenSesionDto>> Resumen(Guid sesionId, CancellationToken ct)
        => Ok(await mediator.Send(new ObtenerResumenSesionQuery(sesionId), ct));

    /// <summary>Ventas registradas en la caja.</summary>
    [HttpGet("sesiones/{sesionId:guid}/ventas")]
    [AutorizarPermiso(Permisos.CajaOperar, Permisos.CajaCerrar)]
    [ProducesResponseType<IReadOnlyList<VentaResumenDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<VentaResumenDto>>> Ventas(Guid sesionId, CancellationToken ct)
        => Ok(await mediator.Send(new ObtenerVentasDeSesionQuery(sesionId), ct));

    /// <summary>
    /// Cierra la caja con el efectivo contado y calcula el arqueo (sobrante / faltante).
    /// Cada usuario cierra la suya; con "Supervisar cajas", cualquiera.
    /// </summary>
    [HttpPost("sesiones/{sesionId:guid}/cierre")]
    [AutorizarPermiso(Permisos.CajaOperar, Permisos.CajaCerrar)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ResumenSesionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ResumenSesionDto>> Cerrar(Guid sesionId, CierreRequest request, CancellationToken ct)
        => Ok(await mediator.Send(new CerrarCajaCommand(sesionId, request.MontoCierreReal, request.Observaciones), ct));

    public sealed record AperturaRequest(decimal MontoApertura);
    public sealed record CierreRequest(decimal MontoCierreReal, string? Observaciones);
}
