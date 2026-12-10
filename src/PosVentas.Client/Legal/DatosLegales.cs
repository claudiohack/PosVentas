namespace PosVentas.Client.Legal;

/// <summary>
/// Datos del titular y de contacto que muestran las páginas legales (los mismos que publica ContratistaSaaS).
/// Cambiar <see cref="Vigencia"/> cada vez que cambie el texto de los términos o de la privacidad.
/// </summary>
public static class DatosLegales
{
    public const string Titular = "Claudio Sergio Hack (HS Tech)";
    public const string Cuit = "20-22221279-1";
    public const string Domicilio = "Alvarado 720, La Paz (CP 3190), Entre Ríos, Argentina";
    public const string Jurisdiccion = "Entre Ríos";
    public const string Email = "posventas@hstech.com.ar";
    public const string WhatsAppVisible = "+54 9 343 748-9342";
    private const string WhatsAppNumero = "5493437489342";

    public static readonly DateOnly Vigencia = new(2026, 12, 10);

    /// <summary>Datos de la suscripción después de la baja: solo lectura y luego borrado.</summary>
    public const int DiasConservacionTrasBaja = 90;
    public const int DiasArrepentimiento = 10;

    public static string Mailto(string asunto, string cuerpo) =>
        $"mailto:{Email}?subject={Uri.EscapeDataString(asunto)}&body={Uri.EscapeDataString(cuerpo)}";

    public static string WhatsApp(string texto) =>
        $"https://wa.me/{WhatsAppNumero}?text={Uri.EscapeDataString(texto)}";
}
