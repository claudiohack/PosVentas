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
