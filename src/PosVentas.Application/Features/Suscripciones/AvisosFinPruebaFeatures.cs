using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Application.Features.Auth;
using PosVentas.Domain.Entities;
using PosVentas.Domain.Seguridad;

namespace PosVentas.Application.Features.Suscripciones;

/// <summary>
/// Proceso programado (lo dispara un servicio en segundo plano de la API, no un usuario): manda por mail los avisos
/// de fin de la prueba gratuita (7 días y 1 día antes) a los Administradores de cada comercio. Devuelve cuántos
/// comercios fueron avisados. Cada aviso queda registrado en la suscripción, así nunca se repite.
/// </summary>
public sealed record EnviarAvisosFinPruebaCommand : IRequest<int>;

public sealed class EnviarAvisosFinPruebaCommandHandler(
    IApplicationDbContext db, ICurrentTenantService tenant, IEmailSender correo, IMercadoPagoService mercadoPago, IReloj reloj,
    IOptions<RegistroOptions> registro, IOptions<MercadoPagoOptions> opcionesMercadoPago,
    ILogger<EnviarAvisosFinPruebaCommandHandler> logger)
    : IRequestHandler<EnviarAvisosFinPruebaCommand, int>
{
    public async Task<int> Handle(EnviarAvisosFinPruebaCommand r, CancellationToken ct)
    {
        if (!correo.Habilitado)
            return 0;

        var ahora = reloj.AhoraUtc;
        var hasta = ahora.AddDays(Suscripcion.DiasAvisoFinPrueba.Max());

        // Suscripciones y comercios no son entidades de tenant: la consulta abarca a todos los comercios
        var candidatos = await db.Suscripciones
            .Where(s => s.EnPrueba && s.VenceUtc >= ahora && s.VenceUtc <= hasta)
            .Join(db.Comercios.Where(c => c.EstaActivo && !c.EsPlataforma),
                s => s.ComercioId, c => c.Id, (s, c) => new { Suscripcion = s, c.Nombre })
            .ToListAsync(ct);

        var avisados = 0;
        foreach (var candidato in candidatos)
        {
            var suscripcion = candidato.Suscripcion;
            if (suscripcion.AvisoFinPruebaPendienteEn(ahora) is not { } dias)
                continue;

            // Los usuarios sí son del comercio: como en el login, se fija el tenant antes de consultarlos
            // (el filtro global se evalúa en cada consulta, así nunca se mezclan comercios).
            tenant.EstablecerTenant(suscripcion.ComercioId);
            var administradores = await db.Usuarios.AsNoTracking()
                .Where(u => u.EstaActivo && u.Email != null && u.Rol!.CodigoSistema == RolesSistema.Administrador)
                .Select(u => new { u.NombreCompleto, Email = u.Email! })
                .ToListAsync(ct);

            if (administradores.Count == 0)
            {
                logger.LogInformation("El comercio {ComercioId} no tiene un Administrador con email: no se le avisa el fin de la prueba.",
                    suscripcion.ComercioId);
            }
            else
            {
                try
                {
                    foreach (var admin in administradores)
                    {
                        var (asunto, html, texto) = PlantillasCorreo.AvisoFinPrueba(admin.NombreCompleto, candidato.Nombre,
                            suscripcion.VenceUtc, ahora, dias, registro.Value.UrlPublica.TrimEnd('/'), registro.Value.Contacto,
                            pagoDisponible: mercadoPago.Habilitado, opcionesMercadoPago.Value.AvisoNoDisponible);
                        await correo.EnviarAsync(admin.Email, asunto, html, texto, ct);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Sin registrar: se reintenta en la próxima pasada
                    logger.LogWarning(ex, "No se pudo enviar el aviso de fin de prueba ({Dias} días) del comercio {ComercioId}.",
                        dias, suscripcion.ComercioId);
                    continue;
                }
                avisados++;
            }

            suscripcion.RegistrarAvisoFinPrueba(dias);
            await db.SaveChangesAsync(ct); // de a uno: un fallo posterior no hace reenviar los ya mandados
        }
        return avisados;
    }
}
