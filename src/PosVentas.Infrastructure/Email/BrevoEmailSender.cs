using System.Net.Http.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PosVentas.Application.Common.Interfaces;

namespace PosVentas.Infrastructure.Email;

/// <summary>Configuración del correo saliente (sección "Email"). La API key va en User Secrets o en Email__BrevoApiKey.</summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";

    /// <summary>API key de Brevo propia de la app ("posventas-app", solo emails transaccionales).</summary>
    public string? BrevoApiKey { get; set; }

    public string Remitente { get; set; } = "no-reply@hstech.com.ar";
    public string NombreRemitente { get; set; } = "PosVentas";

    /// <summary>no-reply@ no reenvía nada: las respuestas van a la casilla de PosVentas.</summary>
    public string ResponderA { get; set; } = "posventas@hstech.com.ar";

    public string PrefijoAsunto { get; set; } = "[PosVentas]";
    public int TimeoutSegundos { get; set; } = 20;
}

/// <summary>Envío por la API transaccional de Brevo (POST /v3/smtp/email). El dominio hstech.com.ar está autenticado.</summary>
public sealed class BrevoEmailSender(HttpClient http, IOptions<EmailOptions> opciones, ILogger<BrevoEmailSender> logger) : IEmailSender
{
    public const string UrlBase = "https://api.brevo.com/";

    public bool Habilitado => !string.IsNullOrWhiteSpace(opciones.Value.BrevoApiKey);

    public async Task EnviarAsync(string destino, string asunto, string html, string texto, CancellationToken ct)
    {
        var o = opciones.Value;
        if (!Habilitado)
            throw new InvalidOperationException("El envío de correos no está configurado (falta Email:BrevoApiKey).");

        using var pedido = new HttpRequestMessage(HttpMethod.Post, "v3/smtp/email")
        {
            Content = JsonContent.Create(new
            {
                sender = new { name = o.NombreRemitente, email = o.Remitente },
                replyTo = new { email = o.ResponderA },
                to = new[] { new { email = destino } },
                subject = $"{o.PrefijoAsunto} {asunto}",
                htmlContent = html,
                textContent = texto
            })
        };
        pedido.Headers.Add("api-key", o.BrevoApiKey);

        using var respuesta = await http.SendAsync(pedido, ct);
        if (!respuesta.IsSuccessStatusCode)
        {
            var detalle = await respuesta.Content.ReadAsStringAsync(ct);
            logger.LogError("Brevo respondió {Status} al enviar \"{Asunto}\": {Detalle}", (int)respuesta.StatusCode, asunto,
                detalle.Length > 300 ? detalle[..300] : detalle);
            throw new HttpRequestException($"No se pudo enviar el correo (Brevo {(int)respuesta.StatusCode}).");
        }
        logger.LogInformation("Correo \"{Asunto}\" enviado.", asunto); // sin el destinatario en el log (dato personal)
    }
}
