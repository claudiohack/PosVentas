using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using PosVentas.Application.Common.Interfaces;

namespace PosVentas.IntegrationTests.Infrastructure;

/// <summary>Correo simulado: guarda los mails en memoria, nunca sale a internet.</summary>
public sealed partial class EmailSenderFalso : IEmailSender
{
    public sealed record Mail(string Destino, string Asunto, string Html, string Texto);

    private readonly ConcurrentQueue<Mail> _enviados = new();

    public bool Habilitado { get; set; } = true;

    /// <summary>Si es true, el próximo envío falla (Brevo caído).</summary>
    public bool FallarProximo { get; set; }

    /// <summary>Si tiene un destino, el próximo envío a ese destino falla (sin afectar los de otros tests).</summary>
    public string? FallarProximoPara { get; set; }

    /// <summary>Retiene los envíos a un destino hasta que se complete la tarea (Brevo lento).</summary>
    public (string Destino, Task Hasta)? Retener { get; set; }

    public IReadOnlyList<Mail> Enviados => [.. _enviados];

    public IReadOnlyList<Mail> Para(string destino) =>
        [.. _enviados.Where(m => string.Equals(m.Destino, destino, StringComparison.OrdinalIgnoreCase))];

    /// <summary>Espera los mails que se mandan fuera del request; falla si no llegan a tiempo.</summary>
    public async Task<IReadOnlyList<Mail>> EsperarAsync(string destino, string asunto, int cantidad = 1)
    {
        for (var intento = 0; intento < 300; intento++)
        {
            var mails = Para(destino).Where(m => m.Asunto == asunto).ToList();
            if (mails.Count >= cantidad)
                return mails;
            await Task.Delay(50);
        }
        throw new TimeoutException($"No llegaron {cantidad} mail(s) \"{asunto}\".");
    }

    /// <summary>Espera un mail a ese destino cuyo asunto empiece con el texto dado; falla si no llega a tiempo.</summary>
    public async Task<Mail> EsperarQueEmpieceAsync(string destino, string inicioAsunto)
    {
        for (var intento = 0; intento < 300; intento++)
        {
            if (Para(destino).FirstOrDefault(m => m.Asunto.StartsWith(inicioAsunto, StringComparison.Ordinal)) is { } mail)
                return mail;
            await Task.Delay(50);
        }
        throw new TimeoutException($"No llegó un mail que empiece con \"{inicioAsunto}\".");
    }

    public async Task EnviarAsync(string destino, string asunto, string html, string texto, CancellationToken ct)
    {
        if (FallarProximo)
        {
            FallarProximo = false;
            throw new HttpRequestException("Brevo simulado caído.");
        }
        if (FallarProximoPara is { } falla && string.Equals(falla, destino, StringComparison.OrdinalIgnoreCase))
        {
            FallarProximoPara = null;
            throw new HttpRequestException("Brevo simulado caído para este destino.");
        }
        if (Retener is { } retener && string.Equals(retener.Destino, destino, StringComparison.OrdinalIgnoreCase))
            await retener.Hasta.WaitAsync(ct);
        _enviados.Enqueue(new Mail(destino, asunto, html, texto));
    }

    /// <summary>Token del enlace de confirmación del último mail de confirmación a ese destino.</summary>
    public string TokenConfirmacion(string destino)
    {
        var mail = Para(destino).Last(m => m.Asunto == "Confirmá tu cuenta");
        return Uri.UnescapeDataString(EnlaceToken().Match(mail.Texto).Groups[1].Value);
    }

    /// <summary>Token del enlace del último mail de "olvidé mi contraseña" a ese destino.</summary>
    public string TokenRecuperacion(string destino)
    {
        var mail = Para(destino).Last(m => m.Asunto == "Cambiá tu contraseña de PosVentas");
        return Uri.UnescapeDataString(EnlaceRecuperacion().Match(mail.Texto).Groups[1].Value);
    }

    [GeneratedRegex(@"/registro/confirmar\?token=(\S+)")]
    private static partial Regex EnlaceToken();

    [GeneratedRegex(@"/recuperar/nueva\?token=(\S+)")]
    private static partial Regex EnlaceRecuperacion();
}
