using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Domain.Fiscal;

namespace PosVentas.Application.Features.Suscripciones;

/// <summary>
/// Sección "Prueba": hasta qué día dura como mínimo la prueba gratuita. Mientras no haya cobro habilitado, ninguna
/// prueba termina antes de que se pueda pagar: si el encendido se corre, se cambia la fecha acá, sin tocar código.
/// </summary>
public sealed class PruebaOptions
{
    public const string SectionName = "Prueba";

    /// <summary>Último día de prueba (inclusive, hora de la Argentina). Vacío: la prueba dura solo los días fijos.</summary>
    public DateOnly? GratisHasta { get; set; }

    /// <summary>Instante en que termina ese día en la Argentina (23:59:59), o null si no hay fecha mínima.</summary>
    public DateTime? FinMinimoUtc =>
        GratisHasta is { } dia ? FechaFiscal.InicioDelDiaUtc(dia.AddDays(1)).AddSeconds(-1) : null;
}

/// <summary>
/// Proceso programado: lleva hasta <see cref="PruebaOptions.GratisHasta"/> las pruebas que terminaban antes (las nuevas
/// ya nacen con esa fecha). Así, correr la fecha en la configuración extiende a todos. Devuelve cuántas extendió.
/// </summary>
public sealed record AplicarFinMinimoPruebaCommand : IRequest<int>;

public sealed class AplicarFinMinimoPruebaCommandHandler(
    IApplicationDbContext db, IOptions<PruebaOptions> opciones, ILogger<AplicarFinMinimoPruebaCommandHandler> logger)
    : IRequestHandler<AplicarFinMinimoPruebaCommand, int>
{
    public async Task<int> Handle(AplicarFinMinimoPruebaCommand r, CancellationToken ct)
    {
        if (opciones.Value.FinMinimoUtc is not { } fin)
            return 0;

        // Suscripciones no es una entidad de tenant: abarca a todos los comercios
        var cortas = await db.Suscripciones.Where(s => s.EnPrueba && s.VenceUtc < fin).ToListAsync(ct);
        var extendidas = cortas.Count(s => s.ExtenderPruebaHasta(fin));
        if (extendidas > 0)
        {
            await db.SaveChangesAsync(ct);
            logger.LogInformation("Prueba gratuita extendida hasta {Fin:u} en {Cantidad} comercio(s).", fin, extendidas);
        }
        return extendidas;
    }
}
