# ============================================================================
#  Prueba de aceptación — DOS CAJAS + caída del servidor + caos de red
#
#  1. Levanta el servidor central y dos agentes (cajas A y B).
#  2. Venden las dos con conexión.
#  3. Se apaga el servidor: ambas siguen vendiendo y acumulan pendientes.
#  4. Se reinicia la caja A (caída de la aplicación): su cola sobrevive.
#  5. Vuelve el servidor: ambas sincronizan y el central consolida 6 ventas.
#  6. Se reinicia la caja B con fallos de red al 100 %: acumula sin perder nada
#     y, al quitar el caos, drena la cola.
#
#  Uso:  powershell -File tools\acceptance\e2e-multicaja.ps1
# ============================================================================

$ErrorActionPreference = 'Stop'

$repo     = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$backend  = Join-Path $repo 'backend'
$work     = Join-Path $env:TEMP 'pos-e2e-multi'
$psql     = 'C:\Program Files\PostgreSQL\17\bin\psql.exe'
$central  = 'Host=127.0.0.1;Port=5432;Database=pos_dev;Username=pos_app;Password=PosDev_9f4Kq2Lm7Xz1;'
$apiUrl   = 'http://localhost:5122'
$agentToken = 'dev-token'

function Wait-Url([string]$url, [int]$seconds = 40) {
    for ($i = 0; $i -lt ($seconds * 2); $i++) {
        try { return Invoke-RestMethod $url -TimeoutSec 2 } catch { Start-Sleep -Milliseconds 500 }
    }
    throw "No respondió: $url"
}

function Stop-ByPort([int]$port) {
    $conn = Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue
    if ($conn) { $conn | ForEach-Object { Stop-Process -Id $_.OwningProcess -Force -ErrorAction SilentlyContinue } }
}

function Start-Central {
    $env:POS_CENTRAL_DB = $central
    $env:ASPNETCORE_URLS = $apiUrl
    Start-Process dotnet -WorkingDirectory $backend `
        -ArgumentList 'run --project Pos.Api --no-launch-profile --no-build' `
        -WindowStyle Hidden -RedirectStandardOutput "$work\api.log" -RedirectStandardError "$work\api.err"
    [void](Wait-Url "$apiUrl/health")
}

function Start-Agent([hashtable]$caja, [double]$chaos = 0) {
    Stop-ByPort ([int]($caja.Url.Split(':')[2]))

    $env:Agent__TerminalId = $caja.Id
    $env:Agent__Name = $caja.Name
    $env:Agent__Token = $agentToken
    $env:Agent__SeedDemoData = 'true'
    $env:Agent__DatabasePath = $caja.Db
    $env:Agent__CentralUrl = "$apiUrl/"
    $env:Agent__ListenUrl = $caja.Url
    $env:Agent__SyncIntervalSeconds = '1'
    $env:Agent__ChaosFailureRate = "$chaos"

    Start-Process dotnet -WorkingDirectory $backend `
        -ArgumentList 'run --project Pos.LocalAgent --no-launch-profile --no-build' `
        -WindowStyle Hidden -RedirectStandardOutput "$work\agente-$($caja.Id).log" -RedirectStandardError "$work\agente-$($caja.Id).err"

    [void](Wait-Url "$($caja.Url)/local/health")
}

function Login-Cajero([hashtable]$caja) {
    $headers = @{ 'X-Agent-Token' = $agentToken }
    $users = Invoke-RestMethod "$($caja.Url)/local/auth/users" -Headers $headers
    $ana = $users | Where-Object { $_.name -eq 'Ana' }

    $body = @{ userId = $ana.id; pin = '1234' } | ConvertTo-Json

    $login = Invoke-RestMethod "$($caja.Url)/local/auth/login" -Method Post `
        -ContentType 'application/json' -Headers $headers -Body $body

    $caja.Token = $login.token
}

function Open-Shift([hashtable]$caja) {
    try {
        Invoke-RestMethod "$($caja.Url)/local/cash/open" -Method Post -ContentType 'application/json' `
            -Headers @{ 'X-Agent-Token' = $agentToken; 'X-Session-Token' = $caja.Token } `
            -Body (@{ openingFloatMinor = 0 } | ConvertTo-Json) | Out-Null
    } catch {
        # Ya estaba abierto tras un reinicio: es lo esperado.
    }
}

function New-Sale([hashtable]$caja, [long]$minor) {
    Invoke-RestMethod "$($caja.Url)/local/sales" -Method Post -ContentType 'application/json' `
        -Headers @{ 'X-Agent-Token' = $agentToken; 'X-Session-Token' = $caja.Token } `
        -Body (@{ totalMinor = $minor; currency = 'VES' } | ConvertTo-Json) | Out-Null
}

function Pending([hashtable]$caja) {
    (Invoke-RestMethod "$($caja.Url)/local/health" -Headers @{ 'X-Agent-Token' = $agentToken }).pendingEvents
}

function Wait-Drain([hashtable]$caja, [int]$seconds = 45) {
    $deadline = (Get-Date).AddSeconds($seconds)

    do {
        Start-Sleep -Seconds 1
        $pending = Pending $caja
    } while ($pending -gt 0 -and (Get-Date) -lt $deadline)

    return $pending
}

$A = @{ Id = 'T-E2E-A'; Name = 'Caja A'; Url = 'http://127.0.0.1:5199'; Db = "$work\a.db"; Token = $null }
$B = @{ Id = 'T-E2E-B'; Name = 'Caja B'; Url = 'http://127.0.0.1:5200'; Db = "$work\b.db"; Token = $null }

New-Item -ItemType Directory -Force -Path $work | Out-Null
Remove-Item "$work\*.db*" -Force -ErrorAction SilentlyContinue
Stop-ByPort 5000
Stop-ByPort 5122
Stop-ByPort 5199
Stop-ByPort 5200

trap {
    Write-Host "ERROR: $_" -ForegroundColor Red
    Stop-ByPort 5122
    Stop-ByPort 5199
    Stop-ByPort 5200
    exit 1
}

$env:PGPASSWORD = 'PosDev_9f4Kq2Lm7Xz1'
$reset = Join-Path $work 'reset.sql'
@"
delete from inbox_message where "TerminalId" in ('T-E2E-A', 'T-E2E-B');
delete from sync_exception where "TerminalId" in ('T-E2E-A', 'T-E2E-B');
delete from terminal where "TerminalId" in ('T-E2E-A', 'T-E2E-B');
"@ | Set-Content -Path $reset -Encoding UTF8
& $psql -U pos_app -h 127.0.0.1 -d pos_dev -q -f $reset

Write-Host "== 1. Construyendo =="
dotnet build (Join-Path $backend 'Pos.sln') -v q --nologo | Out-Null

Write-Host "== 2. Servidor y dos cajas arriba =="
Start-Central
Start-Agent $A
Start-Agent $B
Login-Cajero $A
Login-Cajero $B
Open-Shift $A
Open-Shift $B
Write-Host "   cajas: $($A.Id) en 5199 · $($B.Id) en 5200"

Write-Host "== 3. Dos ventas en cada caja, con conexión =="
New-Sale $A 1000
New-Sale $A 2000
New-Sale $B 3000
New-Sale $B 4000

$pa = Wait-Drain $A
$pb = Wait-Drain $B
Write-Host "   pendientes A=$pa B=$pb"
if ($pa -ne 0 -or $pb -ne 0) { throw 'No sincronizaron las ventas con conexión.' }

Write-Host "== 4. Apagando el servidor central =="
Stop-ByPort 5122
Start-Sleep -Seconds 2

New-Sale $A 5000
New-Sale $B 6000
Start-Sleep -Seconds 3

Write-Host "   pendientes offline A=$(Pending $A) B=$(Pending $B)"
if ((Pending $A) -lt 1 -or (Pending $B) -lt 1) { throw 'Las ventas offline no quedaron pendientes.' }

Write-Host "== 5. Reiniciando la caja A (caída de la aplicación) =="
Start-Agent $A
Login-Cajero $A
$trasReinicio = Pending $A
Write-Host "   pendientes de A tras reiniciar: $trasReinicio"
if ($trasReinicio -lt 1) { throw 'La cola de A no sobrevivió al reinicio.' }

Write-Host "== 6. Servidor de vuelta =="
Start-Central

$pa = Wait-Drain $A
$pb = Wait-Drain $B
Write-Host "   pendientes finales A=$pa B=$pb"
if ($pa -ne 0 -or $pb -ne 0) { throw 'No se sincronizó todo.' }

Write-Host "== 7. Caos: la caja B opera con fallos de red al 100 % =="
Start-Agent $B 1
Login-Cajero $B
New-Sale $B 7000
Start-Sleep -Seconds 4

$caos = Pending $B
Write-Host "   pendientes con caos: $caos"
if ($caos -lt 1) { throw 'Con fallos de red no debería haber sincronizado.' }

Start-Agent $B 0
Login-Cajero $B
$pb = Wait-Drain $B
Write-Host "   pendientes al quitar el caos: $pb"
if ($pb -ne 0) { throw 'La cola no drenó al quitar el caos.' }

Write-Host "== 8. Verificando en PostgreSQL =="
$sql = Join-Path $work 'check.sql'
@"
select 'eventos_A', count(*), count(distinct "EventId"), sum((("Payload"->>'totalMinor')::bigint))
from inbox_message where "TerminalId" = 'T-E2E-A';
select 'eventos_B', count(*), count(distinct "EventId"), sum((("Payload"->>'totalMinor')::bigint))
from inbox_message where "TerminalId" = 'T-E2E-B';
select 'total', count(*), sum((("Payload"->>'totalMinor')::bigint))
from inbox_message where "TerminalId" in ('T-E2E-A', 'T-E2E-B');
select 'terminales', count(*) from terminal where "TerminalId" in ('T-E2E-A', 'T-E2E-B');
"@ | Set-Content -Path $sql -Encoding UTF8

& $psql -U pos_app -h 127.0.0.1 -d pos_dev -tA -f $sql

Write-Host ""
Write-Host "== RESULTADO: dos cajas, caída de servidor y caos superados =="

Stop-ByPort 5122
Stop-ByPort 5199
Stop-ByPort 5200
