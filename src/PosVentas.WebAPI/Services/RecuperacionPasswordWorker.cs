using MediatR;
using PosVentas.Application.Features.Auth;

namespace PosVentas.WebAPI.Services;

/// <summary>
/// Procesa de a uno los pedidos de "olvidé mi contraseña" (<see cref="ColaRecuperacionPassword"/>): busca la cuenta,
/// guarda el enlace y manda el mail. Un pedido que falla queda en el log y no frena a los siguientes.
/// </summary>
public sealed class RecuperacionPasswordWorker(
    ColaRecuperacionPassword cola, IServiceScopeFactory scopes, ILogger<RecuperacionPasswordWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var pedido in cola.LeerAsync(stoppingToken))
        {
            try
            {
                // Un scope por pedido: DbContext y tenant propios, como un request
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ISender>().Send(pedido, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Falló un pedido de recuperación de contraseña.");
            }
        }
    }

    /// <summary>Parada normal (p. ej. un despliegue): termina los pedidos pendientes dentro del plazo de apagado.</summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        cola.Cerrar();
        if (ExecuteTask is { } tarea)
            await Task.WhenAny(tarea, Task.Delay(Timeout.Infinite, cancellationToken));
        if (cola.Pendientes > 0)
            logger.LogError("La API se detuvo con {Cantidad} pedido(s) de recuperación de contraseña sin procesar.", cola.Pendientes);
        await base.StopAsync(cancellationToken);
    }
}