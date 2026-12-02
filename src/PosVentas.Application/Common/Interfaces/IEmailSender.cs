namespace PosVentas.Application.Common.Interfaces;

/// <summary>
/// Envío de correos transaccionales (confirmación de registro, bienvenida). En producción, Brevo; en los tests,
/// un simulador. Remitente "PosVentas &lt;no-reply@hstech.com.ar&gt;", Reply-To posventas@hstech.com.ar y asunto
/// con el prefijo "[PosVentas]" (lo agrega la implementación).
/// </summary>
public interface IEmailSender
{
    /// <summary>true si hay credenciales para enviar (sin ellas, el registro abierto no se puede usar).</summary>
    bool Habilitado { get; }

    /// <param name="asunto">Sin el prefijo "[PosVentas]".</param>
    /// <param name="texto">Versión en texto plano del mismo contenido (para clientes de correo sin HTML).</param>
    Task EnviarAsync(string destino, string asunto, string html, string texto, CancellationToken ct);
}
