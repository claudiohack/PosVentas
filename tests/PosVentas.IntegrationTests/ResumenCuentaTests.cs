using System.Net;
using System.Net.Http.Json;
using PosVentas.Application.Features.Clientes;
using PosVentas.Domain.Enums;
using PosVentas.Domain.Fiscal;
using PosVentas.IntegrationTests.Infrastructure;

namespace PosVentas.IntegrationTests;

/// <summary>Resumen de cuenta corriente y recibo de cobranza para imprimir o mandar al cliente.</summary>
[Collection(ApiCollection.Nombre)]
public sealed class ResumenCuentaTests(PosVentasApiFactory factory)
{
    // Producto de prueba: 1573 por unidad con IVA

    [Fact]
    public async Task Resumen_del_periodo_con_saldo_anterior_y_recibos_numerados()
    {
        var a = await factory.RegistrarComercioAsync();
        var cliente = await a.CrearClienteAsync(limiteCredito: 5000m);
        var producto = await a.CrearProductoOkAsync("RESUMEN", stockInicial: 5);
        var sesion = await a.AbrirCajaAsync(0m);
        Assert.Equal(HttpStatusCode.Created,
            (await a.VenderAsync(sesion.Id, cliente.Id, [(producto.Id, 1m)], [("CuentaCorriente", 1573m)])).StatusCode);
        var recibo1 = await CobrarOkAsync(a, cliente.Id, sesion.Id, "Efectivo", 1000m);
        var recibo2 = await CobrarOkAsync(a, cliente.Id, sesion.Id, "Transferencia", 73m);
        Assert.Equal((1, 2), (recibo1.Numero, recibo2.Numero)); // correlativos del comercio

        // Por defecto: los últimos 30 días, del más viejo al más nuevo
        var resumen = (await a.Http.GetFromJsonAsync<ResumenCuentaDto>($"/api/clientes/{cliente.Id}/resumen", ApiTestHelpers.Json))!;
        var hoy = FechaFiscal.Hoy();
        Assert.Equal((hoy.AddDays(-30), hoy), (resumen.Desde, resumen.Hasta));
        Assert.Equal((0m, 500m), (resumen.SaldoAnterior, resumen.SaldoAlCierre));
        Assert.Equal([1573m, 1000m, 73m], resumen.Movimientos.Select(m => m.Monto));
        Assert.Equal(TipoMovimientoCuentaCorriente.Cargo, resumen.Movimientos[0].Tipo);
        Assert.False(string.IsNullOrWhiteSpace(resumen.Emisor.Nombre));
        Assert.Equal(cliente.Id, resumen.Cliente.Id);

        // Un período que empieza después: todo queda en el saldo anterior
        var despues = (await a.Http.GetFromJsonAsync<ResumenCuentaDto>(
            $"/api/clientes/{cliente.Id}/resumen?desde={hoy.AddDays(1):yyyy-MM-dd}&hasta={hoy.AddDays(5):yyyy-MM-dd}", ApiTestHelpers.Json))!;
        Assert.Equal((500m, 500m), (despues.SaldoAnterior, despues.SaldoAlCierre));
        Assert.Empty(despues.Movimientos);

        // Período al revés: 400
        Assert.Equal(HttpStatusCode.BadRequest,
            (await a.Http.GetAsync($"/api/clientes/{cliente.Id}/resumen?desde={hoy:yyyy-MM-dd}&hasta={hoy.AddDays(-1):yyyy-MM-dd}")).StatusCode);

        // Recibo para imprimir: número, monto, medio, saldos y quién lo registró
        var impreso = (await a.Http.GetFromJsonAsync<ReciboImpresionDto>($"/api/clientes/recibos/{recibo1.Id}", ApiTestHelpers.Json))!;
        Assert.Equal((1, 1000m, MedioPago.Efectivo), (impreso.Numero, impreso.Monto, impreso.Medio));
        Assert.Equal((1573m, 573m), (impreso.SaldoAnterior, impreso.SaldoResultante));
        Assert.Equal(cliente.Id, impreso.ClienteId);
        Assert.False(string.IsNullOrWhiteSpace(impreso.RegistradoPor));
        Assert.NotEqual("—", impreso.RegistradoPor);
    }

    [Fact]
    public async Task Otro_comercio_no_ve_el_resumen_ni_los_recibos_y_numera_desde_uno()
    {
        var a = await factory.RegistrarComercioAsync();
        var b = await factory.RegistrarComercioAsync();
        var clienteA = await a.CrearClienteAsync(limiteCredito: 5000m);
        var productoA = await a.CrearProductoOkAsync("AISLADO", stockInicial: 5);
        var sesionA = await a.AbrirCajaAsync(0m);
        await a.VenderAsync(sesionA.Id, clienteA.Id, [(productoA.Id, 1m)], [("CuentaCorriente", 1573m)]);
        var reciboA = await CobrarOkAsync(a, clienteA.Id, sesionA.Id, "Efectivo", 100m);

        Assert.Equal(HttpStatusCode.NotFound, (await b.Http.GetAsync($"/api/clientes/{clienteA.Id}/resumen")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Http.GetAsync($"/api/clientes/recibos/{reciboA.Id}")).StatusCode);

        var clienteB = await b.CrearClienteAsync(limiteCredito: 5000m);
        var productoB = await b.CrearProductoOkAsync("AISLADO", stockInicial: 5);
        var sesionB = await b.AbrirCajaAsync(0m);
        await b.VenderAsync(sesionB.Id, clienteB.Id, [(productoB.Id, 1m)], [("CuentaCorriente", 1573m)]);
        Assert.Equal(1, (await CobrarOkAsync(b, clienteB.Id, sesionB.Id, "Efectivo", 100m)).Numero);
    }

    private static async Task<ReciboCobranzaDto> CobrarOkAsync(ComercioDePrueba comercio, Guid clienteId, Guid sesionId, string medio, decimal monto)
    {
        var respuesta = await comercio.CobrarAsync(clienteId, sesionId, medio, monto);
        Assert.Equal(HttpStatusCode.Created, respuesta.StatusCode);
        return (await respuesta.Content.ReadFromJsonAsync<ReciboCobranzaDto>(ApiTestHelpers.Json))!;
    }
}
