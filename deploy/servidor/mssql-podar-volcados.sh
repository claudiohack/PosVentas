#!/bin/sh
# /usr/local/sbin/mssql-podar-volcados — lo corre mssql-server antes de cada arranque (permisos.conf).
# De los volcados de fallas de SQL Server (1,2 GB cada uno) conserva solo el último, para diagnosticar;
# los archivos chicos de las fallas se borran a los 7 días. Así un bucle de fallas no puede llenar el disco.
dir="${1:-/var/opt/mssql/log}"
cd "$dir" || exit 0
ls -1dt core.sqlservr.*.d core.sqlservr.*.tbz2 core.sqlservr.*.temp 2>/dev/null | tail -n +2 | xargs -r rm -rf --
find . -maxdepth 1 \( -name 'core.sqlservr.*' -o -name '*.crash.txt' \) -mtime +7 -exec rm -rf -- {} +
exit 0
