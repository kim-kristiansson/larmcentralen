#Requires -Version 7.0
<#
.SYNOPSIS
    Step 2 of 3, run by a Microsoft 365 administrator: gives Larmcentralen one SharePoint library to copy its
    instructions to, and nothing else.

.DESCRIPTION
    You choose the site and the library. The script can be run again at any time; it only adds what is missing.

    1. Finds the site (it must exist) and the document library. Creates the library if it is missing.
    2. Adds ten columns to the library. Of its own columns from before only the name shown is updated. No others, and no
       files, are touched.
    3. Creates an app registration that signs in with the certificate in -CertificateFile. No password or secret.
       If the app registration exists, its certificate is replaced by this one.
    4. Gives the app registration the Microsoft Graph application permission Lists.SelectedOperations.Selected. On its
       own that permission gives access to nothing.
    5. Gives the app the role "write" on this one library. The library then has its own permissions instead of
       following the site's. The people who can read it now still can.
    6. Writes larmcentralen-sharepoint.json next to the certificate file. It holds ids, no secrets. Send it back.

    You stay in control. To take the access away: run the script with -RemoveAccess, or disable the app under
    Enterprise applications in Entra. Larmcentralen keeps working without SharePoint.

    You sign in in a browser window. You need to be able to create app registrations and give admin consent (for example
    Global Administrator, or Privileged Role Administrator with Application Administrator), and be an owner of the site.
    The sign-in asks for consent to three permissions for the tool "Microsoft Graph Command Line Tools":
    Sites.FullControl.All, Application.ReadWrite.All and AppRoleAssignment.ReadWrite.All. They are used as you, only
    while you run this, and not by Larmcentralen.

.PARAMETER SiteUrl
    Any site, new or existing, for example https://contoso.sharepoint.com/sites/larmcentralen

.PARAMETER Library
    The name of the document library, as shown in SharePoint.

.PARAMETER CertificateFile
    larmcentralen-sync.cer from step 1.

.PARAMETER AppName
    The name of the app registration.

.PARAMETER WholeSite
    Fallback if access to a single library doesn't work in your tenant: uses Sites.Selected with "write" on the whole
    site instead. Use it only for a site that holds nothing but this library.

.PARAMETER RemoveAccess
    Takes away the app's access to the library (and the site), and does nothing else. The files stay.

.EXAMPLE
    .\2-Setup-SharePoint.ps1 -SiteUrl https://contoso.sharepoint.com/sites/larmcentralen -CertificateFile .\larmcentralen-sync.cer

.EXAMPLE
    .\2-Setup-SharePoint.ps1 -SiteUrl https://contoso.sharepoint.com/sites/larmcentralen -RemoveAccess
#>
[CmdletBinding(DefaultParameterSetName = 'Setup')]
param(
    [Parameter(Mandatory)][uri]$SiteUrl,
    [string]$Library = 'Instruktioner',
    [Parameter(Mandatory, ParameterSetName = 'Setup')][string]$CertificateFile,
    [string]$AppName = 'Larmcentralen SharePoint Sync',
    [Parameter(ParameterSetName = 'Setup')][switch]$WholeSite,
    [Parameter(Mandatory, ParameterSetName = 'Remove')][switch]$RemoveAccess
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Write-Step([string]$text) { Write-Host "==> $text" -ForegroundColor Cyan }

function Invoke-Graph([string]$Method, [string]$Path, $Body) {
    $request = @{ Method = $Method; Uri = "https://graph.microsoft.com/v1.0/$Path"; OutputType = 'PSObject' }
    if ($null -ne $Body) {
        $request.Body = ConvertTo-Json $Body -Depth 10 -Compress
        $request.ContentType = 'application/json; charset=utf-8'
    }
    Invoke-MgGraphRequest @request
}

# Every item of a list that may come in several pages.
function Get-GraphItems([string]$Path) {
    while ($Path) {
        $page = Invoke-Graph GET $Path
        $page.value
        $next = $page.PSObject.Properties['@odata.nextLink']
        $Path = if ($next) { $next.Value -replace '^https://graph\.microsoft\.com/v1\.0/', '' } else { $null }
    }
}

# Something just created can take a little while to be known everywhere in Microsoft 365.
function Invoke-WithRetry([scriptblock]$Action) {
    for ($attempt = 1; ; $attempt++) {
        try { return & $Action }
        catch {
            if ($attempt -ge 10) { throw }
            Write-Host '    Waiting for Microsoft 365 to catch up...' -ForegroundColor DarkGray
            Start-Sleep -Seconds 10
        }
    }
}

# The app's own entries in a list of permissions.
function Get-AppGrants([string]$PermissionsPath, [string]$AppId) {
    foreach ($permission in @(Get-GraphItems $PermissionsPath)) {
        $holders = foreach ($name in 'grantedToV2', 'grantedToIdentitiesV2') {
            $property = $permission.PSObject.Properties[$name]
            if ($property) { $property.Value }
        }
        foreach ($holder in @($holders)) {
            if ($holder -and $holder.PSObject.Properties['application'] -and $holder.application.id -eq $AppId) { $permission; break }
        }
    }
}

if (-not (Get-Module -ListAvailable Microsoft.Graph.Authentication)) {
    throw 'The PowerShell module Microsoft.Graph.Authentication is missing. Install it with: Install-Module Microsoft.Graph.Authentication -Scope CurrentUser'
}
$certificate = $null
if (-not $RemoveAccess) {
    $CertificateFile = (Resolve-Path $CertificateFile).Path
    $certificate = [System.Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadCertificateFromFile($CertificateFile)
    if ($certificate.NotAfter -lt (Get-Date)) { throw "The certificate expired $($certificate.NotAfter.ToString('yyyy-MM-dd')). Make a new one with step 1." }
}

Write-Step 'Signing in (a browser window opens)'
Connect-MgGraph -Scopes 'Sites.FullControl.All', 'Application.ReadWrite.All', 'AppRoleAssignment.ReadWrite.All' -ContextScope Process -NoWelcome
try {
    $context = Get-MgContext
    Write-Host "    $($context.Account), tenant $($context.TenantId)"

    Write-Step "Site $SiteUrl"
    $path = $SiteUrl.AbsolutePath.TrimEnd('/')
    try { $site = Invoke-Graph GET $(if ($path) { "sites/$($SiteUrl.Host):$path" } else { "sites/$($SiteUrl.Host)" }) }
    catch { throw "The site can't be opened. Check the address, and that $($context.Account) is an owner of it. ($($_.Exception.Message))" }
    Write-Host "    $($site.displayName)"

    Write-Step "Library $Library"
    $list = @(Get-GraphItems "sites/$($site.id)/lists?`$select=id,displayName,webUrl,list") |
        Where-Object { $_.displayName -eq $Library -and $_.list.template -eq 'documentLibrary' } | Select-Object -First 1

    $appFilter = [uri]::EscapeDataString("displayName eq '$($AppName.Replace("'", "''"))'")
    $apps = @(Get-GraphItems "applications?`$filter=$appFilter&`$select=id,appId,displayName,requiredResourceAccess")
    if ($apps.Count -gt 1) { throw "There are $($apps.Count) app registrations named '$AppName'. Choose another name with -AppName." }

    if ($RemoveAccess) {
        if (-not $apps) { throw "There is no app registration named '$AppName'." }
        $places = @("sites/$($site.id)/permissions")
        if ($list) { $places += "sites/$($site.id)/lists/$($list.id)/permissions" }
        $removed = 0
        foreach ($place in $places) {
            foreach ($grant in @(Get-AppGrants $place $apps[0].appId)) {
                Invoke-Graph DELETE "$place/$($grant.id)" | Out-Null
                $removed++
            }
        }
        Write-Host "Done. Removed $removed permission(s) for '$AppName'. The files are still there." -ForegroundColor Green
        return
    }

    if ($list) { Write-Host '    Found.' }
    else {
        $list = Invoke-Graph POST "sites/$($site.id)/lists" @{ displayName = $Library; list = @{ template = 'documentLibrary' } }
        Write-Host '    Created.'
    }

    Write-Step 'Columns'
    $columns = @(
        @{ name = 'LcId'; displayName = 'InstruktionsId'; indexed = $true; text = @{} }
        @{ name = 'LcAvdelning'; displayName = 'Avdelning'; text = @{} }
        @{ name = 'LcEnheter'; displayName = 'Enhet'; text = @{} }
        @{ name = 'LcKoder'; displayName = 'Larmkod'; text = @{} }
        @{ name = 'LcInstruktion'; displayName = 'Instruktion'; text = @{} }
        @{ name = 'LcGallerAven'; displayName = 'Gäller även'; text = @{} }
        @{ name = 'LcStatus'; displayName = 'Status'; choice = @{ choices = @('Aktiv', 'Arkiverad'); displayAs = 'dropDownMenu' } }
        @{ name = 'LcRevision'; displayName = 'Revision'; number = @{ decimalPlaces = 'none' } }
        @{ name = 'LcAndrad'; displayName = 'Uppdaterad'; dateTime = @{ displayAs = 'standard'; format = 'dateTime' } }
        @{ name = 'LcHash'; displayName = 'Innehållshash'; text = @{} }
    )
    $existing = @(Get-GraphItems "sites/$($site.id)/lists/$($list.id)/columns?`$select=id,name,displayName")
    foreach ($column in $columns) {
        $found = $existing | Where-Object name -EQ $column.name | Select-Object -First 1
        if (-not $found) { Invoke-Graph POST "sites/$($site.id)/lists/$($list.id)/columns" $column | Out-Null }
        elseif ($found.displayName -ne $column.displayName) {
            Invoke-Graph PATCH "sites/$($site.id)/lists/$($list.id)/columns/$($found.id)" @{ displayName = $column.displayName } | Out-Null
        }
        else { continue }
        Write-Host "    $($column.displayName)"
    }

    Write-Step "App registration $AppName"
    $roleName = if ($WholeSite) { 'Sites.Selected' } else { 'Lists.SelectedOperations.Selected' }
    $graphAppId = '00000003-0000-0000-c000-000000000000'
    $graph = Get-GraphItems "servicePrincipals?`$filter=appId eq '$graphAppId'&`$select=id,appRoles" | Select-Object -First 1
    $role = $graph.appRoles | Where-Object value -EQ $roleName
    if (-not $role) { throw "This tenant has no Microsoft Graph permission named $roleName." }

    $settings = @{
        requiredResourceAccess = @(@{ resourceAppId = $graphAppId; resourceAccess = @(@{ id = $role.id; type = 'Role' }) })
        keyCredentials         = @(@{
                type = 'AsymmetricX509Cert'; usage = 'Verify'; displayName = 'Larmcentralen SharePoint Sync'
                key  = [Convert]::ToBase64String($certificate.RawData)
            })
    }
    if ($apps) {
        $app = $apps[0]
        Invoke-Graph PATCH "applications/$($app.id)" $settings | Out-Null
        Write-Host '    Found. Its certificate is now the one in the file.'
    }
    else {
        $app = Invoke-Graph POST 'applications' ($settings + @{ displayName = $AppName; signInAudience = 'AzureADMyOrg' })
        Write-Host '    Created.'
    }

    $principal = Get-GraphItems "servicePrincipals?`$filter=appId eq '$($app.appId)'&`$select=id" | Select-Object -First 1
    if (-not $principal) { $principal = Invoke-WithRetry { Invoke-Graph POST 'servicePrincipals' @{ appId = $app.appId } } }

    Write-Step "Admin consent for $roleName"
    $assigned = @(Invoke-WithRetry { Get-GraphItems "servicePrincipals/$($principal.id)/appRoleAssignments" })
    if ($assigned | Where-Object { $_ -and $_.appRoleId -eq $role.id }) { Write-Host '    Already given.' }
    else {
        Invoke-WithRetry {
            Invoke-Graph POST "servicePrincipals/$($principal.id)/appRoleAssignments" @{ principalId = $principal.id; resourceId = $graph.id; appRoleId = $role.id }
        } | Out-Null
        Write-Host '    Given.'
    }

    Write-Step $(if ($WholeSite) { 'Access to the site (write)' } else { "Access to the library $Library (write)" })
    $application = @{ id = $app.appId; displayName = $AppName }
    $place = if ($WholeSite) { "sites/$($site.id)/permissions" } else { "sites/$($site.id)/lists/$($list.id)/permissions" }
    if (@(Get-AppGrants $place $app.appId).Count -gt 0) { Write-Host '    Already given.' }
    else {
        $grant = if ($WholeSite) { @{ roles = @('write'); grantedToIdentities = @(@{ application = $application }) } }
        else { @{ roles = @('write'); grantedToV2 = @{ application = $application } } }
        Invoke-WithRetry { Invoke-Graph POST $place $grant } | Out-Null
        Write-Host '    Given.'
    }

    $drive = Invoke-Graph GET "sites/$($site.id)/lists/$($list.id)/drive?`$select=id,webUrl"
    $file = Join-Path (Split-Path $CertificateFile) 'larmcentralen-sharepoint.json'
    [ordered]@{
        TenantId              = $context.TenantId
        ClientId              = $app.appId
        CertificateThumbprint = $certificate.Thumbprint
        DriveId               = $drive.id
        Library               = $drive.webUrl
        WholeSite             = [bool]$WholeSite
    } | ConvertTo-Json | Set-Content -Encoding utf8 $file

    Write-Host "Done. Send this file back, it holds no secrets: $file" -ForegroundColor Green
}
finally { Disconnect-MgGraph | Out-Null }
