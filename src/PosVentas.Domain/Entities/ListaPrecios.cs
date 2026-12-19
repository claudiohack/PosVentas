using PosVentas.Domain.Common;
using PosVentas.Domain.Enums;
using PosVentas.Domain.ValueObjects;

namespace PosVentas.Domain.Entities;

/// <summary>
/// Lista de precios (mayorista, revendedor…). El precio de cada artículo en la lista es
/// costo × (1 + <see cref="PorcentajeGanancia"/> / 100): el porcentaje de la lista REEMPLAZA al margen propio del
/// artículo. Un artículo sin costo cargado se vende a su precio propio (no hay base para la fórmula).
/// La lista vale para todos los artículos o solo para los de ciertas categorías, proveedores o artículos sueltos
/// (<see cref="AplicaATodos"/>); los que quedan afuera se venden a su precio propio.
/// </summary>
public sealed class ListaPrecios : TenantEntity
{
    public const int LongitudMaximaNombre = 60;
    public const decimal PorcentajeMaximo = 10_000m;
    public const int AlcanceMaximo = 1_000;

    private readonly List<AlcanceListaPrecios> _alcance = [];

    public string Nombre { get; private set; } = string.Empty;
    public decimal PorcentajeGanancia { get; private set; }
    public bool EstaActivo { get; private set; }

    /// <summary>True: vale para todos los artículos. False: solo para lo elegido en <see cref="Alcance"/>.</summary>
    public bool AplicaATodos { get; private set; } = true;

    public IReadOnlyCollection<AlcanceListaPrecios> Alcance => _alcance.AsReadOnly();

    private ListaPrecios(Guid id) : base(id) { }

    // Requerido por EF Core
    private ListaPrecios() { }

    public static ListaPrecios Crear(string nombre, decimal porcentajeGanancia)
    {
        var lista = new ListaPrecios(Guid.NewGuid()) { EstaActivo = true };
        lista.Actualizar(nombre, porcentajeGanancia);
        return lista;
    }

    public void Actualizar(string nombre, decimal porcentajeGanancia)
    {
        if (string.IsNullOrWhiteSpace(nombre))
            throw new DomainException("El nombre de la lista es obligatorio.");
        if (nombre.Trim().Length > LongitudMaximaNombre)
            throw new DomainException($"El nombre de la lista admite hasta {LongitudMaximaNombre} caracteres.");
        if (porcentajeGanancia is < 0 or > PorcentajeMaximo)
            throw new DomainException("El porcentaje de la lista debe estar entre 0 y 10.000 %.");

        Nombre = nombre.Trim();
        PorcentajeGanancia = porcentajeGanancia;
        MarcarModificado();
    }

    public void Desactivar()
    {
        EstaActivo = false;
        MarcarModificado();
    }

    public void Activar()
    {
        EstaActivo = true;
        MarcarModificado();
    }

    /// <summary>
    /// Define a qué artículos se aplica. Con <paramref name="todos"/> se ignoran las selecciones; sin él, hace falta
    /// elegir al menos una categoría, un proveedor o un artículo.
    /// </summary>
    public void FijarAlcance(bool todos, IEnumerable<Guid>? categoriaIds, IEnumerable<Guid>? proveedorIds, IEnumerable<Guid>? productoIds)
    {
        var deseado = todos
            ? new HashSet<(TipoAlcanceLista, Guid)>()
            : (categoriaIds ?? []).Select(id => (TipoAlcanceLista.Categoria, id))
                .Concat((proveedorIds ?? []).Select(id => (TipoAlcanceLista.Proveedor, id)))
                .Concat((productoIds ?? []).Select(id => (TipoAlcanceLista.Producto, id)))
                .Where(x => x.id != Guid.Empty)
                .ToHashSet();

        if (!todos && deseado.Count == 0)
            throw new DomainException("Elegí al menos una categoría, un proveedor o un artículo, o aplicá la lista a todos los artículos.");
        if (deseado.Count > AlcanceMaximo)
            throw new DomainException($"Una lista admite hasta {AlcanceMaximo} categorías, proveedores y artículos elegidos.");

        // Se quita lo que sobra y se agrega lo que falta (sin borrar y volver a crear lo que sigue igual)
        _alcance.RemoveAll(a => !deseado.Contains((a.Tipo, a.ReferenciaId)));
        foreach (var (tipo, id) in deseado.Where(d => !_alcance.Any(a => a.Tipo == d.Item1 && a.ReferenciaId == d.Item2)))
            _alcance.Add(new AlcanceListaPrecios(tipo, id));
        AplicaATodos = todos;
        MarcarModificado();
    }

    /// <summary>Si el artículo entra en la lista (por ser para todos, o por su categoría, su proveedor o por sí mismo).</summary>
    public bool Incluye(Producto producto) =>
        AplicaATodos || _alcance.Any(a =>
            (a.Tipo == TipoAlcanceLista.Categoria && a.ReferenciaId == producto.CategoriaId)
            || (a.Tipo == TipoAlcanceLista.Proveedor && a.ReferenciaId == producto.ProveedorId)
            || (a.Tipo == TipoAlcanceLista.Producto && a.ReferenciaId == producto.Id));

    /// <summary>Precio neto (sin IVA) del artículo en esta lista. Si el artículo no entra en la lista, su precio propio.</summary>
    public Money PrecioPara(Producto producto)
    {
        ArgumentNullException.ThrowIfNull(producto);
        return Incluye(producto) ? PrecioPara(producto.PrecioCompra, producto.PrecioVenta, PorcentajeGanancia) : producto.PrecioVenta;
    }

    /// <summary>Misma fórmula sin la entidad (vista previa de un porcentaje todavía no guardado).</summary>
    public static Money PrecioPara(Money costo, Money precioPropio, decimal porcentajeGanancia) =>
        costo.Monto > 0 ? costo.Multiplicar(1 + porcentajeGanancia / 100m) : precioPropio;
}
