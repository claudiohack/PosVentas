using System.Net;
using System.Net.Http.Json;
using PosVentas.Application.Features.Auditoria;
using PosVentas.Application.Features.Cajas;
using PosVentas.Application.Features.ListasPrecios;
using PosVentas.Application.Features.Ventas;
using PosVentas.IntegrationTests.Infrastructure;

namespace PosVentas.IntegrationTests;

/// <summary>Rebajas en el mostrador: con permiso, nunca bajo el costo ni sobre el precio que corresponde, auditadas.</summary>
[Collection(ApiCollection.Nombre)]
public sealed class RebajasTests(PosVentasApiFactory factory)
{
    [Fact]
    public async Task Rebaja_con_piso_en_el_costo_y_techo_en_el_precio_queda_auditada()
    {
        var a = await factory.RegistrarComercioAsync();
        var producto = await a.CrearProductoOkAsync("RB-1", precioCompra: 100m, ganancia: 30m, iva: 21m, stockInicial: 20m);
        var otro = await a.CrearProductoOkAsync("RB-2", precioCompra: 50m, ganancia: 100m, iva: 21m, stockInicial: 20m);
        var sesion = await a.AbrirCajaAsync(0m);

        // 130 → 115 (2 unidades) y el otro sin rebaja: neto 230 + 100 = 330, IVA 69,30
        var venta = await VenderAsync(a.Http, sesion.Id, 399.30m, (producto.Id, 2m, 115m), (otro.Id, 1m, null));
        var rebajado = venta.Detalles.Single(d => d.ProductoId == producto.Id);
        Assert.Equal((115m, 130m, 230m), (rebajado.PrecioUnitario, rebajado.PrecioSinRebaja, rebajado.Subtotal));
        Assert.Null(venta.Detalles.Single(d => d.ProductoId == otro.Id).PrecioSinRebaja);
        Assert.Equal(399.30m, venta.TotalGeneral);

        // Igual al precio que corresponde: no es rebaja (no se audita)
        var igual = await VenderAsync(a.Http, sesion.Id, 157.30m, (producto.Id, 1m, 130m));
        Assert.Null(igual.Detalles.Single().PrecioSinRebaja);

        // En el costo sí; debajo del costo o por encima del precio, no (422); cero, 400
        Assert.Equal(100m, (await VenderAsync(a.Http, sesion.Id, 121m, (producto.Id, 1m, 100m))).Detalles.Single().PrecioUnitario);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Vender(a.Http, sesion.Id, 200m, (producto.Id, 1m, 99.99m))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Vender(a.Http, sesion.Id, 200m, (producto.Id, 1m, 131m))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Vender(a.Http, sesion.Id, 200m, (producto.Id, 1m, 0m))).StatusCode);
        // Un mismo artículo con dos precios: 400
        Assert.Equal(HttpStatusCode.BadRequest, (await Vender(a.Http, sesion.Id, 300m, (producto.Id, 1m, 120m), (producto.Id, 1m, 110m))).StatusCode);

        // El stock solo bajó por las ventas que se registraron (2 + 1 + 1)
        var guardado = await a.Http.GetFromJsonAsync<Application.Features.Productos.ProductoDto>($"/api/productos/{producto.Id}", ApiTestHelpers.Json);
        Assert.Equal(16m, guardado!.StockActual);

        // Auditoría: una por venta con rebaja (dos), con el detalle de precios
        var auditoria = (await a.Http.GetFromJsonAsync<PaginaAuditoriaDto>("/api/auditoria?entidad=Venta", ApiTestHelpers.Json))!;
        var rebajas = auditoria.Registros.Where(r => r.Accion == "venta.rebaja").ToList();
        Assert.Equal(2, rebajas.Count);
        var primera = rebajas.Single(r => r.EntidadId == venta.Id);
        Assert.Contains("Rebaja de $ 30,00", primera.Detalle);
        Assert.Contains("'Producto RB-1' × 2: $ 130,00 → $ 115,00", primera.Detalle);
    }

    [Fact]
    public async Task La_rebaja_se_aplica_sobre_el_precio_de_la_lista_y_requiere_permiso()
    {
        var a = await factory.RegistrarComercioAsync();
        var producto = await a.CrearProductoOkAsync("RB-L", precioCompra: 100m, ganancia: 30m, iva: 0m, stockInicial: 20m);
        var lista = await a.Http.PostAsJsonAsync("/api/listas-precios", new { nombre = "Mayorista", porcentajeGanancia = 10m });
        var mayorista = (await lista.Content.ReadFromJsonAsync<ListaPreciosDto>(ApiTestHelpers.Json))!;
        var sesion = await a.AbrirCajaAsync(0m);

        // Lista: 110. Rebaja a 105 sí; a 120 no (supera el de la lista aunque sea menor al propio)
        var venta = await VenderAsync(a.Http, sesion.Id, 105m, mayorista.Id, (producto.Id, 1m, 105m));
        Assert.Equal((105m, 110m), (venta.Detalles.Single().PrecioUnitario, venta.Detalles.Single().PrecioSinRebaja));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Vender(a.Http, sesion.Id, 120m, mayorista.Id, (producto.Id, 1m, 120m))).StatusCode);

        // El cajero no puede rebajar (403), pero sí vender al precio que corresponde
        using var cajero = await factory.LoginConRolAsync(a, "cajero-rb", "Cajero");
        var apertura = await cajero.PostAsJsonAsync("/api/cajas/apertura", new { montoApertura = 0m }, ApiTestHelpers.Json);
        var sesionCajero = (await apertura.Content.ReadFromJsonAsync<SesionCajaDto>(ApiTestHelpers.Json))!;
        Assert.Equal(HttpStatusCode.Forbidden, (await Vender(cajero, sesionCajero.Id, 130m, (producto.Id, 1m, 120m))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Vender(cajero, sesionCajero.Id, 130m, (producto.Id, 1m, 130m))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Vender(cajero, sesionCajero.Id, 130m, (producto.Id, 1m, null))).StatusCode);
    }

    private static Task<HttpResponseMessage> Vender(HttpClient http, Guid sesionId, decimal pago, params (Guid Id, decimal Cantidad, decimal? Precio)[] items) =>
        Vender(http, sesionId, pago, null, items);

    private static Task<HttpResponseMessage> Vender(HttpClient http, Guid sesionId, decimal pago, Guid? listaPreciosId,
        params (Guid Id, decimal Cantidad, decimal? Precio)[] items) =>
        http.PostAsJsonAsync("/api/ventas", new
        {
            cajaSesionId = sesionId,
            clienteId = (Guid?)null,
            tipoComprobante = "Ticket",
            items = items.Select(i => new { productoId = i.Id, cantidad = i.Cantidad, precioUnitario = i.Precio }),
            pagos = new[] { new { medio = "Efectivo", monto = pago } },
            listaPreciosId
        }, ApiTestHelpers.Json);

    private static Task<VentaDto> VenderAsync(HttpClient http, Guid sesionId, decimal pago, params (Guid Id, decimal Cantidad, decimal? Precio)[] items) =>
        VenderAsync(http, sesionId, pago, null, items);

    private static async Task<VentaDto> VenderAsync(HttpClient http, Guid sesionId, decimal pago, Guid? listaPreciosId,
        params (Guid Id, decimal Cantidad, decimal? Precio)[] items)
    {
        var respuesta = await Vender(http, sesionId, pago, listaPreciosId, items);
        Assert.True(respuesta.StatusCode == HttpStatusCode.Created, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<VentaDto>(ApiTestHelpers.Json))!;
    }
}
