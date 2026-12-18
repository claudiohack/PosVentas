using PosVentas.Domain.Common;
using PosVentas.Domain.ValueObjects;

namespace PosVentas.Domain.Entities;

/// <summary>
/// Lista de precios (mayorista, revendedor…). El precio de cada artículo en la lista es
/// costo × (1 + <see cref="PorcentajeGanancia"/> / 100): el porcentaje de la lista REEMPLAZA al margen propio del
/// artículo. Un artículo sin costo cargado se vende a su precio propio (no hay base para la fórmula).
/// </summary>
public sealed class ListaPrecios : TenantEntity
{
    public const int LongitudMaximaNombre = 60;
    public const decimal PorcentajeMaximo = 10_000m;

    public string Nombre { get; private set; } = string.Empty;
    public decimal PorcentajeGanancia { get; private set; }
    public bool EstaActivo { get; private set; }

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

    /// <summary>Precio neto (sin IVA) del artículo en esta lista.</summary>
    public Money PrecioPara(Producto producto)
    {
        ArgumentNullException.ThrowIfNull(producto);
        return PrecioPara(producto.PrecioCompra, producto.PrecioVenta, PorcentajeGanancia);
    }

    /// <summary>Misma fórmula sin la entidad (vista previa de un porcentaje todavía no guardado).</summary>
    public static Money PrecioPara(Money costo, Money precioPropio, decimal porcentajeGanancia) =>
        costo.Monto > 0 ? costo.Multiplicar(1 + porcentajeGanancia / 100m) : precioPropio;
}
