using PosVentas.Domain.Common;

namespace PosVentas.Domain.Entities;

/// <summary>
/// Caja del comercio. Cada usuario abre en ella su propio turno (<see cref="CajaSesion"/>): pueden estar abiertos
/// a la vez los turnos de varios usuarios, uno por usuario (lo garantiza un índice único filtrado).
/// </summary>
public sealed class Caja : TenantEntity
{
    public const int LongitudMaximaNombre = 100;

    public string Nombre { get; private set; } = string.Empty;
    public bool EstaActivo { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    private Caja(Guid id) : base(id) { }

    // Requerido por EF Core
    private Caja() { }

    public static Caja Crear(string nombre)
    {
        var caja = new Caja(Guid.NewGuid()) { EstaActivo = true };
        caja.Renombrar(nombre);
        return caja;
    }

    public void Renombrar(string nombre)
    {
        if (string.IsNullOrWhiteSpace(nombre))
            throw new DomainException("El nombre de la caja es obligatorio.");
        Nombre = nombre.Trim();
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
}
