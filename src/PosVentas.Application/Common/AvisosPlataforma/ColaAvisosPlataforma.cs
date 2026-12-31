using System.Threading.Channels;

namespace PosVentas.Application.Common.AvisosPlataforma;

/// <summary>
/// Configuración de los avisos por mail a HS Tech (sección "AvisosPlataforma"): pagos de suscripciones y fallas
/// de Mercado Pago. Salen por el mismo correo de la app (Brevo).
/// </summary>
public sealed class AvisosPlataformaOptions
{
    public const string SectionName = "AvisosPlataforma";

    /// <summary>Casilla de HS Tech que recibe los avisos. Vacío = no se mandan.</summary>
    public string? Destino { get; set; } = "posventas@hstech.com.ar";

    /// <summary>Un aviso con la misma clave de agrupación no se repite antes de estos minutos (evita llenar la casilla).</summary>
    public int MinutosEntreRepetidos { get; set; } = 60;
}

/// <param name="Asunto">Sin el prefijo "[PosVentas]".</param>
/// <param name="Texto">Texto plano; el HTML se arma escapándolo.</param>
/// <param name="Agrupar">Si tiene valor, los avisos con la misma clave se mandan como mucho uno por ventana de tiempo.</param>
public sealed record AvisoPlataforma(string Asunto, string Texto, string? Agrupar = null);

/// <summary>
/// Avisos a la espera de mandarse fuera del request: un mail lento o caído nunca demora ni rompe el procesamiento
/// de un webhook. En memoria: si la API se cae de golpe se pierden los pendientes (quedan igual en el log).
/// </summary>
public sealed class ColaAvisosPlataforma
{
    public const int Capacidad = 100;

    private readonly Channel<AvisoPlataforma> _canal =
        Channel.CreateBounded<AvisoPlataforma>(new BoundedChannelOptions(Capacidad) { SingleReader = true });

    public int Pendientes => _canal.Reader.Count;

    /// <summary>False si la cola está llena o cerrada; nunca espera.</summary>
    public bool Encolar(AvisoPlataforma aviso) => _canal.Writer.TryWrite(aviso);

    public IAsyncEnumerable<AvisoPlataforma> LeerAsync(CancellationToken ct) => _canal.Reader.ReadAllAsync(ct);

    public void Cerrar() => _canal.Writer.TryComplete();
}
