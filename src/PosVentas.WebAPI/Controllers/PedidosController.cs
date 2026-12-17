using MediatR;
using Microsoft.AspNetCore.Mvc;
using PosVentas.Application.Features.Pedidos;
using PosVentas.Domain.Enums;
using PosVentas.Domain.Seguridad;
using PosVentas.WebAPI.Security;

namespace PosVentas.WebAPI.Controllers;

/// <summary>
/// Pedidos de clientes. Se confirman registrando la venta (POST api/ventas con pedidoId): ahí se descuenta el stock,
/// se fijan los precios y se cobra. Después se puede imprimir la nota de entrega (no fiscal).
/// </summary>
[ApiController]
[Route("api/pedidos")]
public sealed class PedidosController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [AutorizarPermiso(Permisos.PedidosGestionar)]
    [ProducesResponseType<IReadOnlyList<PedidoResumenDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PedidoResumenDto>>> Listar([FromQuery] EstadoPedido? estado, [FromQuery] string? buscar, CancellationToken ct)
        => Ok(await mediator.Send(new ObtenerPedidosQuery(estado, buscar), ct));

    [HttpGet("{id:guid}")]
    [AutorizarPermiso(Permisos.PedidosGestionar)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PedidoDto>> Obtener(Guid id, CancellationToken ct)
        => Ok(await mediator.Send(new ObtenerPedidoQuery(id), ct));

    [HttpPost]
    [AutorizarPermiso(Permisos.PedidosGestionar)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PedidoDto>> Crear(CrearPedidoCommand command, CancellationToken ct)
    {
        var pedido = await mediator.Send(command, ct);
        return CreatedAtAction(nameof(Obtener), new { id = pedido.Id }, pedido);
    }

    /// <summary>Edita un pedido pendiente (cliente, artículos, observaciones, fecha de entrega).</summary>
    [HttpPut("{id:guid}")]
    [AutorizarPermiso(Permisos.PedidosGestionar)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PedidoDto>> Actualizar(Guid id, PedidoRequest r, CancellationToken ct)
        => Ok(await mediator.Send(new ActualizarPedidoCommand(id, r.ClienteId, r.Items ?? [], r.Observaciones, r.FechaEntrega), ct));

    [HttpPost("{id:guid}/cancelar")]
    [AutorizarPermiso(Permisos.PedidosGestionar)]
    [ProducesResponseType<PedidoDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PedidoDto>> Cancelar(Guid id, CancelarRequest r, CancellationToken ct)
        => Ok(await mediator.Send(new CancelarPedidoCommand(id, r.Motivo), ct));

    /// <summary>Nota de entrega (no fiscal) de un pedido confirmado.</summary>
    [HttpGet("{id:guid}/nota-entrega")]
    [AutorizarPermiso(Permisos.PedidosGestionar)]
    [ProducesResponseType<NotaEntregaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<NotaEntregaDto>> NotaEntrega(Guid id, CancellationToken ct)
        => Ok(await mediator.Send(new ObtenerNotaEntregaQuery(id), ct));

    public sealed record PedidoRequest(Guid ClienteId, IReadOnlyList<ItemPedidoRequest>? Items, string? Observaciones, DateOnly? FechaEntrega);
    public sealed record CancelarRequest(string? Motivo);
}
