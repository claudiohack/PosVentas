using Microsoft.JSInterop;

namespace PosVentas.Client.Services;

/// <summary>
/// Marca en el Píxel de Meta que se completó un registro (campañas de HS Tech), solo con el consentimiento de
/// cookies de hstech.com.ar. Se usa únicamente en las pantallas públicas de alta; ver wwwroot/js/meta-pixel.js.
/// Nunca interrumpe el alta: cualquier falla se ignora.
/// </summary>
public sealed class MedicionRegistro(IJSRuntime js)
{
    public async Task RegistroCompletoAsync()
    {
        try
        {
            await using var modulo = await js.InvokeAsync<IJSObjectReference>("import", "./js/meta-pixel.js");
            await modulo.InvokeAsync<bool>("registroCompleto");
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or TaskCanceledException or InvalidOperationException)
        {
            // Sin medición: el comercio ya está creado y entra igual
        }
    }
}
