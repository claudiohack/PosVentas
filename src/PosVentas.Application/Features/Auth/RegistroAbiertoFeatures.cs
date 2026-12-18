using System.Net;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PosVentas.Application.Common.Exceptions;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Application.Features.Suscripciones;
using PosVentas.Domain.Common;
using PosVentas.Domain.Entities;
using PosVentas.Domain.Fiscal;

namespace PosVentas.Application.Features.Auth;

/// <summary>Registro abierto (sección "Registro"). Cerrado por defecto: se habilita por configuración, sin tocar código.</summary>
public sealed class RegistroOptions
{
    public const string SectionName = "Registro";

    /// <summary>Interruptor: false cierra el registro abierto (la invitación sigue funcionando).</summary>
    public bool Abierto { get; set; }

    /// <summary>Dirección pública de la app, para armar los enlaces de los mails.</summary>
    public string UrlPublica { get; set; } = "https://pos.hstech.com.ar";

    /// <summary>Solicitudes de confirmación por email en 24 h (reenvíos incluidos).</summary>
    public int SolicitudesPorEmailPorDia { get; set; } = 3;

    public string Contacto { get; set; } = "posventas@hstech.com.ar";
}

/// <param name="PruebaHastaUtc">Fin de la prueba de un comercio que se registra ahora (para mostrarlo antes de registrarse).</param>
public sealed record EstadoRegistroDto(bool Abierto, DateTime PruebaHastaUtc);

/// <param name="Comercio">Identificador con el que va a ingresar (generado si no lo eligió).</param>
public sealed record SolicitudRegistroDto(string Email, int HorasVigencia, string? Comercio = null, string? Username = null);

// ---------- Estado (la pantalla de registro decide qué mostrar) ----------

public sealed record ObtenerEstadoRegistroQuery : IRequest<EstadoRegistroDto>;

public sealed class ObtenerEstadoRegistroQueryHandler(IOptions<RegistroOptions> opciones, IOptions<PruebaOptions> prueba,
    IEmailSender correo, IReloj reloj)
    : IRequestHandler<ObtenerEstadoRegistroQuery, EstadoRegistroDto>
{
    public Task<EstadoRegistroDto> Handle(ObtenerEstadoRegistroQuery request, CancellationToken ct) =>
        Task.FromResult(new EstadoRegistroDto(opciones.Value.Abierto && correo.Habilitado,
            Suscripcion.FinPrueba(reloj.AhoraUtc, prueba.Value.FinMinimoUtc)));
}

// ---------- Solicitud: guarda los datos y manda el mail de confirmación ----------

/// <summary>
/// Registro corto: alcanzan nombre del comercio, email y contraseña. Lo que no venga se completa solo: el
/// identificador sale del nombre (con sufijo si está ocupado), el usuario y el nombre del administrador, del email.
/// </summary>
/// <param name="Slug">Identificador elegido a mano (opcional). Si viene y está ocupado, 409: no se cambia sin avisar.</param>
/// <param name="Sitio">Campo trampa: la pantalla lo oculta, solo lo completan los robots.</param>
/// <param name="Origen">utm con que llegó a /registro (opcional). Los valores inválidos se descartan sin rechazar el alta.</param>
public sealed record SolicitarRegistroCommand(
    string NombreComercio,
    string? Slug,
    string? Cuit,
    string? NombreAdministrador,
    string? Username,
    string Password,
    string Email,
    string? Sitio = null,
    OrigenRegistro? Origen = null) : IRequest<SolicitudRegistroDto>;

public sealed class SolicitarRegistroCommandValidator : AbstractValidator<SolicitarRegistroCommand>
{
    public SolicitarRegistroCommandValidator()
    {
        RuleFor(x => x.NombreComercio).NotEmpty().MaximumLength(Comercio.LongitudMaximaNombre);
        RuleFor(x => x.Slug).Matches(AuthValidationRules.PatronSlug).When(x => !string.IsNullOrWhiteSpace(x.Slug))
            .WithMessage("El identificador debe tener 3 a 50 caracteres: minúsculas, números y guiones.");
        RuleFor(x => x.Cuit).Matches(@"^\d{2}-?\d{8}-?\d$").When(x => !string.IsNullOrWhiteSpace(x.Cuit))
            .WithMessage("El CUIT debe tener 11 dígitos (con o sin guiones).");
        RuleFor(x => x.NombreAdministrador).MaximumLength(Usuario.LongitudMaximaNombre);
        RuleFor(x => x.Username).Matches(AuthValidationRules.PatronUsername).When(x => !string.IsNullOrWhiteSpace(x.Username))
            .WithMessage("El usuario debe tener 3 a 50 caracteres: letras, números, punto, guion o guion bajo.");
        RuleFor(x => x.Password).PasswordSegura();
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(Usuario.LongitudMaximaEmail)
            .WithMessage("Ingresá un email válido: ahí te mandamos el enlace para confirmar la cuenta.");
    }
}

public sealed class SolicitarRegistroCommandHandler(
    IApplicationDbContext db, IPasswordHasher passwordHasher, IEmailSender correo, IReloj reloj,
    IOptions<RegistroOptions> opciones, ILogger<SolicitarRegistroCommandHandler> logger)
    : IRequestHandler<SolicitarRegistroCommand, SolicitudRegistroDto>
{
    public async Task<SolicitudRegistroDto> Handle(SolicitarRegistroCommand r, CancellationToken ct)
    {
        var o = opciones.Value;
        if (!o.Abierto || !correo.Habilitado)
            throw new AccesoDenegadoException($"El registro está cerrado por ahora. Para sumarte, escribinos a {o.Contacto}.");

        var email = RegistroPendiente.NormalizarEmail(r.Email);
        var username = string.IsNullOrWhiteSpace(r.Username) ? UsuarioDesdeEmail(email) : r.Username.Trim().ToLowerInvariant();
        var nombreAdministrador = string.IsNullOrWhiteSpace(r.NombreAdministrador) ? NombreDesdeEmail(email) : r.NombreAdministrador.Trim();
        var respuesta = new SolicitudRegistroDto(email, RegistroPendiente.HorasVigencia, null, username);

        // Robot (completó el campo oculto): misma respuesta que un alta real, sin guardar ni mandar nada.
        if (!string.IsNullOrWhiteSpace(r.Sitio))
        {
            logger.LogWarning("Registro abierto descartado: completaron el campo trampa.");
            return respuesta;
        }

        var ahora = reloj.AhoraUtc;
        if (await db.RegistrosPendientes.AnyAsync(p => p.Email == email && p.ConfirmadoUtc != null, ct))
            throw new ConflictException(
                $"Ya hay una prueba gratuita registrada con ese email. Si es tu comercio, ingresá con tu usuario; si necesitás ayuda, escribinos a {o.Contacto}.");

        var desde = ahora.AddDays(-1);
        if (await db.RegistrosPendientes.CountAsync(p => p.Email == email && p.FechaCreacionUtc >= desde, ct) >= o.SolicitudesPorEmailPorDia)
            throw new DomainException("Ya pediste varias confirmaciones para ese email hoy. Revisá tu correo (también Spam o Promociones) o probá mañana.");

        string slug;
        if (!string.IsNullOrWhiteSpace(r.Slug))
        {
            // Elegido a mano: si está ocupado se avisa (no se cambia sin que lo sepa)
            slug = Comercio.NormalizarSlug(r.Slug);
            if (await db.Comercios.AnyAsync(c => c.Slug == slug, ct))
                throw new ConflictException($"El identificador de comercio '{slug}' ya está en uso.");
            // Reservado por otra solicitud vigente (de otro email): primero que confirma, se lo queda
            if (await SlugReservadoAsync(slug, email, ahora, ct))
                throw new ConflictException($"El identificador '{slug}' está reservado por otro registro en curso. Probá con otro.");
        }
        else
        {
            slug = await SlugDisponibleAsync(Comercio.SugerirSlug(r.NombreComercio), email, ahora, ct);
        }
        respuesta = respuesta with { Comercio = slug };

        // Una solicitud nueva reemplaza a las anteriores de ese email (sus enlaces dejan de servir)
        foreach (var anterior in await db.RegistrosPendientes.Where(p => p.Email == email && p.ConfirmadoUtc == null && p.VenceUtc > ahora).ToListAsync(ct))
            anterior.Anular(ahora);

        var token = TokensInvitacion.Generar();
        db.RegistrosPendientes.Add(RegistroPendiente.Crear(email, r.NombreComercio, slug, r.Cuit, nombreAdministrador,
            username, passwordHasher.Hash(r.Password), TokensInvitacion.Hash(token), ahora, r.Origen));
        await db.SaveChangesAsync(ct);

        var enlace = $"{o.UrlPublica.TrimEnd('/')}/registro/confirmar?token={Uri.EscapeDataString(token)}";
        var (html, texto) = PlantillasCorreo.Confirmacion(nombreAdministrador, r.NombreComercio, slug, username, enlace, o.Contacto);
        try
        {
            await correo.EnviarAsync(email, "Confirmá tu cuenta", html, texto, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "No se pudo enviar el mail de confirmación del registro abierto.");
            throw new CorreoNoDisponibleException();
        }
        return respuesta;
    }

    private const int SufijosMaximos = 200;

    /// <summary>La sugerencia, o la primera con sufijo (-2, -3…) que no use un comercio ni reserve otro registro en curso.</summary>
    private async Task<string> SlugDisponibleAsync(string sugerido, string email, DateTime ahora, CancellationToken ct)
    {
        for (var n = 1; n <= SufijosMaximos; n++)
        {
            var candidato = n == 1 ? sugerido : $"{sugerido}-{n}";
            if (!await db.Comercios.AnyAsync(c => c.Slug == candidato, ct) && !await SlugReservadoAsync(candidato, email, ahora, ct))
                return candidato;
        }
        // Casi imposible: muchísimos homónimos. Un sufijo al azar corto.
        return $"{sugerido}-{Random.Shared.Next(1000, 9999)}";
    }

    private Task<bool> SlugReservadoAsync(string slug, string email, DateTime ahora, CancellationToken ct) =>
        db.RegistrosPendientes.AnyAsync(p => p.Slug == slug && p.Email != email && p.ConfirmadoUtc == null && p.VenceUtc > ahora, ct);

    /// <summary>"Juan.Perez+pos@gmail.com" → "juan.perez": lo que admite un usuario, de 3 a 50 caracteres.</summary>
    public static string UsuarioDesdeEmail(string email)
    {
        var local = email.Split('@')[0].Split('+')[0].ToLowerInvariant();
        var limpio = new string(local.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-').ToArray());
        if (limpio.Length > Usuario.LongitudMaximaUsername)
            limpio = limpio[..Usuario.LongitudMaximaUsername];
        return limpio.Length < 3 ? "admin" : limpio;
    }

    /// <summary>Nombre provisorio del administrador (se cambia después en Usuarios): la parte del email antes de la @.</summary>
    internal static string NombreDesdeEmail(string email)
    {
        var local = email.Split('@')[0];
        return local.Length > Usuario.LongitudMaximaNombre ? local[..Usuario.LongitudMaximaNombre] : local;
    }
}

// ---------- Confirmación: crea el comercio con su prueba gratuita ----------

public sealed record ConfirmarRegistroCommand(string Token) : IRequest<AuthResponse>;

public sealed class ConfirmarRegistroCommandValidator : AbstractValidator<ConfirmarRegistroCommand>
{
    public ConfirmarRegistroCommandValidator() => RuleFor(x => x.Token).NotEmpty().MaximumLength(200);
}

public sealed class ConfirmarRegistroCommandHandler(
    IApplicationDbContext db, ICurrentTenantService tenant, IJwtTokenGenerator tokenGenerator, IEmailSender correo, IReloj reloj,
    IOptions<RegistroOptions> opciones, IOptions<PruebaOptions> prueba, ILogger<ConfirmarRegistroCommandHandler> logger)
    : IRequestHandler<ConfirmarRegistroCommand, AuthResponse>
{
    public async Task<AuthResponse> Handle(ConfirmarRegistroCommand r, CancellationToken ct)
    {
        var ahora = reloj.AhoraUtc;
        var hash = TokensInvitacion.Hash(r.Token);
        var pendiente = await db.RegistrosPendientes.SingleOrDefaultAsync(p => p.TokenHash == hash, ct);
        if (pendiente is null || !pendiente.EstaVigente(ahora))
            throw new ConfirmacionRegistroInvalidaException();

        // Una prueba por email, también ante dos solicitudes confirmadas en carrera (índice único filtrado)
        if (await db.RegistrosPendientes.AnyAsync(p => p.Email == pendiente.Email && p.ConfirmadoUtc != null, ct))
            throw new ConflictException($"Ya hay una prueba gratuita registrada con ese email. Si necesitás ayuda, escribinos a {opciones.Value.Contacto}.");

        var alta = await AltaComercio.CrearAsync(db, tenant, reloj, new AltaComercio.Datos(
            pendiente.NombreComercio, pendiente.Slug, pendiente.Cuit, pendiente.NombreAdministrador, pendiente.Username,
            pendiente.PasswordHash, pendiente.Email), prueba.Value.FinMinimoUtc, ct);
        pendiente.Confirmar(alta.Comercio.Id, ahora);

        // Una transacción: comercio, datos iniciales y la solicitud confirmada (RowVersion: dos clics → uno solo)
        await db.SaveChangesAsync(ct);

        // La bienvenida no es crítica: si falla, el comercio ya está creado y entra igual
        try
        {
            var (html, texto) = PlantillasCorreo.Bienvenida(alta.Administrador.NombreCompleto, alta.Comercio.Nombre, alta.Comercio.Slug,
                alta.Administrador.Username, opciones.Value.UrlPublica.TrimEnd('/'), alta.Suscripcion.VenceUtc, opciones.Value.Contacto);
            await correo.EnviarAsync(pendiente.Email, "¡Bienvenido a PosVentas!", html, texto, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "No se pudo enviar el mail de bienvenida del comercio {ComercioId}.", alta.Comercio.Id);
        }

        return await AltaComercio.RespuestaAsync(db, tokenGenerator, reloj, alta, ct);
    }
}

// ---------- Plantillas de correo (HTML simple + texto plano) ----------

internal static partial class PlantillasCorreo
{
    private static string H(string s) => WebUtility.HtmlEncode(s);

    private static string Envolver(string cuerpo) =>
        "<div style=\"font-family:Arial,Helvetica,sans-serif;max-width:560px;margin:0 auto;color:#172033;line-height:1.5\">" +
        "<p style=\"font-size:20px;font-weight:700;margin:0 0 16px\">Pos<span style=\"color:#ea580c\">Ventas</span></p>" +
        cuerpo +
        "<p style=\"color:#8a93a3;font-size:12px;margin-top:28px\">PosVentas es un producto de HS Tech · hstech.com.ar</p></div>";

    private static string Boton(string url, string texto) =>
        $"<p style=\"margin:24px 0\"><a href=\"{H(url)}\" style=\"background:#2456d3;color:#fff;padding:12px 22px;border-radius:8px;text-decoration:none;font-weight:700\">{H(texto)}</a></p>";

    public static (string Html, string Texto) Confirmacion(string nombre, string comercio, string slug, string usuario, string enlace,
        string contacto)
    {
        var html = Envolver(
            $"<p>Hola {H(nombre)}:</p>" +
            $"<p>Recibimos el registro de <strong>{H(comercio)}</strong> en PosVentas. Para crear tu cuenta y empezar la prueba gratuita, confirmá tu email:</p>" +
            Boton(enlace, "Confirmar mi cuenta") +
            $"<p style=\"margin:0\">Tus datos para ingresar (guardalos):<br>Comercio: <strong>{H(slug)}</strong><br>Usuario: <strong>{H(usuario)}</strong> (con la contraseña que elegiste)</p>" +
            $"<p style=\"font-size:13px;color:#5b6474\">El enlace vence en {RegistroPendiente.HorasVigencia} horas. Si no fuiste vos, ignorá este mail: sin confirmar no se crea nada.</p>" +
            $"<p style=\"font-size:13px;color:#5b6474\">Si el botón no funciona, copiá esta dirección en el navegador:<br>{H(enlace)}</p>" +
            $"<p style=\"font-size:13px;color:#5b6474\">¿Dudas? Respondé este mail o escribinos a {H(contacto)}.</p>");
        var texto =
            $"Hola {nombre}:\n\nRecibimos el registro de {comercio} en PosVentas. Para crear tu cuenta y empezar la prueba gratuita, confirmá tu email entrando a:\n\n{enlace}\n\n" +
            $"Tus datos para ingresar (guardalos):\nComercio: {slug}\nUsuario: {usuario} (con la contraseña que elegiste)\n\n" +
            $"El enlace vence en {RegistroPendiente.HorasVigencia} horas. Si no fuiste vos, ignorá este mail: sin confirmar no se crea nada.\n\n¿Dudas? Escribinos a {contacto}.\n\nPosVentas · HS Tech";
        return (html, texto);
    }

    public static (string Html, string Texto) Bienvenida(string nombre, string comercio, string slug, string usuario, string url,
        DateTime venceUtc, string contacto)
    {
        var vence = FechaFiscal.ALocal(venceUtc).ToString("dd/MM/yyyy");
        var html = Envolver(
            $"<p>Hola {H(nombre)}:</p>" +
            $"<p>¡Listo! <strong>{H(comercio)}</strong> ya está en PosVentas. Tu prueba gratuita del plan completo dura hasta el <strong>{vence}</strong>.</p>" +
            "<p style=\"margin:18px 0 6px\"><strong>Para ingresar</strong></p>" +
            $"<p style=\"margin:0\">Dirección: {H(url)}<br>Comercio: <strong>{H(slug)}</strong><br>Usuario: <strong>{H(usuario)}</strong> (con la contraseña que elegiste)</p>" +
            Boton(url, "Ir a PosVentas") +
            "<p style=\"margin:18px 0 6px\"><strong>Primeros pasos</strong></p>" +
            "<ol style=\"margin:0;padding-left:20px\"><li>Cargá tus productos en <em>Productos</em> (uno por uno o desde una planilla Excel).</li>" +
            "<li>Abrí la caja en <em>Caja</em> con el efectivo inicial.</li><li>Vendé desde <em>Vender</em>: buscá o escaneá y cobrá.</li>" +
            "<li>Si facturás con ARCA, configurá tu certificado en <em>Facturación</em>.</li></ol>" +
            $"<p>Antes de que termine la prueba elegís tu plan desde <em>Mi suscripción</em>. Si no, la cuenta queda en modo consulta: tus datos se conservan y podés verlos y exportarlos.</p>" +
            $"<p style=\"font-size:13px;color:#5b6474\">¿Dudas? Respondé este mail o escribinos a {H(contacto)}.</p>");
        var texto =
            $"Hola {nombre}:\n\n¡Listo! {comercio} ya está en PosVentas. Tu prueba gratuita del plan completo dura hasta el {vence}.\n\n" +
            $"Para ingresar: {url}\nComercio: {slug}\nUsuario: {usuario} (con la contraseña que elegiste)\n\n" +
            "Primeros pasos:\n1. Cargá tus productos en Productos.\n2. Abrí la caja en Caja.\n3. Vendé desde Vender.\n4. Si facturás con ARCA, configurá tu certificado en Facturación.\n\n" +
            $"Antes de que termine la prueba elegís tu plan desde Mi suscripción. Si no, la cuenta queda en modo consulta: tus datos se conservan.\n\n¿Dudas? Escribinos a {contacto}.\n\nPosVentas · HS Tech";
        return (html, texto);
    }
}
