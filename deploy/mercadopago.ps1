<#
.SYNOPSIS
    Carga, enciende o apaga el cobro con Mercado Pago en el servidor, sin mostrar las credenciales.

.DESCRIPTION
    Se ejecuta desde la PC de desarrollo. Sube deploy/servidor/configurar-mercadopago.sh y lo corre en el
    servidor con la acción pedida:
      estado    Qué hay cargado (solo prefijo y largo) y si el cobro está encendido.
      cargar    Pide el Access Token de PRODUCCIÓN y la clave secreta del webhook (no se ven al escribirlos),
                los verifica contra Mercado Pago y los guarda con el cobro APAGADO (si ya estaba encendido,
                reemplaza las credenciales y reinicia).
      encender  Activa el token cargado, oculta el aviso "disponible desde…", reinicia la API y verifica.
      apagar    Vuelve atrás: comenta el token, muestra el aviso otra vez, reinicia y verifica.
    Las credenciales viajan por la entrada estándar de SSH: no quedan en la línea de comandos, en el historial
    ni en archivos de esta PC.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File deploy\mercadopago.ps1 estado
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File deploy\mercadopago.ps1 cargar
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)]
    [ValidateSet('estado', 'cargar', 'encender', 'apagar')]
    [string]$Accion
)

$ErrorActionPreference = 'Stop'
$config = Get-Content -Raw (Join-Path $PSScriptRoot 'deploy.settings.json') | ConvertFrom-Json
$llave = $config.LlaveSsh -replace '^~', $HOME
$destino = "$($config.UsuarioSsh)@$($config.Servidor)"
$opcionesSsh = @('-i', $llave, '-o', 'BatchMode=yes', '-o', 'ConnectTimeout=20')
$scriptRemoto = "/tmp/configurar-mercadopago-$([guid]::NewGuid().ToString('N')).sh"

function TextoPlano([Security.SecureString]$seguro) {
    $puntero = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($seguro)
    try { [Runtime.InteropServices.Marshal]::PtrToStringBSTR($puntero) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($puntero) }
}

if ($Accion -in 'encender', 'apagar') {
    $texto = if ($Accion -eq 'encender') { 'ENCENDER el cobro real con Mercado Pago' } else { 'APAGAR el cobro con Mercado Pago' }
    if ((Read-Host "Vas a $texto en $($config.HostPublico) (reinicia la API). Escribí SI para seguir") -cne 'SI') {
        Write-Host 'Cancelado.'; exit 1
    }
}

$entrada = ''
if ($Accion -eq 'cargar') {
    $token = TextoPlano (Read-Host 'Access Token de PRODUCCIÓN (APP_USR-…)' -AsSecureString)
    $secreto = TextoPlano (Read-Host 'Clave secreta del webhook' -AsSecureString)
    $entrada = "$token`n$secreto`n"
    Remove-Variable token, secreto
}

& scp (@('-P', $config.PuertoSsh) + $opcionesSsh + @((Join-Path $PSScriptRoot 'servidor\configurar-mercadopago.sh'), "${destino}:$scriptRemoto"))
if ($LASTEXITCODE -ne 0) { throw 'No se pudo subir el script al servidor.' }

$comando = "sed -i 's/\r$//' $scriptRemoto && bash $scriptRemoto $Accion; codigo=`$?; rm -f $scriptRemoto; exit `$codigo"
$entrada | & ssh (@('-p', $config.PuertoSsh) + $opcionesSsh + @($destino, $comando))
$codigo = $LASTEXITCODE
Remove-Variable entrada
if ($codigo -ne 0) { Write-Host "`nNo se completó (código $codigo)." -ForegroundColor Red; exit $codigo }
Write-Host "`nListo." -ForegroundColor Green
