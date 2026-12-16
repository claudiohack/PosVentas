using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PosVentas.Application.Common.Auditoria;
using PosVentas.Application.Common.Exceptions;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Application.Features.Productos;
using PosVentas.Domain.Entities;
using PosVentas.Domain.ValueObjects;

namespace PosVentas.Application.Features.ListasPrecios;

/// <param name="PorcentajeGanancia">Null para quien no ve costos: el porcentaje revela el margen.</param>
/// <param name="Clientes">Clientes activos que la tienen asignada.</param>
public sealed record ListaPreciosDto(Guid Id, string Nombre, decimal? PorcentajeGanancia, bool EstaActivo, int Clientes);

public sealed record PrecioEnListaDto(Guid ProductoId, decimal PrecioVenta);

public sealed record ArticuloVistaListaDto(Guid Id, string Nombre, decimal PrecioPropio, decimal PrecioLista, decimal PorcentajeGananciaPropio);

/// <summary>Qué pasaría con los precios si se usa ese porcentaje, comparado con el precio propio de cada artículo.</summary>
/// <param name="Bajan">Artículos cuyo precio en la lista queda por debajo de su precio propio (margen propio mayor al de la lista).</param>
/// <param name="EjemplosQueBajan">Los que más bajan (hasta 20).</param>
public sealed record VistaPreviaListaDto(
    decimal PorcentajeGanancia, int ConCosto, int Bajan, int Suben, int Iguales, int SinCosto, IReadOnlyList<ArticuloVistaListaDto> EjemplosQueBajan);

internal static class ReglasLista
{
    public static async Task ExigirNombreLibreAsync(IApplicationDbContext db, string nombre, Guid? exceptoId, CancellationToken ct)
    {
        var limpio = nombre.Trim();
        if (await db.ListasPrecios.AnyAsync(l => l.Nombre == limpio && l.Id != exceptoId, ct))
            throw new ConflictException($"Ya existe una lista de precios llamada '{limpio}'.");
    }

    public static async Task<ListaPreciosDto> ToDtoAsync(IApplicationDbContext db, ListaPrecios l, bool conPorcentaje, CancellationToken ct) =>
        new(l.Id, l.Nombre, conPorcentaje ? l.PorcentajeGanancia : null, l.EstaActivo,
            await db.Clientes.CountAsync(c => c.ListaPreciosId == l.Id && c.EstaActivo, ct));
}

// ---------- Listado ----------

public sealed record ObtenerListasPreciosQuery(bool IncluirInactivas = false) : IRequest<IReadOnlyList<ListaPreciosDto>>;

public sealed class ObtenerListasPreciosQueryHandler(IApplicationDbContext db, ICurrentUserService usuario)
    : IRequestHandler<ObtenerListasPreciosQuery, IReadOnlyList<ListaPreciosDto>>
{
    public async Task<IReadOnlyList<ListaPreciosDto>> Handle(ObtenerListasPreciosQuery q, CancellationToken ct)
    {
        var conPorcentaje = VisibilidadCostos.PuedeVer(usuario);
        var listas = await db.ListasPrecios.AsNoTracking()
            .Where(l => q.IncluirInactivas || l.EstaActivo)
            .OrderBy(l => l.Nombre)
            .ToListAsync(ct);
        var ids = listas.Select(l => l.Id).ToList();
        var clientes = await db.Clientes.AsNoTracking()
            .Where(c => c.EstaActivo && c.ListaPreciosId != null && ids.Contains(c.ListaPreciosId.Value))
            .GroupBy(c => c.ListaPreciosId!.Value)
            .Select(g => new { g.Key, Cantidad = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Cantidad, ct);
        return listas.Select(l => new ListaPreciosDto(l.Id, l.Nombre, conPorcentaje ? l.PorcentajeGanancia : null, l.EstaActivo,
            clientes.GetValueOrDefault(l.Id))).ToList();
    }
}

// ---------- Alta y edición ----------

public sealed record CrearListaPreciosCommand(string Nombre, decimal PorcentajeGanancia) : IRequest<ListaPreciosDto>;

public sealed record ActualizarListaPreciosCommand(Guid Id, string Nombre, decimal PorcentajeGanancia) : IRequest<ListaPreciosDto>;

public sealed class CrearListaPreciosCommandValidator : AbstractValidator<CrearListaPreciosCommand>
{
    public CrearListaPreciosCommandValidator()
    {
        RuleFor(x => x.Nombre).NotEmpty().MaximumLength(ListaPrecios.LongitudMaximaNombre);
        RuleFor(x => x.PorcentajeGanancia).InclusiveBetween(0, ListaPrecios.PorcentajeMaximo).PrecisionScale(7, 2, true);
    }
}

public sealed class ActualizarListaPreciosCommandValidator : AbstractValidator<ActualizarListaPreciosCommand>
{
    public ActualizarListaPreciosCommandValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        RuleFor(x => x.Nombre).NotEmpty().MaximumLength(ListaPrecios.LongitudMaximaNombre);
        RuleFor(x => x.PorcentajeGanancia).InclusiveBetween(0, ListaPrecios.PorcentajeMaximo).PrecisionScale(7, 2, true);
    }
}

public sealed class CrearListaPreciosCommandHandler(IApplicationDbContext db, RegistradorAuditoria auditoria)
    : IRequestHandler<CrearListaPreciosCommand, ListaPreciosDto>
{
    public const int ListasMaximas = 50;

    public async Task<ListaPreciosDto> Handle(CrearListaPreciosCommand r, CancellationToken ct)
    {
        if (await db.ListasPrecios.CountAsync(ct) >= ListasMaximas)
            throw new Domain.Common.DomainException($"Se pueden tener hasta {ListasMaximas} listas de precios.");
        await ReglasLista.ExigirNombreLibreAsync(db, r.Nombre, null, ct);

        var lista = ListaPrecios.Crear(r.Nombre, r.PorcentajeGanancia);
        db.ListasPrecios.Add(lista);
        auditoria.Registrar(AccionesAuditoria.ListaPreciosCreada, nameof(ListaPrecios), lista.Id,
            $"Lista '{lista.Nombre}': costo + {RegistradorAuditoria.Cantidad(lista.PorcentajeGanancia)} %.");
        await db.SaveChangesAsync(ct);
        return new ListaPreciosDto(lista.Id, lista.Nombre, lista.PorcentajeGanancia, lista.EstaActivo, 0);
    }
}

public sealed class ActualizarListaPreciosCommandHandler(IApplicationDbContext db, RegistradorAuditoria auditoria)
    : IRequestHandler<ActualizarListaPreciosCommand, ListaPreciosDto>
{
    public async Task<ListaPreciosDto> Handle(ActualizarListaPreciosCommand r, CancellationToken ct)
    {
        var lista = await db.ListasPrecios.SingleOrDefaultAsync(l => l.Id == r.Id, ct)
            ?? throw new NotFoundException(nameof(ListaPrecios), r.Id);
        await ReglasLista.ExigirNombreLibreAsync(db, r.Nombre, lista.Id, ct);

        var antes = $"'{lista.Nombre}' costo + {RegistradorAuditoria.Cantidad(lista.PorcentajeGanancia)} %";
        lista.Actualizar(r.Nombre, r.PorcentajeGanancia);
        var ahora = $"'{lista.Nombre}' costo + {RegistradorAuditoria.Cantidad(lista.PorcentajeGanancia)} %";
        if (antes != ahora)
            auditoria.Registrar(AccionesAuditoria.ListaPreciosModificada, nameof(ListaPrecios), lista.Id, $"Antes: {antes}. Ahora: {ahora}.");
        await db.SaveChangesAsync(ct);
        return await ReglasLista.ToDtoAsync(db, lista, conPorcentaje: true, ct);
    }
}

// ---------- Baja lógica ----------

public sealed record CambiarEstadoListaPreciosCommand(Guid Id, bool Activa) : IRequest<ListaPreciosDto>;

public sealed class CambiarEstadoListaPreciosCommandHandler(IApplicationDbContext db, RegistradorAuditoria auditoria)
    : IRequestHandler<CambiarEstadoListaPreciosCommand, ListaPreciosDto>
{
    public async Task<ListaPreciosDto> Handle(CambiarEstadoListaPreciosCommand r, CancellationToken ct)
    {
        var lista = await db.ListasPrecios.SingleOrDefaultAsync(l => l.Id == r.Id, ct)
            ?? throw new NotFoundException(nameof(ListaPrecios), r.Id);

        if (r.Activa == lista.EstaActivo)
            return await ReglasLista.ToDtoAsync(db, lista, conPorcentaje: true, ct);

        if (r.Activa)
            lista.Activar();
        else
        {
            // Una lista en uso no se da de baja: esos clientes se quedarían sin saber a qué precio comprar.
            var clientes = await db.Clientes.CountAsync(c => c.ListaPreciosId == lista.Id && c.EstaActivo, ct);
            if (clientes > 0)
                throw new Domain.Common.DomainException(
                    $"La lista '{lista.Nombre}' la usan {clientes} {(clientes == 1 ? "cliente" : "clientes")}. Cambiales la lista antes de darla de baja.");
            lista.Desactivar();
        }
        auditoria.Registrar(r.Activa ? AccionesAuditoria.ListaPreciosActivada : AccionesAuditoria.ListaPreciosDesactivada,
            nameof(ListaPrecios), lista.Id, $"Lista '{lista.Nombre}'.");
        await db.SaveChangesAsync(ct);
        return await ReglasLista.ToDtoAsync(db, lista, conPorcentaje: true, ct);
    }
}

// ---------- Vista previa de un porcentaje ----------

public sealed record VistaPreviaListaQuery(decimal PorcentajeGanancia) : IRequest<VistaPreviaListaDto>;

public sealed class VistaPreviaListaQueryValidator : AbstractValidator<VistaPreviaListaQuery>
{
    public VistaPreviaListaQueryValidator() =>
        RuleFor(x => x.PorcentajeGanancia).InclusiveBetween(0, ListaPrecios.PorcentajeMaximo).PrecisionScale(7, 2, true);
}

public sealed class VistaPreviaListaQueryHandler(IApplicationDbContext db) : IRequestHandler<VistaPreviaListaQuery, VistaPreviaListaDto>
{
    private const int Ejemplos = 20;

    public async Task<VistaPreviaListaDto> Handle(VistaPreviaListaQuery q, CancellationToken ct)
    {
        var productos = await db.Productos.AsNoTracking().Where(p => p.EstaActivo)
            .Select(p => new { p.Id, p.Nombre, Costo = p.PrecioCompra.Monto, Precio = p.PrecioVenta.Monto, p.PorcentajeGanancia })
            .ToListAsync(ct);

        var conCosto = productos.Where(p => p.Costo > 0)
            .Select(p => new ArticuloVistaListaDto(p.Id, p.Nombre, p.Precio,
                ListaPrecios.PrecioPara(Money.Crear(p.Costo), Money.Crear(p.Precio), q.PorcentajeGanancia).Monto, p.PorcentajeGanancia))
            .ToList();
        var bajan = conCosto.Where(a => a.PrecioLista < a.PrecioPropio).ToList();

        return new VistaPreviaListaDto(
            q.PorcentajeGanancia,
            conCosto.Count,
            bajan.Count,
            conCosto.Count(a => a.PrecioLista > a.PrecioPropio),
            conCosto.Count(a => a.PrecioLista == a.PrecioPropio),
            productos.Count - conCosto.Count,
            bajan.OrderByDescending(a => a.PrecioPropio == 0 ? 0 : (a.PrecioPropio - a.PrecioLista) / a.PrecioPropio)
                .ThenBy(a => a.Nombre).Take(Ejemplos).ToList());
    }
}

// ---------- Precios de artículos en una lista (mostrador) ----------

public sealed record PreciosEnListaQuery(Guid ListaPreciosId, IReadOnlyList<Guid> ProductoIds) : IRequest<IReadOnlyList<PrecioEnListaDto>>;

public sealed class PreciosEnListaQueryValidator : AbstractValidator<PreciosEnListaQuery>
{
    public const int Maximo = 500;

    public PreciosEnListaQueryValidator()
    {
        RuleFor(x => x.ListaPreciosId).NotEmpty();
        RuleFor(x => x.ProductoIds).NotNull().Must(i => i.Count <= Maximo).WithMessage($"Hasta {Maximo} artículos por consulta.");
    }
}

public sealed class PreciosEnListaQueryHandler(IApplicationDbContext db) : IRequestHandler<PreciosEnListaQuery, IReadOnlyList<PrecioEnListaDto>>
{
    public async Task<IReadOnlyList<PrecioEnListaDto>> Handle(PreciosEnListaQuery q, CancellationToken ct)
    {
        var lista = await db.ListasPrecios.AsNoTracking().SingleOrDefaultAsync(l => l.Id == q.ListaPreciosId && l.EstaActivo, ct)
            ?? throw new NotFoundException(nameof(ListaPrecios), q.ListaPreciosId);
        var ids = q.ProductoIds.Distinct().ToList();
        var productos = await db.Productos.AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        return productos.Select(p => new PrecioEnListaDto(p.Id, lista.PrecioPara(p).Monto)).ToList();
    }
}
