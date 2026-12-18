using System.Net;
using System.Net.Http.Json;
using PosVentas.Application.Features.Cajas;
using PosVentas.Application.Features.ListasPrecios;
using PosVentas.Application.Features.Pedidos;
using PosVentas.Application.Features.Productos;
using PosVentas.Application.Features.Ventas;
using PosVentas.Domain.Enums;
using PosVentas.IntegrationTests.Infrastructure;

namespace PosVentas.IntegrationTests;

/// <summary>Pedidos: se toman sin reservar stock, se confirman con la venta (precios de ese momento) y dan nota de entrega.</summary>
[Collection(ApiCollection.Nombre)]
public sealed class PedidosTests(PosVentasApiFactory factory)
{
    [Fact]
    public async Task Tomar_editar_y_confirmar_con_la_venta_a_precio_del_momento_con_nota_de_entrega()
    {
        var a = await factory.RegistrarComercioAsync();
        var arroz = await a.CrearProductoOkAsync("PD-ARZ", precioCompra: 100m, ganancia: 30m, iva: 21m, stockInicial: 50m);
        var fideos = await a.CrearProductoOkAsync("PD-FID", precioCompra: 50m, ganancia: 20m, iva: 21m, stockInicial: 50m);
        var cliente = await a.CrearClienteAsync(100_000m);
        var lista = await (await a.Http.PostAsJsonAsync("/api/listas-precios", new { nombre = "Mayorista", porcentajeGanancia = 10m }))
            .Content.ReadFromJsonAsync<ListaPreciosDto>(ApiTestHelpers.Json);
        await a.Http.PutAsJsonAsync($"/api/clientes/{cliente.Id}/lista-precios", new { listaPreciosId = lista!.Id });

        // Alta: numerado, sin reservar stock, con precio estimado de la lista del cliente
        var p1 = await CrearAsync(a, cliente.Id, (arroz.Id, 10m), (fideos.Id, 5m), (arroz.Id, 2m));
        Assert.Equal((1, EstadoPedido.Pendiente, "Mayorista"), (p1.Numero, p1.Estado, p1.Lista));
        Assert.Equal(12m, p1.Items.Single(i => i.ProductoId == arroz.Id).Cantidad); // repetidos se suman
        Assert.Equal(110m, p1.Items.Single(i => i.ProductoId == arroz.Id).PrecioEstimado);
        Assert.Equal(50m, (await ProductoAsync(a, arroz.Id)).StockActual);
        var p2 = await CrearAsync(a, cliente.Id, (fideos.Id, 1m));
        Assert.Equal(2, p2.Numero);

        // Edición: cambia cantidades y quita un artículo
        var editado = await a.Http.PutAsJsonAsync($"/api/pedidos/{p1.Id}", new
        {
            clienteId = cliente.Id, items = new[] { new { productoId = arroz.Id, cantidad = 8m } }, observaciones = "Por la tarde", fechaEntrega = "2027-01-06"
        }, ApiTestHelpers.Json);
        Assert.Equal(HttpStatusCode.OK, editado.StatusCode);
        var e = (await editado.Content.ReadFromJsonAsync<PedidoDto>(ApiTestHelpers.Json))!;
        Assert.Equal((8m, "Por la tarde", new DateOnly(2027, 1, 6)), (Assert.Single(e.Items).Cantidad, e.Observaciones, e.FechaEntrega));

        // Aumento de costos antes de confirmar: el precio es el del momento de confirmar
        await a.Http.PostAsJsonAsync("/api/productos/aumento-costos", new { porcentaje = 10m, todos = true, simular = false });

        // Confirmación: venta con pedidoId (entrega 7, no 8), a cuenta corriente
        var sesion = await a.AbrirCajaAsync(0m);
        var venta = await VenderAsync(a.Http, sesion.Id, cliente.Id, p1.Id, (arroz.Id, 7m), 1_000_000m, "CuentaCorriente", exacto: true);
        var detalle = venta.Detalles.Single();
        Assert.Equal((7m, 121m, "Mayorista"), (detalle.Cantidad, detalle.PrecioUnitario, venta.ListaPrecios)); // 110 × 1,10
        Assert.Equal(43m, (await ProductoAsync(a, arroz.Id)).StockActual);

        var confirmado = (await a.Http.GetFromJsonAsync<PedidoDto>($"/api/pedidos/{p1.Id}", ApiTestHelpers.Json))!;
        Assert.Equal((EstadoPedido.Confirmado, venta.Id), (confirmado.Estado, confirmado.VentaId));

        // Ya confirmado: no se edita, no se cancela, no se vuelve a confirmar
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await a.Http.PostAsJsonAsync($"/api/pedidos/{p1.Id}/cancelar", new { motivo = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            (await Vender(a.Http, sesion.Id, cliente.Id, p1.Id, (arroz.Id, 1m), 1000m, "Efectivo")).StatusCode);

        // Nota de entrega: lo que se entregó (7), al cliente, no fiscal
        var nota = (await a.Http.GetFromJsonAsync<NotaEntregaDto>($"/api/pedidos/{p1.Id}/nota-entrega", ApiTestHelpers.Json))!;
        Assert.Equal((1, "Ticket interno", 7m), (nota.NumeroPedido, nota.Comprobante, Assert.Single(nota.Renglones).Cantidad));
        Assert.Equal(cliente.Id, nota.Cliente.Id);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await a.Http.GetAsync($"/api/pedidos/{p2.Id}/nota-entrega")).StatusCode);

        // Listado por estado
        var pendientes = (await a.Http.GetFromJsonAsync<List<PedidoResumenDto>>("/api/pedidos?estado=Pendiente", ApiTestHelpers.Json))!;
        Assert.Equal([2], pendientes.Select(p => p.Numero));
    }

    [Fact]
    public async Task Reglas_cliente_cancelacion_permisos_y_otro_comercio()
    {
        var a = await factory.RegistrarComercioAsync();
        var producto = await a.CrearProductoOkAsync("PD-R", precioCompra: 100m, stockInicial: 10m);
        var cliente = await a.CrearClienteAsync(0m, permiteCuentaCorriente: false);
        var otroCliente = await a.CrearClienteAsync(0m, permiteCuentaCorriente: false);

        // Sin artículos: 400. Consumidor final: 422.
        Assert.Equal(HttpStatusCode.BadRequest, (await a.Http.PostAsJsonAsync("/api/pedidos", new { clienteId = cliente.Id, items = Array.Empty<object>() })).StatusCode);
        var clientes = await a.Http.GetFromJsonAsync<List<Application.Features.Clientes.ClienteDto>>("/api/clientes", ApiTestHelpers.Json);
        var cf = clientes!.Single(c => c.EsConsumidorFinal);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Crear(a, cf.Id, (producto.Id, 1m))).StatusCode);

        // La venta tiene que ser al mismo cliente del pedido
        var pedido = await CrearAsync(a, cliente.Id, (producto.Id, 2m));
        var sesion = await a.AbrirCajaAsync(0m);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Vender(a.Http, sesion.Id, otroCliente.Id, pedido.Id, (producto.Id, 2m), 1000m, "Efectivo")).StatusCode);
        Assert.Equal(10m, (await ProductoAsync(a, producto.Id)).StockActual); // nada se registró

        // Cancelación con motivo y auditoría; cancelado no se confirma
        var cancelado = await a.Http.PostAsJsonAsync($"/api/pedidos/{pedido.Id}/cancelar", new { motivo = "Cliente cerrado" });
        Assert.Equal(EstadoPedido.Cancelado, (await cancelado.Content.ReadFromJsonAsync<PedidoDto>(ApiTestHelpers.Json))!.Estado);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Vender(a.Http, sesion.Id, cliente.Id, pedido.Id, (producto.Id, 2m), 1000m, "Efectivo")).StatusCode);
        Assert.Contains("Cliente cerrado", await a.Http.GetStringAsync($"/api/auditoria?entidad=Pedido&entidadId={pedido.Id}"));

        // Cajero: no gestiona pedidos ni confirma (403)
        var otro = await CrearAsync(a, cliente.Id, (producto.Id, 1m));
        using var cajero = await factory.LoginConRolAsync(a, "cajero-pd", "Cajero");
        Assert.Equal(HttpStatusCode.Forbidden, (await cajero.GetAsync("/api/pedidos")).StatusCode);
        var apertura = await cajero.PostAsJsonAsync("/api/cajas/apertura", new { montoApertura = 0m }, ApiTestHelpers.Json);
        var sesionCajero = (await apertura.Content.ReadFromJsonAsync<SesionCajaDto>(ApiTestHelpers.Json))!;
        Assert.Equal(HttpStatusCode.Forbidden, (await Vender(cajero, sesionCajero.Id, cliente.Id, otro.Id, (producto.Id, 1m), 1000m, "Efectivo")).StatusCode);

        // Otro comercio: 404
        var b = await factory.RegistrarComercioAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await b.Http.GetAsync($"/api/pedidos/{otro.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Http.PostAsJsonAsync($"/api/pedidos/{otro.Id}/cancelar", new { motivo = (string?)null })).StatusCode);
    }

    private static Task<HttpResponseMessage> Crear(ComercioDePrueba a, Guid clienteId, params (Guid Id, decimal Cantidad)[] items) =>
        a.Http.PostAsJsonAsync("/api/pedidos", new
        {
            clienteId, items = items.Select(i => new { productoId = i.Id, cantidad = i.Cantidad }), observaciones = (string?)null, fechaEntrega = (string?)null
        }, ApiTestHelpers.Json);

    private static async Task<PedidoDto> CrearAsync(ComercioDePrueba a, Guid clienteId, params (Guid Id, decimal Cantidad)[] items)
    {
        var respuesta = await Crear(a, clienteId, items);
        Assert.True(respuesta.StatusCode == HttpStatusCode.Created, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<PedidoDto>(ApiTestHelpers.Json))!;
    }

    private static async Task<ProductoDto> ProductoAsync(ComercioDePrueba a, Guid id) =>
        (await a.Http.GetFromJsonAsync<ProductoDto>($"/api/productos/{id}", ApiTestHelpers.Json))!;

    private static Task<HttpResponseMessage> Vender(HttpClient http, Guid sesionId, Guid clienteId, Guid pedidoId, (Guid Id, decimal Cantidad) item,
        decimal monto, string medio) =>
        http.PostAsJsonAsync("/api/ventas", new
        {
            cajaSesionId = sesionId,
            clienteId,
            tipoComprobante = "Ticket",
            items = new[] { new { productoId = item.Id, cantidad = item.Cantidad } },
            pagos = new[] { new { medio, monto } },
            pedidoId
        }, ApiTestHelpers.Json);

    /// <summary>Con <paramref name="exacto"/>, primero consulta el total (vista sin pedido no existe): cobra el total exacto calculado acá.</summary>
    private static async Task<VentaDto> VenderAsync(HttpClient http, Guid sesionId, Guid clienteId, Guid pedidoId, (Guid Id, decimal Cantidad) item,
        decimal monto, string medio, bool exacto = false)
    {
        // A cuenta corriente el pago debe ser igual al total: 7 × 121 = 847 + IVA 177,87 = 1.024,87
        var respuesta = await Vender(http, sesionId, clienteId, pedidoId, item, exacto ? 1024.87m : monto, medio);
        Assert.True(respuesta.StatusCode == HttpStatusCode.Created, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<VentaDto>(ApiTestHelpers.Json))!;
    }
}
