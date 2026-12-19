using MediatR;
using Microsoft.AspNetCore.Mvc;
using PosVentas.Application.Features.ListasPrecios;
using PosVentas.Domain.Seguridad;
using PosVentas.WebAPI.Security;

namespace PosVentas.WebAPI.Controllers;

/// <summary>
/// Listas de precios: precio = costo × (1 + % de la lista). Las gestiona quien gestiona productos; el mostrador
/// las consulta (sin el porcentaje si el usuario no ve costos).
/// </summary>
[ApiController]
[Route("api/listas-precios")]
public sealed class ListasPreciosController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [AutorizarPermiso(Permisos.ProductosConsultar)]
    [ProducesResponseType<IReadOnlyList<ListaPreciosDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ListaPreciosDto>>> Listar([FromQuery] bool incluirInactivas, CancellationToken ct)
        => Ok(await mediator.Send(new ObtenerListasPreciosQuery(incluirInactivas), ct));

    [HttpPost]
    [AutorizarPermiso(Permisos.ProductosGestionar)]
    [ProducesResponseType<ListaPreciosDto>(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ListaPreciosDto>> Crear(CrearListaPreciosCommand command, CancellationToken ct)
    {
        var lista = await mediator.Send(command, ct);
        return Created($"api/listas-precios/{lista.Id}", lista);
    }

    [HttpPut("{id:guid}")]
    [AutorizarPermiso(Permisos.ProductosGestionar)]
    [ProducesResponseType<ListaPreciosDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ListaPreciosDto>> Actualizar(Guid id, ListaPreciosRequest r, CancellationToken ct)
        => Ok(await mediator.Send(new ActualizarListaPreciosCommand(id, r.Nombre, r.PorcentajeGanancia,
            r.AplicaATodos, r.CategoriaIds, r.ProveedorIds, r.ProductoIds), ct));

    /// <summary>Activa o da de baja la lista. Una lista asignada a clientes activos no se da de baja (422).</summary>
    [HttpPatch("{id:guid}/estado")]
    [AutorizarPermiso(Permisos.ProductosGestionar)]
    [ProducesResponseType<ListaPreciosDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ListaPreciosDto>> CambiarEstado(Guid id, EstadoListaRequest r, CancellationToken ct)
        => Ok(await mediator.Send(new CambiarEstadoListaPreciosCommand(id, r.Activa), ct));

    /// <summary>Cuántos artículos bajarían o subirían de precio con ese porcentaje, frente a su precio propio.</summary>
    [HttpGet("vista-previa")]
    [AutorizarPermiso(Permisos.ProductosGestionar)]
    [ProducesResponseType<VistaPreviaListaDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<VistaPreviaListaDto>> VistaPrevia([FromQuery] decimal porcentaje, CancellationToken ct)
        => Ok(await mediator.Send(new VistaPreviaListaQuery(porcentaje), ct));

    /// <summary>Lo mismo, para una lista que vale solo para ciertas categorías, proveedores o artículos.</summary>
    [HttpPost("vista-previa")]
    [AutorizarPermiso(Permisos.ProductosGestionar)]
    [ProducesResponseType<VistaPreviaListaDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<VistaPreviaListaDto>> VistaPreviaConAlcance(VistaPreviaListaQuery query, CancellationToken ct)
        => Ok(await mediator.Send(query, ct));

    /// <summary>Precio neto de cada artículo en la lista (para el mostrador).</summary>
    [HttpPost("{id:guid}/precios")]
    [AutorizarPermiso(Permisos.VentasRegistrar)]
    [ProducesResponseType<IReadOnlyList<PrecioEnListaDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<PrecioEnListaDto>>> Precios(Guid id, PreciosRequest r, CancellationToken ct)
        => Ok(await mediator.Send(new PreciosEnListaQuery(id, r.ProductoIds ?? []), ct));

    public sealed record ListaPreciosRequest(string Nombre, decimal PorcentajeGanancia, bool AplicaATodos = true,
        IReadOnlyList<Guid>? CategoriaIds = null, IReadOnlyList<Guid>? ProveedorIds = null, IReadOnlyList<Guid>? ProductoIds = null);
    public sealed record EstadoListaRequest(bool Activa);
    public sealed record PreciosRequest(IReadOnlyList<Guid>? ProductoIds);
}
