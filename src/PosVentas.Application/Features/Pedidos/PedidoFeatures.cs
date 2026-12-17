using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PosVentas.Application.Common.Auditoria;
using PosVentas.Application.Common.Exceptions;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Application.Common.Security;
using PosVentas.Application.Features.Clientes;
using PosVentas.Application.Features.Cajas;
using PosVentas.Domain.Entities;
using PosVentas.Domain.Enums;
using PosVentas.Domain.Seguridad;

namespace PosVentas.Application.Features.Pedidos;

public sealed record ItemPedidoRequest(Guid ProductoId, decimal Cantidad);

/// <param name="PrecioEstimado">Precio neto de hoy (lista del cliente o propio). El definitivo es el de la confirmación.</param>
public sealed record PedidoItemDto(Guid ProductoId, string NombreProducto, decimal Cantidad, decimal PrecioEstimado, decimal PorcentajeIva,
    decimal StockActual, bool VenderSinStock);

/// <param name="TotalEstimado">Con IVA, a precios de hoy (solo pendientes).</param>
public sealed record PedidoDto(
    Guid Id, int Numero, DateTime FechaUtc, Guid ClienteId, string Cliente, string? Lista, string TomadoPor,
    string? Observaciones, DateOnly? FechaEntrega, EstadoPedido Estado,
    Guid? VentaId, DateTime? ConfirmadoUtc, DateTime? CanceladoUtc, string? MotivoCancelacion,
    IReadOnlyList<PedidoItemDto> Items, decimal TotalEstimado);

public sealed record PedidoResumenDto(
    Guid Id, int Numero, DateTime FechaUtc, string Cliente, int Items, DateOnly? FechaEntrega, EstadoPedido Estado, Guid? VentaId);

public sealed record RenglonNotaEntregaDto(string Producto, decimal Cantidad, decimal PrecioUnitario, decimal Total);

/// <summary>Nota de entrega (no fiscal) de un pedido confirmado: lo que se entrega, a quién y dónde.</summary>
public sealed record NotaEntregaDto(
    EmisorDocumentoDto Emisor, int NumeroPedido, DateTime FechaUtc, ClienteDto Cliente, string? Observaciones, DateOnly? FechaEntrega,
    string Comprobante, IReadOnlyList<RenglonNotaEntregaDto> Renglones, decimal Total);

internal static class ReglasPedido
{
    public const int ResultadosMaximos = 300;

    public static async Task<Cliente> ClienteActivoAsync(IApplicationDbContext db, Guid clienteId, CancellationToken ct)
    {
        var cliente = await db.Clientes.SingleOrDefaultAsync(c => c.Id == clienteId && c.EstaActivo, ct)
            ?? throw new NotFoundException(nameof(Cliente), clienteId);
        if (cliente.EsConsumidorFinalGenerico)
            throw new Domain.Common.DomainException("El pedido tiene que ser de un cliente identificado (no de Consumidor Final).");
        return cliente;
    }

    public static async Task<List<(Producto, decimal)>> ItemsAsync(IApplicationDbContext db, IReadOnlyList<ItemPedidoRequest> items, CancellationToken ct)
    {
        var ids = items.Select(i => i.ProductoId).Distinct().ToList();
        var productos = await db.Productos.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        return items.Select(i => (productos.TryGetValue(i.ProductoId, out var p) ? p : throw new NotFoundException(nameof(Producto), i.ProductoId), i.Cantidad))
            .ToList();
    }

    public static async Task<PedidoDto> ToDtoAsync(IApplicationDbContext db, Guid pedidoId, CancellationToken ct)
    {
        var pedido = await db.Pedidos.AsNoTracking().Include(p => p.Items).SingleOrDefaultAsync(p => p.Id == pedidoId, ct)
            ?? throw new NotFoundException(nameof(Pedido), pedidoId);
        var cliente = await db.Clientes.AsNoTracking().SingleAsync(c => c.Id == pedido.ClienteId, ct);
        var tomadoPor = await db.Usuarios.AsNoTracking().Where(u => u.Id == pedido.UsuarioId).Select(u => u.NombreCompleto).SingleOrDefaultAsync(ct) ?? "—";
        var lista = cliente.ListaPreciosId is { } listaId
            ? await db.ListasPrecios.AsNoTracking().SingleOrDefaultAsync(l => l.Id == listaId && l.EstaActivo, ct)
            : null;
        var ids = pedido.Items.Select(i => i.ProductoId).ToList();
        var productos = await db.Productos.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);

        var items = pedido.Items.OrderBy(i => i.NombreProducto).Select(i =>
        {
            var p = productos[i.ProductoId];
            var precio = lista?.PrecioPara(p).Monto ?? p.PrecioVenta.Monto;
            return new PedidoItemDto(i.ProductoId, i.NombreProducto, i.Cantidad, precio, p.PorcentajeIva, p.StockActual, p.VenderSinStock);
        }).ToList();
        var total = items.Sum(i =>
        {
            var neto = decimal.Round(i.Cantidad * i.PrecioEstimado, 2, MidpointRounding.AwayFromZero);
            return neto + decimal.Round(neto * i.PorcentajeIva / 100m, 2, MidpointRounding.AwayFromZero);
        });

        return new PedidoDto(pedido.Id, pedido.Numero, pedido.FechaUtc, cliente.Id, cliente.RazonSocial, lista?.Nombre, tomadoPor,
            pedido.Observaciones, pedido.FechaEntrega, pedido.Estado, pedido.VentaId, pedido.ConfirmadoUtc, pedido.CanceladoUtc,
            pedido.MotivoCancelacion, items, total);
    }
}

public abstract class DatosPedidoValidator<T> : AbstractValidator<T> where T : IDatosPedido
{
    protected DatosPedidoValidator()
    {
        RuleFor(x => x.ClienteId).NotEmpty().WithMessage("Elegí el cliente.");
        RuleFor(x => x.Observaciones).MaximumLength(Pedido.LongitudMaximaObservaciones);
        RuleFor(x => x.Items).NotEmpty().WithMessage("El pedido debe tener al menos un artículo.")
            .Must(i => i.Count <= Pedido.ItemsMaximos).WithMessage($"El pedido no puede superar {Pedido.ItemsMaximos} artículos.");
        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.ProductoId).NotEmpty();
            item.RuleFor(i => i.Cantidad).GreaterThan(0).LessThanOrEqualTo(100_000).PrecisionScale(18, 3, true);
        });
    }
}

public interface IDatosPedido
{
    Guid ClienteId { get; }
    IReadOnlyList<ItemPedidoRequest> Items { get; }
    string? Observaciones { get; }
    DateOnly? FechaEntrega { get; }
}

// ---------- Listado y detalle ----------

[RequierePermiso(Permisos.PedidosGestionar)]
public sealed record ObtenerPedidosQuery(EstadoPedido? Estado, string? Buscar) : IRequest<IReadOnlyList<PedidoResumenDto>>;

public sealed class ObtenerPedidosQueryHandler(IApplicationDbContext db) : IRequestHandler<ObtenerPedidosQuery, IReadOnlyList<PedidoResumenDto>>
{
    public async Task<IReadOnlyList<PedidoResumenDto>> Handle(ObtenerPedidosQuery q, CancellationToken ct)
    {
        var consulta = from p in db.Pedidos.AsNoTracking()
                       join c in db.Clientes.AsNoTracking() on p.ClienteId equals c.Id
                       select new { p, c.RazonSocial };
        if (q.Estado is { } estado)
            consulta = consulta.Where(x => x.p.Estado == estado);
        if (!string.IsNullOrWhiteSpace(q.Buscar))
        {
            var termino = q.Buscar.Trim();
            consulta = int.TryParse(termino, out var numero)
                ? consulta.Where(x => x.p.Numero == numero || x.RazonSocial.Contains(termino))
                : consulta.Where(x => x.RazonSocial.Contains(termino));
        }
        return await consulta
            .OrderByDescending(x => x.p.Numero)
            .Take(ReglasPedido.ResultadosMaximos)
            .Select(x => new PedidoResumenDto(x.p.Id, x.p.Numero, x.p.FechaUtc, x.RazonSocial, x.p.Items.Count, x.p.FechaEntrega, x.p.Estado, x.p.VentaId))
            .ToListAsync(ct);
    }
}

[RequierePermiso(Permisos.PedidosGestionar)]
public sealed record ObtenerPedidoQuery(Guid Id) : IRequest<PedidoDto>;

public sealed class ObtenerPedidoQueryHandler(IApplicationDbContext db) : IRequestHandler<ObtenerPedidoQuery, PedidoDto>
{
    public Task<PedidoDto> Handle(ObtenerPedidoQuery q, CancellationToken ct) => ReglasPedido.ToDtoAsync(db, q.Id, ct);
}

// ---------- Alta ----------

[RequierePermiso(Permisos.PedidosGestionar)]
public sealed record CrearPedidoCommand(Guid ClienteId, IReadOnlyList<ItemPedidoRequest> Items, string? Observaciones, DateOnly? FechaEntrega)
    : IRequest<PedidoDto>, IDatosPedido;

public sealed class CrearPedidoCommandValidator : DatosPedidoValidator<CrearPedidoCommand>;

public sealed class CrearPedidoCommandHandler(IApplicationDbContext db, ICurrentUserService usuarioActual, IReloj reloj)
    : IRequestHandler<CrearPedidoCommand, PedidoDto>
{
    public async Task<PedidoDto> Handle(CrearPedidoCommand r, CancellationToken ct)
    {
        var usuarioId = await UsuarioOperador.ObtenerActivoAsync(db, usuarioActual, ct);
        var cliente = await ReglasPedido.ClienteActivoAsync(db, r.ClienteId, ct);
        var items = await ReglasPedido.ItemsAsync(db, r.Items, ct);

        // Correlativo por comercio; el índice único cubre la carrera (dos altas a la vez → 409, se reintenta).
        var numero = (await db.Pedidos.MaxAsync(p => (int?)p.Numero, ct) ?? 0) + 1;
        var pedido = Pedido.Crear(numero, cliente.Id, usuarioId, reloj.AhoraUtc, r.Observaciones, r.FechaEntrega);
        pedido.FijarItems(items);
        db.Pedidos.Add(pedido);
        await db.SaveChangesAsync(ct);
        return await ReglasPedido.ToDtoAsync(db, pedido.Id, ct);
    }
}

// ---------- Edición (solo pendientes) ----------

[RequierePermiso(Permisos.PedidosGestionar)]
public sealed record ActualizarPedidoCommand(Guid Id, Guid ClienteId, IReadOnlyList<ItemPedidoRequest> Items, string? Observaciones, DateOnly? FechaEntrega)
    : IRequest<PedidoDto>, IDatosPedido;

public sealed class ActualizarPedidoCommandValidator : DatosPedidoValidator<ActualizarPedidoCommand>;

public sealed class ActualizarPedidoCommandHandler(IApplicationDbContext db) : IRequestHandler<ActualizarPedidoCommand, PedidoDto>
{
    public async Task<PedidoDto> Handle(ActualizarPedidoCommand r, CancellationToken ct)
    {
        var pedido = await db.Pedidos.Include(p => p.Items).SingleOrDefaultAsync(p => p.Id == r.Id, ct)
            ?? throw new NotFoundException(nameof(Pedido), r.Id);
        if (r.ClienteId != pedido.ClienteId)
            await ReglasPedido.ClienteActivoAsync(db, r.ClienteId, ct);
        var items = await ReglasPedido.ItemsAsync(db, r.Items, ct);

        pedido.Actualizar(r.ClienteId, r.Observaciones, r.FechaEntrega);
        pedido.FijarItems(items); // los renglones reemplazados quedan huérfanos y EF los borra (relación obligatoria)
        await db.SaveChangesAsync(ct); // RowVersion: si lo confirmaron en el medio, 409
        return await ReglasPedido.ToDtoAsync(db, pedido.Id, ct);
    }
}

// ---------- Cancelación ----------

[RequierePermiso(Permisos.PedidosGestionar)]
public sealed record CancelarPedidoCommand(Guid Id, string? Motivo) : IRequest<PedidoDto>;

public sealed class CancelarPedidoCommandValidator : AbstractValidator<CancelarPedidoCommand>
{
    public CancelarPedidoCommandValidator() => RuleFor(x => x.Motivo).MaximumLength(Pedido.LongitudMaximaObservaciones);
}

public sealed class CancelarPedidoCommandHandler(IApplicationDbContext db, IReloj reloj, RegistradorAuditoria auditoria)
    : IRequestHandler<CancelarPedidoCommand, PedidoDto>
{
    public async Task<PedidoDto> Handle(CancelarPedidoCommand r, CancellationToken ct)
    {
        var pedido = await db.Pedidos.SingleOrDefaultAsync(p => p.Id == r.Id, ct)
            ?? throw new NotFoundException(nameof(Pedido), r.Id);
        pedido.Cancelar(r.Motivo, reloj.AhoraUtc);
        auditoria.Registrar(AccionesAuditoria.PedidoCancelado, nameof(Pedido), pedido.Id,
            $"Pedido {pedido.Numero}" + (pedido.MotivoCancelacion is null ? "." : $": {pedido.MotivoCancelacion}"));
        await db.SaveChangesAsync(ct);
        return await ReglasPedido.ToDtoAsync(db, pedido.Id, ct);
    }
}

// ---------- Nota de entrega ----------

[RequierePermiso(Permisos.PedidosGestionar)]
public sealed record ObtenerNotaEntregaQuery(Guid PedidoId) : IRequest<NotaEntregaDto>;

public sealed class ObtenerNotaEntregaQueryHandler(IApplicationDbContext db, ICurrentTenantService tenant)
    : IRequestHandler<ObtenerNotaEntregaQuery, NotaEntregaDto>
{
    public async Task<NotaEntregaDto> Handle(ObtenerNotaEntregaQuery q, CancellationToken ct)
    {
        var pedido = await db.Pedidos.AsNoTracking().SingleOrDefaultAsync(p => p.Id == q.PedidoId, ct)
            ?? throw new NotFoundException(nameof(Pedido), q.PedidoId);
        if (pedido.Estado != EstadoPedido.Confirmado || pedido.VentaId is not { } ventaId)
            throw new Domain.Common.DomainException("La nota de entrega sale cuando el pedido está confirmado.");

        var venta = await db.Ventas.AsNoTracking().Include(v => v.Detalles).SingleAsync(v => v.Id == ventaId, ct);
        var cliente = await db.Clientes.AsNoTracking().SingleAsync(c => c.Id == pedido.ClienteId, ct);
        var comprobante = venta.EsFiscal
            ? $"{venta.TipoComprobante} {venta.PuntoVenta:00000}-{venta.NumeroComprobante:00000000}"
            : "Ticket interno";

        return new NotaEntregaDto(
            await EmisorDocumento.ObtenerAsync(db, tenant, ct),
            pedido.Numero,
            pedido.ConfirmadoUtc ?? venta.FechaUtc,
            ClienteMapper.ToDto(cliente),
            pedido.Observaciones,
            pedido.FechaEntrega,
            comprobante,
            venta.Detalles.OrderBy(d => d.NombreProducto)
                .Select(d => new RenglonNotaEntregaDto(d.NombreProducto, d.Cantidad, d.PrecioUnitario, d.TotalConIva)).ToList(),
            venta.TotalGeneral);
    }
}
