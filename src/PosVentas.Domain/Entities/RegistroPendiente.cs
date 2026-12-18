using PosVentas.Domain.Common;

namespace PosVentas.Domain.Entities;

/// <summary>
/// Alta abierta de un comercio, pendiente de que se confirme el email. El comercio recién se crea al confirmar
/// (así un robot no llena la base de comercios vacíos). Guarda la contraseña ya hasheada y solo el hash del token
/// del enlace. Confirmado, queda como constancia de que ese email ya usó su prueba gratuita (una por email).
/// No pertenece a ningún comercio (no es una entidad de tenant).
/// </summary>
public sealed class RegistroPendiente : Entity<Guid>
{
    public const int HorasVigencia = 48;
    public const int LongitudHash = 64; // SHA-256 en hexadecimal

    public string Email { get; private set; } = string.Empty;
    public string NombreComercio { get; private set; } = string.Empty;
    public string Slug { get; private set; } = string.Empty;
    public string? Cuit { get; private set; }
    public string NombreAdministrador { get; private set; } = string.Empty;
    public string Username { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public string TokenHash { get; private set; } = string.Empty;
    public DateTime VenceUtc { get; private set; }
    public DateTime? ConfirmadoUtc { get; private set; }
    public Guid? ComercioCreadoId { get; private set; }

    // De dónde llegó (utm del anuncio o del sitio). Solo para medir; nunca bloquea el alta.
    public string? UtmSource { get; private set; }
    public string? UtmMedium { get; private set; }
    public string? UtmCampaign { get; private set; }
    public string? UtmContent { get; private set; }
    public string? UtmTerm { get; private set; }

    /// <summary>Concurrencia optimista: dos clics al enlace a la vez → solo uno crea el comercio.</summary>
    public byte[] RowVersion { get; private set; } = [];

    private RegistroPendiente(Guid id) : base(id) { }

    // Requerido por EF Core
    private RegistroPendiente() { }

    public static RegistroPendiente Crear(string email, string nombreComercio, string slug, string? cuit,
        string nombreAdministrador, string username, string passwordHash, string tokenHash, DateTime ahoraUtc,
        OrigenRegistro? origen = null)
    {
        if (string.IsNullOrWhiteSpace(email))
            throw new DomainException("El email es obligatorio.");
        if (string.IsNullOrWhiteSpace(tokenHash) || tokenHash.Length != LongitudHash)
            throw new DomainException("El hash del token de confirmación no es válido.");
        if (string.IsNullOrWhiteSpace(passwordHash))
            throw new DomainException("La contraseña es obligatoria.");

        return new RegistroPendiente(Guid.NewGuid())
        {
            Email = NormalizarEmail(email),
            NombreComercio = nombreComercio.Trim(),
            Slug = slug,
            Cuit = string.IsNullOrWhiteSpace(cuit) ? null : cuit.Trim(),
            NombreAdministrador = nombreAdministrador.Trim(),
            Username = username.Trim().ToLowerInvariant(),
            PasswordHash = passwordHash,
            TokenHash = tokenHash,
            VenceUtc = ahoraUtc.AddHours(HorasVigencia),
            UtmSource = OrigenRegistro.Limpiar(origen?.UtmSource),
            UtmMedium = OrigenRegistro.Limpiar(origen?.UtmMedium),
            UtmCampaign = OrigenRegistro.Limpiar(origen?.UtmCampaign),
            UtmContent = OrigenRegistro.Limpiar(origen?.UtmContent),
            UtmTerm = OrigenRegistro.Limpiar(origen?.UtmTerm)
        };
    }

    public static string NormalizarEmail(string email) => email.Trim().ToLowerInvariant();

    public bool EstaVigente(DateTime ahoraUtc) => ConfirmadoUtc is null && VenceUtc > ahoraUtc;

    /// <summary>Marca la solicitud como confirmada por el comercio recién creado.</summary>
    public void Confirmar(Guid comercioId, DateTime ahoraUtc)
    {
        if (!EstaVigente(ahoraUtc))
            throw new DomainException("El enlace de confirmación no es válido o ya venció.");
        ConfirmadoUtc = ahoraUtc;
        ComercioCreadoId = comercioId;
        MarcarModificado();
    }

    /// <summary>Una solicitud nueva con el mismo email reemplaza a la anterior: deja de servir su enlace.</summary>
    public void Anular(DateTime ahoraUtc)
    {
        if (ConfirmadoUtc is null && VenceUtc > ahoraUtc)
        {
            VenceUtc = ahoraUtc;
            MarcarModificado();
        }
    }
}
