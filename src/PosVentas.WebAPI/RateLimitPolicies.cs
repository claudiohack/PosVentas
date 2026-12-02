namespace PosVentas.WebAPI;

public static class RateLimitPolicies
{
    /// <summary>Límite por IP para login y alta de comercio (fuerza bruta / abuso).</summary>
    public const string Auth = "auth";

    /// <summary>Límite por IP y por hora para pedir un registro abierto (cada pedido manda un mail).</summary>
    public const string Registro = "registro";
}
