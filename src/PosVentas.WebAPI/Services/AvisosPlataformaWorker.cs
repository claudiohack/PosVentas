using System.Net;
using Microsoft.Extensions.Options;
using PosVentas.Application.Common.AvisosPlataforma;
using PosVentas.Application.Common.Interfaces;

namespace PosVentas.WebAPI.Services;

/// <summary>
/// Manda por mail a HS Tech los avisos de <see cref="ColaAvisosPlataforma"/> (pagos y fallas de Mercado Pago).
/// Un envío que falla queda en el log y no frena a los siguientes.
/// </summary>
public sealed class AvisosPlataformaWorker(
    ColaAvisosPlataforma cola, IServiceScopeFactory scopes, IOptions<AvisosPlataformaOptions> opciones, IReloj reloj,
    ILogger<AvisosPlataformaWorker> logger) : BackgroundService
{
    private readonly Dictionary<string, DateTime> _ultimoPorClave = [];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var aviso in cola.LeerAsync(stoppingToken))
        {
            try
            {
                await EnviarAsync(aviso, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "No se pudo mandar el aviso a HS Tech \"{Asunto}\".", aviso.Asunto);
            }
        }
    }

    private async Task EnviarAsync(AvisoPlataforma aviso, CancellationToken ct)
    {
        var o = opciones.Value;
        if (string.IsNullOrWhiteSpace(o.Destino))
            return;

        var ahora = reloj.AhoraUtc;
        if (aviso.Agrupar is { } clave)
        {
            if (_ultimoPorClave.TryGetValue(clave, out var ultimo) && ahora - ultimo < TimeSpan.FromMinutes(o.MinutosEntreRepetidos))
            {
                logger.LogInformation("Aviso a HS Tech \"{Asunto}\" no enviado: ya se avisó hace menos de {Minutos} min.", aviso.Asunto, o.MinutosEntreRepetidos);
                return;
            }
            _ultimoPorClave[clave] = ahora;
        }

        await using var scope = scopes.CreateAsyncScope();
        var correo = scope.ServiceProvider.GetRequiredService<IEmailSender>();
        if (!correo.Habilitado)
        {
            logger.LogWarning("Aviso a HS Tech \"{Asunto}\" no enviado: el correo no está configurado.", aviso.Asunto);
            return;
        }

        var html = "<div style=\"font-family:Arial,sans-serif;font-size:14px;white-space:pre-line\">" +
                   WebUtility.HtmlEncode(aviso.Texto) + "</div>";
        await correo.EnviarAsync(o.Destino, aviso.Asunto, html, aviso.Texto, ct);
    }

    /// <summary>Parada normal (p. ej. un despliegue): termina de mandar los pendientes dentro del plazo de apagado.</summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        cola.Cerrar();
        if (ExecuteTask is { } tarea)
            await Task.WhenAny(tarea, Task.Delay(Timeout.Infinite, cancellationToken));
        if (cola.Pendientes > 0)
            logger.LogError("La API se detuvo con {Cantidad} aviso(s) a HS Tech sin mandar.", cola.Pendientes);
        await base.StopAsync(cancellationToken);
    }
}
