namespace Larmcentralen.Application.DTOs;

/// <summary>How the copy in SharePoint is doing. <see cref="Off"/> says why the sync is off (Swedish), null when it is on.
/// <see cref="CanSetUp"/>: whether it can be changed in the app. <see cref="Connected"/>: a library is set, also when turned off.
/// <see cref="NewCertificateExpiresAt"/>: a certificate is made, and the file from IT for it hasn't come yet.</summary>
public record SharePointStatusDto(
    string? Off,
    bool Running,
    DateTime? LastRunAt,
    DateTime? LastOkAt,
    string? Error,
    string? LibraryUrl,
    DateTime? CertificateExpiresAt,
    int Synced,
    int Archived,
    List<SharePointProblemDto> Problems,
    bool CanSetUp,
    bool Connected,
    string? SiteUrl,
    string? Library,
    DateTime? NewCertificateExpiresAt);

/// <summary>The site and library to put in the package for IT.</summary>
public record SharePointPackageDto(string? SiteUrl, string? Library);

/// <summary>What larmcentralen-sharepoint.json from IT holds. No secrets.</summary>
public record SharePointConnectDto(string? TenantId, string? ClientId, string? CertificateThumbprint, string? DriveId);

public record SharePointEnabledDto(bool Enabled);

/// <summary>An instruktion whose files could not be updated. It is tried again every round.</summary>
public record SharePointProblemDto(int SolutionId, string Error);
