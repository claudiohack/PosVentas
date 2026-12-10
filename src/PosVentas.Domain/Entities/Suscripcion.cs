using PosVentas.Domain.Common;
using PosVentas.Domain.Enums;

namespace PosVentas.Domain.Entities;

/// <summary>
/// Suscripción de un comercio a un plan. El estado no se guarda: se deriva de <see cref="VenceUtc"/> y del
/// momento de la consulta (sin procesos programados que lo "pasen" de estado):
/// en prueba / activa hasta el vencimiento → en gracia <see cref="DiasGracia"/> días → solo lectura.
/// No es una entidad de tenant: la administran los administradores de la plataforma (HS Tech).
/// </summary>
public sealed class Suscripcion : Entity<Guid>
{
    public const int DiasPrueba = 30;
    public const int DiasGracia = 7;
    public const int MesesMaximosPorPago = 24;

    /// <summary>Días que se conservan los datos en solo lectura después de la baja (Términos y Privacidad).</summary>
    public const int DiasConservacionDatos = 90;

    public Guid ComercioId { get; private set; }
    public Guid PlanId { get; private set; }
    public Plan? Plan { get; private set; }

    /// <summary>true hasta el primer pago: el período vigente es la prueba gratuita.</summary>
    public bool EnPrueba { get; private set; }

    /// <summary>Fin del período pagado (o de la prueba). Después corren los días de gracia.</summary>
    public DateTime VenceUtc { get; private set; }

    public const int LongitudMaximaIdExterno = 100;

    /// <summary>Débito automático vigente en Mercado Pago (id de la "preapproval"); null si paga por otro medio.</summary>
    public string? PreaprobacionMercadoPagoId { get; private set; }

    public EstadoDebitoAutomatico? DebitoAutomatico { get; private set; }

    public byte[] RowVersion { get; private set; } = [];

    /// <summary>Anticipación de los avisos por mail del fin de la prueba gratuita, del primero al último.</summary>
    public static readonly IReadOnlyList<int> DiasAvisoFinPrueba = [7, 1];

    /// <summary>Vencimiento al que corresponde el último aviso de fin de prueba enviado (si la prueba se extiende, se vuelve a avisar).</summary>
    public DateTime? AvisoPruebaVenceUtc { get; private set; }

    /// <summary>Anticipación en días del último aviso de fin de prueba enviado para <see cref="AvisoPruebaVenceUtc"/>.</summary>
    public int? AvisoPruebaDias { get; private set; }

    public DateTime FinGraciaUtc => VenceUtc.AddDays(DiasGracia);

    private Suscripcion(Guid id) : base(id) { }

    // Requerido por EF Core
    private Suscripcion() { }

    /// <summary>
    /// Fin de una prueba que empieza ahora: <see cref="DiasPrueba"/> días o, si es posterior, <paramref name="finMinimoUtc"/>
    /// (mientras no haya cobro, ninguna prueba termina antes de que se pueda pagar).
    /// </summary>
    public static DateTime FinPrueba(DateTime ahoraUtc, DateTime? finMinimoUtc)
    {
        var fin = ahoraUtc.AddDays(DiasPrueba);
        return finMinimoUtc > fin ? finMinimoUtc.Value : fin;
    }

    /// <summary>Suscripción de un comercio nuevo: prueba gratis con el plan indicado hasta <see cref="FinPrueba"/>.</summary>
    public static Suscripcion IniciarPrueba(Guid comercioId, Plan plan, DateTime ahoraUtc, DateTime? finMinimoUtc = null)
    {
        if (comercioId == Guid.Empty)
            throw new DomainException("El comercio de la suscripción es obligatorio.");
        if (!plan.EstaActivo)
            throw new DomainException($"El plan '{plan.Nombre}' no está disponible.");

        return new Suscripcion(Guid.NewGuid())
        {
            ComercioId = comercioId,
            PlanId = plan.Id,
            Plan = plan,
            EnPrueba = true,
            VenceUtc = FinPrueba(ahoraUtc, finMinimoUtc)
        };
    }

    /// <summary>
    /// Lleva la prueba hasta <paramref name="finUtc"/> si terminaba antes (también si ya había vencido: sin cobro
    /// habilitado no había forma de pagar). No acorta pruebas ni toca suscripciones pagadas. true si cambió.
    /// </summary>
    public bool ExtenderPruebaHasta(DateTime finUtc)
    {
        if (!EnPrueba || VenceUtc >= finUtc)
            return false;
        VenceUtc = finUtc;
        MarcarModificado();
        return true;
    }

    public EstadoSuscripcion EstadoEn(DateTime ahoraUtc) =>
        ahoraUtc <= VenceUtc ? (EnPrueba ? EstadoSuscripcion.Prueba : EstadoSuscripcion.Activa)
        : ahoraUtc <= FinGraciaUtc ? EstadoSuscripcion.EnGracia
        : EstadoSuscripcion.SoloLectura;

    /// <summary>Días que faltan para el próximo hito: el vencimiento o, en gracia, el pase a solo lectura (0 si ya pasó).</summary>
    public int DiasRestantesEn(DateTime ahoraUtc)
    {
        var hito = ahoraUtc <= VenceUtc ? VenceUtc : FinGraciaUtc;
        return Math.Max(0, (int)Math.Ceiling((hito - ahoraUtc).TotalDays));
    }

    /// <summary>
    /// Acredita <paramref name="meses"/> meses de servicio. Si la suscripción está al día, se suman al vencimiento
    /// (los días de prueba que quedaban se respetan); si ya venció, el nuevo período corre desde hoy.
    /// </summary>
    public DateTime AcreditarMeses(int meses, DateTime ahoraUtc)
    {
        if (meses is < 1 or > MesesMaximosPorPago)
            throw new DomainException($"Se pueden acreditar entre 1 y {MesesMaximosPorPago} meses por pago.");

        var desde = VenceUtc > ahoraUtc ? VenceUtc : ahoraUtc;
        VenceUtc = desde.AddMonths(meses);
        EnPrueba = false;
        MarcarModificado();
        return VenceUtc;
    }

    /// <summary>
    /// El comercio autorizó un débito automático en Mercado Pago para <paramref name="plan"/>: pasa a ese plan
    /// (aunque HS Tech haya dejado de ofrecerlo después de iniciado el pago) y reemplaza el débito anterior.
    /// Devuelve el id del débito anterior, que hay que cancelar en Mercado Pago para no cobrar dos veces.
    /// </summary>
    public string? VincularDebitoAutomatico(string preaprobacionId, Plan plan)
    {
        if (string.IsNullOrWhiteSpace(preaprobacionId) || preaprobacionId.Length > LongitudMaximaIdExterno)
            throw new DomainException("El identificador del débito automático no es válido.");

        var anterior = PreaprobacionMercadoPagoId != preaprobacionId ? PreaprobacionMercadoPagoId : null;
        PreaprobacionMercadoPagoId = preaprobacionId;
        DebitoAutomatico = EstadoDebitoAutomatico.Activo;
        PlanId = plan.Id;
        Plan = plan;
        MarcarModificado();
        return anterior;
    }

    /// <summary>Pausa, reanudación o cancelación del débito vigente (el servicio sigue hasta <see cref="VenceUtc"/>).</summary>
    public void ActualizarDebitoAutomatico(EstadoDebitoAutomatico estado)
    {
        if (PreaprobacionMercadoPagoId is null)
            throw new DomainException("La suscripción no tiene un débito automático.");
        DebitoAutomatico = estado;
        MarcarModificado();
    }

    /// <summary>
    /// Aviso de fin de prueba que corresponde mandar ahora (7 o 1 días de anticipación), o null si no hay ninguno.
    /// Se manda el más urgente que corresponda y nunca dos veces el mismo para el mismo vencimiento: si el servicio
    /// estuvo caído y ya falta menos de un día, va directo el último. Una prueba extendida vuelve a avisar.
    /// </summary>
    public int? AvisoFinPruebaPendienteEn(DateTime ahoraUtc)
    {
        if (!EnPrueba || ahoraUtc > VenceUtc)
            return null;

        var faltan = VenceUtc - ahoraUtc;
        int? aviso = null;
        foreach (var dias in DiasAvisoFinPrueba)
        {
            if (faltan <= TimeSpan.FromDays(dias))
                aviso = dias; // la lista va de mayor a menor anticipación: queda el más urgente
        }
        if (aviso is null)
            return null;

        var yaAvisado = AvisoPruebaVenceUtc == VenceUtc && AvisoPruebaDias <= aviso;
        return yaAvisado ? null : aviso;
    }

    /// <summary>Deja constancia del aviso de fin de prueba enviado, para no repetirlo.</summary>
    public void RegistrarAvisoFinPrueba(int dias)
    {
        if (!DiasAvisoFinPrueba.Contains(dias))
            throw new DomainException("Anticipación de aviso no válida.");
        AvisoPruebaVenceUtc = VenceUtc;
        AvisoPruebaDias = dias;
        MarcarModificado();
    }

    public const int DiasMaximosExtension = 90;

    /// <summary>
    /// HS Tech extiende la prueba gratuita (p. ej. mientras no haya cobro real). Si ya venció, los días corren desde hoy.
    /// Solo vale para una suscripción que sigue en prueba: una pagada se extiende registrando un pago.
    /// </summary>
    public DateTime ExtenderPrueba(int dias, DateTime ahoraUtc)
    {
        if (!EnPrueba)
            throw new DomainException("La suscripción ya no está en prueba: para darle más tiempo, registrá un pago.");
        if (dias is < 1 or > DiasMaximosExtension)
            throw new DomainException($"La prueba se puede extender entre 1 y {DiasMaximosExtension} días.");

        var desde = VenceUtc > ahoraUtc ? VenceUtc : ahoraUtc;
        VenceUtc = desde.AddDays(dias);
        MarcarModificado();
        return VenceUtc;
    }

    public void CambiarPlan(Plan plan)
    {
        if (plan.Id == PlanId)
            return;
        if (!plan.EstaActivo)
            throw new DomainException($"El plan '{plan.Nombre}' no está disponible.");
        PlanId = plan.Id;
        Plan = plan;
        MarcarModificado();
    }
}

/// <summary>
/// Pago acreditado a una suscripción (historial). En este paso los registra HS Tech a mano; con la integración
/// de Mercado Pago llegarán también por webhook, con la referencia del pago.
/// </summary>
public sealed class PagoSuscripcion : Entity<Guid>
{
    public const int LongitudMaximaReferencia = 100;
    public const int LongitudMaximaNota = 250;

    public Guid SuscripcionId { get; private set; }
    public Guid ComercioId { get; private set; }
    public Guid PlanId { get; private set; }
    public decimal Monto { get; private set; }
    public int Meses { get; private set; }

    /// <summary>Vencimiento de la suscripción después de acreditar este pago.</summary>
    public DateTime PeriodoHastaUtc { get; private set; }

    public OrigenPagoSuscripcion Origen { get; private set; }

    /// <summary>Identificador externo (p. ej. el id del pago en Mercado Pago). Único por origen.</summary>
    public string? Referencia { get; private set; }

    public string? Nota { get; private set; }
    public Guid? RegistradoPorUsuarioId { get; private set; }

    private PagoSuscripcion(Guid id) : base(id) { }

    // Requerido por EF Core
    private PagoSuscripcion() { }

    /// <summary>Acredita el pago en la suscripción y devuelve el registro para el historial.</summary>
    public static PagoSuscripcion Acreditar(Suscripcion suscripcion, decimal monto, int meses, OrigenPagoSuscripcion origen,
        string? referencia, string? nota, Guid? registradoPorUsuarioId, DateTime ahoraUtc)
    {
        if (monto is < 0 or > Plan.PrecioMaximo * Suscripcion.MesesMaximosPorPago || decimal.Round(monto, 2) != monto)
            throw new DomainException("El monto del pago no es válido.");

        var hasta = suscripcion.AcreditarMeses(meses, ahoraUtc);
        return new PagoSuscripcion(Guid.NewGuid())
        {
            SuscripcionId = suscripcion.Id,
            ComercioId = suscripcion.ComercioId,
            PlanId = suscripcion.PlanId,
            Monto = monto,
            Meses = meses,
            PeriodoHastaUtc = hasta,
            Origen = origen,
            Referencia = string.IsNullOrWhiteSpace(referencia) ? null : referencia.Trim(),
            Nota = string.IsNullOrWhiteSpace(nota) ? null : nota.Trim(),
            RegistradoPorUsuarioId = registradoPorUsuarioId
        };
    }
}
