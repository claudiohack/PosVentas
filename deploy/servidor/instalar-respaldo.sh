#!/usr/bin/env bash
# Instalación única (como root) de la parte del servidor del contrato de respaldo HS Tech v1
# (HsTechRespaldo/docs/contrato-respaldo-v1.md): usuario "respaldo" solo SFTP, encerrado en /var/backups/hstech,
# que lee los backups cifrados de /posventas y escribe sus recibos en /recibos.
# Requisitos: age >= 1.3 en /usr/local/bin y la clave pública en /etc/posventas/age-respaldo.txt (ver README).
# Uso: instalar-respaldo.sh "<clave pública ssh-ed25519 de HS Tech Respaldo>"
# Se puede volver a correr: no duplica nada.
set -euo pipefail
CLAVE_SSH="${1:?Falta la clave pública SSH de HS Tech Respaldo}"
[[ "$CLAVE_SSH" == ssh-ed25519\ * ]] || { echo "La clave tiene que ser ssh-ed25519"; exit 1; }

# Usuario de sistema sin contraseña válida ni shell
id respaldo >/dev/null 2>&1 || useradd --system --user-group --no-create-home --home-dir /nonexistent \
    --shell /usr/sbin/nologin respaldo
usermod -p '*' respaldo

# Carpetas del contrato (la raíz del chroot y todo lo de arriba: de root y sin escritura para otros)
install -d -m 755 -o root -g root /var/backups/hstech
install -d -m 750 -o root -g respaldo /var/backups/hstech/posventas
install -d -m 755 -o respaldo -g respaldo /var/backups/hstech/recibos

# Llave autorizada fuera del chroot y de root: el usuario respaldo no la puede cambiar
install -d -m 755 -o root -g root /etc/ssh/authorized_keys
printf '%s\n' "$CLAVE_SSH" > /etc/ssh/authorized_keys/respaldo
chown root:root /etc/ssh/authorized_keys/respaldo; chmod 644 /etc/ssh/authorized_keys/respaldo

cat > /etc/ssh/sshd_config.d/20-respaldo.conf <<'EOF'
# HS Tech Respaldo (contrato v1): solo SFTP, encerrado en /var/backups/hstech, solo llave
Match User respaldo
    AuthorizedKeysFile /etc/ssh/authorized_keys/%u
    ChrootDirectory /var/backups/hstech
    ForceCommand internal-sftp
    PasswordAuthentication no
    AuthenticationMethods publickey
    AllowTcpForwarding no
    AllowAgentForwarding no
    X11Forwarding no
    PermitTTY no
EOF
chmod 644 /etc/ssh/sshd_config.d/20-respaldo.conf

# Validar antes de aplicar: sintaxis, que respaldo quede encerrado y que root no cambie.
# Si algo falla se borra el archivo, para que no se aplique en el próximo reinicio de ssh.
fallar() { rm -f /etc/ssh/sshd_config.d/20-respaldo.conf; echo "NO APLICADO: $1"; exit 1; }
sshd -t || fallar "la configuración de sshd no es válida"
probar() { sshd -T -C "user=$1,host=prueba,addr=203.0.113.1,laddr=127.0.0.1,lport=2222" | grep -Ei '^(chrootdirectory|forcecommand|permittty|allowtcpforwarding|authorizedkeysfile) '; }
echo "--- respaldo:"; probar respaldo
echo "--- root:"; probar root
probar respaldo | grep -q '^chrootdirectory /var/backups/hstech$' || fallar "el Match no se aplica a respaldo"
probar root | grep -q '^chrootdirectory none$' || fallar "el Match afecta a root"

systemctl reload ssh
echo "Listo: usuario respaldo y SFTP encerrado en /var/backups/hstech."
