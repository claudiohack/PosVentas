using System.Net;
using System.Net.Http.Json;
using MediatR;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PosVentas.Application.Features.Auth;
using PosVentas.Application.Features.Suscripciones;
using PosVentas.Domain.Fiscal;
using PosVentas.Infrastructure.Persistence;
using PosVentas.IntegrationTests.Infrastructure;

namespace PosVentas.IntegrationTests;

/// <summary>Fecha mínima de la prueba gratuita (sección "Prueba"): ninguna prueba termina antes de que se pueda pagar.</summary>
[Collection(ApiCollection.Nombre)]
public sealed class PruebaFinMinimoTests(PosVentasApiFactory factory)
{
    private static readonly DateOnly GratisHasta = FechaFiscal.Hoy().AddDays(60);

    /// <summary>Fin del día <see cref="GratisHasta"/> en la Argentina: 23:59:59 ART.</summary>
    private static readonly DateTime FinEsperadoUtc = FechaFiscal.InicioDelDiaUtc(GratisHasta.AddDays(1)).AddSeconds(-1);

    [Fact]
    public async Task Un_registro_nuevo_tiene_prueba_hasta_la_fecha_minima_y_la_bienvenida_la_muestra()
    {
        await using var conFecha = ConFechaMinima(GratisHasta);
        using var anonimo = conFecha.CreateClient();

        var estado = (await anonimo.GetFromJsonAsync<EstadoRegistroDto>("/api/auth/registro-abierto", ApiTestHelpers.Json))!;
        Assert.Equal(FinEsperadoUtc, estado.PruebaHastaUtc);

        var (email, comercioId) = await RegistrarAsync(anonimo);
        Assert.Equal(FinEsperadoUtc, await VenceAsync(comercioId));

        var confirmacion = factory.Correo.Para(email).First();
        Assert.DoesNotContain("30 días", confirmacion.Texto);
        Assert.Contains($"dura hasta el {GratisHasta:dd/MM/yyyy}", factory.Correo.Para(email).Last().Texto);
    }

    [Fact]
    public async Task Sin_fecha_minima_o_si_ya_es_posterior_la_prueba_dura_30_dias()
    {
        using var anonimo = factory.CreateClient();
        var (_, comercioId) = await RegistrarAsync(anonimo);
        var vence = await VenceAsync(comercioId);
        Assert.InRange(vence, factory.Reloj.AhoraUtc.AddDays(29.9), factory.Reloj.AhoraUtc.AddDays(30));

        await using var fechaAnterior = ConFechaMinima(FechaFiscal.Hoy().AddDays(5));
        using var otro = fechaAnterior.CreateClient();
        var (_, otroId) = await RegistrarAsync(otro);
        Assert.True(await VenceAsync(otroId) > factory.Reloj.AhoraUtc.AddDays(29.9));
    }

    [Fact]
    public async Task Las_pruebas_en_curso_se_extienden_a_la_fecha_minima_pero_no_las_pagadas_ni_se_acortan()
    {
        using var anonimo = factory.CreateClient();
        var (_, enPrueba) = await RegistrarAsync(anonimo);
        var (_, pagado) = await RegistrarAsync(anonimo);
        using var plataforma = await factory.ClientePlataformaAsync();
        Assert.Equal(HttpStatusCode.OK,
            (await plataforma.PostAsJsonAsync($"/api/plataforma/comercios/{pagado}/pagos", new { meses = 1 })).StatusCode);
        var vencePagado = await VenceAsync(pagado);

        await using var conFecha = ConFechaMinima(GratisHasta);
        Assert.True(await AplicarAsync(conFecha) >= 1);
        Assert.Equal(FinEsperadoUtc, await VenceAsync(enPrueba));
        Assert.Equal(vencePagado, await VenceAsync(pagado));
        Assert.Equal(0, await AplicarAsync(conFecha)); // ya extendidas: no vuelve a tocar nada

        // Una fecha anterior nunca acorta una prueba
        await using var fechaAnterior = ConFechaMinima(GratisHasta.AddDays(-20));
        await AplicarAsync(fechaAnterior);
        Assert.Equal(FinEsperadoUtc, await VenceAsync(enPrueba));
    }

    private WebApplicationFactory<Program> ConFechaMinima(DateOnly dia) =>
        factory.WithWebHostBuilder(b => b.UseSetting("Prueba:GratisHasta", dia.ToString("yyyy-MM-dd")));

    private static async Task<int> AplicarAsync(WebApplicationFactory<Program> host)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(new AplicarFinMinimoPruebaCommand());
    }

    private async Task<DateTime> VenceAsync(Guid comercioId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Suscripciones.AsNoTracking().Where(s => s.ComercioId == comercioId).Select(s => s.VenceUtc).SingleAsync();
    }

    private async Task<(string Email, Guid ComercioId)> RegistrarAsync(HttpClient anonimo)
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        var email = $"prueba-{id}@almacen.test";
        var solicitud = await anonimo.PostAsJsonAsync("/api/auth/registro-abierto", new
        {
            nombreComercio = "Almacén en prueba", slug = $"prueba-{id}", cuit = (string?)null,
            nombreAdministrador = "Dueño", username = "admin", password = "Clave-Segura-2026", email, sitio = (string?)null
        });
        Assert.Equal(HttpStatusCode.Accepted, solicitud.StatusCode);
        var confirmacion = await anonimo.PostAsJsonAsync("/api/auth/registro-abierto/confirmar",
            new { token = factory.Correo.TokenConfirmacion(email) });
        Assert.Equal(HttpStatusCode.Created, confirmacion.StatusCode);
        var auth = (await confirmacion.Content.ReadFromJsonAsync<AuthResponse>(ApiTestHelpers.Json))!;
        return (email, auth.ComercioId);
    }
}
