using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PosVentas.Application.Common.Auditoria;
using PosVentas.Application.Common.Exceptions;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Application.Features.Productos;
using PosVentas.Domain.Entities;
using PosVentas.Domain.Enums;
using PosVentas.Domain.ValueObjects;

namespace PosVentas.Application.Features.ListasPrecios;

/// <param name="PorcentajeGanancia">Null para quien no ve costos: el porcentaje revela el margen.</param>
/// <param name="Clientes">Clientes activos que la tienen asignada.</param>
/// <param name="AplicaATodos">True: vale para todos los artículos. False: solo para las categorías, proveedores y artículos elegidos.</param>
public sealed record ListaPreciosDto(Guid Id, string Nombre, decimal? PorcentajeGanancia, bool EstaActivo, int Clientes,
    bool AplicaATodos, IReadOnlyList<Guid> CategoriaIds, IReadOnlyList<Guid> ProveedorIds, IReadOnlyList<ArticuloAlcanceDto> Productos);

public sealed record ArticuloAlcanceDto(Guid Id, string Nombre, string Sku);

public sealed record PrecioEnListaDto(Guid ProductoId, decimal PrecioVenta);

public sealed record ArticuloVistaListaDto(Guid Id, string Nombre, decimal PrecioPropio, decimal PrecioLista, decimal PorcentajeGananciaPropio);

/// <summary>Qué pasaría con los precios si se usa ese porcentaje, comparado con el precio propio de cada artículo.</summary>
/// <param name="Bajan">Artículos cuyo precio en la lista queda por debajo de su precio propio (margen propio mayor al de la lista).</param>
/// <param name="EjemplosQueBajan">Los que más bajan (hasta 20).</param>
/// <param name="FueraDeLista">Artículos activos que no entran en la lista: se venden a su precio propio.</param>
public sealed record VistaPreviaListaDto(
    decimal PorcentajeGanancia, int ConCosto, int Bajan, int Suben, int Iguales, int SinCosto, IReadOnlyList<ArticuloVistaListaDto> EjemplosQueBajan,
    int FueraDeLista = 0);

/// <summary>A qué artículos se aplica una lista (lo comparten el alta, la edición y la vista previa).</summary>
public interface IAlcanceLista
{
    bool AplicaATodos { get; }
    IReadOnlyList<Guid>? CategoriaIds { get; }
    IReadOnlyList<Guid>? ProveedorIds { get; }
    IReadOnlyList<Guid>? ProductoIds { get; }
}

internal static class ReglasLista
{
    public static async Task ExigirNombreLibreAsync(IApplicationDbContext db, string nombre, Guid? exceptoId, CancellationToken ct)
    {
        var limpio = nombre.Trim();
        if (await db.ListasPrecios.AnyAsync(l => l.Nombre == limpio && l.Id != exceptoId, ct))
            throw new ConflictException($"Ya existe una lista de precios llamada '{limpio}'.");
    }

    public static async Task<ListaPreciosDto> ToDtoAsync(IApplicationDbContext db, ListaPrecios l, bool conPorcentaje, CancellationToken ct) =>
        (await ToDtosAsync(db, [l], conPorcentaje,
            new Dictionary<Guid, int> { [l.Id] = await db.Clientes.CountAsync(c => c.ListaPreciosId == l.Id && c.EstaActivo, ct) }, ct))[0];

    public static async Task<IReadOnlyList<ListaPreciosDto>> ToDtosAsync(IApplicationDbContext db, IReadOnlyList<ListaPrecios> listas,
        bool conPorcentaje, IReadOnlyDictionary<Guid, int> clientes, CancellationToken ct)
    {
        var idsProductos = listas.SelectMany(l => l.Alcance).Where(a => a.Tipo == TipoAlcanceLista.Producto).Select(a => a.ReferenciaId).Distinct().ToList();
        var productos = idsProductos.Count == 0
            ? new Dictionary<Guid, ArticuloAlcanceDto>()
            : await db.Productos.AsNoTracking().Where(p => idsProductos.Contains(p.Id))
                .Select(p => new ArticuloAlcanceDto(p.Id, p.Nombre, p.Sku.Value)).ToDictionaryAsync(p => p.Id, ct);

        IReadOnlyList<Guid> De(ListaPrecios l, TipoAlcanceLista tipo) =>
            l.Alcance.Where(a => a.Tipo == tipo).Select(a => a.ReferenciaId).ToList();

        return listas.Select(l => new ListaPreciosDto(l.Id, l.Nombre, conPorcentaje ? l.PorcentajeGanancia : null, l.EstaActivo,
            clientes.GetValueOrDefault(l.Id), l.AplicaATodos,
            De(l, TipoAlcanceLista.Categoria), De(l, TipoAlcanceLista.Proveedor),
            De(l, TipoAlcanceLista.Producto).Where(productos.ContainsKey).Select(id => productos[id]).OrderBy(p => p.Nombre).ToList()))
            .ToList();
    }

    /// <summary>Lo elegido tiene que existir en el comercio (el filtro de tenant deja afuera lo de otros comercios).</summary>
    public static async Task ExigirAlcanceValidoAsync(IApplicationDbContext db, IAlcanceLista r, CancellationToken ct)
    {
        if (r.AplicaATodos) return;
        var cats = (r.CategoriaIds ?? []).Distinct().ToList();
        var provs = (r.ProveedorIds ?? []).Distinct().ToList();
        var prods = (r.ProductoIds ?? []).Distinct().ToList();
        if (cats.Count > 0 && await db.Categorias.CountAsync(c => cats.Contains(c.Id), ct) != cats.Count)
            throw new Domain.Common.DomainException("Alguna de las categorías elegidas no existe.");
        if (provs.Count > 0 && await db.Proveedores.CountAsync(p => provs.Contains(p.Id), ct) != provs.Count)
            throw new Domain.Common.DomainException("Alguno de los proveedores elegidos no existe.");
        if (prods.Count > 0 && await db.Productos.CountAsync(p => prods.Contains(p.Id), ct) != prods.Count)
            throw new Domain.Common.DomainException("Alguno de los artículos elegidos no existe.");
    }

    /// <summary>Para la auditoría: "todos los artículos" o "2 categorías, 1 proveedor y 3 artículos".</summary>
    public static string DescribirAlcance(ListaPrecios l)
    {
        if (l.AplicaATodos) return "todos los artículos";
        string Parte(TipoAlcanceLista t, string uno, string varios)
        {
            var n = l.Alcance.Count(a => a.Tipo == t);
            return n == 0 ? "" : $"{n} {(n == 1 ? uno : varios)}";
        }
        var partes = new[] { Parte(TipoAlcanceLista.Categoria, "categoría", "categorías"), Parte(TipoAlcanceLista.Proveedor, "proveedor", "proveedores"),
            Parte(TipoAlcanceLista.Producto, "artículo", "artículos") }.Where(p => p.Length > 0).ToArray();
        return partes.Length == 1 ? partes[0] : string.Join(", ", partes[..^1]) + " y " + partes[^1];
    }
}

public abstract class AlcanceListaValidator<T> : AbstractValidator<T> where T : IAlcanceLista
{
    protected AlcanceListaValidator()
    {
        RuleFor(x => x).Must(x => x.AplicaATodos || (x.CategoriaIds?.Count ?? 0) + (x.ProveedorIds?.Count ?? 0) + (x.ProductoIds?.Count ?? 0) > 0)
            .WithName("Alcance").WithMessage("Elegí al menos una categoría, un proveedor o un artículo, o aplicá la lista a todos los artículos.");
        RuleFor(x => x).Must(x => (x.CategoriaIds?.Count ?? 0) + (x.ProveedorIds?.Count ?? 0) + (x.ProductoIds?.Count ?? 0) <= ListaPrecios.AlcanceMaximo)
            .WithName("Alcance").WithMessage($"Una lista admite hasta {ListaPrecios.AlcanceMaximo} categorías, proveedores y artículos elegidos.");
    }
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
        return await ReglasLista.ToDtosAsync(db, listas, conPorcentaje, clientes, ct);
    }
}

// ---------- Alta y edición ----------

/// <param name="AplicaATodos">True (lo de siempre): todos los artículos. False: solo las categorías, proveedores y artículos elegidos.</param>
public sealed record CrearListaPreciosCommand(string Nombre, decimal PorcentajeGanancia, bool AplicaATodos = true,
    IReadOnlyList<Guid>? CategoriaIds = null, IReadOnlyList<Guid>? ProveedorIds = null, IReadOnlyList<Guid>? ProductoIds = null)
    : IRequest<ListaPreciosDto>, IAlcanceLista;

public sealed record ActualizarListaPreciosCommand(Guid Id, string Nombre, decimal PorcentajeGanancia, bool AplicaATodos = true,
    IReadOnlyList<Guid>? CategoriaIds = null, IReadOnlyList<Guid>? ProveedorIds = null, IReadOnlyList<Guid>? ProductoIds = null)
    : IRequest<ListaPreciosDto>, IAlcanceLista;

public sealed class CrearListaPreciosCommandValidator : AlcanceListaValidator<CrearListaPreciosCommand>
{
    public CrearListaPreciosCommandValidator()
    {
        RuleFor(x => x.Nombre).NotEmpty().MaximumLength(ListaPrecios.LongitudMaximaNombre);
        RuleFor(x => x.PorcentajeGanancia).InclusiveBetween(0, ListaPrecios.PorcentajeMaximo).PrecisionScale(7, 2, true);
    }
}

public sealed class ActualizarListaPreciosCommandValidator : AlcanceListaValidator<ActualizarListaPreciosCommand>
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
        await ReglasLista.ExigirAlcanceValidoAsync(db, r, ct);

        var lista = ListaPrecios.Crear(r.Nombre, r.PorcentajeGanancia);
        lista.FijarAlcance(r.AplicaATodos, r.CategoriaIds, r.ProveedorIds, r.ProductoIds);
        db.ListasPrecios.Add(lista);
        auditoria.Registrar(AccionesAuditoria.ListaPreciosCreada, nameof(ListaPrecios), lista.Id,
            $"Lista '{lista.Nombre}': costo + {RegistradorAuditoria.Cantidad(lista.PorcentajeGanancia)} %, para {ReglasLista.DescribirAlcance(lista)}.");
        await db.SaveChangesAsync(ct);
        return await ReglasLista.ToDtoAsync(db, lista, conPorcentaje: true, ct);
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
        await ReglasLista.ExigirAlcanceValidoAsync(db, r, ct);

        string Describir() => $"'{lista.Nombre}' costo + {RegistradorAuditoria.Cantidad(lista.PorcentajeGanancia)} %, para {ReglasLista.DescribirAlcance(lista)}";
        var alcanceAntes = lista.Alcance.Select(a => (a.Tipo, a.ReferenciaId)).ToHashSet();
        var antes = Describir();
        lista.Actualizar(r.Nombre, r.PorcentajeGanancia);
        lista.FijarAlcance(r.AplicaATodos, r.CategoriaIds, r.ProveedorIds, r.ProductoIds);
        var ahora = Describir();
        // Mismas cantidades pero otros elegidos: también queda registrado
        if (antes == ahora && !alcanceAntes.SetEquals(lista.Alcance.Select(a => (a.Tipo, a.ReferenciaId))))
            ahora += " (cambiaron los elegidos)";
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

public sealed record VistaPreviaListaQuery(decimal PorcentajeGanancia, bool AplicaATodos = true,
    IReadOnlyList<Guid>? CategoriaIds = null, IReadOnlyList<Guid>? ProveedorIds = null, IReadOnlyList<Guid>? ProductoIds = null)
    : IRequest<VistaPreviaListaDto>, IAlcanceLista;

public sealed class VistaPreviaListaQueryValidator : AlcanceListaValidator<VistaPreviaListaQuery>
{
    public VistaPreviaListaQueryValidator() =>
        RuleFor(x => x.PorcentajeGanancia).InclusiveBetween(0, ListaPrecios.PorcentajeMaximo).PrecisionScale(7, 2, true);
}

public sealed class VistaPreviaListaQueryHandler(IApplicationDbContext db) : IRequestHandler<VistaPreviaListaQuery, VistaPreviaListaDto>
{
    private const int Ejemplos = 20;

    public async Task<VistaPreviaListaDto> Handle(VistaPreviaListaQuery q, CancellationToken ct)
    {
        var cats = q.CategoriaIds ?? [];
        var provs = q.ProveedorIds ?? [];
        var prods = q.ProductoIds ?? [];
        var activos = await db.Productos.AsNoTracking().Where(p => p.EstaActivo)
            .Select(p => new { p.Id, p.Nombre, p.CategoriaId, p.ProveedorId, Costo = p.PrecioCompra.Monto, Precio = p.PrecioVenta.Monto, p.PorcentajeGanancia })
            .ToListAsync(ct);
        // Misma regla que ListaPrecios.Incluye, sobre una lista todavía no guardada
        var productos = q.AplicaATodos
            ? activos
            : activos.Where(p => cats.Contains(p.CategoriaId) || provs.Contains(p.ProveedorId) || prods.Contains(p.Id)).ToList();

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
                .ThenBy(a => a.Nombre).Take(Ejemplos).ToList(),
            activos.Count - productos.Count);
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
