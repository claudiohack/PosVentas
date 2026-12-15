using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PosVentas.Application.Common.Exceptions;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Domain.Entities;

namespace PosVentas.Application.Features.Reportes;

// Reportes por cliente. Como el resto: solo ventas vigentes del período y DbSets con filtro global de tenant.

// ---------- Ranking de clientes ----------

/// <summary>
/// Clientes que más compraron en el período, por monto (con IVA). El consumidor final sin identificar no entra en el
/// ranking: se informa aparte, porque agrupa a todos los que no se identificaron.
/// </summary>
public sealed record GetRankingClientesQuery(DateOnly? Desde, DateOnly? Hasta, int Top = 20)
    : IRequest<RankingClientesDto>, IConsultaPorPeriodo;

public sealed class GetRankingClientesQueryValidator : AbstractValidator<GetRankingClientesQuery>
{
    public GetRankingClientesQueryValidator()
    {
        Include(new PeriodoValidator());
        RuleFor(x => x.Top).InclusiveBetween(1, 200);
    }
}

public sealed class GetRankingClientesQueryHandler(IApplicationDbContext db)
    : IRequestHandler<GetRankingClientesQuery, RankingClientesDto>
{
    public async Task<RankingClientesDto> Handle(GetRankingClientesQuery request, CancellationToken ct)
    {
        var periodo = Periodo.De(request);
        var ventas = db.VentasDel(periodo).AsNoTracking();

        var porCliente = await ventas
            .GroupBy(v => v.ClienteId)
            .Select(g => new
            {
                ClienteId = g.Key,
                Compras = g.Count(),
                Total = g.Sum(v => v.TotalGeneral),
                Neto = g.Sum(v => v.TotalNetoGravado + v.TotalNetoNoGravado),
                Ultima = g.Max(v => v.FechaUtc)
            })
            .ToListAsync(ct);

        var costos = await (
                from d in db.VentaDetalles
                join v in ventas on d.VentaId equals v.Id
                group d by v.ClienteId into g
                select new { ClienteId = g.Key, Costo = g.Sum(d => d.Cantidad * d.CostoUnitario) })
            .ToDictionaryAsync(x => x.ClienteId, x => x.Costo, ct);

        var ids = porCliente.Select(c => c.ClienteId).ToList();
        var clientes = await db.Clientes.AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Select(c => new { c.Id, c.RazonSocial, c.Documento, c.EsConsumidorFinalGenerico })
            .ToDictionaryAsync(c => c.Id, ct);

        var totalPeriodo = porCliente.Sum(c => c.Total);
        var genericos = porCliente.Where(c => clientes.GetValueOrDefault(c.ClienteId)?.EsConsumidorFinalGenerico == true).ToList();

        var filas = porCliente
            .Where(c => clientes.GetValueOrDefault(c.ClienteId)?.EsConsumidorFinalGenerico != true)
            .OrderByDescending(c => c.Total).ThenByDescending(c => c.Ultima)
            .Take(request.Top)
            .Select((c, i) =>
            {
                var cliente = clientes.GetValueOrDefault(c.ClienteId);
                var margen = c.Neto - costos.GetValueOrDefault(c.ClienteId);
                return new ClienteRankingDto(i + 1, c.ClienteId, cliente?.RazonSocial ?? "(cliente eliminado)", cliente?.Documento,
                    c.Compras, Consultas.Pesos(c.Total), Consultas.Pesos(c.Neto), Consultas.Pesos(margen),
                    Consultas.Porcentaje(c.Total, totalPeriodo), c.Ultima);
            })
            .ToList();

        return new RankingClientesDto(periodo.ToDto(), filas,
            genericos.Sum(c => c.Compras), Consultas.Pesos(genericos.Sum(c => c.Total)), Consultas.Pesos(totalPeriodo));
    }
}

// ---------- Quién compró un artículo ----------

/// <summary>
/// Clientes que compraron un artículo en el período: un resumen por cliente (unidades, importe, primera y última
/// compra) y el detalle de cada venta, la más reciente primero.
/// </summary>
public sealed record GetCompradoresProductoQuery(Guid ProductoId, DateOnly? Desde, DateOnly? Hasta)
    : IRequest<CompradoresProductoDto>, IConsultaPorPeriodo;

public sealed class GetCompradoresProductoQueryValidator : AbstractValidator<GetCompradoresProductoQuery>
{
    public GetCompradoresProductoQueryValidator()
    {
        Include(new PeriodoValidator());
        RuleFor(x => x.ProductoId).NotEmpty();
    }
}

public sealed class GetCompradoresProductoQueryHandler(IApplicationDbContext db)
    : IRequestHandler<GetCompradoresProductoQuery, CompradoresProductoDto>
{
    /// <summary>Tope del detalle por venta; el resumen por cliente siempre incluye todo el período.</summary>
    public const int LimiteOperaciones = 500;

    public async Task<CompradoresProductoDto> Handle(GetCompradoresProductoQuery request, CancellationToken ct)
    {
        var periodo = Periodo.De(request);

        // Un artículo de otro comercio no existe para este (404). Los dados de baja se pueden consultar.
        var producto = await db.Productos.AsNoTracking()
            .Where(p => p.Id == request.ProductoId)
            .Select(p => new { p.Id, p.Nombre, p.Sku })
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(Producto), request.ProductoId);

        var renglones =
            from d in db.VentaDetalles.AsNoTracking()
            join v in db.VentasDel(periodo) on d.VentaId equals v.Id
            where d.ProductoId == producto.Id
            select new { d, v };

        var porCliente = await renglones
            .GroupBy(x => x.v.ClienteId)
            .Select(g => new
            {
                ClienteId = g.Key,
                Unidades = g.Sum(x => x.d.Cantidad),
                Total = g.Sum(x => x.d.Subtotal + x.d.MontoIva),
                Compras = g.Select(x => x.v.Id).Distinct().Count(),
                Primera = g.Min(x => x.v.FechaUtc),
                Ultima = g.Max(x => x.v.FechaUtc)
            })
            .ToListAsync(ct);

        var operaciones = await renglones
            .OrderByDescending(x => x.v.FechaUtc)
            .Take(LimiteOperaciones + 1)
            .Select(x => new
            {
                VentaId = x.v.Id, x.v.FechaUtc, x.v.ClienteId, x.d.Cantidad, x.d.PrecioUnitario,
                Total = x.d.Subtotal + x.d.MontoIva
            })
            .ToListAsync(ct);

        var ids = porCliente.Select(c => c.ClienteId).ToList();
        var clientes = await db.Clientes.AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Select(c => new { c.Id, c.RazonSocial, c.Documento, c.EsConsumidorFinalGenerico })
            .ToDictionaryAsync(c => c.Id, ct);
        string Nombre(Guid id) => clientes.GetValueOrDefault(id)?.RazonSocial ?? "(cliente eliminado)";

        var resumen = porCliente
            .OrderByDescending(c => c.Unidades).ThenByDescending(c => c.Ultima)
            .Select(c => new CompradorDto(c.ClienteId, Nombre(c.ClienteId), clientes.GetValueOrDefault(c.ClienteId)?.Documento,
                clientes.GetValueOrDefault(c.ClienteId)?.EsConsumidorFinalGenerico == true,
                c.Unidades, Consultas.Pesos(c.Total), c.Compras, c.Primera, c.Ultima))
            .ToList();

        var detalle = operaciones.Take(LimiteOperaciones)
            .Select(o => new CompraDeProductoDto(o.VentaId, o.FechaUtc, o.ClienteId, Nombre(o.ClienteId), o.Cantidad,
                o.PrecioUnitario, Consultas.Pesos(o.Total)))
            .ToList();

        return new CompradoresProductoDto(periodo.ToDto(), producto.Id, producto.Nombre, producto.Sku.Value,
            porCliente.Sum(c => c.Unidades), Consultas.Pesos(porCliente.Sum(c => c.Total)),
            resumen, detalle, operaciones.Count > LimiteOperaciones);
    }
}
