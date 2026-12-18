using System.Net;
using System.Net.Http.Json;
using PosVentas.Application.Features.Auth;
using PosVentas.Application.Features.Productos;
using PosVentas.Application.Features.Roles;
using PosVentas.Domain.Seguridad;
using PosVentas.IntegrationTests.Infrastructure;

namespace PosVentas.IntegrationTests;

/// <summary>
/// El costo y el % de ganancia solo llegan a quien puede verlos: permiso "ver costos", o gestionar productos o
/// registrar compras. El cajero ve precio y stock, nunca el costo.
/// </summary>
[Collection(ApiCollection.Nombre)]
public sealed class VisibilidadCostosTests(PosVentasApiFactory factory)
{
    [Fact]
    public async Task El_cajero_no_recibe_costo_ni_ganancia_en_ninguna_consulta_de_productos()
    {
        var a = await factory.RegistrarComercioAsync();
        var producto = await a.CrearProductoOkAsync("COSTO-1", precioCompra: 100m, ganancia: 50m, stockInicial: 1m);
        await MarcarFavoritoAsync(a, producto);
        using var cajero = await factory.LoginConRolAsync(a, "cajero1", "Cajero");

        var listado = Assert.Single((await cajero.GetFromJsonAsync<List<ProductoDto>>("/api/productos", ApiTestHelpers.Json))!);
        var porId = (await cajero.GetFromJsonAsync<ProductoDto>($"/api/productos/{producto.Id}", ApiTestHelpers.Json))!;
        var favorito = Assert.Single((await cajero.GetFromJsonAsync<List<ProductoDto>>("/api/productos/favoritos", ApiTestHelpers.Json))!);
        var stockBajo = Assert.Single((await cajero.GetFromJsonAsync<List<ProductoDto>>("/api/productos/stock-bajo", ApiTestHelpers.Json))!);
        foreach (var p in new[] { listado, porId, favorito, stockBajo })
        {
            Assert.Null(p.PrecioCompra);
            Assert.Null(p.PorcentajeGanancia);
            Assert.Equal(150m, p.PrecioVenta); // el precio sí lo ve
        }

        // Tampoco aparece en el JSON crudo
        var crudo = await cajero.GetStringAsync($"/api/productos/{producto.Id}");
        Assert.Contains("\"precioCompra\":null", crudo);
    }

    [Fact]
    public async Task Supervisor_y_administrador_ven_costos_y_un_rol_con_el_permiso_tambien()
    {
        var a = await factory.RegistrarComercioAsync();
        var producto = await a.CrearProductoOkAsync("COSTO-2", precioCompra: 100m, ganancia: 50m);

        var deAdmin = (await a.Http.GetFromJsonAsync<ProductoDto>($"/api/productos/{producto.Id}", ApiTestHelpers.Json))!;
        Assert.Equal((100m, 50m), (deAdmin.PrecioCompra, deAdmin.PorcentajeGanancia));

        using var supervisor = await factory.LoginConRolAsync(a, "super1", "Supervisor");
        var deSupervisor = (await supervisor.GetFromJsonAsync<ProductoDto>($"/api/productos/{producto.Id}", ApiTestHelpers.Json))!;
        Assert.Equal(100m, deSupervisor.PrecioCompra);

        // Rol personalizado: consultar productos solo → sin costo; con "ver costos" → con costo
        using var vendedor = await LoginConRolPersonalizadoAsync(a, "Vendedor", "vend1", Permisos.ProductosConsultar);
        Assert.Null((await vendedor.GetFromJsonAsync<ProductoDto>($"/api/productos/{producto.Id}", ApiTestHelpers.Json))!.PrecioCompra);
        using var encargado = await LoginConRolPersonalizadoAsync(a, "Encargado", "enc1", Permisos.ProductosConsultar, Permisos.ProductosVerCostos);
        Assert.Equal(100m, (await encargado.GetFromJsonAsync<ProductoDto>($"/api/productos/{producto.Id}", ApiTestHelpers.Json))!.PrecioCompra);

        // Exportar la planilla (lleva costos) exige poder verlos
        using var exportador = await LoginConRolPersonalizadoAsync(a, "Exportador", "exp1", Permisos.ProductosConsultar, Permisos.ProductosExportar);
        Assert.Equal(HttpStatusCode.Forbidden, (await exportador.GetAsync("/api/productos/exportar")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await supervisor.GetAsync("/api/productos/exportar")).StatusCode);
    }

    [Fact]
    public async Task El_supervisor_trae_el_permiso_de_ver_costos_y_el_cajero_no()
    {
        var a = await factory.RegistrarComercioAsync();
        var roles = (await a.Http.GetFromJsonAsync<List<RolDto>>("/api/roles", ApiTestHelpers.Json))!;
        Assert.Contains(Permisos.ProductosVerCostos, roles.Single(r => r.Nombre == "Supervisor").Permisos);
        Assert.DoesNotContain(Permisos.ProductosVerCostos, roles.Single(r => r.Nombre == "Cajero").Permisos);
    }

    private static async Task MarcarFavoritoAsync(ComercioDePrueba a, ProductoDto p)
    {
        var respuesta = await a.Http.PutAsJsonAsync($"/api/productos/{p.Id}", new
        {
            sku = p.Sku, nombre = p.Nombre, codigoBarras = p.CodigoBarras, categoriaId = p.CategoriaId, precioCompra = p.PrecioCompra,
            porcentajeGanancia = p.PorcentajeGanancia, precioVenta = (decimal?)null, porcentajeIva = p.PorcentajeIva,
            venderSinStock = p.VenderSinStock, stockMinimo = 5m, esFavorito = true
        }, ApiTestHelpers.Json);
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
    }

    private async Task<HttpClient> LoginConRolPersonalizadoAsync(ComercioDePrueba a, string rol, string usuario, params string[] permisos)
    {
        const string clave = "Usuario-2026-segura";
        var alta = await a.Http.PostAsJsonAsync("/api/roles", new { nombre = rol, descripcion = (string?)null, permisos }, ApiTestHelpers.Json);
        Assert.True(alta.StatusCode == HttpStatusCode.Created, await alta.Content.ReadAsStringAsync());
        var rolId = (await alta.Content.ReadFromJsonAsync<RolDto>(ApiTestHelpers.Json))!.Id;

        var usuarioAlta = await a.Http.PostAsJsonAsync("/api/usuarios",
            new { nombreCompleto = usuario, nombreUsuario = usuario, email = (string?)null, password = clave, rolId }, ApiTestHelpers.Json);
        Assert.Equal(HttpStatusCode.Created, usuarioAlta.StatusCode);
        using var anonimo = factory.CreateClient();
        var login = await anonimo.PostAsJsonAsync("/api/auth/login", new { comercio = a.Slug, username = usuario, password = clave });
        var auth = (await login.Content.ReadFromJsonAsync<AuthResponse>(ApiTestHelpers.Json))!;
        return factory.CrearClienteConToken(auth.AccessToken);
    }
}
