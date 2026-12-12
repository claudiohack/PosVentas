using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PosVentas.Application.Common.Auditoria;
using PosVentas.Application.Common.Exceptions;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Domain.Entities;

namespace PosVentas.Application.Features.Auth;

// ---------- "Olvidé mi contraseña": pedido del enlace ----------

/// <summary>
/// Pide el enlace para elegir una contraseña nueva. Siempre responde lo mismo, exista o no la cuenta: así no se
/// puede averiguar qué emails están registrados. Tampoco por el tiempo de respuesta: acá solo se encola, y todo lo que
/// depende de la cuenta lo hace después <see cref="ProcesarRecuperacionPasswordCommand"/>.
/// </summary>
/// <param name="Comercio">Identificador del comercio (el mismo del ingreso).</param>
public sealed record SolicitarRecuperacionPasswordCommand(string Comercio, string Email) : IRequest<RecuperacionSolicitadaDto>;

public sealed record RecuperacionSolicitadaDto(string Email, int MinutosVigencia);

public sealed class SolicitarRecuperacionPasswordCommandValidator : AbstractValidator<SolicitarRecuperacionPasswordCommand>
{
    public SolicitarRecuperacionPasswordCommandValidator()
    {
        RuleFor(x => x.Comercio).NotEmpty().MaximumLength(Comercio.LongitudMaximaSlug)
            .WithMessage("Ingresá el identificador de tu comercio (el que usás para ingresar).");
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(Usuario.LongitudMaximaEmail)
            .WithMessage("Ingresá un email válido.");
    }
}

public sealed class SolicitarRecuperacionPasswordCommandHandler(
    ColaRecuperacionPassword cola, IEmailSender correo, IOptions<RegistroOptions> opciones,
    ILogger<SolicitarRecuperacionPasswordCommandHandler> logger)
    : IRequestHandler<SolicitarRecuperacionPasswordCommand, RecuperacionSolicitadaDto>
{
    public Task<RecuperacionSolicitadaDto> Handle(SolicitarRecuperacionPasswordCommand r, CancellationToken ct)
    {
        if (!correo.Habilitado)
            throw new CorreoNoDisponibleException(
                $"Por ahora no podemos mandar mails. Para recuperar tu contraseña escribinos a {opciones.Value.Contacto}.");

        // Sin consultar la base: cualquier trabajo que dependa de la cuenta se notaría en el tiempo de respuesta
        var email = RegistroPendiente.NormalizarEmail(r.Email);
        if (!cola.Encolar(new ProcesarRecuperacionPasswordCommand(r.Comercio.Trim().ToLowerInvariant(), email)))
            logger.LogError("Pedido de recuperación de contraseña descartado: la cola está llena o la API se está deteniendo.");

        return Task.FromResult(new RecuperacionSolicitadaDto(email, RecuperacionPassword.MinutosVigencia));
    }
}

// ---------- Procesamiento del pedido (fuera del request) ----------

/// <summary>
/// Si el email corresponde a usuarios activos de ese comercio, a cada uno le manda un mail con su usuario y un enlace
/// de un solo uso que vence en una hora. Lo ejecuta el servicio que lee <see cref="ColaRecuperacionPassword"/>.
/// </summary>
/// <param name="Slug">Identificador del comercio, normalizado.</param>
/// <param name="Email">Email normalizado.</param>
public sealed record ProcesarRecuperacionPasswordCommand(string Slug, string Email) : IRequest;

public sealed class ProcesarRecuperacionPasswordCommandHandler(
    IApplicationDbContext db, ICurrentTenantService tenant, IEmailSender correo, IReloj reloj,
    IOptions<RegistroOptions> opciones, ILogger<ProcesarRecuperacionPasswordCommandHandler> logger)
    : IRequestHandler<ProcesarRecuperacionPasswordCommand>
{
    public async Task Handle(ProcesarRecuperacionPasswordCommand r, CancellationToken ct)
    {
        var o = opciones.Value;
        var (slug, email) = r;
        var ahora = reloj.AhoraUtc;

        // La cuenta de la plataforma (HS Tech) no se recupera por mail
        var comercio = await db.Comercios.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Slug == slug && c.EstaActivo && !c.EsPlataforma, ct);
        if (comercio is null)
            return;

        var desde = ahora.AddDays(-1);
        if (await db.RecuperacionesPassword.CountAsync(p => p.Email == email && p.ComercioId == comercio.Id && p.CreadoUtc >= desde, ct)
            >= RecuperacionPassword.PedidosPorDia)
        {
            logger.LogWarning("Recuperación de contraseña descartada: demasiados pedidos en 24 h para un email del comercio {ComercioId}.", comercio.Id);
            return;
        }

        // Los usuarios son del comercio: como en el login, se fija el tenant antes de consultarlos
        tenant.EstablecerTenant(comercio.Id);
        var usuarios = await db.Usuarios.Where(u => u.EstaActivo && u.Email == email).ToListAsync(ct);
        if (usuarios.Count == 0)
            return;

        var enlaces = new List<(Usuario Usuario, string Token)>();
        foreach (var usuario in usuarios)
        {
            var token = TokensInvitacion.Generar();
            db.RecuperacionesPassword.Add(RecuperacionPassword.Crear(usuario, email, TokensInvitacion.Hash(token), ahora));
            enlaces.Add((usuario, token));
        }
        await db.SaveChangesAsync(ct);

        foreach (var (usuario, token) in enlaces)
        {
            var enlace = $"{o.UrlPublica.TrimEnd('/')}/recuperar/nueva?token={Uri.EscapeDataString(token)}";
            var (html, texto) = PlantillasCorreo.RecuperacionPassword(usuario.NombreCompleto, comercio.Nombre, comercio.Slug,
                usuario.Username, enlace, o.Contacto);
            try
            {
                await correo.EnviarAsync(email, "Cambiá tu contraseña de PosVentas", html, texto, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) // incluye el tiempo agotado de Brevo
            {
                // Quien lo pidió ya recibió la respuesta de siempre: queda en el log para revisarlo
                logger.LogError(ex, "No se pudo enviar el mail de recuperación de contraseña del usuario {UsuarioId}.", usuario.Id);
            }
        }
    }
}

// ---------- Contraseña nueva con el enlace ----------

public sealed record ConfirmarRecuperacionPasswordCommand(string Token, string Password) : IRequest<RecuperacionConfirmadaDto>;

/// <summary>Datos para dejar listo el ingreso con la contraseña nueva.</summary>
public sealed record RecuperacionConfirmadaDto(string Comercio, string Username);

public sealed class ConfirmarRecuperacionPasswordCommandValidator : AbstractValidator<ConfirmarRecuperacionPasswordCommand>
{
    public ConfirmarRecuperacionPasswordCommandValidator()
    {
        RuleFor(x => x.Token).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Password).PasswordSegura();
    }
}

public sealed class ConfirmarRecuperacionPasswordCommandHandler(
    IApplicationDbContext db, ICurrentTenantService tenant, IPasswordHasher passwordHasher, IEmailSender correo, IReloj reloj,
    IOptions<RegistroOptions> opciones, ILogger<ConfirmarRecuperacionPasswordCommandHandler> logger)
    : IRequestHandler<ConfirmarRecuperacionPasswordCommand, RecuperacionConfirmadaDto>
{
    public async Task<RecuperacionConfirmadaDto> Handle(ConfirmarRecuperacionPasswordCommand r, CancellationToken ct)
    {
        var ahora = reloj.AhoraUtc;
        var hash = TokensInvitacion.Hash(r.Token);
        var pedido = await db.RecuperacionesPassword.SingleOrDefaultAsync(p => p.TokenHash == hash, ct);
        if (pedido is null || !pedido.EstaVigente(ahora))
            throw new RecuperacionPasswordInvalidaException();

        var comercio = await db.Comercios.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == pedido.ComercioId && c.EstaActivo && !c.EsPlataforma, ct);
        if (comercio is null)
            throw new RecuperacionPasswordInvalidaException();

        tenant.EstablecerTenant(comercio.Id);
        var usuario = await db.Usuarios.SingleOrDefaultAsync(u => u.Id == pedido.UsuarioId, ct);
        // Usuario dado de baja o contraseña cambiada después del pedido (el sello ya no coincide): el enlace no sirve
        if (usuario is null || !usuario.EstaActivo || usuario.SecurityStamp != pedido.SelloUsuario)
            throw new RecuperacionPasswordInvalidaException();

        pedido.Usar(usuario, passwordHasher.Hash(r.Password), ahora);
        // Sin sesión: queda a nombre del propio usuario, que se identificó con el enlace de su mail
        db.RegistrosAuditoria.Add(RegistroAuditoria.Crear(usuario.Id, usuario.NombreCompleto, AccionesAuditoria.UsuarioPasswordRecuperada,
            nameof(Usuario), usuario.Id, $"Contraseña de '{usuario.Username}' cambiada con el enlace de «¿Olvidaste tu contraseña?» enviado a su email."));
        await db.SaveChangesAsync(ct); // RowVersion: dos envíos del mismo enlace → uno solo

        // Aviso de seguridad; no crítico
        if (usuario.Email is { } email)
        {
            try
            {
                var (html, texto) = PlantillasCorreo.PasswordCambiada(usuario.NombreCompleto, comercio.Slug, usuario.Username,
                    opciones.Value.Contacto);
                await correo.EnviarAsync(email, "Tu contraseña de PosVentas cambió", html, texto, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) // incluye el tiempo agotado de Brevo
            {
                logger.LogWarning(ex, "No se pudo enviar el aviso de contraseña cambiada del usuario {UsuarioId}.", usuario.Id);
            }
        }
        return new RecuperacionConfirmadaDto(comercio.Slug, usuario.Username);
    }
}

// ---------- Plantillas ----------

internal static partial class PlantillasCorreo
{
    public static (string Html, string Texto) RecuperacionPassword(string nombre, string comercio, string slug, string usuario,
        string enlace, string contacto)
    {
        var minutos = Domain.Entities.RecuperacionPassword.MinutosVigencia;
        var html = Envolver(
            $"<p>Hola {H(nombre)}:</p>" +
            $"<p>Pediste cambiar la contraseña de PosVentas de <strong>{H(comercio)}</strong>.</p>" +
            $"<p style=\"margin:0\">Comercio: <strong>{H(slug)}</strong><br>Usuario: <strong>{H(usuario)}</strong></p>" +
            Boton(enlace, "Elegir una contraseña nueva") +
            $"<p style=\"font-size:13px;color:#5b6474\">El enlace vence en {minutos} minutos y sirve una sola vez. " +
            "Si no lo pediste vos, ignorá este mail: tu contraseña no cambia.</p>" +
            $"<p style=\"font-size:13px;color:#5b6474\">Si el botón no funciona, copiá esta dirección en el navegador:<br>{H(enlace)}</p>" +
            $"<p style=\"font-size:13px;color:#5b6474\">¿Dudas? Escribinos a {H(contacto)}.</p>");
        var texto =
            $"Hola {nombre}:\n\nPediste cambiar la contraseña de PosVentas de {comercio}.\nComercio: {slug}\nUsuario: {usuario}\n\n" +
            $"Para elegir una contraseña nueva entrá a:\n{enlace}\n\nEl enlace vence en {minutos} minutos y sirve una sola vez. " +
            $"Si no lo pediste vos, ignorá este mail: tu contraseña no cambia.\n\n¿Dudas? Escribinos a {contacto}.\n\nPosVentas · HS Tech";
        return (html, texto);
    }

    public static (string Html, string Texto) PasswordCambiada(string nombre, string slug, string usuario, string contacto)
    {
        var html = Envolver(
            $"<p>Hola {H(nombre)}:</p>" +
            $"<p>La contraseña del usuario <strong>{H(usuario)}</strong> del comercio <strong>{H(slug)}</strong> se cambió recién " +
            "con el enlace de «¿Olvidaste tu contraseña?». Las sesiones abiertas se cerraron.</p>" +
            $"<p><strong>Si no fuiste vos</strong>, escribinos ya a {H(contacto)}.</p>");
        var texto =
            $"Hola {nombre}:\n\nLa contraseña del usuario {usuario} del comercio {slug} se cambió recién con el enlace de «¿Olvidaste tu contraseña?». " +
            $"Las sesiones abiertas se cerraron.\n\nSi no fuiste vos, escribinos ya a {contacto}.\n\nPosVentas · HS Tech";
        return (html, texto);
    }
}
