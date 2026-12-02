#!/usr/bin/env bash
# Backup diario de PosVentas (lo ejecuta posventas-backup.timer). Guarda, en la misma corrida:
#   1. la base PosVentasSaaS: BACKUP completo con CHECKSUM, RESTORE VERIFYONLY y gzip (Express no comprime);
#   2. las claves de Data Protection (/var/lib/posventas/keys). Sin ellas, los certificados de ARCA de un
#      backup de la base NO se pueden descifrar: base y claves se restauran siempre juntas.
# La contraseña de sa se lee de /root/.mssql-sa (root 600) y se pasa por SQLCMDPASSWORD (no aparece en ps).
# Basado en el backup de ContratistaSaaS.
set -euo pipefail
BASE_DATOS=PosVentasSaaS
DIRECTORIO=/var/opt/mssql/backup
CLAVES=/var/lib/posventas/keys
DIAS_A_CONSERVAR=14
SQLCMD=(/opt/mssql-tools18/bin/sqlcmd -S localhost -C -b -U sa -h -1)

export SQLCMDPASSWORD
SQLCMDPASSWORD="$(cat /root/.mssql-sa)"
install -d -m 750 -o mssql -g mssql "$DIRECTORIO"
SELLO="$(date -u +%Y%m%d-%H%M%S)"
ARCHIVO="$DIRECTORIO/${BASE_DATOS}_${SELLO}.bak"

"${SQLCMD[@]}" -Q "BACKUP DATABASE [$BASE_DATOS] TO DISK = N'$ARCHIVO' WITH INIT, CHECKSUM, STATS = 100" >/dev/null
"${SQLCMD[@]}" -Q "RESTORE VERIFYONLY FROM DISK = N'$ARCHIVO' WITH CHECKSUM" >/dev/null
gzip -9 "$ARCHIVO"
chmod 640 "$ARCHIVO.gz"

# Claves de Data Protection: solo root las lee (cifran los certificados de ARCA de los comercios)
ARCHIVO_CLAVES="$DIRECTORIO/claves-dataprotection_${SELLO}.tar.gz"
tar -czf "$ARCHIVO_CLAVES" -C "$(dirname "$CLAVES")" "$(basename "$CLAVES")"
chown root:root "$ARCHIVO_CLAVES"; chmod 600 "$ARCHIVO_CLAVES"
tar -tzf "$ARCHIVO_CLAVES" >/dev/null   # el archivo de claves se puede leer

find "$DIRECTORIO" \( -name "${BASE_DATOS}_*.bak.gz" -o -name 'claves-dataprotection_*.tar.gz' \) -mtime +$DIAS_A_CONSERVAR -delete
echo "Backup OK: $(basename "$ARCHIVO.gz") ($(du -h "$ARCHIVO.gz" | cut -f1)) + $(basename "$ARCHIVO_CLAVES") ($(tar -tzf "$ARCHIVO_CLAVES" | grep -c '\.xml$') claves). Backups guardados: $(ls "$DIRECTORIO"/${BASE_DATOS}_*.bak.gz | wc -l)"

# 3. Copia cifrada para HS Tech Respaldo (contrato de respaldo HS Tech v1): la base y las claves, cifradas con age
#    para la clave pública de HS Tech Respaldo (el servidor no tiene la privada), más manifest.json. La PC de
#    HS Tech Respaldo los descarga por SFTP con el usuario "respaldo" (ver instalar-respaldo.sh).
#    Si falla, el servicio termina con error y el monitoreo avisa por la antigüedad de la copia cifrada.
RESPALDO=/var/backups/hstech/posventas
DESTINATARIO=/etc/posventas/age-respaldo.txt
cifrar() {   # $1 archivo de origen, $2 nombre final (escritura atómica: temporal con "." y rename)
    local tmp="$RESPALDO/.$2.tmp"
    rm -f "$tmp"
    /usr/local/bin/age -R "$DESTINATARIO" -o "$tmp" "$1"
    # La clave es poscuántica híbrida: si el encabezado no lo dice, no es la clave del contrato
    if ! head -c 400 "$tmp" | grep -aq '^-> mlkem768x25519 '; then
        rm -f "$tmp"; echo "ERROR: $2 no quedó cifrado con la clave poscuántica de HS Tech Respaldo" >&2; exit 1
    fi
    chown root:respaldo "$tmp"; chmod 640 "$tmp"
    mv -f "$tmp" "$RESPALDO/$2"
}
cifrar "$ARCHIVO.gz" "posventas_db_${SELLO}.bak.gz.age"
cifrar "$ARCHIVO_CLAVES" "posventas_claves_${SELLO}.tar.gz.age"

find "$RESPALDO" -maxdepth 1 -name 'posventas_*.age' -mtime +$DIAS_A_CONSERVAR -delete
find "$RESPALDO" -maxdepth 1 -name '.*.tmp' -mmin +120 -delete   # restos de una corrida interrumpida

# manifest.json: solo los archivos completos que siguen en la carpeta (se reescribe después de la limpieza)
python3 - "$RESPALDO" <<'PY'
import datetime, grp, hashlib, json, os, re, sys
carpeta = sys.argv[1]
patron = re.compile(r"^posventas_(db|claves)_(\d{8}-\d{6})\.(bak\.gz|tar\.gz)\.age$")
utc = lambda t: datetime.datetime.fromtimestamp(t, datetime.timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
archivos = []
for nombre in sorted(os.listdir(carpeta)):
    m = patron.match(nombre)
    if not m:
        continue
    ruta = os.path.join(carpeta, nombre)
    h = hashlib.sha256()
    with open(ruta, "rb") as f:
        for bloque in iter(lambda: f.read(1 << 20), b""):
            h.update(bloque)
    st = os.stat(ruta)
    archivos.append({"nombre": nombre, "tipo": m.group(1), "lote": m.group(2), "bytes": st.st_size,
                     "sha256": h.hexdigest(), "creadoUtc": utc(st.st_mtime)})
tmp = os.path.join(carpeta, ".manifest.json.tmp")
with open(tmp, "w", encoding="utf-8") as f:
    json.dump({"contrato": 1, "producto": "posventas", "generadoUtc": utc(datetime.datetime.now().timestamp()),
               "archivos": archivos}, f, ensure_ascii=False, indent=2)
    f.write("\n")
os.chown(tmp, 0, grp.getgrnam("respaldo").gr_gid)
os.chmod(tmp, 0o640)
os.replace(tmp, os.path.join(carpeta, "manifest.json"))
lotes = {a["lote"] for a in archivos}
print(f"Copia cifrada OK: manifest.json con {len(archivos)} archivos de {len(lotes)} lotes")
PY
