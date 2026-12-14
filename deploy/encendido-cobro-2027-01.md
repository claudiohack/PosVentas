# Encendido del cobro con Mercado Pago — 1/1/2027

Guía para encender el cobro con Mercado Pago en PosVentas. Todo lo que se puede hacer antes ya está hecho.

## Antes del 1/1 (en diciembre, si Mercado Pago lo permite)

### 1. Crear la aplicación de producción en Mercado Pago

Se hace con la **cuenta real de HS Tech**, no con los usuarios de prueba. Los nombres de los menús pueden cambiar un poco.

1. Entrá a <https://www.mercadopago.com.ar/developers/panel/app> con la cuenta de HS Tech.
2. **Crear aplicación** y completá así:
   - Nombre: `PosVentas`.
   - Tipo de solución: **Pagos online**.
   - ¿Plataforma de e-commerce?: **No**.
   - Producto: **Suscripciones**.
3. Dentro de la aplicación: **Credenciales de producción → Activar credenciales**.
   - Rubro: software / servicios.
   - Sitio web: `https://hstech.com.ar`.
   - Aceptá los términos.

   Si pide datos fiscales que todavía no tenés por el monotributo, dejalo para el 1/1.
4. Anotá dónde está el **Access Token de producción** (empieza con `APP_USR-`). **No lo copies a ningún archivo ni chat**: se pega directo en el script del paso 3.

### 2. Configurar el webhook de producción

1. En la aplicación: **Webhooks → Configurar notificaciones**.
2. Elegí **Modo productivo** (no "Modo de prueba").
3. URL: `https://pos.hstech.com.ar/api/webhooks/mercadopago`
4. Eventos: marcá **Planes y suscripciones**.
5. **Guardar**. Después tocá **Revelar** en **Clave secreta**: es la "clave secreta del webhook" que pide el script.

### 3. Cargar las credenciales (el cobro queda APAGADO)

Desde la PC, en la carpeta del proyecto:

```powershell
powershell -ExecutionPolicy Bypass -File deploy\mercadopago.ps1 cargar
```

1. El script pide el token y la clave sin mostrarlos. Pegás cada uno y das Enter.
2. Tiene que decir **"cuenta real"**. Si dice "USUARIO DE PRUEBA", pegaste el token equivocado.
3. Termina con `COBRO CON MERCADO PAGO: APAGADO`. Los comercios siguen viendo el aviso de enero.

## El 1/1: pasos mínimos

1. **Dá de alta en ARCA el punto de venta para Factura C.** ARCA no deja crearlo hasta enero, cuando empieza el
   monotributo. Sin esto se puede cobrar, pero no facturar las suscripciones.
   - Con clave fiscal: **Administración de puntos de venta y domicilios → Puntos de venta → Agregar**. Los nombres de
     los menús pueden cambiar un poco.
   - Sistema: **Factura en Línea** de monotributo. Al principio las suscripciones se facturan a mano, en
     **Comprobantes en línea** de ARCA.
   - El de **Web Services** queda para más adelante, si HS Tech pasa a facturar desde su propio PosVentas. Lleva otro
     número de punto de venta, así que se puede sumar sin tocar este.
   - Anotá el número de punto de venta.
   - La actividad de software (620100) ya figura en la constancia del monotributo (confirmado el 14/12/2026).
2. Si no se pudo antes, hacé los pasos 1 a 3 de la sección anterior.
3. Encendé el cobro:
   ```powershell
   powershell -ExecutionPolicy Bypass -File deploy\mercadopago.ps1 encender
   ```
   Escribí `SI`. Tiene que terminar con `COBRO CON MERCADO PAGO: ENCENDIDO`.
4. **Prueba de cobro real:**
   1. Entrá a PosVentas con un comercio propio, como Administrador. Si la pantalla no muestra los botones nuevos, recargala con Ctrl+F5.
   2. Andá a **Mi suscripción**: tienen que aparecer el campo de email y los botones **Suscribirme**.
   3. **Antes de pagar, comprobá que la CSP no bloquee la salida a Mercado Pago:** abrí la consola del navegador
      (F12 → Consola) y tocá **Suscribirme**. Tiene que abrirse la página de Mercado Pago, y en la consola no
      tiene que aparecer ningún error que diga *Content Security Policy*. Si aparece y no abre Mercado Pago,
      volvé con `mercadopago.ps1 apagar` y avisá: en el servidor se prueba la CSP sin bloquear nada con
      `CSP_CABECERA=Content-Security-Policy-Report-Only posventas-activar-release --csp` y se corrige
      `escribir_csp` en `deploy/activar-release.sh`.
   4. Suscribite al **plan más barato** con tu tarjeta real y autorizá en Mercado Pago.
   5. Al volver, en unos minutos tiene que figurar **Débito automático: Activo**, un **pago** "Mercado Pago" en la lista y el vencimiento corrido un mes.
   6. **Cancelá el débito** desde la app (Cancelar débito automático) y, si querés, reembolsá el cobro desde el panel de Mercado Pago.
5. Avisale a hs-tech-25 (el hub de HS Tech) que el cobro quedó encendido.

## Si el encendido se posterga

Ninguna prueba gratuita termina antes de que se pueda pagar: la app las lleva hasta el día `Prueba:GratisHasta`
(hoy **1/1/2027** inclusive, en `appsettings.json`). Si el cobro no se enciende el 1/1, corré esa fecha en el servidor
**el mismo 1/1 o antes**:

```bash
echo 'Prueba__GratisHasta=2027-01-15' >> /etc/posventas/posventas.env   # el último día de prueba
systemctl restart posventas-api
```

En menos de un minuto la API extiende las pruebas en curso (y las vencidas que siguen sin pagar) hasta ese día, y los
registros nuevos nacen con esa fecha. Los mails y la barra de la app muestran el día real. Una fecha anterior nunca
acorta una prueba. Con el cobro ya encendido, la línea se puede borrar: las pruebas nuevas vuelven a durar 30 días.

## Si algo sale mal

```powershell
powershell -ExecutionPolicy Bypass -File deploy\mercadopago.ps1 apagar
```

Vuelve todo como estaba: cobro apagado y aviso de enero visible. Cada cambio deja una copia `posventas.env.bak-<fecha>` en el servidor.

Para ver cómo está todo, sin cambiar nada: `deploy\mercadopago.ps1 estado`.
