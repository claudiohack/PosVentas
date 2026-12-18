using PosVentas.Domain.Common;
using PosVentas.Domain.Enums;

namespace PosVentas.Domain.Entities;

/// <summary>
/// Pedido de un cliente (preventa de distribuidora). No reserva stock ni fija precios: al confirmarlo se registra
/// la venta, con el stock, la lista y los precios de ese momento, y queda enlazada al pedido.
/// </summary>
public sealed class Pedido : TenantEntity
{
    public const int LongitudMaximaObservaciones = 500;
    public const int ItemsMaximos = 200;

    /// <summary>Número correlativo dentro del comercio.</summary>
    public int Numero { get; private set; }
    public DateTime FechaUtc { get; private set; }
    public Guid ClienteId { get; private set; }
    /// <summary>Quién tomó el pedido.</summary>
    public Guid UsuarioId { get; private set; }
    public string? Observaciones { get; private set; }
    /// <summary>Día de entrega pactado (opcional).</summary>
    public DateOnly? FechaEntrega { get; private set; }
    public EstadoPedido Estado { get; private set; }

    public Guid? VentaId { get; private set; }
    public DateTime? ConfirmadoUtc { get; private set; }
    public DateTime? CanceladoUtc { get; private set; }
    public string? MotivoCancelacion { get; private set; }

    /// <summary>Concurrencia optimista: dos cajas no pueden confirmar el mismo pedido.</summary>
    public byte[] RowVersion { get; private set; } = [];

    private readonly List<PedidoItem> _items = [];
    public IReadOnlyCollection<PedidoItem> Items => _items.AsReadOnly();

    private Pedido(Guid id) : base(id) { }

    // Requerido por EF Core
    private Pedido() { }

    public static Pedido Crear(int numero, Guid clienteId, Guid usuarioId, DateTime ahoraUtc, string? observaciones, DateOnly? fechaEntrega)
    {
        if (numero <= 0)
            throw new DomainException("El número de pedido no es válido.");
        if (clienteId == Guid.Empty)
            throw new DomainException("El pedido necesita un cliente.");
        if (usuarioId == Guid.Empty)
            throw new DomainException("El usuario es obligatorio.");

        var pedido = new Pedido(Guid.NewGuid())
        {
            Numero = numero,
            FechaUtc = ahoraUtc,
            UsuarioId = usuarioId,
            Estado = EstadoPedido.Pendiente
        };
        pedido.Actualizar(clienteId, observaciones, fechaEntrega);
        return pedido;
    }

    public void Actualizar(Guid clienteId, string? observaciones, DateOnly? fechaEntrega)
    {
        ExigirPendiente();
        if (clienteId == Guid.Empty)
            throw new DomainException("El pedido necesita un cliente.");
        var obs = string.IsNullOrWhiteSpace(observaciones) ? null : observaciones.Trim();
        if (obs is { Length: > LongitudMaximaObservaciones })
            throw new DomainException($"Las observaciones admiten hasta {LongitudMaximaObservaciones} caracteres.");

        ClienteId = clienteId;
        Observaciones = obs;
        FechaEntrega = fechaEntrega;
        MarcarModificado();
    }

    /// <summary>Reemplaza los renglones (un renglón por artículo; repetidos se suman).</summary>
    public void FijarItems(IEnumerable<(Producto Producto, decimal Cantidad)> items)
    {
        ExigirPendiente();
        var agrupados = items.GroupBy(i => i.Producto.Id)
            .Select(g => (g.First().Producto, Cantidad: g.Sum(i => i.Cantidad)))
            .ToList();
        if (agrupados.Count == 0)
            throw new DomainException("El pedido debe tener al menos un artículo.");
        if (agrupados.Count > ItemsMaximos)
            throw new DomainException($"El pedido no puede superar {ItemsMaximos} artículos.");

        _items.Clear();
        foreach (var (producto, cantidad) in agrupados)
        {
            if (!producto.EstaActivo)
                throw new DomainException($"El producto '{producto.Nombre}' está dado de baja.");
            _items.Add(PedidoItem.Crear(Id, producto, cantidad));
        }
        MarcarModificado();
    }

    /// <summary>Enlaza la venta con la que se confirmó (lo hace la registración de la venta, en la misma transacción).</summary>
    public void Confirmar(Guid ventaId, Guid clienteVentaId, DateTime ahoraUtc)
    {
        ExigirPendiente();
        if (ventaId == Guid.Empty)
            throw new DomainException("La venta no es válida.");
        if (clienteVentaId != ClienteId)
            throw new DomainException("La venta del pedido tiene que ser al mismo cliente.");
        VentaId = ventaId;
        ConfirmadoUtc = ahoraUtc;
        Estado = EstadoPedido.Confirmado;
        MarcarModificado();
    }

    public void Cancelar(string? motivo, DateTime ahoraUtc)
    {
        ExigirPendiente();
        var texto = string.IsNullOrWhiteSpace(motivo) ? null : motivo.Trim();
        if (texto is { Length: > LongitudMaximaObservaciones })
            throw new DomainException($"El motivo admite hasta {LongitudMaximaObservaciones} caracteres.");
        MotivoCancelacion = texto;
        CanceladoUtc = ahoraUtc;
        Estado = EstadoPedido.Cancelado;
        MarcarModificado();
    }

    private void ExigirPendiente()
    {
        if (Estado == EstadoPedido.Confirmado)
            throw new DomainException($"El pedido {Numero} ya está confirmado.");
        if (Estado == EstadoPedido.Cancelado)
            throw new DomainException($"El pedido {Numero} está cancelado.");
    }
}

/// <summary>Renglón de un pedido: artículo y cantidad (el precio se define al confirmar).</summary>
public sealed class PedidoItem : TenantEntity
{
    public Guid PedidoId { get; private set; }
    public Guid ProductoId { get; private set; }
    /// <summary>Nombre al tomar el pedido (para mostrarlo aunque el artículo cambie).</summary>
    public string NombreProducto { get; private set; } = string.Empty;
    public decimal Cantidad { get; private set; }

    private PedidoItem(Guid id) : base(id) { }

    // Requerido por EF Core
    private PedidoItem() { }

    internal static PedidoItem Crear(Guid pedidoId, Producto producto, decimal cantidad)
    {
        if (cantidad <= 0)
            throw new DomainException("La cantidad debe ser mayor a cero.");
        return new PedidoItem(Guid.NewGuid())
        {
            PedidoId = pedidoId,
            ProductoId = producto.Id,
            NombreProducto = producto.Nombre,
            Cantidad = cantidad
        };
    }
}
