using System.ComponentModel.DataAnnotations;

namespace PosVentas.Client.Models;

public sealed record ArticuloAumentoCostoDto(
    Guid Id, string Sku, string Nombre, decimal CostoAnterior, decimal CostoNuevo, decimal PrecioAnterior, decimal PrecioNuevo, decimal PorcentajeGanancia);

public sealed record ResultadoAumentoCostosDto(
    bool Aplicado, decimal Porcentaje, int Afectados, int SinCosto, string Alcance, List<ArticuloAumentoCostoDto> Articulos);

public sealed record CategoriaDto(Guid Id, string Nombre, string? Descripcion, int OrdenDisplay, bool EstaActivo);

/// <summary>Resultado (o vista previa, si Aplicado = false y no hay errores) de una importación de productos desde Excel.</summary>
public sealed record ResultadoImportacionDto(
    bool Aplicado, int FilasLeidas, int Nuevos, int Actualizados, int SinCambios,
    List<string> CategoriasNuevas, List<ErrorFilaImportacionDto> Errores);

public sealed record ErrorFilaImportacionDto(int Fila, string Mensaje);

public sealed class CategoriaFormulario
{
    [Required(ErrorMessage = "Ingresá el nombre.")]
    [StringLength(100)]
    public string Nombre { get; set; } = string.Empty;

    [StringLength(250)]
    public string? Descripcion { get; set; }

    [Range(0, 100_000)]
    public int OrdenDisplay { get; set; }
}

/// <summary>Formulario de alta / edición de producto. El precio sale del margen, o se fija y el margen se recalcula.</summary>
public sealed class ProductoFormulario
{
    [Required(ErrorMessage = "Ingresá el SKU.")]
    [StringLength(50)]
    public string Sku { get; set; } = string.Empty;

    [Required(ErrorMessage = "Ingresá el nombre.")]
    [StringLength(150)]
    public string Nombre { get; set; } = string.Empty;

    [RegularExpression("^[A-Za-z0-9]*$", ErrorMessage = "Solo letras y números, sin espacios.")]
    [StringLength(32)]
    public string? CodigoBarras { get; set; }

    public Guid CategoriaId { get; set; }

    /// <summary>Proveedor habitual; null = el proveedor general.</summary>
    public Guid? ProveedorId { get; set; }

    [Range(0, 1_000_000_000, ErrorMessage = "El costo no puede ser negativo.")]
    public decimal PrecioCompra { get; set; }

    [Range(0, 10_000, ErrorMessage = "El margen debe estar entre 0 y 10.000 %.")]
    public decimal PorcentajeGanancia { get; set; } = 30m;

    /// <summary>true = se fija el precio de venta y el margen se recalcula.</summary>
    public bool FijarPrecio { get; set; }

    public decimal PrecioVenta { get; set; }

    public decimal PorcentajeIva { get; set; } = 21m;
    public bool VenderSinStock { get; set; }

    [Range(0, 1_000_000)]
    public decimal StockMinimo { get; set; }

    [Range(0, 1_000_000)]
    public decimal StockInicial { get; set; }

    /// <summary>Emoji del mostrador (opcional).</summary>
    [StringLength(16, ErrorMessage = "Elegí un solo emoji.")]
    public string? Icono { get; set; }

    /// <summary>Aparece en el acceso rápido del mostrador.</summary>
    public bool EsFavorito { get; set; }

    public static readonly decimal[] AlicuotasIva = [0m, 2.5m, 5m, 10.5m, 21m, 27m];

    /// <summary>Precio neto (sin IVA) que resulta del margen, para la vista previa.</summary>
    public decimal PrecioPorMargen => decimal.Round(PrecioCompra * (1 + PorcentajeGanancia / 100m), 2, MidpointRounding.AwayFromZero);

    public decimal PrecioNeto => FijarPrecio ? PrecioVenta : PrecioPorMargen;
    public decimal PrecioFinal => decimal.Round(PrecioNeto * (1 + PorcentajeIva / 100m), 2, MidpointRounding.AwayFromZero);
    public decimal? MargenResultante => PrecioCompra > 0 ? decimal.Round((PrecioNeto / PrecioCompra - 1) * 100m, 2) : null;

    public static ProductoFormulario Desde(ProductoDto p) => new()
    {
        Sku = p.Sku,
        Nombre = p.Nombre,
        CodigoBarras = p.CodigoBarras,
        CategoriaId = p.CategoriaId,
        ProveedorId = p.ProveedorId,
        PrecioCompra = p.PrecioCompra ?? 0m,
        PorcentajeGanancia = p.PorcentajeGanancia ?? 0m,
        PrecioVenta = p.PrecioVenta,
        PorcentajeIva = p.PorcentajeIva,
        VenderSinStock = p.VenderSinStock,
        StockMinimo = p.StockMinimo,
        Icono = p.Icono,
        EsFavorito = p.EsFavorito
    };
}

public sealed record InvitacionDto(
    Guid Id, string? EmailDestinatario, string? Nota, DateTime FechaCreacionUtc, DateTime VenceUtc, string Estado,
    DateTime? UsadaUtc, Guid? ComercioCreadoId);

public sealed record InvitacionCreadaDto(Guid Id, string Token, DateTime VenceUtc, string? EmailDestinatario);

/// <summary>Los utm de la llegada a /registro. El servidor vuelve a validar cada valor.</summary>
public sealed record OrigenRegistroDto(string? UtmSource, string? UtmMedium, string? UtmCampaign, string? UtmContent, string? UtmTerm)
{
    public bool Vacio => UtmSource is null && UtmMedium is null && UtmCampaign is null && UtmContent is null && UtmTerm is null;
}

/// <summary>
/// Alta de comercio, para los dos caminos: con código de invitación o registro abierto (con email a confirmar).
/// <see cref="ConInvitacion"/> decide cuál de los dos datos es obligatorio.
/// </summary>
public sealed class RegistroComercioFormulario : IValidatableObject
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool ConInvitacion { get; set; }

    public string TokenInvitacion { get; set; } = string.Empty;

    [EmailAddress(ErrorMessage = "Ingresá un email válido.")]
    [StringLength(150)]
    public string? Email { get; set; }

    /// <summary>Campo trampa contra robots: oculto en la pantalla, una persona nunca lo completa.</summary>
    public string? Sitio { get; set; }

    /// <summary>utm con que se llegó a /registro (del anuncio o del sitio), para medir de dónde vienen las altas.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public OrigenRegistroDto? Origen { get; set; }

    [Required(ErrorMessage = "Ingresá el nombre del comercio.")]
    [StringLength(150)]
    public string NombreComercio { get; set; } = string.Empty;

    /// <summary>
    /// Con invitación, obligatorio. En el registro abierto, opcional: vacío = lo genera el servidor a partir del nombre.
    /// </summary>
    [RegularExpression("^[a-z0-9][a-z0-9-]{1,48}[a-z0-9]$", ErrorMessage = "De 3 a 50 caracteres: minúsculas, números y guiones.")]
    public string Slug { get; set; } = string.Empty;

    [RegularExpression(@"^\d{2}-?\d{8}-?\d$", ErrorMessage = "El CUIT debe tener 11 dígitos.")]
    public string? Cuit { get; set; }

    /// <summary>Con invitación, obligatorio. En el registro abierto sale del email (se cambia después en Usuarios).</summary>
    [StringLength(150)]
    public string NombreAdministrador { get; set; } = string.Empty;

    /// <summary>Con invitación, obligatorio. En el registro abierto sale del email.</summary>
    [RegularExpression("^[a-zA-Z0-9._-]{3,50}$", ErrorMessage = "De 3 a 50 caracteres: letras, números, punto, guion o guion bajo.")]
    public string Username { get; set; } = "admin";

    [Required(ErrorMessage = "Elegí una contraseña.")]
    [StringLength(128, MinimumLength = 10, ErrorMessage = "Al menos 10 caracteres, con letras y números.")]
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// Vista previa del identificador que va a generar el servidor (misma regla que Comercio.SugerirSlug). Si ya está
    /// en uso, el servidor le agrega un sufijo y la pantalla siguiente muestra el definitivo.
    /// </summary>
    public static string SugerirSlug(string? nombre)
    {
        var sinAcentos = new string((nombre ?? string.Empty).Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            .ToArray()).ToLowerInvariant();
        var sb = new System.Text.StringBuilder();
        foreach (var c in sinAcentos)
        {
            if (char.IsAsciiLetterOrDigit(c)) sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        if (slug.Length > 46)
            slug = slug[..46].TrimEnd('-');
        if (slug.Length == 0)
            return "mi-comercio";
        return slug.Length < 3 ? $"{slug}-pos" : slug;
    }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ConInvitacion && string.IsNullOrWhiteSpace(TokenInvitacion))
            yield return new ValidationResult("Pegá el código de invitación.", [nameof(TokenInvitacion)]);
        if (!ConInvitacion && string.IsNullOrWhiteSpace(Email))
            yield return new ValidationResult("Ingresá tu email: ahí te mandamos el enlace para confirmar la cuenta.", [nameof(Email)]);
        if (ConInvitacion && string.IsNullOrWhiteSpace(Slug))
            yield return new ValidationResult("Elegí un identificador.", [nameof(Slug)]);
        if (ConInvitacion && string.IsNullOrWhiteSpace(NombreAdministrador))
            yield return new ValidationResult("Ingresá tu nombre.", [nameof(NombreAdministrador)]);
        if (ConInvitacion && string.IsNullOrWhiteSpace(Username))
            yield return new ValidationResult("Elegí un usuario.", [nameof(Username)]);
    }
}

public sealed record RecuperacionSolicitadaDto(string Email, int MinutosVigencia);

public sealed record RecuperacionConfirmadaDto(string Comercio, string Username);

public sealed record EstadoRegistroDto(bool Abierto, DateTime PruebaHastaUtc);

/// <param name="Comercio">Identificador con el que va a ingresar (generado si no lo eligió).</param>
public sealed record SolicitudRegistroDto(string Email, int HorasVigencia, string? Comercio = null, string? Username = null);
