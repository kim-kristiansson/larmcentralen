namespace Larmcentralen.Domain.Entities;

/// <summary>
/// The connection to SharePoint made under Inställningar → SharePoint (one row, <see cref="SingletonId"/>). Holds no
/// password or key: the certificate's private key stays in the server's certificate store. Not synced to the apps.
/// </summary>
public class SharePointSettings
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    /// <summary>False when an admin turned the copy off. The rest is kept.</summary>
    public bool Enabled { get; set; }

    /// <summary>Set together when the file from IT has been tested. Null before that.</summary>
    public string? TenantId { get; set; }
    public string? ClientId { get; set; }
    public string? CertificateThumbprint { get; set; }
    public string? DriveId { get; set; }

    /// <summary>The site and library last put in a package for IT.</summary>
    public string? SiteUrl { get; set; }
    public string? Library { get; set; }

    /// <summary>A certificate that has been made but that IT's file hasn't come back for yet.</summary>
    public string? NewCertificateThumbprint { get; set; }

    public DateTime? UpdatedAt { get; set; }
}
