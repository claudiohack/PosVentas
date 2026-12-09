using System.Net;
using System.Net.Http.Json;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using PosVentas.Application.Features.Suscripciones;
using PosVentas.IntegrationTests.Infrastructure;

namespace PosVentas.IntegrationTests;

[Collection(ApiCollection.Nombre)]
public sealed class AvisosFinPruebaTests(PosVentasApiFactory factory)
{
    [Fact]
    public async Task Avisa_a_7_dias_y_a_1_dia_una_sola_vez_y_de_nuevo_si_se_extiende_la_prueba()
    {
        var (email, comercioId) = await RegistrarConEmailAsync();
        try
        {
            // Con 30 días por delante no hay nada que avisar
            await PasadaAsync();
            Assert.Empty(AvisosPara(email));

            // A 6,5 días del fin: aviso de 7 días, una sola vez aunque la pasada se repita
            factory.Reloj.Adelantar(TimeSpan.FromDays(23.5));
            await PasadaAsync();
            await PasadaAsync();
            var primero = Assert.Single(AvisosPara(email));
            Assert.Equal("Tu prueba de PosVentas termina en 7 días", primero.Asunto);
            Assert.Contains("Almacén con avisos", primero.Texto);
            Assert.Contains("7 días de gracia", primero.Texto);
            Assert.Contains("90 días", primero.Texto);

            // A medio día del fin: el último aviso, también una sola vez
            factory.Reloj.Adelantar(TimeSpan.FromDays(6));
            await PasadaAsync();
            await PasadaAsync();
            Assert.Equal(2, AvisosPara(email).Count);
            Assert.Matches("^Tu prueba de PosVentas termina (hoy|mañana)$", AvisosPara(email)[1].Asunto);

            // HS Tech extiende 15 días: el nuevo vencimiento vuelve a avisar a los 7 días, no antes
            using var plataforma = await factory.ClientePlataformaAsync();
            Assert.Equal(HttpStatusCode.OK,
                (await plataforma.PostAsJsonAsync($"/api/plataforma/comercios/{comercioId}/extender-prueba", new { dias = 15 })).StatusCode);
            await PasadaAsync();
            Assert.Equal(2, AvisosPara(email).Count);
            factory.Reloj.Adelantar(TimeSpan.FromDays(9));
            await PasadaAsync();
            Assert.Equal(3, AvisosPara(email).Count);
            Assert.Equal("Tu prueba de PosVentas termina en 7 días", AvisosPara(email)[2].Asunto);
        }
        finally
        {
            factory.Reloj.Restablecer();
        }
    }

    [Fact]
    public async Task Si_el_mail_falla_se_reintenta_en_la_proxima_pasada_y_si_paga_no_se_avisa()
    {
        var (email, _) = await RegistrarConEmailAsync();
        var (emailPago, comercioPago) = await RegistrarConEmailAsync();
        using var plataforma = await factory.ClientePlataformaAsync();
        Assert.Equal(HttpStatusCode.OK,
            (await plataforma.PostAsJsonAsync($"/api/plataforma/comercios/{comercioPago}/pagos", new { meses = 1 })).StatusCode);

        factory.Reloj.Adelantar(TimeSpan.FromDays(29.5));
        try
        {
            factory.Correo.FallarProximoPara = email;
            await PasadaAsync();
            Assert.Empty(AvisosPara(email));

            await PasadaAsync();
            Assert.Single(AvisosPara(email)); // directo el último aviso: el de 7 días ya no corresponde

            // El que pagó ya no está en prueba: nunca recibe avisos de fin de prueba
            Assert.Empty(AvisosPara(emailPago));
        }
        finally
        {
            factory.Correo.FallarProximoPara = null;
            factory.Reloj.Restablecer();
        }
    }

    private IReadOnlyList<EmailSenderFalso.Mail> AvisosPara(string email) =>
        [.. factory.Correo.Para(email).Where(m => m.Asunto.StartsWith("Tu prueba de PosVentas termina", StringComparison.Ordinal))];

    private async Task PasadaAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ISender>().Send(new EnviarAvisosFinPruebaCommand());
    }

    /// <summary>Comercio nuevo por el registro abierto: su Administrador tiene email.</summary>
    private async Task<(string Email, Guid ComercioId)> RegistrarConEmailAsync()
    {
        using var anonimo = factory.CreateClient();
        var id = Guid.NewGuid().ToString("N")[..12];
        var email = $"avisos-{id}@almacen.test";
        var solicitud = await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", new
        {
            nombreComercio = "Almacén con avisos", slug = $"avisos-{id}", cuit = (string?)null,
            nombreAdministrador = "Dueña", username = "admin", password = "Clave-Segura-2026", email, sitio = (string?)null
        });
        Assert.Equal(HttpStatusCode.Accepted, solicitud.StatusCode);
        var confirmacion = await anonimo.PostAsJsonAsync("/api/auth/registro-abierto/confirmar",
            new { token = factory.Correo.TokenConfirmacion(email) });
        Assert.Equal(HttpStatusCode.Created, confirmacion.StatusCode);
        var auth = (await confirmacion.Content.ReadFromJsonAsync<Application.Features.Auth.AuthResponse>(ApiTestHelpers.Json))!;
        return (email, auth.ComercioId);
    }
}
