using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PosVentas.Application.Features.Auth;
using PosVentas.Application.Features.Suscripciones;
using PosVentas.Domain.Entities;
using PosVentas.Infrastructure.Persistence;
using PosVentas.IntegrationTests.Infrastructure;

namespace PosVentas.IntegrationTests;

[Collection(ApiCollection.Nombre)]
public sealed class RegistroAbiertoTests(PosVentasApiFactory factory)
{
    [Fact]
    public async Task Registro_con_confirmacion_crea_el_comercio_en_prueba_y_manda_la_bienvenida()
    {
        using var anonimo = factory.CreateClient();
        Assert.True((await anonimo.GetFromJsonAsync<EstadoRegistroDto>("/api/auth/registro-abierto", ApiTestHelpers.Json))!.Abierto);

        var (email, slug) = DatosNuevos();
        var solicitud = await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", Datos(email.ToUpperInvariant(), slug));
        Assert.True(solicitud.StatusCode == HttpStatusCode.Accepted, await solicitud.Content.ReadAsStringAsync());
        var dto = (await solicitud.Content.ReadFromJsonAsync<SolicitudRegistroDto>(ApiTestHelpers.Json))!;
        Assert.Equal((email, RegistroPendiente.HorasVigencia), (dto.Email, dto.HorasVigencia)); // email normalizado

        // Todavía no hay comercio: recién se crea al confirmar
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await db.Comercios.IgnoreQueryFilters().AnyAsync(c => c.Slug == slug));
        }

        var mail = Assert.Single(factory.Correo.Para(email));
        Assert.Equal("Confirmá tu cuenta", mail.Asunto);
        Assert.Contains("https://pos.test/registro/confirmar?token=", mail.Texto);
        var token = factory.Correo.TokenConfirmacion(email);

        var confirmacion = await anonimo.PostAsJsonAsync("/api/auth/registro-abierto/confirmar", new { token });
        Assert.True(confirmacion.StatusCode == HttpStatusCode.Created, await confirmacion.Content.ReadAsStringAsync());
        var auth = (await confirmacion.Content.ReadFromJsonAsync<AuthResponse>(ApiTestHelpers.Json))!;
        Assert.True(auth.Suscripcion.EnPrueba);
        Assert.False(auth.EsAdministradorPlataforma);

        // Entra directo y opera; también puede volver a ingresar con su usuario
        using var nuevo = factory.CrearClienteConToken(auth.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await nuevo.GetAsync("/api/cajas/mi-caja")).StatusCode);
        var login = await anonimo.PostAsJsonAsync("/api/auth/login", new { comercio = slug, username = "admin", password = "Clave-Segura-2026" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        var bienvenida = factory.Correo.Para(email).Last();
        Assert.Equal("¡Bienvenido a PosVentas!", bienvenida.Asunto);
        Assert.Contains(slug, bienvenida.Texto);

        // El enlace es de un solo uso
        Assert.Equal(HttpStatusCode.BadRequest,
            (await anonimo.PostAsJsonAsync("/api/auth/registro-abierto/confirmar", new { token })).StatusCode);

        // En la base queda el hash del token y la contraseña hasheada, nunca en claro
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var guardado = await db.RegistrosPendientes.SingleAsync(p => p.Email == email);
            Assert.Equal((TokensInvitacion.Hash(token), auth.ComercioId), (guardado.TokenHash, guardado.ComercioCreadoId!.Value));
            Assert.DoesNotContain("Clave-Segura-2026", guardado.PasswordHash);
        }
    }

    [Fact]
    public async Task Una_sola_prueba_por_email()
    {
        using var anonimo = factory.CreateClient();
        var (email, slug) = DatosNuevos();
        await ConfirmarAsync(anonimo, email, slug);

        // Mismo email, otro comercio: rechazado aunque cambien mayúsculas o espacios
        var otra = await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", Datos($"  {email.ToUpperInvariant()} ", DatosNuevos().Slug));
        Assert.Equal(HttpStatusCode.Conflict, otra.StatusCode);
    }

    [Fact]
    public async Task Una_solicitud_nueva_anula_el_enlace_anterior_y_el_slug_en_uso_se_rechaza()
    {
        using var anonimo = factory.CreateClient();
        var (email, slug) = DatosNuevos();
        await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", Datos(email, slug));
        var primero = factory.Correo.TokenConfirmacion(email);
        await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", Datos(email, slug));
        var segundo = factory.Correo.TokenConfirmacion(email);
        Assert.NotEqual(primero, segundo);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await anonimo.PostAsJsonAsync("/api/auth/registro-abierto/confirmar", new { token = primero })).StatusCode);

        // Otro email no puede tomar un identificador reservado por un registro en curso
        Assert.Equal(HttpStatusCode.Conflict,
            (await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", Datos(DatosNuevos().Email, slug))).StatusCode);

        Assert.Equal(HttpStatusCode.Created,
            (await anonimo.PostAsJsonAsync("/api/auth/registro-abierto/confirmar", new { token = segundo })).StatusCode);

        // Ya creado, el identificador queda tomado para siempre
        Assert.Equal(HttpStatusCode.Conflict,
            (await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", Datos(DatosNuevos().Email, slug))).StatusCode);
    }

    [Fact]
    public async Task El_enlace_vence_a_las_48_horas()
    {
        using var anonimo = factory.CreateClient();
        var (email, slug) = DatosNuevos();
        await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", Datos(email, slug));
        var token = factory.Correo.TokenConfirmacion(email);

        factory.Reloj.Adelantar(TimeSpan.FromHours(RegistroPendiente.HorasVigencia + 1));
        try
        {
            var confirmacion = await anonimo.PostAsJsonAsync("/api/auth/registro-abierto/confirmar", new { token });
            Assert.Equal(HttpStatusCode.BadRequest, confirmacion.StatusCode);
        }
        finally
        {
            factory.Reloj.Restablecer();
        }
    }

    [Fact]
    public async Task El_campo_trampa_responde_igual_pero_no_guarda_ni_manda_nada()
    {
        using var anonimo = factory.CreateClient();
        var (email, slug) = DatosNuevos();
        var respuesta = await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", Datos(email, slug, sitio: "https://spam.example"));

        Assert.Equal(HttpStatusCode.Accepted, respuesta.StatusCode);
        Assert.Empty(factory.Correo.Para(email));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.RegistrosPendientes.AnyAsync(p => p.Email == email));
    }

    [Fact]
    public async Task Datos_invalidos_y_correo_caido()
    {
        using var anonimo = factory.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", Datos("no-es-un-email", DatosNuevos().Slug))).StatusCode);

        // Brevo no responde: 503 reintentable, y el reintento funciona
        var (email, slug) = DatosNuevos();
        factory.Correo.FallarProximo = true;
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", Datos(email, slug))).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted,
            (await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", Datos(email, slug))).StatusCode);
    }

    [Fact]
    public async Task Con_el_registro_cerrado_se_rechaza_y_la_invitacion_sigue_funcionando()
    {
        await using var cerrado = factory.WithWebHostBuilder(b => b.UseSetting("Registro:Abierto", "false"));
        using var anonimo = cerrado.CreateClient();

        Assert.False((await anonimo.GetFromJsonAsync<EstadoRegistroDto>("/api/auth/registro-abierto", ApiTestHelpers.Json))!.Abierto);
        var (email, slug) = DatosNuevos();
        Assert.Equal(HttpStatusCode.Forbidden, (await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", Datos(email, slug))).StatusCode);
        Assert.Empty(factory.Correo.Para(email));

        var token = await factory.CrearInvitacionAsync();
        var conInvitacion = await anonimo.PostAsJsonAsync("/api/auth/registro-invitacion", new
        {
            tokenInvitacion = token, nombreComercio = "Invitado", slug, cuit = (string?)null,
            nombreAdministrador = "Dueño", username = "admin", password = "Clave-Segura-2026"
        });
        Assert.Equal(HttpStatusCode.Created, conInvitacion.StatusCode);
    }

    [Fact]
    public async Task HS_Tech_extiende_la_prueba_y_no_una_suscripcion_paga()
    {
        var comercio = await factory.RegistrarComercioAsync();
        using var plataforma = await factory.ClientePlataformaAsync();
        var antes = comercio.Auth.Suscripcion.VenceUtc!.Value;

        var extension = await plataforma.PostAsJsonAsync($"/api/plataforma/comercios/{comercio.TenantId}/extender-prueba", new { dias = 15 });
        Assert.True(extension.StatusCode == HttpStatusCode.OK, await extension.Content.ReadAsStringAsync());
        var dto = (await extension.Content.ReadFromJsonAsync<ComercioSuscripcionDto>(ApiTestHelpers.Json))!;
        Assert.True(dto.EnPrueba);
        Assert.InRange(dto.VenceUtc, antes.AddDays(15).AddMinutes(-1), antes.AddDays(15).AddMinutes(1));

        // Fuera de rango → 400; el comercio no puede extenderse su propia prueba → 403
        Assert.Equal(HttpStatusCode.BadRequest,
            (await plataforma.PostAsJsonAsync($"/api/plataforma/comercios/{comercio.TenantId}/extender-prueba", new { dias = 91 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await comercio.Http.PostAsJsonAsync($"/api/plataforma/comercios/{comercio.TenantId}/extender-prueba", new { dias = 5 })).StatusCode);

        // Una vez que paga ya no está en prueba: se le da tiempo registrando un pago → 422
        Assert.Equal(HttpStatusCode.OK,
            (await plataforma.PostAsJsonAsync($"/api/plataforma/comercios/{comercio.TenantId}/pagos", new { meses = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await plataforma.PostAsJsonAsync($"/api/plataforma/comercios/{comercio.TenantId}/extender-prueba", new { dias = 5 })).StatusCode);
    }

    private async Task ConfirmarAsync(HttpClient anonimo, string email, string slug)
    {
        Assert.Equal(HttpStatusCode.Accepted, (await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", Datos(email, slug))).StatusCode);
        var token = factory.Correo.TokenConfirmacion(email);
        Assert.Equal(HttpStatusCode.Created, (await anonimo.PostAsJsonAsync("/api/auth/registro-abierto/confirmar", new { token })).StatusCode);
    }

    private static (string Email, string Slug) DatosNuevos()
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        return ($"dueno-{id}@almacen.test", $"abierto-{id}");
    }

    private static object Datos(string email, string slug, string? sitio = null) => new
    {
        nombreComercio = "Almacén abierto",
        slug,
        cuit = (string?)null,
        nombreAdministrador = "Dueño",
        username = "admin",
        password = "Clave-Segura-2026",
        email,
        sitio
    };
}
