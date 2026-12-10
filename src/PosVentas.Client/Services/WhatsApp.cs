namespace PosVentas.Client.Services;

/// <summary>
/// Enlaces de WhatsApp (wa.me) con un mensaje listo para mandar. wa.me no adjunta archivos: va solo el texto.
/// Sin un teléfono válido, el enlace abre WhatsApp para elegir el contacto.
/// </summary>
public static class WhatsApp
{
    public static string Enlace(string? telefono, string mensaje)
    {
        var numero = NumeroInternacional(telefono);
        return $"https://wa.me/{numero}?text={Uri.EscapeDataString(mensaje)}";
    }

    /// <summary>
    /// Número en formato internacional sin "+" (Argentina: 549 + característica + número). Un teléfono cargado con
    /// el 54 se respeta; uno local se completa (sin el 0 de la característica). Si no parece un teléfono, vacío.
    /// No se puede quitar con certeza el "15" de un celular cargado a la antigua: conviene cargarlos sin él.
    /// </summary>
    public static string NumeroInternacional(string? telefono)
    {
        var digitos = new string((telefono ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        if (digitos.StartsWith("00", StringComparison.Ordinal))
            digitos = digitos[2..];
        if (!digitos.StartsWith("54", StringComparison.Ordinal))
            digitos = "549" + digitos.TrimStart('0');
        else if (!digitos.StartsWith("549", StringComparison.Ordinal))
            digitos = "549" + digitos[2..].TrimStart('0');
        return digitos.Length == 13 ? digitos : string.Empty; // 549 + los 10 dígitos de un número argentino
    }
}
