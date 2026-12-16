using System.Net;
using System.Net.Http.Json;
using PosVentas.Application.Features.Cajas;
using PosVentas.Application.Features.Clientes;
using PosVentas.Application.Features.ListasPrecios;
using PosVentas.Application.Features.Ventas;
using PosVentas.IntegrationTests.Infrastructure;

namespace PosVentas.IntegrationTests;

/// <summary>Listas de precios: precio = costo × (1 + % de la lista), por cliente y en el mostrador.</summary>
[Collection(ApiCollection.Nombre)]
public sealed class ListasPreciosTests(PosVentasApiFactory factory)
{
    [Fact]
    public async Task Alta_edicion_nombre_unico_vista_previa_y_quien_ve_el_porcentaje()
    {
        var a = await factory.RegistrarComercioAsync();
        await a.CrearProductoOkAsync("LP-30", precioCompra: 100m, ganancia: 30m);
        await a.CrearProductoOkAsync("LP-50", precioCompra: 200m, ganancia: 50m);
        await a.CrearProductoOkAsync("LP-0", precioCompra: 0m, ganancia: 0m);

        var mayorista = await CrearListaAsync(a, "Mayorista", 20m);
        Assert.Equal(("Mayorista", 20m, true, 0), (mayorista.Nombre, mayorista.PorcentajeGanancia, mayorista.EstaActivo, mayorista.Clientes));
        Assert.Equal(HttpStatusCode.Conflict, (await a.Http.PostAsJsonAsync("/api/listas-precios", new { nombre = " Mayorista ", porcentajeGanancia = 10m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Http.PostAsJsonAsync("/api/listas-precios", new { nombre = "Negativa", porcentajeGanancia = -1m })).StatusCode);

        var editada = await a.Http.PutAsJsonAsync($"/api/listas-precios/{mayorista.Id}", new { nombre = "Mayorista A", porcentajeGanancia = 35m });
        Assert.Equal(HttpStatusCode.OK, editada.StatusCode);
        Assert.Equal(35m, (await editada.Content.ReadFromJsonAsync<ListaPreciosDto>(ApiTestHelpers.Json))!.PorcentajeGanancia);

        // Vista previa: con 40 %, el de margen 50 % baja; el de 30 % sube; el sin costo no cuenta
        var previa = (await a.Http.GetFromJsonAsync<VistaPreviaListaDto>("/api/listas-precios/vista-previa?porcentaje=40", ApiTestHelpers.Json))!;
        Assert.Equal((2, 1, 1, 0, 1), (previa.ConCosto, previa.Bajan, previa.Suben, previa.Iguales, previa.SinCosto));
        var baja = Assert.Single(previa.EjemplosQueBajan);
        Assert.Equal(("Producto LP-50", 300m, 280m), (baja.Nombre, baja.PrecioPropio, baja.PrecioLista));

        // El cajero ve las listas (para el mostrador) pero no el porcentaje, y no las gestiona
        using var cajero = await factory.LoginConRolAsync(a, "cajero-lp", "Cajero");
        var vistas = (await cajero.GetFromJsonAsync<List<ListaPreciosDto>>("/api/listas-precios", ApiTestHelpers.Json))!;
        Assert.Null(Assert.Single(vistas).PorcentajeGanancia);
        Assert.Equal(HttpStatusCode.Forbidden, (await cajero.PostAsJsonAsync("/api/listas-precios", new { nombre = "X", porcentajeGanancia = 1m })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cajero.GetAsync("/api/listas-precios/vista-previa?porcentaje=10")).StatusCode);
    }

    [Fact]
    public async Task La_venta_usa_la_lista_del_cliente_y_otra_lista_requiere_permiso()
    {
        var a = await factory.RegistrarComercioAsync();
        var producto = await a.CrearProductoOkAsync("LP-V", precioCompra: 100m, ganancia: 30m, iva: 21m, stockInicial: 50m);
        var sinCosto = await a.CrearProductoOkAsync("LP-SC", precioCompra: 0m, ganancia: 0m, iva: 21m, stockInicial: 50m);
        var mayorista = await CrearListaAsync(a, "Mayorista", 10m);
        var revendedor = await CrearListaAsync(a, "Revendedor", 20m);

        var cliente = await a.CrearClienteAsync(0m, permiteCuentaCorriente: false);
        var asignado = await a.Http.PutAsJsonAsync($"/api/clientes/{cliente.Id}/lista-precios", new { listaPreciosId = mayorista.Id });
        Assert.Equal(mayorista.Id, (await asignado.Content.ReadFromJsonAsync<ClienteDto>(ApiTestHelpers.Json))!.ListaPreciosId);

        // Precios en la lista para el mostrador: costo × 1,10; sin costo, su precio propio (0)
        var precios = await (await a.Http.PostAsJsonAsync($"/api/listas-precios/{mayorista.Id}/precios",
            new { productoIds = new[] { producto.Id, sinCosto.Id } })).Content.ReadFromJsonAsync<List<PrecioEnListaDto>>(ApiTestHelpers.Json);
        Assert.Equal(110m, precios!.Single(p => p.ProductoId == producto.Id).PrecioVenta);

        // Admin, sin indicar lista: se aplica la del cliente (110 + IVA 21 % = 133,10)
        var sesion = await a.AbrirCajaAsync(0m);
        var venta = await VenderAsync(a.Http, sesion.Id, cliente.Id, producto.Id, 133.10m, listaPreciosId: null);
        Assert.Equal(("Mayorista", 110m, 133.10m), (venta.ListaPrecios, venta.Detalles.Single().PrecioUnitario, venta.TotalGeneral));

        // Admin elige otra lista o los precios propios (Guid.Empty)
        var conOtra = await VenderAsync(a.Http, sesion.Id, cliente.Id, producto.Id, 145.20m, revendedor.Id);
        Assert.Equal(("Revendedor", 120m), (conOtra.ListaPrecios, conOtra.Detalles.Single().PrecioUnitario));
        var propios = await VenderAsync(a.Http, sesion.Id, cliente.Id, producto.Id, 157.30m, Guid.Empty);
        Assert.Equal(((string?)null, 130m), (propios.ListaPrecios, propios.Detalles.Single().PrecioUnitario));

        // Consumidor final sin lista: precio propio; con lista elegida por el admin: la lista
        var cf = await VenderAsync(a.Http, sesion.Id, null, producto.Id, 157.30m, listaPreciosId: null);
        Assert.Equal(130m, cf.Detalles.Single().PrecioUnitario);

        // Cajero: la lista del cliente se aplica sola (explícita o no), pero no puede cambiarla
        using var cajero = await factory.LoginConRolAsync(a, "cajero-lpv", "Cajero");
        var apertura = await cajero.PostAsJsonAsync("/api/cajas/apertura", new { montoApertura = 0m }, ApiTestHelpers.Json);
        var sesionCajero = (await apertura.Content.ReadFromJsonAsync<SesionCajaDto>(ApiTestHelpers.Json))!;
        Assert.Equal(110m, (await VenderAsync(cajero, sesionCajero.Id, cliente.Id, producto.Id, 133.10m, null)).Detalles.Single().PrecioUnitario);
        Assert.Equal(110m, (await VenderAsync(cajero, sesionCajero.Id, cliente.Id, producto.Id, 133.10m, mayorista.Id)).Detalles.Single().PrecioUnitario);
        Assert.Equal(HttpStatusCode.Forbidden, (await Vender(cajero, sesionCajero.Id, cliente.Id, producto.Id, 157.30m, Guid.Empty)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Vender(cajero, sesionCajero.Id, null, producto.Id, 145.20m, revendedor.Id)).StatusCode);
    }

    [Fact]
    public async Task Una_lista_en_uso_no_se_da_de_baja_y_una_dada_de_baja_no_se_usa()
    {
        var a = await factory.RegistrarComercioAsync();
        var producto = await a.CrearProductoOkAsync("LP-B", precioCompra: 100m, stockInicial: 10m);
        var lista = await CrearListaAsync(a, "Especial", 10m);
        var cliente = await a.CrearClienteAsync(0m, permiteCuentaCorriente: false);
        Assert.Equal(HttpStatusCode.OK, (await a.Http.PutAsJsonAsync($"/api/clientes/{cliente.Id}/lista-precios", new { listaPreciosId = lista.Id })).StatusCode);

        Assert.Equal(1, (await a.Http.GetFromJsonAsync<List<ListaPreciosDto>>("/api/listas-precios", ApiTestHelpers.Json))!.Single().Clientes);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await a.Http.PatchAsJsonAsync($"/api/listas-precios/{lista.Id}/estado", new { activa = false })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await a.Http.PutAsJsonAsync($"/api/clientes/{cliente.Id}/lista-precios", new { listaPreciosId = (Guid?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await a.Http.PatchAsJsonAsync($"/api/listas-precios/{lista.Id}/estado", new { activa = false })).StatusCode);

        // Dada de baja: no se asigna (404), no se vende con ella (422) y no lista sus precios (404)
        Assert.Equal(HttpStatusCode.NotFound, (await a.Http.PutAsJsonAsync($"/api/clientes/{cliente.Id}/lista-precios", new { listaPreciosId = lista.Id })).StatusCode);
        var sesion = await a.AbrirCajaAsync(0m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Vender(a.Http, sesion.Id, null, producto.Id, 2000m, lista.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Http.PostAsJsonAsync($"/api/listas-precios/{lista.Id}/precios", new { productoIds = new[] { producto.Id } })).StatusCode);

        // Lista de otro comercio: 404 al asignarla y al vender
        var b = await factory.RegistrarComercioAsync();
        var deB = await CrearListaAsync(b, "De B", 5m);
        Assert.Equal(HttpStatusCode.NotFound, (await a.Http.PutAsJsonAsync($"/api/clientes/{cliente.Id}/lista-precios", new { listaPreciosId = deB.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Vender(a.Http, sesion.Id, null, producto.Id, 2000m, deB.Id)).StatusCode);

        // Auditoría del cambio de lista del cliente
        var auditoria = await a.Http.GetStringAsync($"/api/auditoria?entidad=Cliente&entidadId={cliente.Id}");
        Assert.Contains("cliente.lista-precios-cambiada", auditoria);
        Assert.Contains("precios propios", auditoria);
    }

    private static async Task<ListaPreciosDto> CrearListaAsync(ComercioDePrueba a, string nombre, decimal porcentaje)
    {
        var respuesta = await a.Http.PostAsJsonAsync("/api/listas-precios", new { nombre, porcentajeGanancia = porcentaje });
        Assert.True(respuesta.StatusCode == HttpStatusCode.Created, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<ListaPreciosDto>(ApiTestHelpers.Json))!;
    }

    private static Task<HttpResponseMessage> Vender(HttpClient http, Guid sesionId, Guid? clienteId, Guid productoId, decimal pago, Guid? listaPreciosId) =>
        http.PostAsJsonAsync("/api/ventas", new
        {
            cajaSesionId = sesionId,
            clienteId,
            tipoComprobante = "Ticket",
            items = new[] { new { productoId, cantidad = 1m } },
            pagos = new[] { new { medio = "Efectivo", monto = pago } },
            listaPreciosId
        }, ApiTestHelpers.Json);

    private static async Task<VentaDto> VenderAsync(HttpClient http, Guid sesionId, Guid? clienteId, Guid productoId, decimal pago, Guid? listaPreciosId)
    {
        var respuesta = await Vender(http, sesionId, clienteId, productoId, pago, listaPreciosId);
        Assert.True(respuesta.StatusCode == HttpStatusCode.Created, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<VentaDto>(ApiTestHelpers.Json))!;
    }
}
