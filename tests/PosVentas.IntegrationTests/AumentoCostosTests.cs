using System.Net;
using System.Net.Http.Json;
using PosVentas.Application.Features.Auditoria;
using PosVentas.Application.Features.Categorias;
using PosVentas.Application.Features.Productos;
using PosVentas.Application.Features.Proveedores;
using PosVentas.IntegrationTests.Infrastructure;

namespace PosVentas.IntegrationTests;

/// <summary>Cambio masivo de costo: vista previa, alcance, margen que se conserva y auditoría.</summary>
[Collection(ApiCollection.Nombre)]
public sealed class AumentoCostosTests(PosVentasApiFactory factory)
{
    private const string Ruta = "/api/productos/aumento-costos";

    [Fact]
    public async Task La_vista_previa_no_guarda_y_al_aplicar_sube_el_costo_y_el_precio_con_el_mismo_margen()
    {
        var a = await factory.RegistrarComercioAsync();
        var p1 = await a.CrearProductoOkAsync("AUM-1", precioCompra: 100m, ganancia: 30m);
        var p2 = await a.CrearProductoOkAsync("AUM-2", precioCompra: 1000m, ganancia: 50m);
        var sinCosto = await a.CrearProductoOkAsync("AUM-0", precioCompra: 0m, ganancia: 0m);

        var previa = await EnviarAsync(a, new { porcentaje = 10m, todos = true, simular = true });
        Assert.False(previa.Aplicado);
        Assert.Equal((2, 1), (previa.Afectados, previa.SinCosto));
        var a1 = previa.Articulos.Single(x => x.Id == p1.Id);
        Assert.Equal((100m, 110m, 130m, 143m, 30m), (a1.CostoAnterior, a1.CostoNuevo, a1.PrecioAnterior, a1.PrecioNuevo, a1.PorcentajeGanancia));
        Assert.Equal(100m, (await ObtenerAsync(a, p1.Id)).PrecioCompra); // nada guardado
        Assert.Equal(0, (await AuditoriaAsync(a)).Registros.Count(r => r.Accion == "productos.costos-modificados"));

        var aplicado = await EnviarAsync(a, new { porcentaje = 10m, todos = true, simular = false });
        Assert.True(aplicado.Aplicado);
        var g1 = await ObtenerAsync(a, p1.Id);
        var g2 = await ObtenerAsync(a, p2.Id);
        Assert.Equal((110m, 30m, 143m), (g1.PrecioCompra, g1.PorcentajeGanancia, g1.PrecioVenta));
        Assert.Equal((1100m, 50m, 1650m), (g2.PrecioCompra, g2.PorcentajeGanancia, g2.PrecioVenta));
        Assert.Equal(0m, (await ObtenerAsync(a, sinCosto.Id)).PrecioCompra);

        // Auditoría: un resumen del lote y un cambio de precio por artículo
        var registros = (await AuditoriaAsync(a)).Registros;
        var resumen = Assert.Single(registros, r => r.Accion == "productos.costos-modificados");
        Assert.Contains("+10 %", resumen.Detalle);
        Assert.Contains("todos los artículos: 2 artículos", resumen.Detalle);
        Assert.Contains("Sin costo cargado, no se tocaron: 1", resumen.Detalle);
        var delP1 = (await AuditoriaAsync(a, p1.Id)).Registros.First(r => r.Accion == "producto.precio-modificado");
        Assert.Contains("Cambio masivo de costo +10 %", delP1.Detalle);
        Assert.Contains("143,00", delP1.Detalle);

        // Una rebaja funciona igual (y redondea a centavos)
        var rebaja = await EnviarAsync(a, new { porcentaje = -5m, productoIds = new[] { p1.Id }, simular = false });
        Assert.Equal(1, rebaja.Afectados);
        var r1 = await ObtenerAsync(a, p1.Id);
        Assert.Equal((104.5m, 135.85m), (r1.PrecioCompra, r1.PrecioVenta));
    }

    [Fact]
    public async Task El_alcance_filtra_por_categoria_proveedor_marcados_y_activos()
    {
        var a = await factory.RegistrarComercioAsync();
        var categoriaGeneral = await a.CategoriaGeneralAsync(); // antes de crear otra categoría
        var general = await a.CrearProductoOkAsync("ALC-GEN", precioCompra: 100m);
        var bebidas = await CrearCategoriaAsync(a, "Bebidas");
        var norte = await CrearProveedorAsync(a, "Distribuidora Norte");

        var gaseosa = await CrearProductoAsync(a, "ALC-GAS", bebidas, norte.Id);
        var agua = await CrearProductoAsync(a, "ALC-AGU", bebidas, null);
        var deNorte = await CrearProductoAsync(a, "ALC-NOR", categoriaGeneral, norte.Id);
        var baja = await CrearProductoAsync(a, "ALC-BAJ", bebidas, norte.Id);
        Assert.Equal(HttpStatusCode.OK, (await a.Http.PatchAsJsonAsync($"/api/productos/{baja}/estado", new { activo = false })).StatusCode);

        async Task<HashSet<Guid>> Ids(object pedido) => (await EnviarAsync(a, pedido)).Articulos.Select(x => x.Id).ToHashSet();

        Assert.Equal([gaseosa, agua], await Ids(new { porcentaje = 5m, categoriaId = bebidas }));
        Assert.Equal([gaseosa, agua, baja], await Ids(new { porcentaje = 5m, categoriaId = bebidas, incluirInactivos = true }));
        Assert.Equal([gaseosa, deNorte], await Ids(new { porcentaje = 5m, proveedorId = norte.Id }));
        Assert.Equal([gaseosa], await Ids(new { porcentaje = 5m, categoriaId = bebidas, proveedorId = norte.Id }));
        Assert.Equal([general.Id, agua], await Ids(new { porcentaje = 5m, productoIds = new[] { general.Id, agua, baja } }));
        Assert.Equal([general.Id, gaseosa, agua, deNorte], await Ids(new { porcentaje = 5m, todos = true }));

        var resumen = await EnviarAsync(a, new { porcentaje = 5m, categoriaId = bebidas, proveedorId = norte.Id, simular = false });
        Assert.Equal("categoría 'Bebidas', proveedor 'Distribuidora Norte'", resumen.Alcance);
        Assert.Equal(105m, (await ObtenerAsync(a, gaseosa)).PrecioCompra);
        Assert.Equal(100m, (await ObtenerAsync(a, agua)).PrecioCompra);
    }

    [Fact]
    public async Task Valida_el_pedido_y_respeta_permisos_y_comercio()
    {
        var a = await factory.RegistrarComercioAsync();
        var producto = await a.CrearProductoOkAsync("VAL-1", precioCompra: 100m);

        // Sin alcance, porcentaje cero o fuera de rango, "todos" combinado con filtros: 400
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Http.PostAsJsonAsync(Ruta, new { porcentaje = 10m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Http.PostAsJsonAsync(Ruta, new { porcentaje = 0m, todos = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Http.PostAsJsonAsync(Ruta, new { porcentaje = -95m, todos = true })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Http.PostAsJsonAsync(Ruta, new { porcentaje = 10m, todos = true, productoIds = new[] { producto.Id } })).StatusCode);

        // Categoría o proveedor de otro comercio: 404. Artículos de otro comercio: no se tocan.
        var b = await factory.RegistrarComercioAsync();
        var deB = await b.CrearProductoOkAsync("VAL-B", precioCompra: 100m);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Http.PostAsJsonAsync(Ruta, new { porcentaje = 10m, categoriaId = await b.CategoriaGeneralAsync() })).StatusCode);
        var ajeno = await EnviarAsync(a, new { porcentaje = 10m, productoIds = new[] { deB.Id }, simular = false });
        Assert.Equal((false, 0), (ajeno.Aplicado, ajeno.Afectados));
        Assert.Equal(100m, (await ObtenerAsync(b, deB.Id)).PrecioCompra);

        // El cajero no puede
        using var cajero = await factory.LoginConRolAsync(a, "cajero-aum", "Cajero");
        Assert.Equal(HttpStatusCode.Forbidden, (await cajero.PostAsJsonAsync(Ruta, new { porcentaje = 10m, todos = true })).StatusCode);
    }

    private static async Task<ResultadoAumentoCostosDto> EnviarAsync(ComercioDePrueba a, object pedido)
    {
        var respuesta = await a.Http.PostAsJsonAsync(Ruta, pedido);
        Assert.True(respuesta.StatusCode == HttpStatusCode.OK, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ResultadoAumentoCostosDto>(ApiTestHelpers.Json))!;
    }

    private static async Task<ProductoDto> ObtenerAsync(ComercioDePrueba a, Guid id) =>
        (await a.Http.GetFromJsonAsync<ProductoDto>($"/api/productos/{id}", ApiTestHelpers.Json))!;

    private static async Task<PaginaAuditoriaDto> AuditoriaAsync(ComercioDePrueba a, Guid? entidadId = null) =>
        (await a.Http.GetFromJsonAsync<PaginaAuditoriaDto>(
            "/api/auditoria?entidad=Producto" + (entidadId is { } id ? $"&entidadId={id}" : string.Empty), ApiTestHelpers.Json))!;

    private static async Task<Guid> CrearCategoriaAsync(ComercioDePrueba a, string nombre)
    {
        var respuesta = await a.Http.PostAsJsonAsync("/api/categorias", new { nombre, descripcion = (string?)null, ordenDisplay = 1 });
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        return (await respuesta.Content.ReadFromJsonAsync<CategoriaDto>(ApiTestHelpers.Json))!.Id;
    }

    private static async Task<Guid> CrearProductoAsync(ComercioDePrueba a, string sku, Guid categoriaId, Guid? proveedorId)
    {
        var respuesta = await a.Http.PostAsJsonAsync("/api/productos", new
        {
            sku, nombre = $"Producto {sku}", precioCompra = 100m, moneda = "ARS", porcentajeGanancia = 30m,
            porcentajeIva = 21m, categoriaId, venderSinStock = false, proveedorId
        }, ApiTestHelpers.Json);
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        return (await respuesta.Content.ReadFromJsonAsync<ProductoDto>(ApiTestHelpers.Json))!.Id;
    }

    private static async Task<ProveedorDto> CrearProveedorAsync(ComercioDePrueba a, string razonSocial)
    {
        var cuit = Random.Shared.NextInt64(20_000_000_000, 34_999_999_999).ToString();
        var respuesta = await a.Http.PostAsJsonAsync("/api/proveedores",
            new { razonSocial, cuit, telefono = (string?)null, email = (string?)null, direccion = (string?)null });
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        return (await respuesta.Content.ReadFromJsonAsync<ProveedorDto>(ApiTestHelpers.Json))!;
    }
}
