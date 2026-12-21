using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using PosVentas.Client.Models;

namespace PosVentas.Client.Services;

public sealed class ApiException(string message, HttpStatusCode status) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;

    /// <summary>Venta que quedó registrada pendiente de facturación (rechazo de ARCA o ARCA no disponible).</summary>
    public Guid? VentaPendienteId { get; init; }

    public IReadOnlyList<ErrorAfipDto> ErroresAfip { get; init; } = [];
}

/// <summary>
/// Cliente tipado de la WebAPI. Agrega el JWT de la sesión a cada request autenticado.
/// </summary>
public sealed class PosVentasApi(HttpClient http, SesionService sesion)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    // ---------- Auth ----------

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        using var respuesta = await http.PostAsJsonAsync("api/auth/login", request, Json, ct);
        return await LeerAsync<AuthResponse>(respuesta, ct);
    }

    public async Task<AuthResponse> RegistrarComercioAsync(RegistroComercioFormulario f, CancellationToken ct = default)
    {
        using var respuesta = await http.PostAsJsonAsync("api/auth/registro-invitacion", f, Json, ct);
        return await LeerAsync<AuthResponse>(respuesta, ct);
    }

    public async Task<EstadoRegistroDto> ObtenerEstadoRegistroAsync(CancellationToken ct = default)
    {
        using var respuesta = await http.GetAsync("api/auth/registro-abierto", ct);
        return await LeerAsync<EstadoRegistroDto>(respuesta, ct);
    }

    /// <summary>Registro abierto: no crea el comercio, manda el mail de confirmación.</summary>
    public async Task<SolicitudRegistroDto> SolicitarRegistroAsync(RegistroComercioFormulario f, CancellationToken ct = default)
    {
        // Registro corto: solo nombre, email y contraseña (y el identificador si lo cambió a mano); el resto lo completa el servidor
        using var respuesta = await http.PostAsJsonAsync("api/auth/registro-abierto", new
        {
            f.NombreComercio, Slug = string.IsNullOrWhiteSpace(f.Slug) ? null : f.Slug, f.Password, f.Email, f.Sitio, f.Origen
        }, Json, ct);
        return await LeerAsync<SolicitudRegistroDto>(respuesta, ct);
    }

    public async Task<RecuperacionSolicitadaDto> SolicitarRecuperacionPasswordAsync(string comercio, string email, CancellationToken ct = default)
    {
        using var respuesta = await http.PostAsJsonAsync("api/auth/recuperar-password", new { comercio, email }, Json, ct);
        return await LeerAsync<RecuperacionSolicitadaDto>(respuesta, ct);
    }

    public async Task<RecuperacionConfirmadaDto> ConfirmarRecuperacionPasswordAsync(string token, string password, CancellationToken ct = default)
    {
        using var respuesta = await http.PostAsJsonAsync("api/auth/recuperar-password/confirmar", new { token, password }, Json, ct);
        return await LeerAsync<RecuperacionConfirmadaDto>(respuesta, ct);
    }

    public async Task<AuthResponse> ConfirmarRegistroAsync(string token, CancellationToken ct = default)
    {
        using var respuesta = await http.PostAsJsonAsync("api/auth/registro-abierto/confirmar", new { token }, Json, ct);
        return await LeerAsync<AuthResponse>(respuesta, ct);
    }

    // ---------- Invitaciones (administradores de la plataforma) ----------

    public Task<List<InvitacionDto>> ObtenerInvitacionesAsync(CancellationToken ct = default) =>
        EnviarAsync<List<InvitacionDto>>(HttpMethod.Get, "api/auth/invitaciones", null, ct);

    public Task<InvitacionCreadaDto> CrearInvitacionAsync(string? emailDestinatario, string? nota, int diasVigencia, CancellationToken ct = default) =>
        EnviarAsync<InvitacionCreadaDto>(HttpMethod.Post, "api/auth/invitaciones", new { emailDestinatario, nota, diasVigencia }, ct);

    public Task<InvitacionDto> RevocarInvitacionAsync(Guid id, CancellationToken ct = default) =>
        EnviarAsync<InvitacionDto>(HttpMethod.Delete, $"api/auth/invitaciones/{id}", null, ct);

    // ---------- Suscripción del comercio ----------

    public Task<MiSuscripcionDto> ObtenerMiSuscripcionAsync(CancellationToken ct = default) =>
        EnviarAsync<MiSuscripcionDto>(HttpMethod.Get, "api/suscripcion", null, ct);

    public Task<InicioPagoDto> IniciarPagoMercadoPagoAsync(Guid planId, string emailPagador, CancellationToken ct = default) =>
        EnviarAsync<InicioPagoDto>(HttpMethod.Post, "api/suscripcion/mercadopago", new { planId, emailPagador }, ct);

    public async Task CancelarDebitoAutomaticoAsync(CancellationToken ct = default)
    {
        using var respuesta = await http.DeleteAsync("api/suscripcion/mercadopago", ct);
        if (!respuesta.IsSuccessStatusCode)
            await LeerAsync<object>(respuesta, ct); // lanza ApiException con el ProblemDetails
    }

    // ---------- Plataforma: planes y comercios ----------

    public Task<List<ModuloPlanDto>> ObtenerModulosPlanAsync(CancellationToken ct = default) =>
        EnviarAsync<List<ModuloPlanDto>>(HttpMethod.Get, "api/plataforma/modulos", null, ct);

    public Task<List<PlanDto>> ObtenerPlanesAsync(CancellationToken ct = default) =>
        EnviarAsync<List<PlanDto>>(HttpMethod.Get, "api/plataforma/planes", null, ct);

    public Task<PlanDto> CrearPlanAsync(PlanFormulario f, CancellationToken ct = default) =>
        EnviarAsync<PlanDto>(HttpMethod.Post, "api/plataforma/planes", new
        {
            f.Codigo, f.Nombre, f.Descripcion, f.PrecioMensual, f.MaxUsuarios, f.MaxProductos, Modulos = f.Modulos.ToList(), f.Orden
        }, ct);

    public Task<PlanDto> ActualizarPlanAsync(Guid id, PlanFormulario f, CancellationToken ct = default) =>
        EnviarAsync<PlanDto>(HttpMethod.Put, $"api/plataforma/planes/{id}", new
        {
            f.Nombre, f.Descripcion, f.PrecioMensual, f.MaxUsuarios, f.MaxProductos, Modulos = f.Modulos.ToList(), f.Orden,
            f.EstaActivo, f.EsPredeterminado
        }, ct);

    public Task<List<ComercioSuscripcionDto>> ObtenerComerciosPlataformaAsync(CancellationToken ct = default) =>
        EnviarAsync<List<ComercioSuscripcionDto>>(HttpMethod.Get, "api/plataforma/comercios", null, ct);

    public Task<List<PagoSuscripcionDto>> ObtenerPagosComercioAsync(Guid comercioId, CancellationToken ct = default) =>
        EnviarAsync<List<PagoSuscripcionDto>>(HttpMethod.Get, $"api/plataforma/comercios/{comercioId}/pagos", null, ct);

    public Task<ComercioSuscripcionDto> CambiarPlanComercioAsync(Guid comercioId, Guid planId, CancellationToken ct = default) =>
        EnviarAsync<ComercioSuscripcionDto>(HttpMethod.Put, $"api/plataforma/comercios/{comercioId}/plan", new { planId }, ct);

    public Task<ComercioSuscripcionDto> RegistrarPagoManualAsync(Guid comercioId, int meses, decimal? monto, string? nota, CancellationToken ct = default) =>
        EnviarAsync<ComercioSuscripcionDto>(HttpMethod.Post, $"api/plataforma/comercios/{comercioId}/pagos", new { meses, monto, nota }, ct);

    public Task<ComercioSuscripcionDto> ExtenderPruebaAsync(Guid comercioId, int dias, CancellationToken ct = default) =>
        EnviarAsync<ComercioSuscripcionDto>(HttpMethod.Post, $"api/plataforma/comercios/{comercioId}/extender-prueba", new { dias }, ct);

    // ---------- Categorías ----------

    public Task<List<CategoriaDto>> ObtenerCategoriasAsync(bool incluirInactivas = false, CancellationToken ct = default) =>
        EnviarAsync<List<CategoriaDto>>(HttpMethod.Get, $"api/categorias{(incluirInactivas ? "?incluirInactivas=true" : null)}", null, ct);

    public async Task<Guid> CrearCategoriaAsync(CategoriaFormulario f, CancellationToken ct = default) =>
        (await EnviarAsync<IdCreado>(HttpMethod.Post, "api/categorias", f, ct)).Id;

    public Task<CategoriaDto> ActualizarCategoriaAsync(Guid id, CategoriaFormulario f, CancellationToken ct = default) =>
        EnviarAsync<CategoriaDto>(HttpMethod.Put, $"api/categorias/{id}", f, ct);

    public Task<CategoriaDto> CambiarEstadoCategoriaAsync(Guid id, bool activa, CancellationToken ct = default) =>
        EnviarAsync<CategoriaDto>(HttpMethod.Patch, $"api/categorias/{id}/estado", new { activa }, ct);

    public Task<List<CategoriaDto>> ReordenarCategoriasAsync(IReadOnlyList<Guid> ids, CancellationToken ct = default) =>
        EnviarAsync<List<CategoriaDto>>(HttpMethod.Put, "api/categorias/orden", new { ids }, ct);

    private sealed record IdCreado(Guid Id);

    // ---------- Productos ----------

    public Task<ProductoDto> CrearProductoAsync(ProductoFormulario f, CancellationToken ct = default) =>
        EnviarAsync<ProductoDto>(HttpMethod.Post, "api/productos", new
        {
            f.Sku, f.Nombre, f.CodigoBarras, f.PrecioCompra, moneda = "ARS", f.PorcentajeGanancia,
            precioVenta = f.FijarPrecio ? f.PrecioVenta : (decimal?)null, f.PorcentajeIva, f.CategoriaId,
            f.VenderSinStock, f.StockMinimo, f.StockInicial, f.Icono, f.EsFavorito, f.ProveedorId
        }, ct);

    public Task<ProductoDto> ActualizarProductoAsync(Guid id, ProductoFormulario f, CancellationToken ct = default) =>
        EnviarAsync<ProductoDto>(HttpMethod.Put, $"api/productos/{id}", new
        {
            f.Sku, f.Nombre, f.CodigoBarras, f.CategoriaId, f.PrecioCompra, f.PorcentajeGanancia,
            precioVenta = f.FijarPrecio ? f.PrecioVenta : (decimal?)null, f.PorcentajeIva, f.VenderSinStock, f.StockMinimo,
            f.Icono, f.EsFavorito, f.ProveedorId
        }, ct);

    /// <summary>Proveedores activos para elegir en el artículo (el general primero).</summary>
    public Task<List<ProveedorOpcionDto>> ObtenerProveedoresParaProductosAsync(CancellationToken ct = default) =>
        EnviarAsync<List<ProveedorOpcionDto>>(HttpMethod.Get, "api/productos/proveedores", null, ct);

    /// <summary>Favoritos activos para la grilla de acceso rápido del mostrador.</summary>
    public Task<ProductoDto> ObtenerProductoAsync(Guid id, CancellationToken ct = default) =>
        EnviarAsync<ProductoDto>(HttpMethod.Get, $"api/productos/{id}", null, ct);

    public Task<List<ProductoDto>> ObtenerProductosFavoritosAsync(CancellationToken ct = default) =>
        EnviarAsync<List<ProductoDto>>(HttpMethod.Get, "api/productos/favoritos", null, ct);

    public Task<ProductoDto> CambiarEstadoProductoAsync(Guid id, bool activo, CancellationToken ct = default) =>
        EnviarAsync<ProductoDto>(HttpMethod.Patch, $"api/productos/{id}/estado", new { activo }, ct);

    public Task<List<ProductoDto>> ObtenerProductosTodosAsync(string? buscar, bool incluirInactivos, CancellationToken ct = default)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(buscar)) query.Add($"buscar={Uri.EscapeDataString(buscar)}");
        if (incluirInactivos) query.Add("incluirInactivos=true");
        return EnviarAsync<List<ProductoDto>>(HttpMethod.Get, query.Count == 0 ? "api/productos" : $"api/productos?{string.Join('&', query)}", null, ct);
    }

    public Task<List<ProductoDto>> ObtenerProductosAsync(string? buscar, CancellationToken ct = default)
    {
        var ruta = string.IsNullOrWhiteSpace(buscar)
            ? "api/productos"
            : $"api/productos?buscar={Uri.EscapeDataString(buscar)}";
        return EnviarAsync<List<ProductoDto>>(HttpMethod.Get, ruta, null, ct);
    }

    /// <summary>Catálogo completo en .xlsx (sirve también de plantilla para importar).</summary>
    public async Task<byte[]> ExportarProductosAsync(CancellationToken ct = default)
    {
        using var request = CrearRequest(HttpMethod.Get, "api/productos/exportar", null);
        using var respuesta = await http.SendAsync(request, ct);
        if (!respuesta.IsSuccessStatusCode)
            await LeerAsync<object>(respuesta, ct); // lanza ApiException con el ProblemDetails
        return await respuesta.Content.ReadAsByteArrayAsync(ct);
    }

    /// <param name="simular">true = vista previa sin guardar.</param>
    public async Task<ResultadoImportacionDto> ImportarProductosAsync(byte[] contenido, string nombreArchivo, bool simular, CancellationToken ct = default)
    {
        using var request = CrearRequest(HttpMethod.Post, $"api/productos/importar?simular={(simular ? "true" : "false")}", null);
        var archivo = new ByteArrayContent(contenido);
        archivo.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        request.Content = new MultipartFormDataContent { { archivo, "archivo", nombreArchivo } };
        using var respuesta = await http.SendAsync(request, ct);
        return await LeerAsync<ResultadoImportacionDto>(respuesta, ct);
    }

    /// <summary>Cambio masivo de costo. Sin filtros = todos. <paramref name="simular"/> true = vista previa.</summary>
    public Task<ResultadoAumentoCostosDto> AumentarCostosAsync(decimal porcentaje, Guid? categoriaId, Guid? proveedorId,
        IReadOnlyList<Guid>? productoIds, bool incluirInactivos, bool simular, CancellationToken ct = default)
    {
        var todos = categoriaId is null && proveedorId is null && productoIds is not { Count: > 0 };
        return EnviarAsync<ResultadoAumentoCostosDto>(HttpMethod.Post, "api/productos/aumento-costos",
            new { porcentaje, todos, categoriaId, proveedorId, productoIds, incluirInactivos, simular }, ct);
    }

    public Task<List<ProductoDto>> ObtenerProductosStockBajoAsync(CancellationToken ct = default) =>
        EnviarAsync<List<ProductoDto>>(HttpMethod.Get, "api/productos/stock-bajo", null, ct);

    public Task<ProductoDto> ConfigurarStockMinimoAsync(Guid productoId, decimal stockMinimo, CancellationToken ct = default) =>
        EnviarAsync<ProductoDto>(HttpMethod.Put, $"api/productos/{productoId}/stock-minimo", new { stockMinimo }, ct);

    // ---------- Proveedores ----------

    public Task<List<ProveedorDto>> ObtenerProveedoresAsync(string? buscar = null, bool incluirInactivos = false, CancellationToken ct = default)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(buscar)) query.Add($"buscar={Uri.EscapeDataString(buscar)}");
        if (incluirInactivos) query.Add("incluirInactivos=true");
        var ruta = query.Count == 0 ? "api/proveedores" : $"api/proveedores?{string.Join('&', query)}";
        return EnviarAsync<List<ProveedorDto>>(HttpMethod.Get, ruta, null, ct);
    }

    public Task<ProveedorDto> CrearProveedorAsync(ProveedorFormulario f, CancellationToken ct = default) =>
        EnviarAsync<ProveedorDto>(HttpMethod.Post, "api/proveedores", f, ct);

    public Task<ProveedorDto> ActualizarProveedorAsync(Guid id, ProveedorFormulario f, CancellationToken ct = default) =>
        EnviarAsync<ProveedorDto>(HttpMethod.Put, $"api/proveedores/{id}", f, ct);

    public Task<ProveedorDto> CambiarEstadoProveedorAsync(Guid id, bool activo, CancellationToken ct = default) =>
        EnviarAsync<ProveedorDto>(HttpMethod.Patch, $"api/proveedores/{id}/estado", new { activo }, ct);

    // ---------- Compras ----------

    public Task<List<CompraResumenDto>> ObtenerComprasAsync(Guid? proveedorId = null, CancellationToken ct = default) =>
        EnviarAsync<List<CompraResumenDto>>(HttpMethod.Get,
            proveedorId is { } id ? $"api/compras?proveedorId={id}" : "api/compras", null, ct);

    public Task<CompraDto> RegistrarCompraAsync(RegistrarCompraRequest request, CancellationToken ct = default) =>
        EnviarAsync<CompraDto>(HttpMethod.Post, "api/compras", request, ct);

    // ---------- Caja ----------

    public Task<MiCajaDto> ObtenerMiCajaAsync(CancellationToken ct = default) =>
        EnviarAsync<MiCajaDto>(HttpMethod.Get, "api/cajas/mi-caja", null, ct);

    /// <summary>Mi caja abierta como lista (vacía o con un elemento), para las pantallas que operan con caja.</summary>
    public async Task<List<SesionCajaDto>> ObtenerMiCajaAbiertaAsync(CancellationToken ct = default) =>
        (await ObtenerMiCajaAsync(ct)).Sesion is { } s ? [s] : [];

    public Task<List<CajaAbiertaDto>> ObtenerCajasAbiertasAsync(CancellationToken ct = default) =>
        EnviarAsync<List<CajaAbiertaDto>>(HttpMethod.Get, "api/cajas/abiertas", null, ct);

    public Task<SesionCajaDto> AbrirCajaAsync(decimal montoApertura, CancellationToken ct = default) =>
        EnviarAsync<SesionCajaDto>(HttpMethod.Post, "api/cajas/apertura", new { montoApertura }, ct);

    public Task<ResumenSesionDto> ObtenerResumenAsync(Guid sesionId, CancellationToken ct = default) =>
        EnviarAsync<ResumenSesionDto>(HttpMethod.Get, $"api/cajas/sesiones/{sesionId}/resumen", null, ct);

    public Task<ResumenSesionDto> CerrarCajaAsync(Guid sesionId, decimal montoCierreReal, string? observaciones, CancellationToken ct = default) =>
        EnviarAsync<ResumenSesionDto>(HttpMethod.Post, $"api/cajas/sesiones/{sesionId}/cierre", new { montoCierreReal, observaciones }, ct);

    // ---------- Ventas ----------

    public Task<VentaDto> RegistrarVentaAsync(RegistrarVentaRequest request, CancellationToken ct = default) =>
        EnviarAsync<VentaDto>(HttpMethod.Post, "api/ventas", request, ct);

    // ---------- Pedidos ----------

    public Task<List<PedidoResumenDto>> ObtenerPedidosAsync(EstadoPedido? estado, string? buscar, CancellationToken ct = default)
    {
        var query = new List<string>();
        if (estado is { } e) query.Add($"estado={e}");
        if (!string.IsNullOrWhiteSpace(buscar)) query.Add($"buscar={Uri.EscapeDataString(buscar)}");
        return EnviarAsync<List<PedidoResumenDto>>(HttpMethod.Get, query.Count == 0 ? "api/pedidos" : $"api/pedidos?{string.Join('&', query)}", null, ct);
    }

    public Task<PedidoDto> ObtenerPedidoAsync(Guid id, CancellationToken ct = default) =>
        EnviarAsync<PedidoDto>(HttpMethod.Get, $"api/pedidos/{id}", null, ct);

    public Task<PedidoDto> CrearPedidoAsync(PedidoRequest request, CancellationToken ct = default) =>
        EnviarAsync<PedidoDto>(HttpMethod.Post, "api/pedidos", request, ct);

    public Task<PedidoDto> ActualizarPedidoAsync(Guid id, PedidoRequest request, CancellationToken ct = default) =>
        EnviarAsync<PedidoDto>(HttpMethod.Put, $"api/pedidos/{id}", request, ct);

    public Task<PedidoDto> CancelarPedidoAsync(Guid id, string? motivo, CancellationToken ct = default) =>
        EnviarAsync<PedidoDto>(HttpMethod.Post, $"api/pedidos/{id}/cancelar", new { motivo }, ct);

    public Task<NotaEntregaDto> ObtenerNotaEntregaAsync(Guid pedidoId, CancellationToken ct = default) =>
        EnviarAsync<NotaEntregaDto>(HttpMethod.Get, $"api/pedidos/{pedidoId}/nota-entrega", null, ct);

    // ---------- Listas de precios ----------

    public Task<List<ListaPreciosDto>> ObtenerListasPreciosAsync(bool incluirInactivas = false, CancellationToken ct = default) =>
        EnviarAsync<List<ListaPreciosDto>>(HttpMethod.Get, $"api/listas-precios{(incluirInactivas ? "?incluirInactivas=true" : "")}", null, ct);

    public Task<ListaPreciosDto> CrearListaPreciosAsync(string nombre, decimal porcentajeGanancia, AlcanceListaFormulario alcance, CancellationToken ct = default) =>
        EnviarAsync<ListaPreciosDto>(HttpMethod.Post, "api/listas-precios", new
        {
            nombre, porcentajeGanancia, alcance.AplicaATodos, alcance.CategoriaIds, alcance.ProveedorIds, alcance.ProductoIds
        }, ct);

    public Task<ListaPreciosDto> ActualizarListaPreciosAsync(Guid id, string nombre, decimal porcentajeGanancia, AlcanceListaFormulario alcance, CancellationToken ct = default) =>
        EnviarAsync<ListaPreciosDto>(HttpMethod.Put, $"api/listas-precios/{id}", new
        {
            nombre, porcentajeGanancia, alcance.AplicaATodos, alcance.CategoriaIds, alcance.ProveedorIds, alcance.ProductoIds
        }, ct);

    public Task<ListaPreciosDto> CambiarEstadoListaPreciosAsync(Guid id, bool activa, CancellationToken ct = default) =>
        EnviarAsync<ListaPreciosDto>(HttpMethod.Patch, $"api/listas-precios/{id}/estado", new { activa }, ct);

    public Task<VistaPreviaListaDto> VistaPreviaListaAsync(decimal porcentaje, AlcanceListaFormulario alcance, CancellationToken ct = default) =>
        EnviarAsync<VistaPreviaListaDto>(HttpMethod.Post, "api/listas-precios/vista-previa", new
        {
            porcentajeGanancia = porcentaje, alcance.AplicaATodos, alcance.CategoriaIds, alcance.ProveedorIds, alcance.ProductoIds
        }, ct);

    public Task<List<PrecioEnListaDto>> ObtenerPreciosEnListaAsync(Guid listaId, IReadOnlyList<Guid> productoIds, CancellationToken ct = default) =>
        EnviarAsync<List<PrecioEnListaDto>>(HttpMethod.Post, $"api/listas-precios/{listaId}/precios", new { productoIds }, ct);

    public Task<ClienteDto> AsignarListaPreciosClienteAsync(Guid clienteId, Guid? listaPreciosId, CancellationToken ct = default) =>
        EnviarAsync<ClienteDto>(HttpMethod.Put, $"api/clientes/{clienteId}/lista-precios", new { listaPreciosId }, ct);

    // ---------- Clientes y cuentas corrientes ----------

    public Task<List<ClienteDto>> ObtenerClientesAsync(string? buscar = null, bool soloCuentaCorriente = false, CancellationToken ct = default)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(buscar)) query.Add($"buscar={Uri.EscapeDataString(buscar)}");
        if (soloCuentaCorriente) query.Add("soloCuentaCorriente=true");
        var ruta = query.Count == 0 ? "api/clientes" : $"api/clientes?{string.Join('&', query)}";
        return EnviarAsync<List<ClienteDto>>(HttpMethod.Get, ruta, null, ct);
    }

    public Task<ClienteDto> CrearClienteAsync(NuevoClienteRequest request, CancellationToken ct = default) =>
        EnviarAsync<ClienteDto>(HttpMethod.Post, "api/clientes", request, ct);

    public Task<ClienteDto> ActualizarCreditoAsync(Guid clienteId, bool permiteCuentaCorriente, decimal limiteCredito, CancellationToken ct = default) =>
        EnviarAsync<ClienteDto>(HttpMethod.Put, $"api/clientes/{clienteId}/credito", new { permiteCuentaCorriente, limiteCredito }, ct);

    public Task<CuentaCorrienteDto> ObtenerCuentaCorrienteAsync(Guid clienteId, CancellationToken ct = default) =>
        EnviarAsync<CuentaCorrienteDto>(HttpMethod.Get, $"api/clientes/{clienteId}/cuenta-corriente", null, ct);

    public Task<ResumenCuentaDto> ObtenerResumenCuentaAsync(Guid clienteId, DateOnly? desde, DateOnly? hasta, CancellationToken ct = default)
    {
        var filtros = string.Join("&", new[] { desde is { } d ? $"desde={d:yyyy-MM-dd}" : null, hasta is { } h ? $"hasta={h:yyyy-MM-dd}" : null }
            .Where(f => f is not null));
        return EnviarAsync<ResumenCuentaDto>(HttpMethod.Get, $"api/clientes/{clienteId}/resumen{(filtros.Length > 0 ? "?" + filtros : null)}", null, ct);
    }

    public Task<ReciboImpresionDto> ObtenerReciboCobranzaAsync(Guid reciboId, CancellationToken ct = default) =>
        EnviarAsync<ReciboImpresionDto>(HttpMethod.Get, $"api/clientes/recibos/{reciboId}", null, ct);

    public Task<ReciboCobranzaDto> RegistrarCobranzaAsync(Guid clienteId, decimal monto, MedioPago medio, Guid cajaSesionId, string? observaciones, CancellationToken ct = default) =>
        EnviarAsync<ReciboCobranzaDto>(HttpMethod.Post, $"api/clientes/{clienteId}/cobranzas",
            new { monto, medio, cajaSesionId, observaciones }, ct);

    public Task<VentaDto> FacturarVentaAsync(Guid ventaId, string tipoComprobante, CancellationToken ct = default) =>
        EnviarAsync<VentaDto>(HttpMethod.Post, $"api/ventas/{ventaId}/facturar", new { tipoComprobante }, ct);

    public Task<ComprobanteImpresionDto> ObtenerComprobanteAsync(Guid ventaId, CancellationToken ct = default) =>
        EnviarAsync<ComprobanteImpresionDto>(HttpMethod.Get, $"api/ventas/{ventaId}/comprobante", null, ct);

    // ---------- Historial y anulaciones ----------

    public Task<List<VentaHistorialDto>> ObtenerHistorialVentasAsync(DateOnly desde, DateOnly hasta, EstadoVenta? estado, CancellationToken ct = default) =>
        EnviarAsync<List<VentaHistorialDto>>(HttpMethod.Get,
            $"api/ventas?desde={desde:yyyy-MM-dd}&hasta={hasta:yyyy-MM-dd}{(estado is { } e ? $"&estado={e}" : null)}", null, ct);

    public Task<AnulacionDto> AnularVentaAsync(Guid ventaId, string motivoAnulacion, CancellationToken ct = default) =>
        EnviarAsync<AnulacionDto>(HttpMethod.Post, $"api/ventas/{ventaId}/anular", new { motivoAnulacion }, ct);

    public Task<AnulacionDto> ObtenerAnulacionAsync(Guid ventaId, CancellationToken ct = default) =>
        EnviarAsync<AnulacionDto>(HttpMethod.Get, $"api/ventas/{ventaId}/anulacion", null, ct);

    public Task<AnulacionDto> EmitirNotaCreditoAsync(Guid ventaId, CancellationToken ct = default) =>
        EnviarAsync<AnulacionDto>(HttpMethod.Post, $"api/ventas/{ventaId}/nota-credito", new { }, ct);

    public Task<ComprobanteImpresionDto> ObtenerNotaCreditoAsync(Guid ventaId, CancellationToken ct = default) =>
        EnviarAsync<ComprobanteImpresionDto>(HttpMethod.Get, $"api/ventas/{ventaId}/nota-credito", null, ct);

    // ---------- Reportes (administradores y supervisores) ----------

    private static string Periodo(DateOnly desde, DateOnly hasta) => $"desde={desde:yyyy-MM-dd}&hasta={hasta:yyyy-MM-dd}";

    public Task<DashboardResumenDto> ObtenerDashboardAsync(DateOnly desde, DateOnly hasta, CancellationToken ct = default) =>
        EnviarAsync<DashboardResumenDto>(HttpMethod.Get, $"api/reportes/dashboard?{Periodo(desde, hasta)}", null, ct);

    public Task<TopProductosDto> ObtenerTopProductosAsync(DateOnly desde, DateOnly hasta, int top, string ordenarPor, CancellationToken ct = default) =>
        EnviarAsync<TopProductosDto>(HttpMethod.Get, $"api/reportes/top-productos?{Periodo(desde, hasta)}&top={top}&ordenarPor={ordenarPor}", null, ct);

    public Task<RentabilidadPorCategoriaDto> ObtenerRentabilidadPorCategoriaAsync(DateOnly desde, DateOnly hasta, CancellationToken ct = default) =>
        EnviarAsync<RentabilidadPorCategoriaDto>(HttpMethod.Get, $"api/reportes/categorias?{Periodo(desde, hasta)}", null, ct);

    public Task<ReporteCierresCajaDto> ObtenerReporteCajasAsync(DateOnly desde, DateOnly hasta, CancellationToken ct = default) =>
        EnviarAsync<ReporteCierresCajaDto>(HttpMethod.Get, $"api/reportes/cajas?{Periodo(desde, hasta)}", null, ct);

    public Task<RankingClientesDto> ObtenerRankingClientesAsync(DateOnly desde, DateOnly hasta, int top, CancellationToken ct = default) =>
        EnviarAsync<RankingClientesDto>(HttpMethod.Get, $"api/reportes/clientes?{Periodo(desde, hasta)}&top={top}", null, ct);

    public Task<CompradoresProductoDto> ObtenerCompradoresProductoAsync(Guid productoId, DateOnly desde, DateOnly hasta, CancellationToken ct = default) =>
        EnviarAsync<CompradoresProductoDto>(HttpMethod.Get, $"api/reportes/productos/{productoId}/compradores?{Periodo(desde, hasta)}", null, ct);

    public Task<ReporteVentasPorUsuarioDto> ObtenerReporteUsuariosAsync(DateOnly desde, DateOnly hasta, CancellationToken ct = default) =>
        EnviarAsync<ReporteVentasPorUsuarioDto>(HttpMethod.Get, $"api/reportes/usuarios?{Periodo(desde, hasta)}", null, ct);

    // ---------- Configuración fiscal (solo administradores) ----------

    public Task<ConfiguracionFiscalDto> ObtenerConfiguracionFiscalAsync(CancellationToken ct = default) =>
        EnviarAsync<ConfiguracionFiscalDto>(HttpMethod.Get, "api/comercio/configuracion-fiscal", null, ct);

    public Task<ConfiguracionFiscalDto> ActualizarDatosFiscalesAsync(DatosFiscalesFormulario f, CancellationToken ct = default) =>
        EnviarAsync<ConfiguracionFiscalDto>(HttpMethod.Put, "api/comercio/configuracion-fiscal", f, ct);

    public Task<ConfiguracionFiscalDto> CargarCertificadoPkcs12Async(byte[] contenido, string? password, CancellationToken ct = default) =>
        EnviarAsync<ConfiguracionFiscalDto>(HttpMethod.Put, "api/comercio/certificado-afip",
            new { formato = "Pkcs12", pkcs12Base64 = Convert.ToBase64String(contenido), password }, ct);

    public Task<ConfiguracionFiscalDto> CargarCertificadoPemAsync(string certificadoPem, string clavePrivadaPem, string? password, CancellationToken ct = default) =>
        EnviarAsync<ConfiguracionFiscalDto>(HttpMethod.Put, "api/comercio/certificado-afip",
            new { formato = "Pem", certificadoPem, clavePrivadaPem, password }, ct);

    public Task<EstadoServicioAfipDto> VerificarConexionAfipAsync(CancellationToken ct = default) =>
        EnviarAsync<EstadoServicioAfipDto>(HttpMethod.Post, "api/comercio/afip/verificacion", new { }, ct);

    // ---------- Usuarios (solo administradores) ----------

    public Task<List<UsuarioDto>> ObtenerUsuariosAsync(CancellationToken ct = default) =>
        EnviarAsync<List<UsuarioDto>>(HttpMethod.Get, "api/usuarios", null, ct);

    public Task<UsuarioDto> CrearUsuarioAsync(UsuarioFormulario f, CancellationToken ct = default) =>
        EnviarAsync<UsuarioDto>(HttpMethod.Post, "api/usuarios",
            new { f.NombreCompleto, f.NombreUsuario, f.Email, f.Password, f.RolId }, ct);

    public Task<UsuarioDto> ActualizarUsuarioAsync(Guid id, UsuarioFormulario f, CancellationToken ct = default) =>
        EnviarAsync<UsuarioDto>(HttpMethod.Put, $"api/usuarios/{id}", new { f.NombreCompleto, f.Email, f.RolId }, ct);

    public Task CambiarPasswordAsync(Guid id, string nuevaPassword, CancellationToken ct = default) =>
        EnviarSinRespuestaAsync(HttpMethod.Put, $"api/usuarios/{id}/password", new { nuevaPassword }, ct);

    public Task<UsuarioDto> CambiarEstadoUsuarioAsync(Guid id, bool activo, CancellationToken ct = default) =>
        EnviarAsync<UsuarioDto>(HttpMethod.Patch, $"api/usuarios/{id}/estado", new { activo }, ct);

    // ---------- Roles, sesión y auditoría ----------

    public Task<SesionDto> ObtenerSesionAsync(CancellationToken ct = default) =>
        EnviarAsync<SesionDto>(HttpMethod.Get, "api/auth/sesion", null, ct);

    public Task<List<RolDto>> ObtenerRolesAsync(bool incluirEliminados = false, CancellationToken ct = default) =>
        EnviarAsync<List<RolDto>>(HttpMethod.Get, $"api/roles{(incluirEliminados ? "?incluirEliminados=true" : null)}", null, ct);

    public Task<List<GrupoPermisosDto>> ObtenerCatalogoPermisosAsync(CancellationToken ct = default) =>
        EnviarAsync<List<GrupoPermisosDto>>(HttpMethod.Get, "api/roles/permisos", null, ct);

    public Task<RolDto> CrearRolAsync(RolFormulario f, CancellationToken ct = default) =>
        EnviarAsync<RolDto>(HttpMethod.Post, "api/roles", new { f.Nombre, f.Descripcion, permisos = f.Permisos.ToList() }, ct);

    public Task<RolDto> ActualizarRolAsync(Guid id, RolFormulario f, CancellationToken ct = default) =>
        EnviarAsync<RolDto>(HttpMethod.Put, $"api/roles/{id}", new { f.Nombre, f.Descripcion, permisos = f.Permisos.ToList() }, ct);

    public async Task EliminarRolAsync(Guid id, CancellationToken ct = default)
    {
        using var request = CrearRequest(HttpMethod.Delete, $"api/roles/{id}", null);
        using var respuesta = await http.SendAsync(request, ct);
        if (!respuesta.IsSuccessStatusCode)
            await LeerAsync<object>(respuesta, ct);
    }

    public Task<PaginaAuditoriaDto> ObtenerAuditoriaAsync(DateOnly? desde, DateOnly? hasta, string? entidad, int pagina, CancellationToken ct = default)
    {
        var query = new List<string> { $"pagina={pagina}", "tamanioPagina=50" };
        if (desde is { } d) query.Add($"desde={d:yyyy-MM-dd}");
        if (hasta is { } h) query.Add($"hasta={h:yyyy-MM-dd}");
        if (!string.IsNullOrWhiteSpace(entidad)) query.Add($"entidad={Uri.EscapeDataString(entidad)}");
        return EnviarAsync<PaginaAuditoriaDto>(HttpMethod.Get, $"api/auditoria?{string.Join('&', query)}", null, ct);
    }

    // ---------- Infraestructura ----------

    private async Task EnviarSinRespuestaAsync(HttpMethod metodo, string ruta, object cuerpo, CancellationToken ct)
    {
        using var request = CrearRequest(metodo, ruta, cuerpo);
        using var respuesta = await http.SendAsync(request, ct);
        if (!respuesta.IsSuccessStatusCode)
            await LeerAsync<object>(respuesta, ct); // lanza ApiException con el ProblemDetails
    }

    private HttpRequestMessage CrearRequest(HttpMethod metodo, string ruta, object? cuerpo)
    {
        var request = new HttpRequestMessage(metodo, ruta);
        if (sesion.Actual is { } actual)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", actual.AccessToken);
        if (cuerpo is not null)
            request.Content = JsonContent.Create(cuerpo, cuerpo.GetType(), options: Json);
        return request;
    }

    private async Task<T> EnviarAsync<T>(HttpMethod metodo, string ruta, object? cuerpo, CancellationToken ct)
    {
        using var request = CrearRequest(metodo, ruta, cuerpo);
        using var respuesta = await http.SendAsync(request, ct);
        return await LeerAsync<T>(respuesta, ct);
    }

    private async Task<T> LeerAsync<T>(HttpResponseMessage respuesta, CancellationToken ct)
    {
        if (respuesta.IsSuccessStatusCode)
            return (await respuesta.Content.ReadFromJsonAsync<T>(Json, ct))!;

        if (respuesta.StatusCode == HttpStatusCode.Unauthorized && sesion.EstaAutenticado)
            sesion.Cerrar();

        ProblemaApi? problema = null;
        try
        {
            problema = await respuesta.Content.ReadFromJsonAsync<ProblemaApi>(Json, ct);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // La respuesta no era ProblemDetails
        }

        var mensaje = respuesta.StatusCode switch
        {
            // 403 con explicación de la API (límite del plan, módulo no incluido, permiso faltante): se muestra tal cual.
            // Sin cuerpo (lo rechazó la política de autorización del endpoint): mensaje genérico.
            HttpStatusCode.Forbidden => problema?.Detail ?? "No tenés permisos para esta operación.",
            HttpStatusCode.TooManyRequests => "Demasiados intentos. Esperá un minuto y volvé a probar.",
            _ when problema?.ErroresAfip is { Count: > 0 } afip =>
                $"{problema.Title} " + string.Join(" · ", afip.Select(e => $"[{e.Codigo}] {e.Mensaje}")),
            _ when problema?.Errors is { Count: > 0 } errores => string.Join(" ", errores.Values.SelectMany(e => e).Distinct()),
            _ => problema?.Detail ?? problema?.Title ?? $"Error {(int)respuesta.StatusCode} al comunicarse con el servidor."
        };
        throw new ApiException(mensaje, respuesta.StatusCode)
        {
            VentaPendienteId = problema?.VentaId,
            ErroresAfip = problema?.ErroresAfip ?? []
        };
    }
}
