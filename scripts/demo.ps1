#Requires -Version 7.0
<#
.SYNOPSIS
    Runs Larmcentralen on demo data without touching the real database or the real app's data.

.DESCRIPTION
    - Builds the API and the app into $env:TEMP\larm-demo\build (your bin\ folders and a running real API are left alone).
    - By default: copies the real server database (read only) into $env:TEMP\larm-demo\db-real and adds mock data on
      top (Larmcentralen.Api --seed-demo-overlay): a year of alarm events, some kvitteringslarm, invented contacts with
      Kontaktordning if there are none, and empty SMS settings. The real alarms and åtgärder are kept as they are.
      With -Fake: a fully invented plant in $env:TEMP\larm-demo\db-fake instead (Larmcentralen.Api --seed-demo).
      An existing demo database is reused; -Reset makes a new one.
    - Starts a test API on http://localhost:5299 on that database with throwaway keys (no 46elks, no SharePoint).
    - Backs up the real app's local copy, starts the app against the test API, and when the app closes: stops the
      test API and puts the real local copy back.

    The app keeps its local copy in one fixed place, so the real app must be closed while the demo runs.

.PARAMETER Reset
    Throws away the demo database and makes a new one (a new copy of the real database, or a new invented plant).

.PARAMETER Fake
    Uses a fully invented plant instead of a copy of the real alarms.

.PARAMETER Operator
    Starts the app with the read key (what an operator sees) instead of the admin key.

.EXAMPLE
    .\scripts\demo.ps1
    .\scripts\demo.ps1 -Reset
    .\scripts\demo.ps1 -Operator
#>
[CmdletBinding()]
param(
    [switch]$Reset,
    [switch]$Operator,
    [switch]$Fake
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$Port = 5299
$ApiUrl = "http://localhost:$Port/"
$Framework = 'net11.0-windows10.0.19041.0'
$Solution = Join-Path (Split-Path $PSScriptRoot -Parent) 'Larmcentralen'
$Demo = Join-Path $env:TEMP 'larm-demo'
$DbFolder = Join-Path $Demo $(if ($Fake) { 'db-fake' } else { 'db-real' })
$Build = Join-Path $Demo 'build'
$KeysFile = Join-Path $Demo 'keys.json'
$LocalData = Join-Path $env:LOCALAPPDATA 'Larmcentralen\se.larmcentralen.app\Data'
$LocalDb = Join-Path $LocalData 'larmcentralen.db'
$LocalBackup = Join-Path $Demo 'app-local-backup'
$ApiExe = Join-Path $Build 'bin\Larmcentralen.Api\debug\Larmcentralen.Api.exe'
$AppExe = Join-Path $Build "bin\Larmcentralen.App\debug_$Framework\Larmcentralen.App.exe"

function Write-Step([string]$text) { Write-Host "==> $text" -ForegroundColor Cyan }

# The real app and the demo app share the local copy in %LOCALAPPDATA%: never run both.
if (Get-Process -Name 'Larmcentralen.App' -ErrorAction SilentlyContinue) {
    Write-Host 'Larmcentralen-appen är igång. Stäng den först: demot och appen delar samma lokala fil.' -ForegroundColor Yellow
    exit 1
}
if (Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue) {
    Write-Host "Port $Port används redan (ett demo-API som redan körs?). Stäng det först." -ForegroundColor Yellow
    exit 1
}

New-Item -ItemType Directory -Force $DbFolder | Out-Null
New-Item -ItemType Directory -Force $LocalBackup | Out-Null

# The local copy is one .db file plus, sometimes, -wal and -shm files: they are backed up and put back together.
$LocalFiles = @('larmcentralen.db', 'larmcentralen.db-wal', 'larmcentralen.db-shm')

function Restore-LocalCopy {
    foreach ($name in $LocalFiles) {
        $live = Join-Path $LocalData $name
        if (Test-Path $live) { Remove-Item $live -Force }
        $saved = Join-Path $LocalBackup $name
        if (Test-Path $saved) { Copy-Item $saved $live -Force }
    }
    Remove-Item (Join-Path $LocalBackup '*') -Force -ErrorAction SilentlyContinue
}

# A backup left behind means an earlier demo was cut off (window closed) before it put the real copy back: do it now,
# before anything could overwrite the backup.
if ((Get-ChildItem $LocalBackup -Force | Measure-Object).Count -gt 0) {
    Write-Host 'Ett tidigare demo avbröts innan den riktiga appens lokala kopia lades tillbaka. Lägger tillbaka den nu.' -ForegroundColor Yellow
    Restore-LocalCopy
}
if ($Reset) {
    Write-Step 'Tar bort demodatabasen'
    Get-ChildItem $DbFolder -Force | Remove-Item -Recurse -Force
}

# Throwaway keys, made once and kept with the demo database. Never the real keys.
if (-not (Test-Path $KeysFile)) {
    @{ ApiKey = [guid]::NewGuid().ToString('N'); AdminApiKey = [guid]::NewGuid().ToString('N'); SmsWebhookSecret = [guid]::NewGuid().ToString('N') } |
        ConvertTo-Json | Set-Content -Encoding utf8 $KeysFile
}
$Keys = Get-Content $KeysFile -Raw | ConvertFrom-Json

Write-Step 'Bygger API och app (till en egen mapp)'
dotnet build (Join-Path $Solution 'Larmcentralen.Api') --artifacts-path $Build --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'API:t gick inte att bygga.' }
dotnet build (Join-Path $Solution 'Larmcentralen.App') -f $Framework --artifacts-path $Build --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Appen gick inte att bygga.' }

# Settings for the test API: its own database, URL and keys; nothing goes out to 46elks or SharePoint.
function New-ApiStartInfo([string[]]$arguments) {
    $info = [System.Diagnostics.ProcessStartInfo]::new($ApiExe)
    foreach ($a in $arguments) { $info.ArgumentList.Add($a) }
    $info.WorkingDirectory = Split-Path $ApiExe
    $info.UseShellExecute = $false
    $info.Environment['ASPNETCORE_ENVIRONMENT'] = 'Development'
    $info.Environment['ASPNETCORE_URLS'] = "http://localhost:$Port"
    $info.Environment['ConnectionStrings__DefaultConnection'] = "Data Source=$(Join-Path $DbFolder 'larmcentralen.db')"
    $info.Environment['Security__ApiKey'] = $Keys.ApiKey
    $info.Environment['Security__AdminApiKey'] = $Keys.AdminApiKey
    $info.Environment['Security__SmsWebhookSecret'] = $Keys.SmsWebhookSecret
    $info.Environment['Elks__FetchIntervalSeconds'] = '0'
    $info.Environment['SharePoint__TenantId'] = ''
    $info.Environment['SharePoint__ClientId'] = ''
    $info.Environment['SharePoint__CertificateThumbprint'] = ''
    $info.Environment['SharePoint__DriveId'] = ''
    return $info
}

if ($Fake) {
    Write-Step 'Lägger in den påhittade anläggningen om databasen är tom'
    $seedArgs = @('--seed-demo')
}
else {
    # The real server database, where the real API keeps it (a ConnectionStrings entry in its Development settings
    # wins over the default data\larmcentralen.db). It is only ever opened for reading, to copy it.
    $apiFolder = Join-Path $Solution 'Larmcentralen.Api'
    $realDb = Join-Path $apiFolder 'data\larmcentralen.db'
    $devSettings = Join-Path $apiFolder 'appsettings.Development.json'
    if (Test-Path $devSettings) {
        try { $configured = (Get-Content $devSettings -Raw | ConvertFrom-Json).ConnectionStrings.DefaultConnection } catch { $configured = $null }
        if ($configured -match 'Data Source=([^;]+)') {
            $path = $Matches[1].Trim()
            $realDb = if ([IO.Path]::IsPathRooted($path)) { $path } else { Join-Path $apiFolder $path }
        }
    }
    if (-not (Test-Path $realDb)) { throw "Hittar inte den riktiga databasen ($realDb). Kör med -Fake för en påhittad anläggning." }
    Write-Step 'Kopierar de riktiga larmen och lägger demodata ovanpå (om kopian inte redan finns)'
    $seedArgs = @('--seed-demo-overlay', '--from', $realDb)
}
$seed = [System.Diagnostics.Process]::Start((New-ApiStartInfo $seedArgs))
$seed.WaitForExit()
switch ($seed.ExitCode) {
    0 { }
    3 { Write-Host '    Demodatabasen finns redan: den används som den är (-Reset gör en ny).' }
    default { throw "Demodata kunde inte läggas in (kod $($seed.ExitCode))." }
}

$api = $null
$app = $null
try {
    Write-Step "Startar test-API:t på $ApiUrl"
    $apiInfo = New-ApiStartInfo @()
    $apiInfo.RedirectStandardOutput = $true
    $apiInfo.RedirectStandardError = $true
    $api = [System.Diagnostics.Process]::Start($apiInfo)
    $api.BeginOutputReadLine(); $api.BeginErrorReadLine()   # keep the pipes from filling up

    $ready = $false
    foreach ($i in 1..60) {
        try {
            Invoke-WebRequest "${ApiUrl}api/me" -Headers @{ 'X-Api-Key' = $Keys.AdminApiKey } -UseBasicParsing -TimeoutSec 2 | Out-Null
            $ready = $true; break
        }
        catch { if ($api.HasExited) { break }; Start-Sleep -Milliseconds 500 }
    }
    if (-not $ready) { throw 'Test-API:t svarade inte.' }

    Write-Step 'Sparar den riktiga appens lokala kopia'
    foreach ($name in $LocalFiles) {
        $live = Join-Path $LocalData $name
        if (Test-Path $live) { Copy-Item $live (Join-Path $LocalBackup $name) -Force }
    }
    # An empty marker, so an interrupted run still knows to clean up even if there was no local copy at all.
    New-Item -ItemType File -Force (Join-Path $LocalBackup '.demo-running') | Out-Null

    $key = if ($Operator) { $Keys.ApiKey } else { $Keys.AdminApiKey }
    Write-Step "Startar appen som $(if ($Operator) { 'operatör (läsnyckel)' } else { 'administratör' }). Stäng appen när du är klar."
    Write-Host "    Engångsnycklar för demot: läs $($Keys.ApiKey)  admin $($Keys.AdminApiKey)" -ForegroundColor DarkGray
    $appInfo = [System.Diagnostics.ProcessStartInfo]::new($AppExe)
    $appInfo.UseShellExecute = $false
    $appInfo.Environment['LARMCENTRALEN_API_URL'] = $ApiUrl
    $appInfo.Environment['LARMCENTRALEN_API_KEY'] = $key
    $app = [System.Diagnostics.Process]::Start($appInfo)
    $app.WaitForExit()
}
finally {
    if ($api -and -not $api.HasExited) {
        Write-Step 'Stoppar test-API:t'
        $api.Kill($true); $api.WaitForExit()
    }
    if ($app -and -not $app.HasExited) { $app.Kill($true); $app.WaitForExit() }
    # Put the real app's local copy back exactly as it was (no file before means no file after).
    if ((Get-ChildItem $LocalBackup -Force | Measure-Object).Count -gt 0) {
        Write-Step 'Lägger tillbaka den riktiga appens lokala kopia'
        Restore-LocalCopy
    }
}
Write-Step 'Klart. Den riktiga appen och databasen är orörda.'
