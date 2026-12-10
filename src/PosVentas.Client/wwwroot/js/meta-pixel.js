// Píxel de Meta: solo marca el registro completo (CompleteRegistration) para medir la campaña de HS Tech.
// Se carga recién en el momento del alta exitosa y SOLO si el visitante aceptó las cookies en hstech.com.ar
// (cookie hs_consent=si, dominio .hstech.com.ar). Sin consentimiento no se carga nada de Meta.
// No se manda ningún dato personal (ni email, ni nombre, ni CUIT, ni con hash) y no queda midiendo después:
// sin vistas de página automáticas al navegar dentro de la app ni configuración automática (clics, formularios).

const ID_PIXEL = "1669070148050200";

function consintio() {
    return document.cookie.split(";").some(function (c) { return c.trim() === "hs_consent=si"; });
}

/** Carga el código base; la promesa se cumple cuando fbevents.js terminó de cargar (o falló). */
function cargarBase() {
    if (window.fbq) return Promise.resolve();
    // Código base de Meta (equivalente al snippet oficial, sin script en línea para respetar la CSP)
    const fbq = window.fbq = function () {
        fbq.callMethod ? fbq.callMethod.apply(fbq, arguments) : fbq.queue.push(arguments);
    };
    if (!window._fbq) window._fbq = fbq;
    fbq.push = fbq;
    fbq.loaded = true;
    fbq.version = "2.0";
    fbq.queue = [];
    fbq.disablePushState = true; // la app es de una sola página: no reportar las pantallas internas
    fbq("set", "autoConfig", false, ID_PIXEL);
    fbq("init", ID_PIXEL);
    return new Promise(function (listo) {
        const script = document.createElement("script");
        script.async = true;
        script.src = "https://connect.facebook.net/en_US/fbevents.js";
        script.onload = script.onerror = function () { listo(); };
        document.head.appendChild(script);
    });
}

/**
 * Marca el registro completo. La app lo espera antes de pasar a las pantallas internas, así Meta ve la dirección
 * del registro y no la de la app (como mucho 2,5 segundos). Devuelve true si se envió.
 */
export async function registroCompleto() {
    try {
        if (!consintio()) return false;
        // La dirección que ve Meta no lleva el código del enlace de confirmación
        if (location.search) history.replaceState(history.state, "", location.pathname);
        const carga = cargarBase();
        window.fbq("track", "CompleteRegistration", { content_name: "PosVentas" });
        const espera = function (ms) { return new Promise(function (r) { setTimeout(r, ms); }); };
        await Promise.race([carga.then(function () { return espera(300); }), espera(2500)]);
        return true;
    } catch {
        return false; // la medición nunca interrumpe el alta
    }
}
