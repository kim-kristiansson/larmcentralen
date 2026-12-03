#Requires -Version 7.0
<#
.SYNOPSIS
    Step 1 of 3, on the server that runs the Larmcentralen API: makes the certificate the API signs in to SharePoint with.

.DESCRIPTION
    The private key is made in this computer's certificate store, can't be exported and never leaves the computer. The
    file larmcentralen-sync.cer holds only the public half and is safe to send to IT for step 2.

    Run it again before the certificate expires, then steps 2 and 3 again with the new file.

.PARAMETER Folder
    Where the .cer file is put. Outside the repository by default.

.PARAMETER Months
    How long the certificate works.

.PARAMETER Machine
    Puts the certificate in the computer's store instead of yours, for an API that runs under another account than
    yours. Needs an administrator window, and that account must be given read access to the private key
    (certlm.msc, Personal, the certificate, All Tasks, Manage Private Keys).

.EXAMPLE
    .\scripts\sharepoint\1-New-Certificate.ps1
#>
[CmdletBinding()]
param(
    [string]$Folder = (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'larmcentralen-data\sharepoint'),
    [ValidateRange(1, 24)][int]$Months = 12,
    [switch]$Machine
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$store = if ($Machine) { 'Cert:\LocalMachine\My' } else { 'Cert:\CurrentUser\My' }
$certificate = New-SelfSignedCertificate -Subject 'CN=Larmcentralen SharePoint Sync' -CertStoreLocation $store `
    -KeyExportPolicy NonExportable -KeySpec Signature -KeyLength 2048 -HashAlgorithm SHA256 -NotAfter (Get-Date).AddMonths($Months)

New-Item -ItemType Directory -Force $Folder | Out-Null
$file = Join-Path $Folder 'larmcentralen-sync.cer'
Export-Certificate -Cert $certificate -FilePath $file -Force | Out-Null

Write-Host "Klart. Certifikatet gäller till $($certificate.NotAfter.ToString('yyyy-MM-dd'))." -ForegroundColor Green
Write-Host "Filen till steg 2: $file"
