using System.Net;
using System.Net.Http.Json;
using PosVentas.Application.Features.Productos;
using PosVentas.IntegrationTests.Infrastructure;

namespace PosVentas.IntegrationTests;

/// <summary>Ícono por producto y grilla de favoritos del mostrador.</summary>
[Collection(ApiCollection.Nombre)]
public sealed class ProductosFavoritosTests(PosVentasApiFactory factory)
{
    [Fact]
    public async Task El_mostrador_muestra_solo_los_favoritos_activos_del_comercio_con_su_icono()
    {
        var a = await factory.RegistrarComercioAsync();
        var b = await factory.RegistrarComercioAsync();
        var categoria = await a.CategoriaGeneralAsync();

        var remera = await CrearAsync(a, categoria, "FAV-REMERA", "Remera lisa", icono: "👕", favorito: true);
        await CrearAsync(a, categoria, "FAV-ANTEOJO", "Anteojos", icono: "🕶️", favorito: true);       // emoji con selector de variante
        await CrearAsync(a, categoria, "FAV-COCINERA", "Gorro de cocina", icono: "🧑‍🍳", favorito: true); // secuencia ZWJ
        await CrearAsync(a, categoria, "NOFAV", "Media", icono: "🧦", favorito: false);
        var baja = await CrearAsync(a, categoria, "FAV-BAJA", "Campera vieja", icono: "🧥", favorito: true);
        Assert.Equal(HttpStatusCode.OK, (await a.Http.PatchAsJsonAsync($"/api/productos/{baja.Id}/estado", new { activo = false })).StatusCode);
        await CrearAsync(b, await b.CategoriaGeneralAsync(), "FAV-DE-B", "Producto de B", icono: "👟", favorito: true);

        var favoritos = await FavoritosAsync(a.Http);
        Assert.Equal(["Anteojos", "Gorro de cocina", "Remera lisa"], favoritos.Select(p => p.Nombre)); // por nombre, sin baja, sin no-favorito
        Assert.Equal(("👕", true), (favoritos.Single(p => p.Id == remera.Id).Icono, favoritos.Single(p => p.Id == remera.Id).EsFavorito));
        Assert.DoesNotContain(favoritos, p => p.Nombre == "Producto de B"); // aislamiento entre comercios

        // El cajero (que vende) también la ve
        using var cajero = await factory.LoginConRolAsync(a, "cajero-fav", "Cajero");
        Assert.Equal(3, (await FavoritosAsync(cajero)).Count);
    }

    [Fact]
    public async Task Editar_cambia_o_quita_el_icono_y_el_favorito_y_un_texto_no_es_un_icono()
    {
        var a = await factory.RegistrarComercioAsync();
        var categoria = await a.CategoriaGeneralAsync();
        var producto = await CrearAsync(a, categoria, "ICO-1", "Leche entera", icono: "🥛", favorito: true);

        var editado = await EditarAsync(a, producto, icono: null, favorito: false);
        Assert.Equal(HttpStatusCode.OK, editado.StatusCode);
        var dto = (await editado.Content.ReadFromJsonAsync<ProductoDto>(ApiTestHelpers.Json))!;
        Assert.Equal(((string?)null, false), (dto.Icono, dto.EsFavorito));
        Assert.Empty(await FavoritosAsync(a.Http));

        // Texto común, dígitos o algo largo no son un ícono
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await EditarAsync(a, producto, icono: "AB", favorito: true)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await EditarAsync(a, producto, icono: "1", favorito: true)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await EditarAsync(a, producto, icono: new string('★', 20), favorito: true)).StatusCode);
    }

    private static async Task<List<ProductoDto>> FavoritosAsync(HttpClient http) =>
        (await http.GetFromJsonAsync<List<ProductoDto>>("/api/productos/favoritos", ApiTestHelpers.Json))!;

    private static async Task<ProductoDto> CrearAsync(ComercioDePrueba comercio, Guid categoriaId, string sku, string nombre, string? icono, bool favorito)
    {
        var respuesta = await comercio.Http.PostAsJsonAsync("/api/productos", new
        {
            sku, nombre, precioCompra = 1000m, moneda = "ARS", porcentajeGanancia = 30m, porcentajeIva = 21m,
            categoriaId, venderSinStock = false, icono, esFavorito = favorito
        }, ApiTestHelpers.Json);
        Assert.True(respuesta.StatusCode == HttpStatusCode.Created, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>(ApiTestHelpers.Json))!;
    }

    private static Task<HttpResponseMessage> EditarAsync(ComercioDePrueba comercio, ProductoDto p, string? icono, bool favorito) =>
        comercio.Http.PutAsJsonAsync($"/api/productos/{p.Id}", new
        {
            sku = p.Sku, nombre = p.Nombre, codigoBarras = (string?)null, categoriaId = p.CategoriaId, precioCompra = p.PrecioCompra,
            porcentajeGanancia = p.PorcentajeGanancia, precioVenta = (decimal?)null, porcentajeIva = p.PorcentajeIva,
            venderSinStock = p.VenderSinStock, stockMinimo = p.StockMinimo, icono, esFavorito = favorito
        }, ApiTestHelpers.Json);
}
