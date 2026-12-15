using System.Net;
using System.Net.Http.Json;
using PosVentas.Application.Features.Productos;
using PosVentas.Application.Features.Proveedores;
using PosVentas.IntegrationTests.Infrastructure;

namespace PosVentas.IntegrationTests;

/// <summary>Cada artículo tiene proveedor: el elegido o, si no se elige, el proveedor general del comercio.</summary>
[Collection(ApiCollection.Nombre)]
public sealed class ProveedorEnProductoTests(PosVentasApiFactory factory)
{
    [Fact]
    public async Task Comercio_nuevo_tiene_proveedor_general_que_no_se_edita_ni_se_da_de_baja()
    {
        var a = await factory.RegistrarComercioAsync();

        var proveedores = (await a.Http.GetFromJsonAsync<List<ProveedorDto>>("/api/proveedores", ApiTestHelpers.Json))!;
        var general = Assert.Single(proveedores);
        Assert.Equal(("Proveedor general", true, (string?)null, true), (general.RazonSocial, general.EsGenerico, general.Cuit, general.EstaActivo));

        var edicion = await a.Http.PutAsJsonAsync($"/api/proveedores/{general.Id}",
            new { razonSocial = "Otro nombre", cuit = "30712345679", telefono = (string?)null, email = (string?)null, direccion = (string?)null });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, edicion.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await a.Http.PatchAsJsonAsync($"/api/proveedores/{general.Id}/estado", new { activo = false })).StatusCode);

        // Con un proveedor real, el general sigue primero en la lista
        await CrearProveedorAsync(a, "Aaa Distribuidora");
        var lista = (await a.Http.GetFromJsonAsync<List<ProveedorOpcionDto>>("/api/productos/proveedores", ApiTestHelpers.Json))!;
        Assert.Equal(["Proveedor general", "Aaa Distribuidora"], lista.Select(p => p.RazonSocial));
    }

    [Fact]
    public async Task Articulo_sin_proveedor_queda_con_el_general_y_se_puede_cambiar_por_uno_del_comercio()
    {
        var a = await factory.RegistrarComercioAsync();
        var general = (await a.Http.GetFromJsonAsync<List<ProveedorDto>>("/api/proveedores", ApiTestHelpers.Json))!.Single();
        var distribuidora = await CrearProveedorAsync(a, "Distribuidora Norte");

        var sinElegir = await a.CrearProductoOkAsync("SIN-PROV");
        Assert.Equal(general.Id, sinElegir.ProveedorId);

        var categoria = await a.CategoriaGeneralAsync();
        var conProveedor = await a.Http.PostAsJsonAsync("/api/productos", new
        {
            sku = "CON-PROV", nombre = "Con proveedor", precioCompra = 100m, moneda = "ARS", porcentajeGanancia = 30m,
            porcentajeIva = 21m, categoriaId = categoria, venderSinStock = false, proveedorId = distribuidora.Id
        }, ApiTestHelpers.Json);
        Assert.Equal(HttpStatusCode.Created, conProveedor.StatusCode);
        Assert.Equal(distribuidora.Id, (await conProveedor.Content.ReadFromJsonAsync<ProductoDto>(ApiTestHelpers.Json))!.ProveedorId);

        // Edición: cambia el proveedor; sin proveedor en el pedido se conserva
        var editado = await Editar(a, sinElegir, distribuidora.Id);
        Assert.Equal(HttpStatusCode.OK, editado.StatusCode);
        Assert.Equal(distribuidora.Id, (await editado.Content.ReadFromJsonAsync<ProductoDto>(ApiTestHelpers.Json))!.ProveedorId);
        var sinCambio = await Editar(a, sinElegir, null);
        Assert.Equal(distribuidora.Id, (await sinCambio.Content.ReadFromJsonAsync<ProductoDto>(ApiTestHelpers.Json))!.ProveedorId);

        // Un proveedor dado de baja, inexistente o de otro comercio no se puede asignar (404)
        var otro = await CrearProveedorAsync(a, "Distribuidora Sur");
        Assert.Equal(HttpStatusCode.OK, (await a.Http.PatchAsJsonAsync($"/api/proveedores/{otro.Id}/estado", new { activo = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Editar(a, sinElegir, otro.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Editar(a, sinElegir, Guid.NewGuid())).StatusCode);
        var b = await factory.RegistrarComercioAsync();
        var deB = await CrearProveedorAsync(b, "Proveedor de B");
        Assert.Equal(HttpStatusCode.NotFound, (await Editar(a, sinElegir, deB.Id)).StatusCode);
    }

    [Fact]
    public async Task La_lista_de_proveedores_para_articulos_es_de_quien_gestiona_productos()
    {
        var a = await factory.RegistrarComercioAsync();
        using var cajero = await factory.LoginConRolAsync(a, "cajero1", "Cajero");
        Assert.Equal(HttpStatusCode.Forbidden, (await cajero.GetAsync("/api/productos/proveedores")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.Http.GetAsync("/api/productos/proveedores")).StatusCode);
    }

    private static Task<HttpResponseMessage> Editar(ComercioDePrueba a, ProductoDto p, Guid? proveedorId) =>
        a.Http.PutAsJsonAsync($"/api/productos/{p.Id}", new
        {
            sku = p.Sku, nombre = p.Nombre, codigoBarras = p.CodigoBarras, categoriaId = p.CategoriaId, precioCompra = p.PrecioCompra,
            porcentajeGanancia = p.PorcentajeGanancia, precioVenta = (decimal?)null, porcentajeIva = p.PorcentajeIva,
            venderSinStock = p.VenderSinStock, stockMinimo = p.StockMinimo, proveedorId
        }, ApiTestHelpers.Json);

    private static async Task<ProveedorDto> CrearProveedorAsync(ComercioDePrueba a, string razonSocial)
    {
        var cuit = Random.Shared.NextInt64(20_000_000_000, 34_999_999_999).ToString();
        var respuesta = await a.Http.PostAsJsonAsync("/api/proveedores",
            new { razonSocial, cuit, telefono = (string?)null, email = (string?)null, direccion = (string?)null });
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        return (await respuesta.Content.ReadFromJsonAsync<ProveedorDto>(ApiTestHelpers.Json))!;
    }
}
