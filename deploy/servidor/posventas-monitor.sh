#!/usr/bin/env bash
# Monitoreo de PosVentas (lo ejecuta posventas-monitor.timer cada 5 minutos). Basado en el de ContratistaSaaS.
# Revisa: servicios, la app en el servidor y desde internet, disco, memoria, antigüedad del backup (base y
# claves) y vencimiento del certificado https. Avisa por correo (API de Brevo) cuando algo falla DOS chequeos
# seguidos y cuando se recupera; sin avisos repetidos mientras dura el problema.
# Uso manual: posventas-monitor            -> un chequeo
#             posventas-monitor --prueba   -> envía un correo de prueba
#             posventas-monitor --registros -> parte de registros de las últimas 24 h (correo solo si hay novedades)
# Configuración (sin secretos): /etc/posventas/monitor.conf. La API key de Brevo del monitoreo
# (Monitor__BrevoApiKey, distinta de la de la app) se lee de /etc/posventas/posventas.env (root 600).
# Sin API key, chequea igual pero no manda correos.
set -u

source /etc/posventas/monitor.conf   # DESTINO, REMITENTE, RESPONDER_A, HOST_PUBLICO, DISCO_MAX_PCT, MEMORIA_MIN_MB, BACKUP_MAX_HORAS, CERT_MIN_DIAS
API_KEY="$(grep '^Monitor__BrevoApiKey=' /etc/posventas/posventas.env 2>/dev/null | cut -d= -f2-)"
# Compatibilidad: instalaciones anteriores tenían una sola clave, con el nombre de la app
[ -n "$API_KEY" ] || API_KEY="$(grep '^Email__BrevoApiKey=' /etc/posventas/posventas.env 2>/dev/null | cut -d= -f2-)"
ESTADO_DIR=/var/lib/posventas-monitor
install -d -m 700 "$ESTADO_DIR"
export DESTINO REMITENTE RESPONDER_A
RESPALDO_DIR=/var/backups/hstech/posventas
RECIBOS_DIR=/var/backups/hstech/recibos

# Horas desde la última copia verificada por HS Tech Respaldo, según el recibo más reciente
# (recibos/posventas-<equipo>.json). Vacío si no hay ningún recibo válido. El recibo lo escribe el usuario
# respaldo: solo se lee la fecha, como dato.
horas_recibo() {
    python3 - "$RECIBOS_DIR" <<'PY'
import datetime, glob, json, os, sys
fechas = []
for ruta in glob.glob(os.path.join(sys.argv[1], "posventas-*.json")):
    try:
        with open(ruta, encoding="utf-8") as f:
            r = json.load(f)
        if r.get("contrato") == 1 and r.get("producto") == "posventas":
            fecha = datetime.datetime.fromisoformat(r["ultimaCopiaVerificadaUtc"].replace("Z", "+00:00"))
            if fecha.tzinfo is not None:   # el contrato exige UTC con "Z"
                fechas.append(fecha)
    except (OSError, ValueError, KeyError, TypeError, AttributeError):
        pass
if fechas:
    print(int((datetime.datetime.now(datetime.timezone.utc) - max(fechas)).total_seconds() // 3600))
PY
}

enviar() {   # $1 asunto, $2 cuerpo (texto plano). Devuelve el código HTTP de Brevo (201 = enviado).
    if [ -z "$API_KEY" ]; then echo "sin-api-key"; return 0; fi
    local html
    html="$(printf '%s' "$2" | python3 -c 'import sys,html; print("<br>".join(html.escape(l) for l in sys.stdin.read().splitlines()))')"
    python3 - "$1" "$html" <<'PY' | curl -s -o /dev/null -w '%{http_code}' -X POST https://api.brevo.com/v3/smtp/email \
        -H "api-key: $API_KEY" -H 'Content-Type: application/json' --data-binary @- ; echo
import json, os, sys
print(json.dumps({"sender": {"name": "PosVentas", "email": os.environ["REMITENTE"]},
                  "replyTo": {"email": os.environ["RESPONDER_A"]},
                  "to": [{"email": os.environ["DESTINO"]}], "subject": sys.argv[1],
                  "htmlContent": f"<p style='font-family:Arial'>{sys.argv[2]}</p>"}))
PY
}

# Resumen semanal (posventas-resumen.timer): confirma que el monitoreo sigue vivo y mantiene activa la API key de
# Brevo (caduca tras 90 días sin uso; los avisos solo salen cuando algo falla).
if [ "${1:-}" = "--resumen" ]; then
    chequeo=$("$0" --solo-chequeo 2>&1); estado=$([ "$chequeo" = "OK" ] && echo "Todo funciona" || echo "HAY PROBLEMAS")
    ultimo=$(ls -1t /var/opt/mssql/backup/PosVentasSaaS_*.bak.gz 2>/dev/null | head -1)
    vence=$(openssl x509 -enddate -noout -in "/etc/letsencrypt/live/$HOST_PUBLICO/fullchain.pem" 2>/dev/null | cut -d= -f2)
    datos=$(SQLCMDPASSWORD="$(cat /root/.posventas-db)" /opt/mssql-tools18/bin/sqlcmd -S localhost -U posventas_app -d PosVentasSaaS -C -h -1 -W -Q "SET NOCOUNT ON; SELECT CAST((SELECT COUNT(*) FROM Comercios WHERE EsPlataforma = 0) AS varchar) + ' comercios, ' + CAST((SELECT COUNT(*) FROM Ventas WHERE FechaUtc >= DATEADD(day, -7, SYSUTCDATETIME())) AS varchar) + ' ventas en los últimos 7 días'" 2>/dev/null | tr -d '\r')
    echo "Resumen: HTTP $(enviar "[PosVentas] $estado - resumen semanal" "Estado: $chequeo

Último backup: $(basename "${ultimo:-ninguno}") ($(du -h "$ultimo" 2>/dev/null | cut -f1)). Backups guardados: $(ls /var/opt/mssql/backup/PosVentasSaaS_*.bak.gz 2>/dev/null | wc -l)
Copia fuera del servidor (HS Tech Respaldo): $(h=$(horas_recibo); [ -n "$h" ] && echo "última verificada hace $h horas" || echo "sin recibo todavía")
Disco: $(df --output=pcent / | tail -1 | tr -d ' ') usado. Memoria disponible: $(awk '/MemAvailable/ {print int($2/1024)}' /proc/meminfo) MB. Swap usada: $(free -m | awk '/Swap/ {print $3}') MB.
Certificado https vence: $vence
Servidor encendido desde: $(uptime -s) UTC
Uso: ${datos:-sin datos}

$(hostname) - $(date -u '+%d/%m/%Y %H:%M') UTC")"
    exit 0
fi

# Parte diario del registro abierto (posventas-registros.timer): comercios nuevos, solicitudes sin confirmar y
# correos de PosVentas que rebotaron, de las últimas 24 horas. Solo manda correo si hubo alguna novedad.
if [ "${1:-}" = "--registros" ]; then
    consulta() {   # $1 SQL; una fila por línea, columnas separadas por " · "
        SQLCMDPASSWORD="$(cat /root/.posventas-db)" /opt/mssql-tools18/bin/sqlcmd -S localhost -U posventas_app \
            -d PosVentasSaaS -C -I -b -h -1 -W -s ' · ' -Q "SET NOCOUNT ON; $1" 2>&1 | tr -d '\r' | sed '/^$/d'
    }
    desde="DATEADD(hour, -24, SYSUTCDATETIME())"
    hora_ar="CONVERT(varchar(16), DATEADD(hour, -3, %s), 120)"
    nuevos=$(consulta "SELECT $(printf "$hora_ar" ConfirmadoUtc), NombreComercio, Slug, Email FROM RegistrosPendientes
        WHERE ConfirmadoUtc >= $desde ORDER BY ConfirmadoUtc")
    esperando=$(consulta "SELECT $(printf "$hora_ar" FechaCreacionUtc), NombreComercio, Slug, Email FROM RegistrosPendientes
        WHERE ConfirmadoUtc IS NULL AND FechaCreacionUtc >= $desde AND VenceUtc > SYSUTCDATETIME() ORDER BY FechaCreacionUtc")
    # Vencidas sin confirmar (no cuenta las anuladas por una solicitud nueva del mismo email: esas vencen antes de 48 h)
    vencidas=$(consulta "SELECT $(printf "$hora_ar" FechaCreacionUtc), NombreComercio, Slug, Email FROM RegistrosPendientes
        WHERE ConfirmadoUtc IS NULL AND VenceUtc >= $desde AND VenceUtc <= SYSUTCDATETIME()
          AND DATEDIFF(hour, FechaCreacionUtc, VenceUtc) >= 47 ORDER BY FechaCreacionUtc")
    # Rebotes en Brevo (la cuenta es compartida con otros productos: solo los asuntos "[PosVentas] ...")
    rebotes=""
    if [ -n "$API_KEY" ]; then
        rebotes=$(for evento in hardBounces softBounces blocked invalid spam error; do
            curl -s -m 20 -H "api-key: $API_KEY" -H 'accept: application/json' \
                "https://api.brevo.com/v3/smtp/statistics/events?days=1&limit=100&event=$evento"; echo
        done | python3 -c '
import sys, json
for linea in sys.stdin:
    if not linea.strip(): continue
    try: eventos = json.loads(linea).get("events", [])
    except ValueError: print("No se pudo consultar Brevo"); continue
    for e in eventos:
        if (e.get("subject") or "").startswith("[PosVentas]"):
            fecha = (e.get("date") or "")[:16].replace("T", " ")
            print(" · ".join([fecha, e.get("event") or "", e.get("email") or "", e["subject"], e.get("reason") or ""]))
' | sort -u)
    fi
    seccion() { [ -n "$2" ] && printf '%s:\n%s' "$1" "$2" || printf '%s: ninguno' "$1"; }
    cuerpo="$(seccion "Comercios nuevos (confirmaron el registro)" "$nuevos")

$(seccion "Esperando confirmación (el enlace sigue vigente)" "$esperando")

$(seccion "Vencieron sin confirmar" "$vencidas")

$(seccion "Correos de PosVentas rebotados o bloqueados" "$rebotes")
"
    echo "$cuerpo"
    if [ -z "$nuevos$esperando$vencidas$rebotes" ]; then echo "Sin novedades: no se manda correo."; exit 0; fi
    echo "Parte: HTTP $(enviar "[PosVentas] Registros de las últimas 24 horas" "$cuerpo
Horas de Argentina. $(hostname) - $(date -u '+%d/%m/%Y %H:%M') UTC")"
    exit 0
fi

if [ "${1:-}" = "--prueba" ]; then
    echo "Correo de prueba: HTTP $(enviar "[PosVentas] Prueba del monitoreo" "El monitoreo de $HOST_PUBLICO funciona y te va a avisar a esta casilla si algo falla.
Servidor: $(hostname) - $(date -u '+%d/%m/%Y %H:%M') UTC")"
    exit 0
fi

problemas=()

for servicio in posventas-api mssql-server nginx; do
    systemctl is-active --quiet "$servicio" || problemas+=("El servicio $servicio no está activo")
done

codigo_local=$(curl -s -o /dev/null -m 15 -w '%{http_code}' -H "Host: $HOST_PUBLICO" -H 'X-Forwarded-Proto: https' http://127.0.0.1:5100/health)
[ "$codigo_local" = "200" ] || problemas+=("La API no responde en el servidor (/health HTTP $codigo_local)")

codigo_publico=$(curl -s -o /dev/null -m 20 -w '%{http_code}' "https://$HOST_PUBLICO/health")
[ "$codigo_publico" = "200" ] || problemas+=("https://$HOST_PUBLICO no responde desde internet (HTTP $codigo_publico)")

disco=$(df --output=pcent / | tail -1 | tr -dc '0-9')
[ "$disco" -lt "$DISCO_MAX_PCT" ] || problemas+=("Disco al $disco% (límite $DISCO_MAX_PCT%)")

memoria=$(awk '/MemAvailable/ {print int($2/1024)}' /proc/meminfo)
[ "$memoria" -ge "$MEMORIA_MIN_MB" ] || problemas+=("Memoria disponible: $memoria MB (mínimo $MEMORIA_MIN_MB MB)")

for patron in 'PosVentasSaaS_*.bak.gz' 'claves-dataprotection_*.tar.gz'; do
    ultimo=$(ls -1t /var/opt/mssql/backup/$patron 2>/dev/null | head -1)
    if [ -z "$ultimo" ]; then
        problemas+=("No hay ningún backup ($patron)")
    else
        horas=$(( ( $(date +%s) - $(stat -c %Y "$ultimo") ) / 3600 ))
        [ "$horas" -lt "$BACKUP_MAX_HORAS" ] || problemas+=("El último backup ($patron) tiene $horas horas (límite $BACKUP_MAX_HORAS)")
    fi
done

# Copia cifrada para HS Tech Respaldo (la genera posventas-backup) y su manifest.json
if [ -d "$RESPALDO_DIR" ]; then
    for tipo in db claves; do
        ultimo=$(ls -1t "$RESPALDO_DIR"/posventas_${tipo}_*.age 2>/dev/null | head -1)
        if [ -z "$ultimo" ]; then
            problemas+=("No hay copia cifrada ($tipo) para HS Tech Respaldo")
        else
            horas=$(( ( $(date +%s) - $(stat -c %Y "$ultimo") ) / 3600 ))
            [ "$horas" -lt "$BACKUP_MAX_HORAS" ] || problemas+=("La última copia cifrada ($tipo) tiene $horas horas (límite $BACKUP_MAX_HORAS)")
        fi
    done
    [ -f "$RESPALDO_DIR/manifest.json" ] || problemas+=("Falta manifest.json en $RESPALDO_DIR")
fi

# Recibo de HS Tech Respaldo: la última copia verificada fuera del servidor (se activa con RECIBO_MAX_HORAS)
if [ -n "${RECIBO_MAX_HORAS:-}" ]; then
    horas=$(horas_recibo)
    if [ -z "$horas" ]; then
        problemas+=("No hay recibo de HS Tech Respaldo: nunca se copió el backup fuera del servidor")
    elif [ "$horas" -ge "$RECIBO_MAX_HORAS" ]; then
        problemas+=("La última copia fuera del servidor (HS Tech Respaldo) tiene $horas horas (límite $RECIBO_MAX_HORAS)")
    fi
fi

vence=$(openssl x509 -enddate -noout -in "/etc/letsencrypt/live/$HOST_PUBLICO/fullchain.pem" 2>/dev/null | cut -d= -f2)
if [ -n "$vence" ]; then
    dias=$(( ( $(date -d "$vence" +%s) - $(date +%s) ) / 86400 ))
    [ "$dias" -ge "$CERT_MIN_DIAS" ] || problemas+=("El certificado https vence en $dias días (no se está renovando)")
fi

# --solo-chequeo: los chequeos sin tocar el estado de alertas ni mandar correos (lo usa el resumen semanal)
if [ "${1:-}" = "--solo-chequeo" ]; then
    if [ ${#problemas[@]} -eq 0 ]; then echo OK; else printf '%s\n' "${problemas[@]}"; fi
    exit 0
fi

anterior=$(cat "$ESTADO_DIR/estado" 2>/dev/null || echo ok)
if [ ${#problemas[@]} -eq 0 ]; then
    if [ "$anterior" = "alertado" ]; then
        enviar "[PosVentas] Recuperado: todo funciona" "Todos los chequeos de $HOST_PUBLICO volvieron a estar bien.
$(date -u '+%d/%m/%Y %H:%M') UTC" >/dev/null
    fi
    echo ok > "$ESTADO_DIR/estado"
    echo "OK"
else
    detalle=$(printf '%s\n' "${problemas[@]}")
    echo "$detalle"
    case "$anterior" in
        ok) echo sospecha > "$ESTADO_DIR/estado" ;;
        sospecha)
            enviar "[PosVentas] ALERTA: hay un problema en producción" "Detectado en dos chequeos seguidos:
$detalle

Servidor: $(hostname) - $(date -u '+%d/%m/%Y %H:%M') UTC
Últimas líneas del log de la API:
$(journalctl -u posventas-api --no-pager -n 8 -o cat 2>/dev/null | cut -c1-160)" >/dev/null
            echo alertado > "$ESTADO_DIR/estado" ;;
    esac
    exit 1
fi
