using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PosVentas.Application.Common.Exceptions;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Domain.Entities;
using PosVentas.Domain.Enums;
using PosVentas.Domain.Fiscal;

namespace PosVentas.Application.Features.Clientes;

/// <summary>Datos del comercio que encabezan el resumen y el recibo (los mismos del comprobante).</summary>
public sealed record EmisorDocumentoDto(string Nombre, string? Cuit, string? CondicionIva, string? Domicilio);

internal static class EmisorDocumento
{
    public static async Task<EmisorDocumentoDto> ObtenerAsync(IApplicationDbContext db, ICurrentTenantService tenant, CancellationToken ct)
    {
        var c = await db.Comercios.AsNoTracking().SingleAsync(x => x.Id == tenant.TenantId, ct);
        return new EmisorDocumentoDto(c.Nombre, c.Cuit is null ? null : CuitArgentino.Formatear(c.Cuit),
            c.CondicionIva?.ToString(), c.DomicilioFiscal);
    }
}

// ---------- Resumen de cuenta (imprimible / para mandarle al cliente) ----------

/// <param name="Desde">Primer día del período (hora de la Argentina). Por defecto, 30 días atrás.</param>
/// <param name="Hasta">Último día del período, inclusive. Por defecto, hoy.</param>
public sealed record ObtenerResumenCuentaQuery(Guid ClienteId, DateOnly? Desde, DateOnly? Hasta) : IRequest<ResumenCuentaDto>;

/// <param name="SaldoAnterior">Saldo al empezar el período (el del último movimiento anterior; 0 si no hubo).</param>
/// <param name="SaldoAlCierre">Saldo al terminar el período.</param>
/// <param name="Movimientos">Del período, del más viejo al más nuevo.</param>
public sealed record ResumenCuentaDto(
    EmisorDocumentoDto Emisor,
    ClienteDto Cliente,
    DateOnly Desde,
    DateOnly Hasta,
    decimal SaldoAnterior,
    decimal SaldoAlCierre,
    IReadOnlyList<MovimientoCuentaCorrienteDto> Movimientos,
    bool Truncado,
    DateTime EmitidoUtc);

public sealed class ObtenerResumenCuentaQueryValidator : AbstractValidator<ObtenerResumenCuentaQuery>
{
    public const int DiasMaximos = 366;

    public ObtenerResumenCuentaQueryValidator()
    {
        RuleFor(x => x).Must(x => x.Desde is not { } d || x.Hasta is not { } h || d <= h)
            .WithMessage("La fecha «desde» no puede ser posterior a «hasta».");
        RuleFor(x => x).Must(x => x.Desde is not { } d || x.Hasta is not { } h || h.DayNumber - d.DayNumber < DiasMaximos)
            .WithMessage($"El período puede abarcar hasta {DiasMaximos} días.");
    }
}

public sealed class ObtenerResumenCuentaQueryHandler(IApplicationDbContext db, ICurrentTenantService tenant, IReloj reloj)
    : IRequestHandler<ObtenerResumenCuentaQuery, ResumenCuentaDto>
{
    public const int DiasPorDefecto = 30;
    private const int LimiteMovimientos = 1000;

    public async Task<ResumenCuentaDto> Handle(ObtenerResumenCuentaQuery r, CancellationToken ct)
    {
        var cliente = await db.Clientes.AsNoTracking().SingleOrDefaultAsync(c => c.Id == r.ClienteId, ct)
            ?? throw new NotFoundException(nameof(Cliente), r.ClienteId);

        var hoy = DateOnly.FromDateTime(FechaFiscal.ALocal(reloj.AhoraUtc));
        var hasta = r.Hasta ?? hoy;
        var desde = r.Desde ?? (r.Hasta ?? hoy).AddDays(-DiasPorDefecto);
        var inicioUtc = FechaFiscal.InicioDelDiaUtc(desde);
        var finUtc = FechaFiscal.InicioDelDiaUtc(hasta.AddDays(1));

        var deCliente = db.MovimientosCuentaCorriente.AsNoTracking().Where(m => m.ClienteId == cliente.Id);
        var saldoAnterior = await deCliente.Where(m => m.FechaUtc < inicioUtc)
            .OrderByDescending(m => m.FechaUtc).Select(m => (decimal?)m.SaldoResultante).FirstOrDefaultAsync(ct) ?? 0m;

        var movimientos = await deCliente.Where(m => m.FechaUtc >= inicioUtc && m.FechaUtc < finUtc)
            .OrderBy(m => m.FechaUtc)
            .Take(LimiteMovimientos + 1)
            .Select(m => new MovimientoCuentaCorrienteDto(
                m.Id, m.FechaUtc, m.Tipo, m.Monto, m.SaldoResultante, m.VentaId, m.ReciboCobranzaId, m.Descripcion))
            .ToListAsync(ct);
        var truncado = movimientos.Count > LimiteMovimientos;
        if (truncado)
            movimientos.RemoveAt(movimientos.Count - 1);

        var saldoAlCierre = truncado
            ? await deCliente.Where(m => m.FechaUtc < finUtc).OrderByDescending(m => m.FechaUtc)
                .Select(m => m.SaldoResultante).FirstAsync(ct)
            : movimientos.Count > 0 ? movimientos[^1].SaldoResultante : saldoAnterior;

        return new ResumenCuentaDto(await EmisorDocumento.ObtenerAsync(db, tenant, ct), ClienteMapper.ToDto(cliente),
            desde, hasta, saldoAnterior, saldoAlCierre, movimientos, truncado, reloj.AhoraUtc);
    }
}

// ---------- Recibo de cobranza para imprimir o mandar ----------

public sealed record ObtenerReciboCobranzaQuery(Guid ReciboId) : IRequest<ReciboImpresionDto>;

/// <param name="RegistradoPor">Nombre del usuario que registró el cobro.</param>
public sealed record ReciboImpresionDto(
    Guid Id,
    int Numero,
    DateTime FechaUtc,
    EmisorDocumentoDto Emisor,
    Guid ClienteId,
    string Cliente,
    string? DocumentoCliente,
    string? TelefonoCliente,
    MedioPago Medio,
    decimal Monto,
    decimal SaldoAnterior,
    decimal SaldoResultante,
    string RegistradoPor,
    string? Observaciones);

public sealed class ObtenerReciboCobranzaQueryHandler(IApplicationDbContext db, ICurrentTenantService tenant)
    : IRequestHandler<ObtenerReciboCobranzaQuery, ReciboImpresionDto>
{
    public async Task<ReciboImpresionDto> Handle(ObtenerReciboCobranzaQuery r, CancellationToken ct)
    {
        // Recibo de otro comercio: no visible por el filtro global → 404
        var recibo = await db.RecibosCobranza.AsNoTracking().SingleOrDefaultAsync(x => x.Id == r.ReciboId, ct)
            ?? throw new NotFoundException(nameof(ReciboCobranza), r.ReciboId);
        var cliente = await db.Clientes.AsNoTracking().SingleAsync(c => c.Id == recibo.ClienteId, ct);
        var usuario = await db.Usuarios.AsNoTracking().Where(u => u.Id == recibo.UsuarioId)
            .Select(u => u.NombreCompleto).SingleOrDefaultAsync(ct) ?? "—";

        return new ReciboImpresionDto(recibo.Id, recibo.Numero, recibo.FechaUtc, await EmisorDocumento.ObtenerAsync(db, tenant, ct),
            cliente.Id, cliente.RazonSocial, cliente.Documento, cliente.Telefono, recibo.Medio, recibo.Monto,
            recibo.SaldoAnterior, recibo.SaldoResultante, usuario, recibo.Observaciones);
    }
}
