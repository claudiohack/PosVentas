using MediatR;
using Microsoft.Extensions.Options;
using PosVentas.Application.Features.Suscripciones;

namespace PosVentas.WebAPI.Services;

/// <summary>Sección "AvisosSuscripcion": avisos por mail del fin de la prueba gratuita (y la extensión a la fecha mínima).</summary>
public sealed class AvisosSuscripcionOptions
{
    public const string SectionName = "AvisosSuscripcion";

    public bool Habilitado { get; set; } = true;
    public int IntervaloMinutos { get; set; } = 60;

    /// <summary>Franja horaria de Argentina en la que se mandan los mails (no a la madrugada).</summary>
    public int HoraDesde { get; set; } = 9;
    public int HoraHasta { get; set; } = 21;
}

/// <summary>
/// Cada <see cref="AvisosSuscripcionOptions.IntervaloMinutos"/> lleva las pruebas a la fecha mínima configurada
/// (<see cref="PruebaOptions"/>) y, dentro de la franja horaria, manda los avisos de fin de prueba pendientes. Si la API se reinicia no se pierde ni se duplica nada: cada aviso queda registrado en la
/// suscripción. Supone una sola instancia de la API (como hoy): con varias, dos podrían mandar el mismo aviso.
/// </summary>
public sealed class AvisosSuscripcionWorker(
    IServiceScopeFactory scopes, IOptions<AvisosSuscripcionOptions> opciones, ILogger<AvisosSuscripcionWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = opciones.Value;
        if (!o.Habilitado)
            return;

        // Espera inicial corta: que la API termine de arrancar (migraciones, verificaciones) antes de la primera pasada
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        using var temporizador = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, o.IntervaloMinutos)));
        do
        {
            var horaArgentina = DateTime.UtcNow.AddHours(-3).Hour;
            await PasadaAsync(enviarAvisos: horaArgentina >= o.HoraDesde && horaArgentina < o.HoraHasta, stoppingToken);
        }
        while (await temporizador.WaitForNextTickAsync(stoppingToken));
    }

    private async Task PasadaAsync(bool enviarAvisos, CancellationToken ct)
    {
        try
        {
            // Un scope por pasada: DbContext y tenant propios, como un request
            await using var scope = scopes.CreateAsyncScope();
            var mediator = scope.ServiceProvider.GetRequiredService<ISender>();

            // Primero la fecha mínima de la prueba (a cualquier hora): así no se avisa el fin de una prueba que se extiende
            await mediator.Send(new AplicarFinMinimoPruebaCommand(), ct);
            if (!enviarAvisos)
                return;

            var avisados = await mediator.Send(new EnviarAvisosFinPruebaCommand(), ct);
            if (avisados > 0)
                logger.LogInformation("Avisos de fin de prueba enviados a {Cantidad} comercio(s).", avisados);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Falló la pasada de extensión y avisos de fin de prueba.");
        }
    }
}
