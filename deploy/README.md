# Despliegue de PosVentas

**https://pos.hstech.com.ar** — Droplet de DigitalOcean `pos-staging` (NYC3, Ubuntu 24.04, 1 vCPU / 2 GB).
Es el entorno de PosVentas: primero de pruebas y después del piloto. Antes de salir a vender: limpiar los datos
de prueba, pasar Mercado Pago a credenciales de producción y sumar un backup diario de la base fuera del servidor.

## Desplegar

Desde la raíz del repositorio, en `main` y con la CI de GitHub en verde para el último commit:

```powershell
powershell -ExecutionPolicy Bypass -File deploy\deploy.ps1
```

`-TestsLocales` corre los tests en la PC en lugar de exigir la CI (necesita SQL Server local).

El script publica la API y el cliente, sube el paquete por SSH y lo activa con `activar-release.sh`:
reinicia la API, verifica `/health` (directo y a través de Nginx) y la página del cliente, y si algo falla
**vuelve solo al release anterior**. Al final verifica `https://pos.hstech.com.ar/health` desde internet.
Conserva los últimos 3 releases en `/var/www/posventas/releases`.

## Cómo llega un pedido

```
Navegador ──https──> Cloudflare (proxy, modo SSL Full strict)
                        ──https──> Nginx :443 (Let's Encrypt)  ─┬─ /         → Blazor estático (wwwroot)
                                                                 └─ /api, /health → API en 127.0.0.1:5100
```

- El firewall (ufw) solo deja entrar 80/443 **desde los rangos de Cloudflare**: la IP directa no atiende la web.
  `cloudflare-ips.sh` actualiza esos rangos (y la IP real del visitante en Nginx) todos los lunes.
- El puerto 80 solo atiende el desafío de Let's Encrypt y redirige todo lo demás a https.
- El certificado se renueva solo (`certbot.timer`; simulacro: `certbot renew --dry-run`).

## Servidor

| Qué | Dónde |
|---|---|
| SSH (la red de la oficina bloquea el 22) | `ssh -i ~/.ssh/posventas_do -p 2222 root@104.236.96.190` |
| Release activo | `/var/www/posventas/current` → `api/` (API) y `wwwroot/` (Blazor) |
| Servicio de la API | `systemctl status posventas-api` · logs: `journalctl -u posventas-api -f` |
| Secretos (root 600, nunca en el repo) | `/etc/posventas/posventas.env` |
| Claves de Data Protection (cifran certificados ARCA) | `/var/lib/posventas/keys` — **no borrar** |
| Nginx | `/etc/nginx/sites-available/posventas` (copia en `deploy/servidor/`) |
| Cabeceras de seguridad (HSTS, CSP, frame, referrer) | `/etc/nginx/snippets/posventas-seguridad.conf`; la CSP (`posventas-csp.conf`) la genera cada despliegue |
| fail2ban (bloqueo incremental, hasta 1 semana) | `/etc/fail2ban/jail.local` (copia en `deploy/servidor/fail2ban-jail.local`) |
| SQL Server: antes de cada arranque devuelve los hives a mssql y deja solo el último volcado de fallas; a lo sumo 4 arranques cada 30 min; volcados `mini` (`coredump.coredumptype` en mssql.conf). **Nunca correr `mssql-conf` ni `sqlservr` como root**: usar `sudo -u mssql`; versión con `dpkg -l mssql-server` | `/etc/systemd/system/mssql-server.service.d/permisos.conf` y `/usr/local/sbin/mssql-podar-volcados` (copias en `deploy/servidor/`) |
| Certificado | `/etc/letsencrypt/live/pos.hstech.com.ar/` |
| SQL Server 2025 Express | base `PosVentasSaaS`, login `posventas_app` (db_owner); puerto 1433 cerrado |
| Contraseña del admin de HS Tech (`hs-admin`) | `/root/.posventas-plataforma` |

`deploy/servidor/` tiene copia de la configuración del servidor (sin secretos): sitio de Nginx, servicio systemd
y script de Cloudflare. Si se cambia algo en el servidor, actualizar también la copia.

Volver a mano al release anterior: `ls -1dt /var/www/posventas/releases/*/`, apuntar `current` al elegido
(`ln -sfn <dir> /var/www/posventas/current`), **regenerar la CSP** con `posventas-activar-release --csp`
(cada compilación tiene otros hashes: sin esto el cliente no carga) y `systemctl restart posventas-api`.

Si se pierde el acceso SSH: **Web Console** del Droplet en el panel de DigitalOcean.

## Backup y monitoreo

| Qué | Cuándo | Dónde |
|---|---|---|
| Backup de la base `PosVentasSaaS` (CHECKSUM + RESTORE VERIFYONLY + gzip) **y** de las claves de Data Protection | Diario 06:30 UTC (03:30 AR), 14 días | `/var/opt/mssql/backup` · `posventas-backup.timer` |
| Monitoreo: servicios, `/health` local y público, disco, memoria, edad de los backups, vencimiento del certificado | Cada 5 minutos | `posventas-monitor.timer` |
| Resumen semanal (mantiene activa la API key de Brevo, que caduca tras 90 días sin uso) | Lunes 12:00 UTC (09:00 AR) | `posventas-resumen.timer` |
| Parte del registro abierto de las últimas 24 h: comercios nuevos, solicitudes esperando confirmación o vencidas, correos `[PosVentas]` rebotados en Brevo. **Solo manda correo si hay novedades** | Diario 11:00 UTC (08:00 AR) | `posventas-registros.timer` |

- Las alertas llegan a **posventas@hstech.com.ar** (Cloudflare Email Routing → Gmail), desde `PosVentas <no-reply@hstech.com.ar>`, con respuesta a posventas@ y asunto `[PosVentas]`. Avisa al fallar **dos chequeos seguidos** y al recuperarse, sin repetir.
- Dos API keys de Brevo (solo "Emails transaccionales"), en `/etc/posventas/posventas.env`:
  - `Monitor__BrevoApiKey` (`posventas-monitor`): alertas y resumen semanal. **Vence el 01/12/2027: renovarla antes.**
  - `Email__BrevoApiKey` (`posventas-app`): mails de la app (confirmación del registro abierto y bienvenida). Sin ella, el registro abierto queda cerrado.
- **Cobro con Mercado Pago**: `deploy\mercadopago.ps1 estado|cargar|encender|apagar` (desde la PC). `cargar` pide el Access Token de producción y la clave secreta del webhook sin mostrarlos, los verifica contra Mercado Pago (`/users/me`: cuenta, país, si es de prueba) y los guarda con el cobro **apagado**; `encender` activa el token, oculta `MercadoPago__AvisoNoDisponible`, reinicia y verifica; `apagar` lo revierte. Cada cambio deja `posventas.env.bak-<fecha>`. Webhook de producción: `https://pos.hstech.com.ar/api/webhooks/mercadopago`, eventos "Planes y suscripciones".
- Avisos de Mercado Pago a HS Tech: la API manda un mail a `posventas@hstech.com.ar` por cada suscripción nueva, pago recibido, cobro no acreditado, débito pausado o cancelado y falla de webhook (firma inválida, error al procesar), con el correo de la app (`Email__BrevoApiKey`). Otra casilla: `AvisosPlataforma__Destino=...`; vacío los apaga. Los repetidos se mandan como mucho uno por hora (`AvisosPlataforma__MinutosEntreRepetidos`).
- Registro abierto: `Registro__Abierto=true` en el mismo archivo para abrirlo (cerrado por defecto) y `systemctl restart posventas-api`.
- Probar: `posventas-monitor` (un chequeo), `posventas-monitor --prueba` (correo de prueba), `posventas-monitor --resumen`, `posventas-monitor --registros`.
- **Restaurar** (base + claves van juntas; sin las claves, los certificados de ARCA no se descifran):
  1. `systemctl stop posventas-api`
  2. `gunzip -c PosVentasSaaS_<fecha>.bak.gz > /var/opt/mssql/backup/restaurar.bak && chown mssql: …` y `RESTORE DATABASE [PosVentasSaaS] FROM DISK = N'…' WITH REPLACE` (con `sa`)
  3. `tar -xzf claves-dataprotection_<fecha>.tar.gz -C /var/lib/posventas && chown -R posventas: /var/lib/posventas/keys`
  4. `systemctl start posventas-api`
- **Copia diaria fuera del servidor (HS Tech Respaldo, contrato v1** en `HsTechRespaldo/docs/contrato-respaldo-v1.md`):
  - `posventas-backup` deja además, en `/var/backups/hstech/posventas/`, `posventas_db_<sello>.bak.gz.age` y `posventas_claves_<sello>.tar.gz.age`, cifrados con `age` para la clave pública **poscuántica** de HS Tech Respaldo (`/etc/posventas/age-respaldo.txt`), y reescribe `manifest.json`. Retención: 14 días. **El servidor no tiene la clave privada**: se descifran solo en la PC de HS Tech Respaldo.
  - La PC los descarga por SFTP (puerto 2222) con el usuario `respaldo`, que solo tiene SFTP, encerrado en `/var/backups/hstech`, y solo puede escribir en `recibos/`. Se instala una vez con `instalar-respaldo.sh "<clave ssh-ed25519>"`.
  - `age` ≥ 1.3 (la clave es `age1pq1…`; el de apt de Ubuntu 24.04 no sirve): binario oficial v1.4.0 en `/usr/local/bin/age`, verificado con `sigsum-verify` según `SIGSUM.md` del repo de age.
  - El monitoreo avisa si la copia cifrada tiene más de `BACKUP_MAX_HORAS`, si falta `manifest.json` y, con `RECIBO_MAX_HORAS=48` en `monitor.conf`, si no hay recibo (`recibos/posventas-<equipo>.json`) o si la última copia verificada tiene más de 2 días.
  - Además siguen los Backups semanales de DigitalOcean.
