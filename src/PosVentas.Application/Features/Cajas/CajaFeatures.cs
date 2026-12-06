using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PosVentas.Application.Common.Auditoria;
using PosVentas.Application.Common.Exceptions;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Application.Common.Security;
using PosVentas.Domain.Common;
using PosVentas.Domain.Entities;
using PosVentas.Domain.Seguridad;
using PosVentas.Domain.Enums;

namespace PosVentas.Application.Features.Cajas;

// ---------- Mi caja: la caja abierta del usuario actual ----------

/// <summary>La caja abierta del usuario que consulta (null si no tiene una abierta).</summary>
public sealed record ObtenerMiCajaQuery : IRequest<MiCajaDto>;

public sealed class ObtenerMiCajaQueryHandler(IApplicationDbContext db, ICurrentUserService usuarioActual)
    : IRequestHandler<ObtenerMiCajaQuery, MiCajaDto>
{
    public async Task<MiCajaDto> Handle(ObtenerMiCajaQuery request, CancellationToken cancellationToken)
    {
        var usuarioId = await UsuarioOperador.ObtenerActivoAsync(db, usuarioActual, cancellationToken);
        var sesion = await db.CajaSesiones.AsNoTracking().Include(s => s.Caja)
            .SingleOrDefaultAsync(s => s.EnCurso && s.UsuarioAperturaId == usuarioId, cancellationToken);
        return new MiCajaDto(sesion is null ? null : CajaMapper.ToDto(sesion, sesion.Caja!.Nombre));
    }
}

// ---------- Cajas abiertas de todos los usuarios (Administrador / quien puede cerrar cajas ajenas) ----------

[RequierePermiso(Permisos.CajaCerrar)]
public sealed record ObtenerCajasAbiertasQuery : IRequest<IReadOnlyList<CajaAbiertaDto>>;

public sealed class ObtenerCajasAbiertasQueryHandler(IApplicationDbContext db)
    : IRequestHandler<ObtenerCajasAbiertasQuery, IReadOnlyList<CajaAbiertaDto>>
{
    public async Task<IReadOnlyList<CajaAbiertaDto>> Handle(ObtenerCajasAbiertasQuery request, CancellationToken cancellationToken)
    {
        var abiertas = await db.CajaSesiones.AsNoTracking().Include(s => s.Caja)
            .Where(s => s.EnCurso)
            .OrderBy(s => s.FechaAperturaUtc)
            .ToListAsync(cancellationToken);

        var ids = abiertas.Select(s => s.UsuarioAperturaId).Distinct().ToList();
        var usuarios = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, cancellationToken);

        return abiertas.Select(s => new CajaAbiertaDto(
                CajaMapper.ToDto(s, s.Caja!.Nombre),
                usuarios.GetValueOrDefault(s.UsuarioAperturaId, "—"),
                s.CantidadVentas,
                s.TotalVendido))
            .ToList();
    }
}

// ---------- Apertura ----------

/// <summary>El usuario actual abre su caja con el fondo inicial indicado.</summary>
public sealed record AbrirCajaCommand(decimal MontoApertura) : IRequest<SesionCajaDto>;

public sealed class AbrirCajaCommandValidator : AbstractValidator<AbrirCajaCommand>
{
    public AbrirCajaCommandValidator()
    {
        RuleFor(x => x.MontoApertura).GreaterThanOrEqualTo(0).LessThanOrEqualTo(1_000_000_000m).PrecisionScale(18, 2, true);
    }
}

public sealed class AbrirCajaCommandHandler(IApplicationDbContext db, ICurrentUserService usuarioActual, RegistradorAuditoria auditoria)
    : IRequestHandler<AbrirCajaCommand, SesionCajaDto>
{
    public async Task<SesionCajaDto> Handle(AbrirCajaCommand request, CancellationToken cancellationToken)
    {
        var usuarioId = await UsuarioOperador.ObtenerActivoAsync(db, usuarioActual, cancellationToken);

        // Un índice único filtrado lo garantiza ante carreras; esto da un mensaje claro en el caso normal.
        if (await db.CajaSesiones.AnyAsync(s => s.EnCurso && s.UsuarioAperturaId == usuarioId, cancellationToken))
            throw new DomainException("Ya tenés tu caja abierta: seguí con ella o cerrala antes de abrir otra.");

        var caja = await db.Cajas.Where(c => c.EstaActivo).OrderBy(c => c.Nombre).FirstOrDefaultAsync(cancellationToken)
            ?? throw new DomainException("El comercio no tiene una caja activa.");

        var sesion = CajaSesion.Abrir(caja, usuarioId, request.MontoApertura);
        db.CajaSesiones.Add(sesion);
        auditoria.Registrar(AccionesAuditoria.CajaAbierta, nameof(CajaSesion), sesion.Id,
            $"Caja abierta con {RegistradorAuditoria.Importe(sesion.MontoApertura)}.");
        await db.SaveChangesAsync(cancellationToken);

        return CajaMapper.ToDto(sesion, caja.Nombre);
    }
}

// ---------- Resumen / vista previa del arqueo ----------

/// <summary>Resumen de una caja: la propia, o cualquiera para quien puede ver y cerrar cajas ajenas.</summary>
public sealed record ObtenerResumenSesionQuery(Guid SesionId) : IRequest<ResumenSesionDto>;

public sealed class ObtenerResumenSesionQueryHandler(IApplicationDbContext db, ICurrentUserService usuarioActual)
    : IRequestHandler<ObtenerResumenSesionQuery, ResumenSesionDto>
{
    public async Task<ResumenSesionDto> Handle(ObtenerResumenSesionQuery request, CancellationToken cancellationToken)
    {
        var sesion = await db.CajaSesiones.AsNoTracking()
            .Include(s => s.Caja)
            .SingleOrDefaultAsync(s => s.Id == request.SesionId, cancellationToken)
            ?? throw new NotFoundException("Sesión de caja", request.SesionId);
        AccesoCaja.ExigirPropiaOSupervisor(sesion, usuarioActual, "ver");

        return await ResumenSesionBuilder.ConstruirAsync(db, sesion, cancellationToken);
    }
}

// ---------- Cierre con arqueo ----------

/// <summary>Cierra una caja con arqueo: la propia, o cualquiera para quien puede ver y cerrar cajas ajenas.</summary>
public sealed record CerrarCajaCommand(Guid SesionId, decimal MontoCierreReal, string? Observaciones) : IRequest<ResumenSesionDto>;

public sealed class CerrarCajaCommandValidator : AbstractValidator<CerrarCajaCommand>
{
    public CerrarCajaCommandValidator()
    {
        RuleFor(x => x.SesionId).NotEmpty();
        RuleFor(x => x.MontoCierreReal).GreaterThanOrEqualTo(0).LessThanOrEqualTo(1_000_000_000m).PrecisionScale(18, 2, true);
        RuleFor(x => x.Observaciones).MaximumLength(500);
    }
}

public sealed class CerrarCajaCommandHandler(IApplicationDbContext db, ICurrentUserService usuarioActual, RegistradorAuditoria auditoria)
    : IRequestHandler<CerrarCajaCommand, ResumenSesionDto>
{
    public async Task<ResumenSesionDto> Handle(CerrarCajaCommand request, CancellationToken cancellationToken)
    {
        var usuarioId = await UsuarioOperador.ObtenerActivoAsync(db, usuarioActual, cancellationToken);

        var sesion = await db.CajaSesiones
            .Include(s => s.Caja)
            .SingleOrDefaultAsync(s => s.Id == request.SesionId, cancellationToken)
            ?? throw new NotFoundException("Sesión de caja", request.SesionId);
        AccesoCaja.ExigirPropiaOSupervisor(sesion, usuarioActual, "cerrar");

        var efectivoCobrado = await ResumenSesionBuilder.TotalEfectivoAsync(db, sesion.Id, cancellationToken);

        sesion.Cerrar(sesion.Caja!, usuarioId, efectivoCobrado, request.MontoCierreReal, request.Observaciones);

        var diferencia = sesion.DiferenciaArqueo ?? 0m;
        var arqueo = diferencia switch
        {
            > 0 => $"sobrante de {RegistradorAuditoria.Importe(diferencia)}",
            < 0 => $"faltante de {RegistradorAuditoria.Importe(-diferencia)}",
            _ => "sin diferencias"
        };
        var deOtro = sesion.EsDe(usuarioId) ? string.Empty
            : $" de {await db.Usuarios.Where(u => u.Id == sesion.UsuarioAperturaId).Select(u => u.NombreCompleto).SingleAsync(cancellationToken)}";
        auditoria.Registrar(AccionesAuditoria.CajaCerrada, nameof(CajaSesion), sesion.Id,
            $"Caja{deOtro} cerrada. Esperado en efectivo: {RegistradorAuditoria.Importe(sesion.MontoCierreSistema ?? 0m)}; " +
            $"contado: {RegistradorAuditoria.Importe(request.MontoCierreReal)}; {arqueo}." +
            (string.IsNullOrWhiteSpace(request.Observaciones) ? string.Empty : $" Observaciones: {request.Observaciones.Trim()}"));
        await db.SaveChangesAsync(cancellationToken);

        return await ResumenSesionBuilder.ConstruirAsync(db, sesion, cancellationToken);
    }
}

// ---------- Apoyo ----------

internal static class CajaMapper
{
    public static SesionCajaDto ToDto(CajaSesion s, string nombreCaja) =>
        new(s.Id, s.CajaId, nombreCaja, s.UsuarioAperturaId, s.FechaAperturaUtc, s.MontoApertura, s.EnCurso);
}

internal static class ResumenSesionBuilder
{
    public static async Task<decimal> TotalEfectivoAsync(IApplicationDbContext db, Guid sesionId, CancellationToken ct) =>
        await db.MovimientosCaja
            .Where(m => m.CajaSesionId == sesionId && m.Medio == MedioPago.Efectivo)
            .SumAsync(m => (decimal?)m.Monto, ct) ?? 0m;

    public static async Task<ResumenSesionDto> ConstruirAsync(IApplicationDbContext db, CajaSesion sesion, CancellationToken ct)
    {
        // Ingresos (ventas + cobranzas) por medio. Los pagos a proveedores se informan aparte.
        var porMedio = await db.MovimientosCaja.AsNoTracking()
            .Where(m => m.CajaSesionId == sesion.Id
                        && m.Tipo != TipoMovimientoCaja.PagoProveedor && m.Tipo != TipoMovimientoCaja.DevolucionAnulacion)
            .GroupBy(m => m.Medio)
            .Select(g => new { Medio = g.Key, Total = g.Sum(m => m.Monto) })
            .ToListAsync(ct);

        // Dinero que ingresó a la caja (ventas + cobranzas), por medio. La cuenta corriente no es dinero.
        var totales = Enum.GetValues<MedioPago>()
            .Where(m => m != MedioPago.CuentaCorriente)
            .Select(m => new TotalPorMedioDto(m, porMedio.SingleOrDefault(x => x.Medio == m)?.Total ?? 0m))
            .ToList();

        var ventasACredito = await db.VentaPagos.AsNoTracking()
            .Where(p => p.Medio == MedioPago.CuentaCorriente)
            .Join(db.Ventas.Where(v => v.CajaSesionId == sesion.Id), p => p.VentaId, v => v.Id, (p, _) => p.Monto)
            .SumAsync(m => (decimal?)m, ct) ?? 0m;

        // Neto en efectivo: cobros menos pagos a proveedores en efectivo.
        var efectivoNeto = await TotalEfectivoAsync(db, sesion.Id, ct);

        var resultado = sesion.DiferenciaArqueo switch
        {
            null => null,
            > 0 => "Sobrante",
            < 0 => "Faltante",
            _ => "Exacto"
        };

        return new ResumenSesionDto(
            sesion.Id,
            sesion.CajaId,
            sesion.Caja?.Nombre ?? string.Empty,
            sesion.EnCurso,
            sesion.FechaAperturaUtc,
            sesion.FechaCierreUtc,
            sesion.MontoApertura,
            sesion.CantidadVentas,
            sesion.TotalVendido,
            ventasACredito,
            sesion.CantidadCobranzas,
            sesion.TotalCobranzas,
            sesion.CantidadPagosProveedores,
            sesion.TotalPagosProveedores,
            sesion.CantidadDevoluciones,
            sesion.TotalDevoluciones,
            totales,
            sesion.MontoCierreSistema ?? sesion.MontoApertura + efectivoNeto,
            sesion.MontoCierreReal,
            sesion.DiferenciaArqueo,
            resultado,
            sesion.Observaciones);
    }
}

/// <summary>Caja por usuario: quién puede ver, cerrar y operar cada caja.</summary>
internal static class AccesoCaja
{
    /// <summary>Ver o cerrar: la propia, o cualquiera con el permiso de ver y cerrar cajas de otros usuarios.</summary>
    public static void ExigirPropiaOSupervisor(CajaSesion sesion, ICurrentUserService usuarioActual, string accion)
    {
        if (usuarioActual.UsuarioId is { } id && sesion.EsDe(id))
            return;
        if (!usuarioActual.TienePermiso(Permisos.CajaCerrar))
            throw new AccesoDenegadoException($"Solo podés {accion} tu propia caja.");
    }

    /// <summary>
    /// Vender, cobrar, pagar o devolver dinero: solo desde la caja propia y abierta. Así cada usuario rinde su caja.
    /// </summary>
    public static async Task<CajaSesion> PropiaAbiertaAsync(IApplicationDbContext db, Guid sesionId, Guid usuarioId, CancellationToken ct)
    {
        var sesion = await db.CajaSesiones.SingleOrDefaultAsync(s => s.Id == sesionId, ct)
            ?? throw new NotFoundException("Sesión de caja", sesionId);
        if (!sesion.EsDe(usuarioId))
            throw new AccesoDenegadoException("Solo podés operar con tu propia caja.");
        if (!sesion.EnCurso)
            throw new DomainException("Tu caja está cerrada: abrila de nuevo para seguir operando.");
        return sesion;
    }

    /// <summary>La caja abierta del usuario, o null si no tiene.</summary>
    public static Task<CajaSesion?> PropiaAbiertaOVaciaAsync(IApplicationDbContext db, Guid usuarioId, CancellationToken ct) =>
        db.CajaSesiones.SingleOrDefaultAsync(s => s.EnCurso && s.UsuarioAperturaId == usuarioId, ct);
}

/// <summary>
/// Obtiene el usuario del JWT y confirma que siga activo en su comercio
/// (un token vigente de un usuario dado de baja no puede operar caja ni vender).
/// </summary>
internal static class UsuarioOperador
{
    public static async Task<Guid> ObtenerActivoAsync(IApplicationDbContext db, ICurrentUserService usuarioActual, CancellationToken ct)
    {
        var usuarioId = usuarioActual.UsuarioId
            ?? throw new TenantAccessException("No hay un usuario autenticado.");

        var activo = await db.Usuarios.AnyAsync(u => u.Id == usuarioId && u.EstaActivo, ct);
        if (!activo)
            throw new TenantAccessException("El usuario no está activo en este comercio.");

        return usuarioId;
    }
}
