using System.Text.RegularExpressions;

namespace PosVentas.Domain.Entities;

/// <summary>
/// Los utm con que llegó un registro (del anuncio o de un botón del sitio). Lista de claves fija.
/// Un valor que no cumple (más largo de lo permitido o con caracteres raros) se descarta: la medición nunca frena un alta.
/// </summary>
public sealed partial record OrigenRegistro(
    string? UtmSource = null,
    string? UtmMedium = null,
    string? UtmCampaign = null,
    string? UtmContent = null,
    string? UtmTerm = null)
{
    public const int LongitudMaxima = 80;

    [GeneratedRegex("^[A-Za-z0-9._~-]+$")]
    private static partial Regex CaracteresSeguros();

    public static string? Limpiar(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
            return null;
        valor = valor.Trim();
        return valor.Length <= LongitudMaxima && CaracteresSeguros().IsMatch(valor) ? valor : null;
    }
}
