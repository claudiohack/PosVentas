using PosVentas.Domain.Common;

namespace PosVentas.Domain.Entities;

/// <summary>
/// Pedido de "olvidé mi contraseña": enlace de un solo uso que vence en <see cref="MinutosVigencia"/> minutos.
/// Se guarda solo el hash del token. No es una entidad de tenant: se busca por el token, sin sesión, y recién
/// entonces se fija el comercio. El sello del usuario al pedirlo invalida el enlace si la contraseña ya cambió.
/// </summary>
public sealed class RecuperacionPassword : Entity<Guid>
{
    public const int MinutosVigencia = 60;

    /// <summary>Pedidos por email y comercio en 24 h: más que eso es abuso (o un robot).</summary>
    public const int PedidosPorDia = 3;

    public Guid ComercioId { get; private set; }
    public Guid UsuarioId { get; private set; }

    /// <summary>Email al que se mandó (normalizado), para limitar los pedidos.</summary>
    public string Email { get; private set; } = string.Empty;

    public string TokenHash { get; private set; } = string.Empty;
    public Guid SelloUsuario { get; private set; }
    public DateTime CreadoUtc { get; private set; }
    public DateTime VenceUtc { get; private set; }
    public DateTime? UsadoUtc { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    private RecuperacionPassword(Guid id) : base(id) { }

    // Requerido por EF Core
    private RecuperacionPassword() { }

    public static RecuperacionPassword Crear(Usuario usuario, string email, string tokenHash, DateTime ahoraUtc)
    {
        ArgumentNullException.ThrowIfNull(usuario);
        if (string.IsNullOrWhiteSpace(tokenHash))
            throw new DomainException("El token de recuperación es obligatorio.");

        return new RecuperacionPassword(Guid.NewGuid())
        {
            ComercioId = usuario.TenantId,
            UsuarioId = usuario.Id,
            Email = email,
            TokenHash = tokenHash,
            SelloUsuario = usuario.SecurityStamp,
            CreadoUtc = ahoraUtc,
            VenceUtc = ahoraUtc.AddMinutes(MinutosVigencia)
        };
    }

    public bool EstaVigente(DateTime ahoraUtc) => UsadoUtc is null && VenceUtc > ahoraUtc;

    /// <summary>Cambia la contraseña del usuario y consume el enlace. El sello nuevo cierra las sesiones abiertas.</summary>
    public void Usar(Usuario usuario, string nuevoHash, DateTime ahoraUtc)
    {
        ArgumentNullException.ThrowIfNull(usuario);
        if (!EstaVigente(ahoraUtc) || usuario.Id != UsuarioId || !usuario.EstaActivo || usuario.SecurityStamp != SelloUsuario)
            throw new DomainException("El enlace para cambiar la contraseña venció o ya se usó.");

        usuario.CambiarPasswordHash(nuevoHash);
        UsadoUtc = ahoraUtc;
        MarcarModificado();
    }
}
