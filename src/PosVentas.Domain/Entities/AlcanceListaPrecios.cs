using PosVentas.Domain.Enums;

namespace PosVentas.Domain.Entities;

/// <summary>Una categoría, un proveedor o un artículo al que se aplica una lista de precios. Lo maneja la lista.</summary>
public sealed class AlcanceListaPrecios
{
    public TipoAlcanceLista Tipo { get; private set; }
    public Guid ReferenciaId { get; private set; }

    internal AlcanceListaPrecios(TipoAlcanceLista tipo, Guid referenciaId)
    {
        Tipo = tipo;
        ReferenciaId = referenciaId;
    }

    // Requerido por EF Core
    private AlcanceListaPrecios() { }
}
