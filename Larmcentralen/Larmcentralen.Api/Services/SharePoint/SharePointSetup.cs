using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;

namespace Larmcentralen.Api.Services.SharePoint;

/// <summary>A step of the setup can't be done. The message (Swedish) says why.</summary>
public sealed class SharePointSetupException(string message) : Exception(message);

/// <summary>
/// The setup under Inställningar → SharePoint: make the certificate, pack what IT needs, and turn the copy on with the
/// file IT sends back. Nobody signs in to Microsoft 365 as an administrator here: IT does that in its own script.
/// </summary>
public sealed class SharePointSetup(
    ISharePointSettingsRepository repo,
    ISharePointCertificates certificates,
    SharePointConnection connection,
    SharePointSyncState state,
    SharePointSignIn signIn,
    IHttpClientFactory http,
    ILogger<SharePointSetup> logger)
{
    public const string PackageName = "Larmcentralen-SharePoint.zip";
    private const string ScriptName = "Setup-SharePoint.ps1", CertificateName = "larmcentralen-sync.cer", AnswerName = "larmcentralen-sharepoint.json";

    /// <summary>Makes a certificate. One in use is left in place until IT's file for the new one has been tested.</summary>
    public async Task CreateCertificateAsync(CancellationToken ct)
    {
        var settings = Open();
        try
        {
            using var certificate = certificates.Create();
            settings.NewCertificateThumbprint = certificate.Thumbprint;
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "The SharePoint certificate could not be made");
            throw new SharePointSetupException("Certifikatet kunde inte skapas på servern. Se serverns logg.");
        }
        await SaveAsync(settings, ct);
    }

    /// <summary>The zip for IT: the script, the certificate's public half and a request with the ready command.</summary>
    public async Task<byte[]> PackageAsync(SharePointPackageDto dto, CancellationToken ct)
    {
        var settings = Open();
        var site = SiteAddress(dto.SiteUrl);
        var library = LibraryName(dto.Library);
        using var certificate = certificates.Find(settings.NewCertificateThumbprint ?? connection.Current.CertificateThumbprint)
            ?? throw new SharePointSetupException("Skapa certifikatet först.");

        settings.SiteUrl = site;
        settings.Library = library;
        await SaveAsync(settings, ct);

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "README.txt", Encoding.UTF8.GetBytes(Request(site, library, certificate.NotAfter)));
            Add(zip, ScriptName, Script());
            Add(zip, CertificateName, certificate.Export(X509ContentType.Cert));
        }
        return stream.ToArray();
    }

    /// <summary>Tests the file from IT against SharePoint, and only when it works saves it and starts the copy.</summary>
    public async Task ConnectAsync(SharePointConnectDto dto, CancellationToken ct)
    {
        var settings = Open();
        if (!Guid.TryParse(dto.TenantId, out _) || !Guid.TryParse(dto.ClientId, out _)
            || string.IsNullOrWhiteSpace(dto.CertificateThumbprint) || string.IsNullOrWhiteSpace(dto.DriveId) || dto.DriveId.Length > 200)
            throw new SharePointSetupException($"Filen är inte {AnswerName} från IT, eller så är den inte hel.");
        using (var certificate = certificates.Find(dto.CertificateThumbprint))
            if (certificate is null)
                throw new SharePointSetupException("Filen hör till ett annat certifikat än serverns. Be IT köra skriptet ur det senaste paketet.");

        var candidate = new SharePointOptions
        {
            TenantId = dto.TenantId.Trim(),
            ClientId = dto.ClientId.Trim(),
            CertificateThumbprint = dto.CertificateThumbprint.Trim(),
            DriveId = dto.DriveId.Trim()
        };
        var library = new GraphSharePointLibrary(http.CreateClient(nameof(GraphSharePointLibrary)), candidate, t => signIn(candidate, t));
        try
        {
            await library.GetWebUrlAsync(ct);
            if (await library.CanOpenMainSiteAsync(ct))
                throw new SharePointSetupException("Appen kommer åt företagets huvudsajt också. Den har för stor behörighet, så inget har slagits på. Be IT kontrollera app-registreringen.");
        }
        catch (Exception ex) when (ex is SharePointUnavailableException or SharePointFileException)
        {
            logger.LogWarning(ex, "The SharePoint connection test failed");
            throw new SharePointSetupException($"{ex.Message} Om IT nyss har kört skriptet kan det ta några minuter innan åtkomsten gäller.");
        }

        settings.Enabled = true;
        settings.TenantId = candidate.TenantId;
        settings.ClientId = candidate.ClientId;
        settings.CertificateThumbprint = candidate.CertificateThumbprint;
        settings.DriveId = candidate.DriveId;
        settings.NewCertificateThumbprint = null;
        await SaveAsync(settings, ct);
        Switch(settings);
    }

    /// <summary>Turns the copy off or on again. The files in SharePoint are left as they are.</summary>
    public async Task SetEnabledAsync(bool enabled, CancellationToken ct)
    {
        var settings = Open();
        var current = connection.Current;
        if (!current.Complete) throw new SharePointSetupException("SharePoint är inte inställt.");
        // Also when the connection came from the configuration: from now on it is the one set in the app.
        settings.Enabled = enabled;
        settings.TenantId = current.TenantId;
        settings.ClientId = current.ClientId;
        settings.CertificateThumbprint = current.CertificateThumbprint;
        settings.DriveId = current.DriveId;
        await SaveAsync(settings, ct);
        Switch(settings);
    }

    private SharePointSettings Open()
    {
        if (connection.Locked is { } reason) throw new SharePointSetupException(reason);
        if (repo.Find() is { } settings) return settings;
        repo.Add(settings = new SharePointSettings());
        return settings;
    }

    private Task SaveAsync(SharePointSettings settings, CancellationToken ct)
    {
        settings.UpdatedAt = DateTime.UtcNow;
        return repo.SaveChangesAsync(ct);
    }

    private void Switch(SharePointSettings settings)
    {
        connection.Use(settings);
        state.ConnectionChanged();
    }

    /// <summary>Only the site: what was copied from the address bar may go on to a page or a library.</summary>
    internal static string SiteAddress(string? typed)
    {
        if (!Uri.TryCreate(typed?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort || uri.UserInfo.Length > 0
            || !uri.Host.EndsWith(".sharepoint.com", StringComparison.OrdinalIgnoreCase))
            throw new SharePointSetupException("Sajtens adress ska se ut som https://foretaget.sharepoint.com/sites/larmcentralen.");
        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts is [var kind, _, ..] && kind.ToLowerInvariant() is "sites" or "teams"
            ? $"https://{uri.Host}/{parts[0]}/{parts[1]}"
            : $"https://{uri.Host}";
    }

    internal static string LibraryName(string? typed)
    {
        var name = typed?.Trim() ?? "";
        if (name.Length is 0 or > 100 || name.Any(c => char.IsControl(c) || "\"*:<>?/\\|#%".Contains(c)))
            throw new SharePointSetupException("Bibliotekets namn får vara högst 100 tecken och inte innehålla \" * : < > ? / \\ | # %.");
        return name;
    }

    /// <summary>In single quotes PowerShell takes everything as it is, except the quotes it reads as one (' and the curly ones).</summary>
    internal static string Quote(string value)
        => $"'{string.Concat(value.Select(c => c is '\'' or '‘' or '’' or '‚' or '‛' ? $"{c}{c}" : $"{c}"))}'";

    private static void Add(ZipArchive zip, string name, byte[] content)
    {
        using var entry = zip.CreateEntry(name).Open();
        entry.Write(content);
    }

    private static byte[] Script()
    {
        using var resource = typeof(SharePointSetup).Assembly.GetManifestResourceStream(ScriptName)
            ?? throw new InvalidOperationException($"{ScriptName} is not in the assembly.");
        using var copy = new MemoryStream();
        resource.CopyTo(copy);
        return copy.ToArray();
    }

    private static string Request(string site, string library, DateTime expires) => $"""
        Request: SharePoint library for Larmcentralen (alarm instructions)

        Larmcentralen is an internal knowledge base with step-by-step instructions for machine alarms. We would like a copy
        of the instructions in SharePoint, so staff can find them with Microsoft 365 search. The copy is optional and goes
        one way; the app works fully without it.

        WHAT TO DO
        1. Make sure the site exists: {site}
           Another site or library name is fine too, change it in the command below.
        2. Unpack this zip file and open PowerShell 7 in the folder. Run these, one at a time:

           Unblock-File .\{ScriptName}
           Install-Module Microsoft.Graph.Authentication -Scope CurrentUser
           .\{ScriptName} -SiteUrl {Quote(site)} -Library {Quote(library)} -CertificateFile .\{CertificateName}

           You sign in in a browser window. You need to be an owner of the site, and to be able to create app
           registrations and give admin consent.
        3. Send back {AnswerName} from the same folder. It holds ids, no secrets.
        4. Apply your normal retention policy to the site, and check that the library keeps 500 major versions.

        WHAT THE SCRIPT DOES
        It creates the library and its columns if they are missing, and an app registration with one Microsoft Graph
        application permission, Lists.SelectedOperations.Selected. The app gets the "write" role on that single library
        and reaches nothing else. It signs in with a certificate, with no password or client secret. The certificate in
        this package is the public half; the private key never leaves our server. Valid until {expires:yyyy-MM-dd}.

        YOU STAY IN CONTROL
        To take the access away, disable the app under Enterprise applications in Entra, or run:

           .\{ScriptName} -SiteUrl {Quote(site)} -Library {Quote(library)} -RemoveAccess

        The files stay in SharePoint.
        """.ReplaceLineEndings("\r\n");
}
