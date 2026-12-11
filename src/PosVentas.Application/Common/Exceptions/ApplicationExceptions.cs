namespace PosVentas.Application.Common.Exceptions;

/// <summary>El recurso no existe o pertenece a otro comercio (no se distingue a propósito).</summary>
public sealed class NotFoundException(string entidad, object clave)
    : Exception($"No se encontró {entidad} con identificador '{clave}'.");

/// <summary>El estado actual impide la operación (duplicados, concurrencia).</summary>
public sealed class ConflictException(string message) : Exception(message);

/// <summary>Usuario, contraseña o comercio inválidos. El mensaje nunca indica cuál falló.</summary>
public sealed class CredencialesInvalidasException()
    : Exception("Comercio, usuario o contraseña incorrectos.");

/// <summary>El token de invitación no existe, ya se usó, fue revocado o venció. El mensaje no distingue el motivo.</summary>
public sealed class InvitacionInvalidaException()
    : Exception("La invitación no es válida o ya venció. Pedile a HS Tech una nueva.");

/// <summary>El enlace de confirmación del registro abierto no existe, ya se usó o venció (400).</summary>
public sealed class ConfirmacionRegistroInvalidaException()
    : Exception("El enlace de confirmación no es válido o ya venció. Volvé a registrarte para recibir uno nuevo.");

/// <summary>Enlace de "olvidé mi contraseña" inexistente, vencido o ya usado (400).</summary>
public sealed class RecuperacionPasswordInvalidaException()
    : Exception("El enlace para cambiar la contraseña no es válido, venció o ya se usó. Pedí uno nuevo desde «¿Olvidaste tu contraseña?».");

/// <summary>No se pudo enviar un correo indispensable (p. ej. la confirmación del registro). Reintentable (503).</summary>
public sealed class CorreoNoDisponibleException(string mensaje = "No pudimos enviarte el mail de confirmación. Probá de nuevo en unos minutos.")
    : Exception(mensaje);

/// <summary>El archivo subido no es una planilla legible o no tiene el formato esperado.</summary>
public sealed class PlanillaInvalidaException(string message) : Exception(message);

/// <summary>El usuario está autenticado pero su rol no permite la operación.</summary>
public sealed class AccesoDenegadoException(string message) : Exception(message);

/// <summary>
/// ARCA rechazó el comprobante. La venta ya quedó registrada como pendiente de facturación
/// (<see cref="VentaId"/>) y se puede reintentar con POST /api/ventas/{id}/facturar.
/// </summary>
public sealed class AfipRechazoException(Guid ventaId, IReadOnlyList<Interfaces.MensajeAfip> errores)
    : Exception("ARCA rechazó el comprobante: " + string.Join(" | ", errores))
{
    public Guid VentaId { get; } = ventaId;
    public IReadOnlyList<Interfaces.MensajeAfip> Errores { get; } = errores;

    /// <summary>Explicación para el usuario de en qué estado quedó la operación (si no, la de una factura pendiente).</summary>
    public string? Detalle { get; init; }
}

/// <summary>No se pudo comunicar con ARCA (red, timeout o servicio caído). Es reintentable.</summary>
public sealed class AfipNoDisponibleException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Venta que quedó pendiente de facturación, si la hay.</summary>
    public Guid? VentaId { get; init; }
}

/// <summary>No se pudo comunicar con Mercado Pago (red, timeout, servicio caído o token inválido). Es reintentable (503).</summary>
public sealed class MercadoPagoNoDisponibleException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>El plan del comercio no incluye el módulo o se alcanzó uno de sus límites (403).</summary>
public sealed class LimitePlanException(string message) : Exception(message);

/// <summary>La suscripción del comercio venció y pasó los días de gracia: solo consulta (402).</summary>
public sealed class SuscripcionVencidaException()
    : Exception("Tu suscripción está vencida: podés consultar y exportar tus datos, pero no registrar operaciones. Regularizá el pago para seguir operando.");

/// <summary>Intento de leer o escribir datos fuera del comercio del usuario autenticado.</summary>
public sealed class TenantAccessException(string message) : Exception(message);
