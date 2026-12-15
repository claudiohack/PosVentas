using System.Net;
using System.Net.Http.Json;
using PosVentas.Application.Features.Auth;
using PosVentas.Application.Features.Reportes;
using PosVentas.Application.Features.Ventas;
using PosVentas.IntegrationTests.Infrastructure;

namespace PosVentas.IntegrationTests;

/// <summary>
/// Escenario con importes calculados a mano:
///   P1: costo 100, margen 50 % → neto 150, IVA 21 % → 181,50 final.   P2: costo 10, margen 100 % → neto 20, sin IVA.
///   C1: 2 × P1 (363) y otra venta 1 × P1 + 5 × P2 (281,50)   → 2 compras, 644,50; neto 550, costo 350, margen 200.
///   C2: 4 × P1 (726)                                           → 1 compra,  726;    neto 600, costo 400, margen 200.
///   Consumidor final: 1 × P1 (181,50).
///   C2: 1 × P1 más, ANULADA: no cuenta en ningún reporte.
///   Total del período: 1552.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class ReportesClientesTests(PosVentasApiFactory factory)
{
    [Fact]
    public async Task Ranking_ordena_clientes_por_monto_con_margen_y_deja_aparte_al_consumidor_final()
    {
        var a = await factory.RegistrarComercioAsync();
        var e = await CargarEscenarioAsync(a);

        var ranking = (await a.Http.GetFromJsonAsync<RankingClientesDto>("/api/reportes/clientes", ApiTestHelpers.Json))!;

        Assert.Equal([e.C2, e.C1], ranking.Clientes.Select(c => c.ClienteId));
        var primero = ranking.Clientes[0];
        Assert.Equal((1, 1, 726m, 600m, 200m, 46.78m), (primero.Posicion, primero.Compras, primero.Total, primero.VentaNeta, primero.Margen, primero.ParticipacionPorcentaje));
        var segundo = ranking.Clientes[1];
        Assert.Equal((2, 2, 644.5m, 550m, 200m, 41.53m), (segundo.Posicion, segundo.Compras, segundo.Total, segundo.VentaNeta, segundo.Margen, segundo.ParticipacionPorcentaje));
        Assert.Equal((1, 181.5m, 1552m), (ranking.ComprasConsumidorFinal, ranking.TotalConsumidorFinal, ranking.TotalPeriodo));

        var soloUno = (await a.Http.GetFromJsonAsync<RankingClientesDto>("/api/reportes/clientes?top=1", ApiTestHelpers.Json))!;
        Assert.Equal(e.C2, Assert.Single(soloUno.Clientes).ClienteId);

        // Un período sin ventas no rompe
        var antes = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-3)).ToString("yyyy-MM-dd");
        var vacio = (await a.Http.GetFromJsonAsync<RankingClientesDto>($"/api/reportes/clientes?desde={antes}&hasta={antes}", ApiTestHelpers.Json))!;
        Assert.Equal((0, 0m), (vacio.Clientes.Count, vacio.TotalPeriodo));

        Assert.Equal(HttpStatusCode.BadRequest, (await a.Http.GetAsync("/api/reportes/clientes?top=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Http.GetAsync("/api/reportes/clientes?top=201")).StatusCode);
    }

    [Fact]
    public async Task Compradores_de_un_articulo_resume_por_cliente_y_detalla_cada_venta_sin_las_anuladas()
    {
        var a = await factory.RegistrarComercioAsync();
        var e = await CargarEscenarioAsync(a);

        var reporte = (await a.Http.GetFromJsonAsync<CompradoresProductoDto>($"/api/reportes/productos/{e.P1}/compradores", ApiTestHelpers.Json))!;

        Assert.Equal((e.P1, "P1", 8m, 1452m, false), (reporte.ProductoId, reporte.Sku, reporte.Unidades, reporte.Total, reporte.DetalleIncompleto));
        Assert.Equal([e.C2, e.C1], reporte.Clientes.Take(2).Select(c => c.ClienteId)); // por unidades
        var c1 = reporte.Clientes.Single(c => c.ClienteId == e.C1);
        Assert.Equal((3m, 544.5m, 2, false), (c1.Unidades, c1.Total, c1.Compras, c1.EsConsumidorFinal));
        var consumidorFinal = reporte.Clientes.Single(c => c.EsConsumidorFinal);
        Assert.Equal((1m, 181.5m), (consumidorFinal.Unidades, consumidorFinal.Total));
        Assert.Equal(3, reporte.Clientes.Count);

        Assert.Equal(4, reporte.Operaciones.Count); // la anulada no figura
        Assert.DoesNotContain(reporte.Operaciones, o => o.VentaId == e.Anulada);
        Assert.Equal(reporte.Operaciones.OrderByDescending(o => o.FechaUtc).Select(o => o.VentaId), reporte.Operaciones.Select(o => o.VentaId));
        var deC2 = reporte.Operaciones.Single(o => o.ClienteId == e.C2);
        Assert.Equal((4m, 150m, 726m), (deC2.Cantidad, deC2.PrecioUnitario, deC2.Total));

        var p2 = (await a.Http.GetFromJsonAsync<CompradoresProductoDto>($"/api/reportes/productos/{e.P2}/compradores", ApiTestHelpers.Json))!;
        var unico = Assert.Single(p2.Clientes);
        Assert.Equal((e.C1, 5m, 100m), (unico.ClienteId, unico.Unidades, unico.Total));

        Assert.Equal(HttpStatusCode.NotFound, (await a.Http.GetAsync($"/api/reportes/productos/{Guid.NewGuid()}/compradores")).StatusCode);
    }

    [Fact]
    public async Task Otro_comercio_no_ve_clientes_ni_compradores_y_el_cajero_no_tiene_acceso()
    {
        var a = await factory.RegistrarComercioAsync();
        var b = await factory.RegistrarComercioAsync();
        var e = await CargarEscenarioAsync(a);

        var rankingB = (await b.Http.GetFromJsonAsync<RankingClientesDto>("/api/reportes/clientes", ApiTestHelpers.Json))!;
        Assert.Equal((0, 0m, 0m), (rankingB.Clientes.Count, rankingB.TotalConsumidorFinal, rankingB.TotalPeriodo));
        // El artículo del comercio A no existe para B
        Assert.Equal(HttpStatusCode.NotFound, (await b.Http.GetAsync($"/api/reportes/productos/{e.P1}/compradores")).StatusCode);

        using var cajero = await LoginConRolAsync(a, "cajero1", "Cajero");
        Assert.Equal(HttpStatusCode.Forbidden, (await cajero.GetAsync("/api/reportes/clientes")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cajero.GetAsync($"/api/reportes/productos/{e.P1}/compradores")).StatusCode);
        using var supervisor = await LoginConRolAsync(a, "super1", "Supervisor");
        Assert.Equal(HttpStatusCode.OK, (await supervisor.GetAsync("/api/reportes/clientes")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await supervisor.GetAsync($"/api/reportes/productos/{e.P1}/compradores")).StatusCode);
    }

    // ---------- Escenario ----------

    private sealed record Escenario(Guid P1, Guid P2, Guid C1, Guid C2, Guid Anulada);

    private static async Task<Escenario> CargarEscenarioAsync(ComercioDePrueba a)
    {
        var p1 = (await a.CrearProductoOkAsync("P1", precioCompra: 100m, ganancia: 50m, iva: 21m, stockInicial: 50m)).Id;
        var p2 = (await a.CrearProductoOkAsync("P2", precioCompra: 10m, ganancia: 100m, iva: 0m, stockInicial: 50m)).Id;
        var c1 = (await a.CrearClienteAsync(limiteCredito: 0m, permiteCuentaCorriente: false)).Id;
        var c2 = (await a.CrearClienteAsync(limiteCredito: 0m, permiteCuentaCorriente: false)).Id;
        var sesion = (await a.AbrirCajaAsync(10_000m)).Id;

        await VenderAsync(a, sesion, c1, [(p1, 2m)], 363m);
        await VenderAsync(a, sesion, c1, [(p1, 1m), (p2, 5m)], 281.5m);
        await VenderAsync(a, sesion, c2, [(p1, 4m)], 726m);
        await VenderAsync(a, sesion, null, [(p1, 1m)], 181.5m);
        var anulada = await VenderAsync(a, sesion, c2, [(p1, 1m)], 181.5m);
        var anulacion = await a.Http.PostAsJsonAsync($"/api/ventas/{anulada}/anular", new { motivoAnulacion = "Se cargó dos veces" });
        Assert.True(anulacion.IsSuccessStatusCode, await anulacion.Content.ReadAsStringAsync());

        return new Escenario(p1, p2, c1, c2, anulada);
    }

    private static async Task<Guid> VenderAsync(ComercioDePrueba a, Guid sesion, Guid? cliente, (Guid, decimal)[] items, decimal efectivo)
    {
        var respuesta = await a.VenderAsync(sesion, cliente, items, [("Efectivo", efectivo)]);
        Assert.True(respuesta.StatusCode == HttpStatusCode.Created, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<VentaDto>(ApiTestHelpers.Json))!.Id;
    }

    private async Task<HttpClient> LoginConRolAsync(ComercioDePrueba comercio, string usuario, string rol)
    {
        const string clave = "Usuario-2026-segura";
        var alta = await comercio.Http.PostAsJsonAsync("/api/usuarios",
            new { nombreCompleto = usuario, nombreUsuario = usuario, email = (string?)null, password = clave, rolId = await comercio.RolIdAsync(rol) },
            ApiTestHelpers.Json);
        Assert.Equal(HttpStatusCode.Created, alta.StatusCode);

        using var anonimo = factory.CreateClient();
        var login = await anonimo.PostAsJsonAsync("/api/auth/login", new { comercio = comercio.Slug, username = usuario, password = clave });
        var auth = (await login.Content.ReadFromJsonAsync<AuthResponse>(ApiTestHelpers.Json))!;
        return factory.CrearClienteConToken(auth.AccessToken);
    }
}
