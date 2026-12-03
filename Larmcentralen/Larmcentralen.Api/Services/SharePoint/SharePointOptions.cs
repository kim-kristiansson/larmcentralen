namespace Larmcentralen.Api.Services.SharePoint;

/// <summary>
/// The SharePoint section: which library, and how the API signs in. SharePoint is optional, and off until all four are
/// set. None of them is a password (the certificate's private key stays in the Windows certificate store), but they
/// belong to the company, so keep them in user-secrets or environment variables, never in git.
/// scripts/sharepoint/3-Connect-Larmcentralen.ps1 saves them.
/// </summary>
public sealed class SharePointOptions
{
    /// <summary>False switches the sync off without forgetting the rest.</summary>
    public bool Enabled { get; set; } = true;

    public string TenantId { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string CertificateThumbprint { get; set; } = "";

    /// <summary>The library's Graph drive id. The only address needed, so the app needs no access to the site itself.</summary>
    public string DriveId { get; set; } = "";

    /// <summary>Seconds between rounds when nothing has been changed in the app.</summary>
    public int IntervalSeconds { get; set; } = 900;

    /// <summary>Null when the sync should run, otherwise why not (Swedish).</summary>
    public string? WhyOff(string databasePath, string tempFolder)
    {
        if (!Enabled) return "SharePoint är avstängt i serverns inställningar.";
        if (new[] { TenantId, ClientId, CertificateThumbprint, DriveId }.Any(string.IsNullOrWhiteSpace))
            return "SharePoint är inte inställt.";
        // Demo and try-out copies (scripts/demo.ps1) must never reach the real library.
        var temp = Path.GetFullPath(tempFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(databasePath).StartsWith(temp, StringComparison.OrdinalIgnoreCase)
            ? "Det här är en testdatabas, så inget skickas till SharePoint."
            : null;
    }
}
