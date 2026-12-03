#Requires -Version 7.0
<#
.SYNOPSIS
    Step 3 of 3, on the server that runs the Larmcentralen API: checks the access and saves the settings.

.DESCRIPTION
    Signs in as the app, with the certificate from step 1, and checks that the library can be reached and that the
    tenant's main site can't. Then saves the SharePoint settings as user-secrets for the API (outside the repository).
    Restart the API afterwards: the first copy starts by itself.

    User-secrets are only read when the API runs in Development (as with "dotnet run"). For an API in Production, use
    -ShowOnly and set what it prints as environment variables for the API.

.PARAMETER SettingsFile
    larmcentralen-sharepoint.json from step 2.

.PARAMETER ShowOnly
    Checks the access and prints the environment variables, saves nothing.

.EXAMPLE
    .\scripts\sharepoint\3-Connect-Larmcentralen.ps1
#>
[CmdletBinding()]
param(
    [string]$SettingsFile = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'larmcentralen-data\sharepoint\larmcentralen-sharepoint.json'),
    [switch]$ShowOnly
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Write-Step([string]$text) { Write-Host "==> $text" -ForegroundColor Cyan }

if (-not (Get-Module -ListAvailable Microsoft.Graph.Authentication)) {
    throw 'PowerShell-modulen Microsoft.Graph.Authentication saknas. Installera den med: Install-Module Microsoft.Graph.Authentication -Scope CurrentUser'
}
$settings = Get-Content $SettingsFile -Raw | ConvertFrom-Json
$certificate = Get-ChildItem Cert:\CurrentUser\My, Cert:\LocalMachine\My |
    Where-Object { $_.Thumbprint -eq $settings.CertificateThumbprint -and $_.HasPrivateKey } | Select-Object -First 1
if (-not $certificate) { throw 'Certifikatet från steg 1 finns inte på den här datorn. Kör steg 1 här, och sedan steg 2 med den nya filen.' }

Write-Step 'Loggar in som appen och öppnar biblioteket'
$library = "https://graph.microsoft.com/v1.0/drives/$($settings.DriveId)/root?`$select=id,webUrl"
for ($attempt = 1; ; $attempt++) {
    try {
        Connect-MgGraph -TenantId $settings.TenantId -ClientId $settings.ClientId -Certificate $certificate -ContextScope Process -NoWelcome
        $root = Invoke-MgGraphRequest -Method GET -Uri $library -OutputType PSObject
        break
    }
    catch {
        # New access can take a few minutes, and a token fetched too early doesn't have it: sign in again each time.
        if ($attempt -ge 10) { throw "Appen kommer inte åt biblioteket. ($($_.Exception.Message))" }
        Write-Host '    Väntar på att åtkomsten ska börja gälla...' -ForegroundColor DarkGray
        Disconnect-MgGraph -ErrorAction SilentlyContinue | Out-Null
        Start-Sleep -Seconds 20
    }
}
Write-Host "    OK: $($root.webUrl)"

Write-Step 'Kontrollerar att appen inte kommer åt något annat'
$reached = $false
try {
    Invoke-MgGraphRequest -Method GET -Uri 'https://graph.microsoft.com/v1.0/sites/root/drive/root/children' -OutputType PSObject | Out-Null
    $reached = $true
}
catch {
    $status = if ($_.Exception.PSObject.Properties['Response'] -and $_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { 0 }
    if ($status -notin 401, 403, 404) { throw }
}
Disconnect-MgGraph | Out-Null
if ($reached) { throw 'Appen kommer åt företagets huvudsajt också. Den har för stor behörighet: kontrollera app-registreringen. Inget har sparats.' }
Write-Host '    OK: företagets huvudsajt är stängd för appen.'

$values = [ordered]@{
    TenantId              = $settings.TenantId
    ClientId              = $settings.ClientId
    CertificateThumbprint = $settings.CertificateThumbprint
    DriveId               = $settings.DriveId
}
if ($ShowOnly) {
    $values.GetEnumerator() | ForEach-Object { "SharePoint__$($_.Key)=$($_.Value)" }
    return
}
Write-Step 'Sparar inställningarna'
foreach ($value in $values.GetEnumerator()) {
    dotnet user-secrets set --id larmcentralen-api "SharePoint:$($value.Key)" $value.Value | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Inställningarna kunde inte sparas.' }
}
Write-Host 'Klart. Starta om API:t, så börjar det kopiera instruktionerna.' -ForegroundColor Green
