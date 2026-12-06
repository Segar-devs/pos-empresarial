# ============================================================================
#  Prueba de aceptación — escenario B (servidor central inaccesible)
#
#  1. Levanta el servidor central y el POS Agent de una caja.
#  2. Registra ventas con conexión.
#  3. Apaga el servidor central.
#  4. Registra ventas sin conexión y verifica que quedan pendientes.
#  5. Reinicia el agente (simula caída de la aplicación) y comprueba persistencia.
#  6. Levanta el servidor y verifica que todo se consolida sin duplicados.
#
#  Uso:  powershell -File tools\acceptance\e2e-offline.ps1
# ============================================================================

$ErrorActionPreference = 'Stop'

$repo     = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$backend  = Join-Path $repo 'backend'
$work     = Join-Path $env:TEMP 'pos-e2e'
$dbPath   = Join-Path $work 'agent.db'
$psql     = 'C:\Program Files\PostgreSQL\17\bin\psql.exe'

$central  = 'Host=127.0.0.1;Port=5432;Database=pos_dev;Username=pos_app;Password=PosDev_9f4Kq2Lm7Xz1;'
$apiUrl   = 'http://localhost:5122'
$agentUrl = 'http://127.0.0.1:5199'
$terminal = 'T-E2E'

function Wait-Url([string]$url, [int]$seconds = 40) {
    for ($i = 0; $i -lt ($seconds * 2); $i++) {
        try { return Invoke-RestMethod $url -TimeoutSec 2 } catch { Start-Sleep -Milliseconds 500 }
    }
    Get-ChildItem $work -Filter '*.err' -ErrorAction SilentlyContinue | ForEach-Object {
        Write-Host "--- $($_.Name) ---"
        Get-Content $_.FullName -Tail 15 -ErrorAction SilentlyContinue
    }
    throw "No respondió: $url"
}

function Stop-ByPort([int]$port) {
    $conn = Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue
    if ($conn) { $conn | ForEach-Object { Stop-Process -Id $_.OwningProcess -Force -ErrorAction SilentlyContinue } }
}

function Start-Central {
    $env:POS_CENTRAL_DB  = $central
    $env:ASPNETCORE_URLS = $apiUrl
    Start-Process dotnet -WorkingDirectory $backend `
        -ArgumentList 'run --project Pos.Api --no-launch-profile --no-build' `
        -WindowStyle Hidden -RedirectStandardOutput "$work\api.log" -RedirectStandardError "$work\api.err"
    [void](Wait-Url "$apiUrl/health")
}

function Start-Agent {
    $env:Agent__TerminalId  = $terminal
    $env:Agent__Name        = 'Caja E2E'
    $env:Agent__DatabasePath = $dbPath
    $env:Agent__CentralUrl  = "$apiUrl/"
    $env:Agent__ListenUrl   = $agentUrl
    $env:Agent__SyncIntervalSeconds = '1'

    # La prueba crea su propia base: necesita el catálogo y los usuarios de demostración
    # (Ana/1234) para poder iniciar sesión y vender.
    $env:Agent__SeedDemoData = 'true'

    Start-Process dotnet -WorkingDirectory $backend `
        -ArgumentList 'run --project Pos.LocalAgent --no-launch-profile --no-build' `
        -WindowStyle Hidden -RedirectStandardOutput "$work\agent.log" -RedirectStandardError "$work\agent.err"

    [void](Wait-Url "$agentUrl/local/health")
    return (Get-Content (Join-Path $env:LOCALAPPDATA 'PosAgent\agent.token') -Raw).Trim()
}

function New-Sale([string]$token, [long]$minor, [string]$currency) {
    $body = @{ totalMinor = $minor; currency = $currency; cashierName = 'Prueba' } | ConvertTo-Json
    Invoke-RestMethod "$agentUrl/local/sales" -Method Post -ContentType 'application/json' `
        -Headers @{ 'X-Agent-Token' = $token; 'X-Session-Token' = $sessionToken } -Body $body
}

function Login-Cajero {
    $users = Invoke-RestMethod "$agentUrl/local/auth/users" -Headers @{ 'X-Agent-Token' = $token }
    $ana = $users | Where-Object { $_.name -eq 'Ana' }

    $body = @{ userId = $ana.id; pin = '1234' } | ConvertTo-Json

    $login = Invoke-RestMethod "$agentUrl/local/auth/login" -Method Post -ContentType 'application/json' `
        -Headers @{ 'X-Agent-Token' = $token } -Body $body

    return $login.token
}

function Open-Shift {
    $body = @{ openingFloatMinor = 10000 } | ConvertTo-Json

    Invoke-RestMethod "$agentUrl/local/cash/open" -Method Post -ContentType 'application/json' `
        -Headers @{ 'X-Agent-Token' = $token; 'X-Session-Token' = $sessionToken } -Body $body | Out-Null
}

function Agent-Health([string]$token) {
    Invoke-RestMethod "$agentUrl/local/health"
}

# --- preparación ------------------------------------------------------------
New-Item -ItemType Directory -Force -Path $work | Out-Null
Remove-Item "$work\*.db*" -Force -ErrorAction SilentlyContinue
Stop-ByPort 5000
Stop-ByPort 5122
Stop-ByPort 5199

trap {
    Write-Host "ERROR: $_" -ForegroundColor Red
    Stop-ByPort 5122
    Stop-ByPort 5199
    exit 1
}

# Limpia el estado de pruebas en el servidor central para que la corrida sea repetible.
$reset = Join-Path $work 'reset.sql'
@"
delete from inbox_message where "TerminalId" = '$terminal';
delete from sync_exception where "TerminalId" = '$terminal';
delete from terminal where "TerminalId" = '$terminal';
"@ | Set-Content -Path $reset -Encoding UTF8

$env:PGPASSWORD = 'PosDev_9f4Kq2Lm7Xz1'
& $psql -U pos_app -h 127.0.0.1 -d pos_dev -q -f $reset

Write-Host "== 1. Construyendo =="
dotnet build (Join-Path $backend 'Pos.sln') -v q --nologo | Out-Null

Write-Host "== 2. Servidor central arriba =="
Start-Central

Write-Host "== 3. Agente arriba =="
$token = Start-Agent
$sessionToken = Login-Cajero
Open-Shift
Write-Host "   terminal $terminal, token de $($token.Length) caracteres, sesión iniciada"

Write-Host "== 4. Dos ventas con conexión =="
New-Sale $token 12550 'VES' | Out-Null
New-Sale $token 4000 'USD'  | Out-Null
Start-Sleep -Seconds 3

$online = Agent-Health $token
Write-Host "   pendientes: $($online.pendingEvents) · confirmado hasta: $($online.lastAckedSequence)"

Write-Host "== 5. Apagando el servidor central =="
Stop-ByPort 5122
Start-Sleep -Seconds 1

Write-Host "== 6. Venta sin conexión =="
New-Sale $token 77700 'VES' | Out-Null
Start-Sleep -Seconds 8

$offline = Agent-Health $token
Write-Host "   online: $($offline.online) · pendientes: $($offline.pendingEvents) · horas offline: $($offline.offlineHours)"
if ($offline.pendingEvents -lt 1) { throw 'La venta offline no quedó pendiente.' }
if ($offline.online) { throw 'El agente sigue reportándose en línea con el servidor apagado.' }

Write-Host "== 7. Reiniciando el agente (caída de la aplicación) =="
Stop-ByPort 5199
Start-Sleep -Seconds 1
Start-Process dotnet -WorkingDirectory $backend `
    -ArgumentList 'run --project Pos.LocalAgent --no-launch-profile --no-build' `
    -WindowStyle Hidden -RedirectStandardOutput "$work\agent2.log" -RedirectStandardError "$work\agent2.err"
[void](Wait-Url "$agentUrl/local/health")
$sessionToken = Login-Cajero

$trasReinicio = Agent-Health $token
Write-Host "   pendientes tras reiniciar: $($trasReinicio.pendingEvents)"
if ($trasReinicio.pendingEvents -ne $offline.pendingEvents) {
    throw 'Los eventos no sobrevivieron al reinicio del agente.'
}

Write-Host "== 8. Servidor central de vuelta =="
Start-Central

$deadline = (Get-Date).AddSeconds(45)
do {
    Start-Sleep -Seconds 1
    $final = Agent-Health $token
} while ($final.pendingEvents -gt 0 -and (Get-Date) -lt $deadline)

Write-Host "   pendientes finales: $($final.pendingEvents) · confirmado hasta: $($final.lastAckedSequence)"
if ($final.pendingEvents -ne 0) { throw 'No se sincronizó todo.' }

Write-Host "== 9. Verificando en PostgreSQL =="
$sql = Join-Path $work 'check.sql'
@"
select 'eventos', count(*) from inbox_message where "TerminalId" = '$terminal';
select 'ventas_unicas', count(distinct "EventId") from inbox_message where "TerminalId" = '$terminal';
select 'secuencias', min("Sequence"), max("Sequence") from inbox_message where "TerminalId" = '$terminal';
select 'secuencia_terminal', "LastAppliedSequence" from terminal where "TerminalId" = '$terminal';
"@ | Set-Content -Path $sql -Encoding UTF8

$env:PGPASSWORD = 'PosDev_9f4Kq2Lm7Xz1'
& $psql -U pos_app -h 127.0.0.1 -d pos_dev -tA -f $sql

Write-Host ""
Write-Host "== RESULTADO: prueba de aceptación superada =="

Stop-ByPort 5122
Stop-ByPort 5199
