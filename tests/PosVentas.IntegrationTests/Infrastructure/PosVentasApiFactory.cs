using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PosVentas.Application.Common.Interfaces;
using PosVentas.Infrastructure.Persistence;

namespace PosVentas.IntegrationTests.Infrastructure;

/// <summary>
/// Levanta la WebAPI real en memoria contra una base SQL Server exclusiva de esta corrida,
/// creada con las migraciones de EF Core y eliminada al finalizar.
/// Servidor configurable con la variable de entorno POSVENTAS_TEST_SQLSERVER (por defecto .\SQLEXPRESS).
/// </summary>
public sealed class PosVentasApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly string _nombreBase = $"PosVentasSaaS_Tests_{Guid.NewGuid():N}";

    /// <summary>Clave de firma aleatoria, exclusiva de esta corrida de tests.</summary>
    public string ClaveFirmaJwt { get; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));

    /// <summary>Administrador del comercio operador de la plataforma (HS Tech), creado por el inicializador.</summary>
    public const string SlugPlataforma = "hs-tech";
    public const string UsuarioPlataforma = "hs-admin";
    public string PasswordPlataforma { get; } = $"Plataforma-{Convert.ToHexString(RandomNumberGenerator.GetBytes(8))}";

    /// <summary>Clave con la que los tests firman los webhooks simulados de Mercado Pago.</summary>
    public string SecretoWebhookMercadoPago { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    /// <summary>Reloj de la lógica de suscripciones (adelantable).</summary>
    public RelojDePrueba Reloj { get; } = new();

    /// <summary>Correo simulado (confirmación y bienvenida del registro abierto).</summary>
    public EmailSenderFalso Correo { get; } = new();

    /// <summary>
    /// Base de esta corrida. Por defecto, SQL Server local con autenticación de Windows. En CI (Linux, sin
    /// autenticación integrada) se pasa una conexión completa sin base en POSVENTAS_TEST_CONNECTION, p. ej.
    /// "Server=localhost,1433;User Id=sa;Password=...;TrustServerCertificate=True;Encrypt=True".
    /// </summary>
    public string ConnectionString
    {
        get
        {
            var conexion = Environment.GetEnvironmentVariable("POSVENTAS_TEST_CONNECTION");
            if (!string.IsNullOrWhiteSpace(conexion))
                return new SqlConnectionStringBuilder(conexion) { InitialCatalog = _nombreBase }.ConnectionString;

            var servidor = Environment.GetEnvironmentVariable("POSVENTAS_TEST_SQLSERVER") ?? @".\SQLEXPRESS";
            return $"Server={servidor};Database={_nombreBase};Trusted_Connection=True;TrustServerCertificate=True;Encrypt=True";
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:PosVentas", ConnectionString);
        builder.UseSetting("Jwt:SigningKey", ClaveFirmaJwt);
        builder.UseSetting("RateLimiting:AuthPorMinuto", "100000");
        builder.UseSetting("RateLimiting:RegistroPorHora", "100000");
        builder.UseSetting("Registro:Abierto", "true");
        builder.UseSetting("Registro:UrlPublica", "https://pos.test");
        builder.UseSetting("Plataforma:Slug", SlugPlataforma);
        builder.UseSetting("Plataforma:AdminUsuario", UsuarioPlataforma);
        builder.UseSetting("Plataforma:AdminPassword", PasswordPlataforma);
        builder.UseSetting("MercadoPago:WebhookSecret", SecretoWebhookMercadoPago);
        builder.UseSetting("MercadoPago:PermitirWebhookSinFirma", "false");
        // Los tests disparan los avisos de fin de prueba a mano (con el reloj adelantado), no el servicio programado
        builder.UseSetting("AvisosSuscripcion:Habilitado", "false");
        // Sin fecha mínima de prueba (la de appsettings depende del día en que corran): los tests que la usan la fijan
        builder.UseSetting("Prueba:GratisHasta", "");

        builder.ConfigureTestServices(services =>
        {
            // ARCA simulada: los tests nunca salen a internet ni necesitan un certificado real.
            services.RemoveAll<IAfipService>();
            services.AddSingleton<AfipServiceFalso>();
            services.AddSingleton<IAfipService>(sp => sp.GetRequiredService<AfipServiceFalso>());

            // Claves de Data Protection en memoria: no se escribe nada en el perfil del usuario.
            services.AddSingleton<IDataProtectionProvider, EphemeralDataProtectionProvider>();

            // Mercado Pago simulado: los tests nunca salen a internet ni usan credenciales reales.
            services.RemoveAll<IMercadoPagoService>();
            services.AddSingleton<MercadoPagoServiceFalso>();
            services.AddSingleton<IMercadoPagoService>(sp => sp.GetRequiredService<MercadoPagoServiceFalso>());

            // Reloj de las suscripciones, adelantable para probar vencimientos.
            services.RemoveAll<IReloj>();
            services.AddSingleton<IReloj>(Reloj);

            // Correo simulado: los tests nunca mandan mails reales.
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Correo);
        });
    }

    public async Task InitializeAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        // Protección: jamás correr los tests contra la base de desarrollo.
        var conexion = db.Database.GetConnectionString() ?? string.Empty;
        if (!conexion.Contains(_nombreBase, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Los tests no tomaron la base de pruebas; se aborta para no tocar otra base.");

        await db.Database.MigrateAsync();
        await InicializadorBaseDatos.InicializarAsync(Services, aplicarMigraciones: false);
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.EnsureDeletedAsync();
        }

        await DisposeAsync();
    }
}

[CollectionDefinition(Nombre)]
public sealed class ApiCollection : ICollectionFixture<PosVentasApiFactory>
{
    public const string Nombre = "API PosVentas";
}
