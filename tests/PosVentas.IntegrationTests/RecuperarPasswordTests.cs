using System.Net;
using System.Net.Http.Json;
using PosVentas.Application.Features.Auth;
using PosVentas.IntegrationTests.Infrastructure;

namespace PosVentas.IntegrationTests;

/// <summary>"Olvidé mi contraseña": enlace por mail de un solo uso que vence en una hora.</summary>
[Collection(ApiCollection.Nombre)]
public sealed class RecuperarPasswordTests(PosVentasApiFactory factory)
{
    private const string PasswordOriginal = "Clave-Segura-2026";
    private const string PasswordNueva = "Otra-Clave-2027";
    private const string AsuntoEnlace = "Cambiá tu contraseña de PosVentas";

    [Fact]
    public async Task Con_el_enlace_se_cambia_la_contrasena_una_sola_vez_y_se_cierran_las_sesiones()
    {
        using var anonimo = factory.CreateClient();
        var (email, slug, auth) = await RegistrarAsync(anonimo);
        using var sesionVieja = factory.CrearClienteConToken(auth.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await sesionVieja.GetAsync("/api/cajas/mi-caja")).StatusCode);

        // Mayúsculas y espacios no importan; la respuesta no dice si la cuenta existe
        var pedido = await anonimo.PostAsJsonAsync("/api/auth/recuperar-password", new { comercio = $" {slug.ToUpperInvariant()} ", email = email.ToUpperInvariant() });
        Assert.Equal(HttpStatusCode.Accepted, pedido.StatusCode);
        var mail = Assert.Single(await factory.Correo.EsperarAsync(email, AsuntoEnlace));
        Assert.Contains($"Comercio: {slug}", mail.Texto);
        Assert.Contains("Usuario: admin", mail.Texto);
        var token = factory.Correo.TokenRecuperacion(email);

        // Contraseña débil: 400 y el enlace sigue sirviendo
        Assert.Equal(HttpStatusCode.BadRequest,
            (await anonimo.PostAsJsonAsync("/api/auth/recuperar-password/confirmar", new { token, password = "corta" })).StatusCode);

        var confirmacion = await anonimo.PostAsJsonAsync("/api/auth/recuperar-password/confirmar", new { token, password = PasswordNueva });
        Assert.Equal(HttpStatusCode.OK, confirmacion.StatusCode);
        var listo = (await confirmacion.Content.ReadFromJsonAsync<RecuperacionConfirmadaDto>(ApiTestHelpers.Json))!;
        Assert.Equal((slug, "admin"), (listo.Comercio, listo.Username));
        Assert.Equal("Tu contraseña de PosVentas cambió", factory.Correo.Para(email).Last().Asunto);

        // Ingresa con la nueva, no con la vieja; la sesión que estaba abierta quedó cerrada
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(anonimo, slug, PasswordNueva)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(anonimo, slug, PasswordOriginal)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await sesionVieja.GetAsync("/api/cajas/mi-caja")).StatusCode);

        // El enlace sirve una sola vez
        Assert.Equal(HttpStatusCode.BadRequest,
            (await anonimo.PostAsJsonAsync("/api/auth/recuperar-password/confirmar", new { token, password = "Tercera-Clave-2028" })).StatusCode);
    }

    [Fact]
    public async Task Comercio_o_email_desconocidos_responden_igual_sin_mandar_nada_y_hay_tope_de_pedidos()
    {
        using var anonimo = factory.CreateClient();
        var (email, slug, _) = await RegistrarAsync(anonimo);
        var otroEmail = $"nadie-{Guid.NewGuid():N}@almacen.test";

        foreach (var datos in new[] { new { comercio = slug, email = otroEmail }, new { comercio = "no-existe-" + Guid.NewGuid().ToString("N")[..8], email },
                     new { comercio = PosVentasApiFactory.SlugPlataforma, email } })
        {
            var respuesta = await anonimo.PostAsJsonAsync("/api/auth/recuperar-password", datos);
            Assert.Equal(HttpStatusCode.Accepted, respuesta.StatusCode);
        }
        await EsperarProcesadosAsync(anonimo);
        Assert.Empty(factory.Correo.Para(otroEmail));
        Assert.DoesNotContain(factory.Correo.Para(email), m => m.Asunto == AsuntoEnlace);

        // Hasta 3 pedidos por día: el cuarto responde igual pero no manda otro mail
        for (var i = 0; i < 4; i++)
            Assert.Equal(HttpStatusCode.Accepted, (await anonimo.PostAsJsonAsync("/api/auth/recuperar-password", new { comercio = slug, email })).StatusCode);
        await EsperarProcesadosAsync(anonimo);
        Assert.Equal(3, factory.Correo.Para(email).Count(m => m.Asunto == AsuntoEnlace));
    }

    [Fact]
    public async Task La_respuesta_no_espera_al_mail_y_un_envio_fallido_no_frena_los_siguientes()
    {
        using var anonimo = factory.CreateClient();
        var (email, slug, _) = await RegistrarAsync(anonimo);

        // Correo trabado: la respuesta llega igual, antes de que salga el mail
        var soltar = new TaskCompletionSource();
        factory.Correo.Retener = (email, soltar.Task);
        try
        {
            var respuesta = await anonimo.PostAsJsonAsync("/api/auth/recuperar-password", new { comercio = slug, email })
                .WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.Accepted, respuesta.StatusCode);
            Assert.DoesNotContain(factory.Correo.Para(email), m => m.Asunto == AsuntoEnlace);
        }
        finally
        {
            soltar.SetResult();
            factory.Correo.Retener = null;
        }
        await factory.Correo.EsperarAsync(email, AsuntoEnlace);

        // El correo falla: misma respuesta, y el pedido siguiente sale
        factory.Correo.FallarProximoPara = email;
        Assert.Equal(HttpStatusCode.Accepted, (await anonimo.PostAsJsonAsync("/api/auth/recuperar-password", new { comercio = slug, email })).StatusCode);
        await EsperarProcesadosAsync(anonimo);
        Assert.Null(factory.Correo.FallarProximoPara);
        Assert.Single(factory.Correo.Para(email), m => m.Asunto == AsuntoEnlace);
        await PedirAsync(anonimo, slug, email);
        Assert.Equal(2, factory.Correo.Para(email).Count(m => m.Asunto == AsuntoEnlace));
    }

    [Fact]
    public async Task El_enlace_vence_a_la_hora_y_un_cambio_posterior_de_contrasena_lo_anula()
    {
        using var anonimo = factory.CreateClient();
        var (email, slug, auth) = await RegistrarAsync(anonimo);

        await PedirAsync(anonimo, slug, email);
        var vencido = factory.Correo.TokenRecuperacion(email);
        factory.Reloj.Adelantar(TimeSpan.FromMinutes(61));
        try
        {
            Assert.Equal(HttpStatusCode.BadRequest,
                (await anonimo.PostAsJsonAsync("/api/auth/recuperar-password/confirmar", new { token = vencido, password = PasswordNueva })).StatusCode);
        }
        finally
        {
            factory.Reloj.Restablecer();
        }

        // Pedido nuevo, pero antes de usarlo el Administrador cambia la contraseña desde Usuarios: el enlace ya no sirve
        await PedirAsync(anonimo, slug, email);
        var anulado = factory.Correo.TokenRecuperacion(email);
        using var admin = factory.CrearClienteConToken(auth.AccessToken);
        var cambio = await admin.PutAsJsonAsync($"/api/usuarios/{auth.UsuarioId}/password", new { nuevaPassword = "Cambiada-Por-Admin-1" });
        Assert.True(cambio.IsSuccessStatusCode, await cambio.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.BadRequest,
            (await anonimo.PostAsJsonAsync("/api/auth/recuperar-password/confirmar", new { token = anulado, password = PasswordNueva })).StatusCode);
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient http, string slug, string password) =>
        http.PostAsJsonAsync("/api/auth/login", new { comercio = slug, username = "admin", password });

    /// <summary>Pide el enlace y espera el mail, que sale fuera del request.</summary>
    private async Task PedirAsync(HttpClient http, string slug, string email)
    {
        var previos = factory.Correo.Para(email).Count(m => m.Asunto == AsuntoEnlace);
        Assert.Equal(HttpStatusCode.Accepted, (await http.PostAsJsonAsync("/api/auth/recuperar-password", new { comercio = slug, email })).StatusCode);
        await factory.Correo.EsperarAsync(email, AsuntoEnlace, previos + 1);
    }

    /// <summary>Los pedidos se procesan de a uno y en orden: cuando sale el de un comercio nuevo, los anteriores ya terminaron.</summary>
    private async Task EsperarProcesadosAsync(HttpClient http)
    {
        var (email, slug, _) = await RegistrarAsync(http);
        await PedirAsync(http, slug, email);
    }

    /// <summary>Comercio nuevo por el registro abierto: su Administrador ("admin") tiene email.</summary>
    private async Task<(string Email, string Slug, AuthResponse Auth)> RegistrarAsync(HttpClient anonimo)
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        var email = $"recuperar-{id}@almacen.test";
        var slug = $"recuperar-{id}";
        var solicitud = await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", new
        {
            nombreComercio = "Almacén que olvida", slug, cuit = (string?)null,
            nombreAdministrador = "Dueña", username = "admin", password = PasswordOriginal, email, sitio = (string?)null
        });
        Assert.Equal(HttpStatusCode.Accepted, solicitud.StatusCode);
        var confirmacion = await anonimo.PostAsJsonAsync("/api/auth/registro-abierto/confirmar",
            new { token = factory.Correo.TokenConfirmacion(email) });
        Assert.Equal(HttpStatusCode.Created, confirmacion.StatusCode);
        return (email, slug, (await confirmacion.Content.ReadFromJsonAsync<AuthResponse>(ApiTestHelpers.Json))!);
    }
}
