using System.Threading.Channels;

namespace PosVentas.Application.Features.Auth;

/// <summary>
/// Pedidos de "olvidé mi contraseña" a la espera de procesarse fuera del request: así la respuesta tarda lo mismo
/// exista o no la cuenta. En memoria: si la API se cae de golpe se pierden los pendientes y la persona vuelve a
/// pedir el enlace (en una parada normal se terminan antes de salir).
/// </summary>
public sealed class ColaRecuperacionPassword
{
    public const int Capacidad = 200;

    private readonly Channel<ProcesarRecuperacionPasswordCommand> _canal =
        Channel.CreateBounded<ProcesarRecuperacionPasswordCommand>(new BoundedChannelOptions(Capacidad) { SingleReader = true });

    public int Pendientes => _canal.Reader.Count;

    /// <summary>False si la cola está llena o cerrada; nunca espera.</summary>
    public bool Encolar(ProcesarRecuperacionPasswordCommand pedido) => _canal.Writer.TryWrite(pedido);

    public IAsyncEnumerable<ProcesarRecuperacionPasswordCommand> LeerAsync(CancellationToken ct) => _canal.Reader.ReadAllAsync(ct);

    /// <summary>No acepta más pedidos; los que ya están se terminan de leer.</summary>
    public void Cerrar() => _canal.Writer.TryComplete();
}