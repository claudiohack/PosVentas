using System.Globalization;
using PosVentas.Domain.Entities;

namespace PosVentas.Application.Features.Auth;

// Mails de la suscripción (mismo estilo que los del registro: Envolver, Boton y H están en RegistroAbiertoFeatures)
internal static partial class PlantillasCorreo
{
    // Argentina no tiene horario de verano: UTC-3 todo el año
    private static readonly TimeSpan HoraArgentina = TimeSpan.FromHours(-3);
    private static readonly CultureInfo Cultura = CultureInfo.GetCultureInfo("es-AR");

    /// <summary>Aviso de fin de la prueba gratuita, <paramref name="dias"/> días (7 o 1) antes del vencimiento.</summary>
    public static (string Asunto, string Html, string Texto) AvisoFinPrueba(string nombre, string comercio, DateTime venceUtc,
        DateTime ahoraUtc, int dias, string url, string contacto, bool pagoDisponible, string? avisoNoDisponible)
    {
        var vence = venceUtc + HoraArgentina;
        var hoy = (ahoraUtc + HoraArgentina).Date;
        var fecha = vence.ToString("dddd d 'de' MMMM", Cultura);
        var cuando = vence.Date == hoy ? $"hoy a las {vence:HH:mm}"
            : vence.Date == hoy.AddDays(1) ? $"mañana, {fecha}"
            : $"el {fecha}";
        var asunto = dias <= 1 ? $"Tu prueba de PosVentas termina {(vence.Date == hoy ? "hoy" : "mañana")}"
            : $"Tu prueba de PosVentas termina en {dias} días";
        var urlSuscripcion = $"{url}/suscripcion";

        var noDisponible = string.IsNullOrWhiteSpace(avisoNoDisponible) ? "El pago online todavía no está disponible." : avisoNoDisponible.Trim();
        var (comoSeguirHtml, comoSeguirTexto) = pagoDisponible
            ? ("<p>Para seguir usando PosVentas, elegí tu plan en <strong>Mi suscripción</strong>: autorizás tu tarjeta una vez con Mercado Pago y se cobra solo cada mes.</p>",
               "Para seguir usando PosVentas, elegí tu plan en Mi suscripción: autorizás tu tarjeta una vez con Mercado Pago y se cobra solo cada mes.")
            : ($"<p>{H(noDisponible)} Si tu prueba termina antes, <strong>respondé este mail y la extendemos sin costo</strong>.</p>",
               $"{noDisponible} Si tu prueba termina antes, respondé este mail y la extendemos sin costo.");
        var siNo =
            $"Si no elegís un plan, tenés {Suscripcion.DiasGracia} días de gracia; después la cuenta queda en solo lectura: podés entrar y consultar " +
            $"tu información, pero no vender ni facturar. Tus datos se conservan {Suscripcion.DiasConservacionDatos} días. No se cobra nada automáticamente.";
        var destino = pagoDisponible ? urlSuscripcion : url;

        var html = Envolver(
            $"<p>Hola {H(nombre)}:</p>" +
            $"<p>La prueba gratuita de <strong>{H(comercio)}</strong> en PosVentas termina <strong>{H(cuando)}</strong>.</p>" +
            comoSeguirHtml +
            Boton(destino, pagoDisponible ? "Elegir mi plan" : "Ir a PosVentas") +
            $"<p style=\"font-size:13px;color:#5b6474\">{H(siNo)}</p>" +
            $"<p style=\"font-size:13px;color:#5b6474\">¿Dudas? Respondé este mail o escribinos a {H(contacto)}.</p>");
        var texto =
            $"Hola {nombre}:\n\nLa prueba gratuita de {comercio} en PosVentas termina {cuando}.\n\n{comoSeguirTexto}\n\n" +
            $"{destino}\n\n{siNo}\n\n¿Dudas? Escribinos a {contacto}.\n\nPosVentas · HS Tech";
        return (asunto, html, texto);
    }
}
