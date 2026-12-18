using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PosVentas.Application.Common.Security;
using PosVentas.Application.Features.Clientes;
using PosVentas.Domain.Enums;
using PosVentas.Domain.Seguridad;
using PosVentas.WebAPI.Security;

namespace PosVentas.WebAPI.Controllers;

[ApiController]
[Route("api/clientes")]
public sealed class ClientesController(ISender mediator) : ControllerBase
{
    /// <summary>Clientes del comercio con su saldo y crédito disponible.</summary>
    [HttpGet]
    [AutorizarPermiso(Permisos.ClientesConsultar)]
    [ProducesResponseType<IReadOnlyList<ClienteDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ClienteDto>>> Listar(
        [FromQuery] string? buscar, [FromQuery] bool soloCuentaCorriente, CancellationToken ct)
        => Ok(await mediator.Send(new ObtenerClientesQuery(buscar, soloCuentaCorriente), ct));

    [HttpPost]
    [AutorizarPermiso(Permisos.ClientesGestionar)]
    [ProducesResponseType<ClienteDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClienteDto>> Crear(CrearClienteCommand command, CancellationToken ct)
    {
        var cliente = await mediator.Send(command, ct);
        return CreatedAtAction(nameof(CuentaCorriente), new { id = cliente.Id }, cliente);
    }

    /// <summary>Habilita / deshabilita la cuenta corriente y fija el límite de crédito.</summary>
    [HttpPut("{id:guid}/credito")]
    [AutorizarPermiso(Permisos.ClientesGestionar)]
    [ProducesResponseType<ClienteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ClienteDto>> ActualizarCredito(Guid id, CreditoRequest request, CancellationToken ct)
        => Ok(await mediator.Send(new ActualizarCreditoClienteCommand(id, request.PermiteCuentaCorriente, request.LimiteCredito), ct));

    /// <summary>Lista de precios que se le aplica por defecto en el mostrador (null = precios propios).</summary>
    [HttpPut("{id:guid}/lista-precios")]
    [AutorizarPermiso(Permisos.ClientesGestionar)]
    [ProducesResponseType<ClienteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ClienteDto>> AsignarListaPrecios(Guid id, ListaPreciosClienteRequest request, CancellationToken ct)
        => Ok(await mediator.Send(new AsignarListaPreciosClienteCommand(id, request.ListaPreciosId), ct));

    /// <summary>Saldo actual e historial de movimientos (cargos y abonos), más recientes primero.</summary>
    [HttpGet("{id:guid}/cuenta-corriente")]
    [AutorizarPermiso(Permisos.ClientesConsultar)]
    [ProducesResponseType<CuentaCorrienteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CuentaCorrienteDto>> CuentaCorriente(Guid id, CancellationToken ct)
        => Ok(await mediator.Send(new ObtenerCuentaCorrienteQuery(id), ct));

    /// <summary>Resumen de cuenta de un período (por defecto, los últimos 30 días), con el saldo anterior al inicio.</summary>
    [HttpGet("{id:guid}/resumen")]
    [AutorizarPermiso(Permisos.ClientesConsultar)]
    [ProducesResponseType<ResumenCuentaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ResumenCuentaDto>> Resumen(Guid id, [FromQuery] DateOnly? desde, [FromQuery] DateOnly? hasta, CancellationToken ct)
        => Ok(await mediator.Send(new ObtenerResumenCuentaQuery(id, desde, hasta), ct));

    /// <summary>Recibo de cobranza para imprimir o mandar (recibo interno, no es un comprobante fiscal).</summary>
    [HttpGet("recibos/{reciboId:guid}")]
    [AutorizarPermiso(Permisos.ClientesConsultar)]
    [ProducesResponseType<ReciboImpresionDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ReciboImpresionDto>> Recibo(Guid reciboId, CancellationToken ct)
        => Ok(await mediator.Send(new ObtenerReciboCobranzaQuery(reciboId), ct));

    /// <summary>Recibo de cobranza: reduce el saldo del cliente e ingresa el dinero en el turno de caja indicado.</summary>
    [HttpPost("{id:guid}/cobranzas")]
    [AutorizarPermiso(Permisos.ClientesCobrar)]
    [ProducesResponseType<ReciboCobranzaDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ReciboCobranzaDto>> RegistrarCobranza(Guid id, CobranzaRequest request, CancellationToken ct)
    {
        var recibo = await mediator.Send(
            new RegistrarCobranzaCommand(id, request.Monto, request.Medio, request.CajaSesionId, request.Observaciones), ct);
        return StatusCode(StatusCodes.Status201Created, recibo);
    }

    public sealed record CreditoRequest(bool PermiteCuentaCorriente, decimal LimiteCredito);
    public sealed record ListaPreciosClienteRequest(Guid? ListaPreciosId);
    public sealed record CobranzaRequest(decimal Monto, MedioPago Medio, Guid CajaSesionId, string? Observaciones);
}
