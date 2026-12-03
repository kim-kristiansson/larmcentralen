namespace Larmcentralen.Api.Services.SharePoint;

/// <summary>
/// Which library, and how the API signs in. SharePoint is optional, and off until all four ids are set. Normally they
/// come from the database (set under Inställningar → SharePoint). The SharePoint section in the configuration is used
/// when nothing is set there; keep the values in user-secrets or environment variables, never in git.
/// </summary>
public sealed class SharePointOptions
{
    /// <summary>False in the configuration switches the sync off whatever is set in the app.</summary>
    public bool Enabled { get; set; } = true;

    public string TenantId { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string CertificateThumbprint { get; set; } = "";

    /// <summary>The library's Graph drive id. The only address needed, so the app needs no access to the site itself.</summary>
    public string DriveId { get; set; } = "";

    /// <summary>Seconds between rounds when nothing has been changed in the app.</summary>
    public int IntervalSeconds { get; set; } = 900;

    public bool Complete => !new[] { TenantId, ClientId, CertificateThumbprint, DriveId }.Any(string.IsNullOrWhiteSpace);

    /// <summary>Demo and try-out copies (scripts/demo.ps1) lie in the temp folder and must never reach the real library.</summary>
    public static bool IsTestDatabase(string databasePath, string tempFolder)
    {
        var temp = Path.GetFullPath(tempFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(databasePath).StartsWith(temp, StringComparison.OrdinalIgnoreCase);
    }
}
