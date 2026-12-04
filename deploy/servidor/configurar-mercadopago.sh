#!/usr/bin/env bash
# Se ejecuta EN EL SERVIDOR (lo sube y lo invoca deploy/mercadopago.ps1). Maneja las credenciales de Mercado Pago
# en /etc/posventas/posventas.env SIN mostrarlas nunca (ni en pantalla, ni en el log, ni en la línea de comandos).
#
#   configurar-mercadopago.sh estado     -> qué hay cargado (solo prefijo y largo) y si el cobro está encendido
#   configurar-mercadopago.sh cargar     -> lee de stdin 2 líneas: access token y clave secreta del webhook.
#                                           Las guarda con el token COMENTADO: el cobro sigue apagado. Verifica el
#                                           token contra la API de Mercado Pago (cuenta, país, si es de prueba).
#   configurar-mercadopago.sh encender   -> activa el token cargado, oculta el aviso "disponible desde…",
#                                           reinicia la API y verifica.
#   configurar-mercadopago.sh apagar     -> comenta el token, vuelve a mostrar el aviso, reinicia y verifica.
#
# Antes de cada cambio deja una copia posventas.env.bak-<fecha> (root 600).
# Para probarlo fuera del servidor: ARCHIVO_ENTORNO=<archivo> SERVICIO=ninguno.
set -euo pipefail

ARCHIVO_ENTORNO="${ARCHIVO_ENTORNO:-/etc/posventas/posventas.env}"
SERVICIO="${SERVICIO:-posventas-api}"
HOST_PUBLICO="${HOST_PUBLICO:-pos.hstech.com.ar}"
TOKEN=MercadoPago__AccessToken
SECRETO=MercadoPago__WebhookSecret
AVISO=MercadoPago__AvisoNoDisponible

fallar() { echo "ERROR: $*" >&2; exit 1; }
[ -f "$ARCHIVO_ENTORNO" ] || fallar "No existe $ARCHIVO_ENTORNO."

# Valor de una clave: "activa" (línea KEY=...) o "comentada" (#KEY=...). Nunca se imprime.
valor() {   # $1 clave, $2 activa|comentada
    local prefijo=""; [ "$2" = comentada ] && prefijo="#"
    grep -m1 "^${prefijo}$1=" "$ARCHIVO_ENTORNO" | cut -d= -f2- || true
}
describir() {   # resumen sin el valor: solo el largo (del token, además, el prefijo fijo "APP_USR-")
    if [ -z "$1" ]; then echo "no está"
    elif [[ "$1" == APP_USR-* ]]; then echo "APP_USR-… (${#1} caracteres)"
    else echo "cargada (${#1} caracteres)"; fi
}
# Reemplaza (o agrega) la línea de una clave, activa o comentada, sin pasar el valor por la línea de comandos
escribir() {   # $1 clave, $2 activa|comentada; el valor llega por stdin
    local prefijo=""; [ "$2" = comentada ] && prefijo="#"
    local nuevo; nuevo="$(mktemp "$ARCHIVO_ENTORNO.XXXXXX")"
    CLAVE="$1" PREFIJO="$prefijo" python3 -c '
import os, sys
clave, prefijo, valor = os.environ["CLAVE"], os.environ["PREFIJO"], sys.stdin.read()
ruta = sys.argv[1]
lineas = open(ruta, encoding="utf-8").read().splitlines()
lineas = [l for l in lineas if not (l.startswith(clave + "=") or l.startswith("#" + clave + "="))]
lineas.append(f"{prefijo}{clave}={valor}")
open(sys.argv[2], "w", encoding="utf-8").write("\n".join(lineas) + "\n")
' "$ARCHIVO_ENTORNO" "$nuevo"
    chmod 600 "$nuevo"; chown root:root "$nuevo" 2>/dev/null || true
    mv -f "$nuevo" "$ARCHIVO_ENTORNO"
}
copia() {
    local c; c="$ARCHIVO_ENTORNO.bak-$(date -u +%Y%m%d-%H%M%S)"
    cp -p "$ARCHIVO_ENTORNO" "$c"; chmod 600 "$c"
    echo "Copia del archivo anterior: $c"
}

# Consulta /users/me con el token (por stdin a curl, no en la línea de comandos). Muestra la cuenta sin secretos.
verificar_token() {   # $1 token
    local respuesta
    respuesta="$(printf 'header = "Authorization: Bearer %s"\n' "$1" | curl -s -m 20 -K - -w '\n%{http_code}' https://api.mercadopago.com/users/me)"
    local http="${respuesta##*$'\n'}"
    [ "$http" = "200" ] || fallar "Mercado Pago rechazó el token (HTTP $http). Revisá que sea el Access Token de producción, completo."
    printf '%s' "${respuesta%$'\n'*}" | python3 -c '
import json, sys
u = json.load(sys.stdin)
prueba = "test_user" in (u.get("tags") or [])
tipo = "USUARIO DE PRUEBA (sandbox)" if prueba else "cuenta real"
print("Token válido. Cuenta: %s (id %s), país %s, %s" % (u.get("nickname"), u.get("id"), u.get("site_id"), tipo))
if u.get("site_id") != "MLA":
    print("ATENCIÓN: la cuenta no es de Argentina (MLA).")
'
}

reiniciar_y_verificar() {
    if [ "$SERVICIO" = ninguno ]; then echo "(prueba: sin reiniciar)"; return 0; fi
    systemctl restart "$SERVICIO"
    local limite=$((SECONDS + 120))
    until [ "$(curl -s -o /dev/null -w '%{http_code}' -H "Host: $HOST_PUBLICO" -H 'X-Forwarded-Proto: https' http://127.0.0.1:5100/health)" = "200" ]; do
        [ $SECONDS -lt $limite ] || { journalctl -u "$SERVICIO" --no-pager -n 30 -o cat >&2; fallar "La API no respondió después de reiniciar."; }
        sleep 3
    done
    echo "API reiniciada y respondiendo (/health 200)."
}

estado() {
    local activo comentado secreto aviso aviso_oculto
    activo="$(valor $TOKEN activa)"; comentado="$(valor $TOKEN comentada)"
    secreto="$(valor $SECRETO activa)"; aviso="$(valor $AVISO activa)"; aviso_oculto="$(valor $AVISO comentada)"
    echo "Access token activo:     $(describir "$activo")"
    echo "Access token comentado:  $(describir "$comentado")"
    echo "Clave secreta webhook:   $(describir "$secreto")"
    echo "Aviso a los comercios:   $([ -n "$aviso" ] && echo "visible: \"$aviso\"" || { [ -n "$aviso_oculto" ] && echo "oculto" || echo "no está"; })"
    echo "COBRO CON MERCADO PAGO:  $([ -n "$activo" ] && echo ENCENDIDO || echo APAGADO)"
}

case "${1:-}" in
    estado)
        estado ;;
    cargar)
        IFS= read -r token || true; IFS= read -r secreto || true
        token="$(printf '%s' "$token" | tr -d '\r[:space:]')"; secreto="$(printf '%s' "$secreto" | tr -d '\r[:space:]')"
        [[ "$token" == APP_USR-* ]] || fallar "El access token tiene que empezar con APP_USR- (el de producción de la aplicación)."
        [ ${#secreto} -ge 16 ] || fallar "La clave secreta del webhook está vacía o es demasiado corta."
        verificar_token "$token"
        copia
        # Si el cobro ya estaba encendido, el token nuevo queda activo; si no, queda comentado (apagado)
        if [ -n "$(valor $TOKEN activa)" ]; then modo=activa; else modo=comentada; fi
        printf '%s' "$token" | escribir $TOKEN $modo
        printf '%s' "$secreto" | escribir $SECRETO activa
        echo "Credenciales guardadas (token $modo)."
        if [ "$modo" = activa ]; then reiniciar_y_verificar; fi
        estado ;;
    encender)
        token="$(valor $TOKEN activa)"; [ -n "$token" ] || token="$(valor $TOKEN comentada)"
        [ -n "$token" ] || fallar "No hay access token cargado. Primero: cargar."
        [ -n "$(valor $SECRETO activa)" ] || fallar "No hay clave secreta del webhook cargada. Primero: cargar."
        verificar_token "$token"
        copia
        printf '%s' "$token" | escribir $TOKEN activa
        aviso="$(valor $AVISO activa)"
        if [ -n "$aviso" ]; then printf '%s' "$aviso" | escribir $AVISO comentada; fi
        reiniciar_y_verificar
        estado ;;
    apagar)
        token="$(valor $TOKEN activa)"
        [ -n "$token" ] || { echo "El cobro ya estaba apagado."; estado; exit 0; }
        copia
        printf '%s' "$token" | escribir $TOKEN comentada
        aviso="$(valor $AVISO comentada)"
        if [ -n "$aviso" ]; then printf '%s' "$aviso" | escribir $AVISO activa; fi
        reiniciar_y_verificar
        estado ;;
    *)
        fallar "Uso: $0 estado|cargar|encender|apagar" ;;
esac
