namespace Larmcentralen.Application.DTOs;

/// <summary>How the copy in SharePoint is doing. <see cref="Off"/> says why the sync is off (Swedish), null when it is on.</summary>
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
    List<SharePointProblemDto> Problems);

/// <summary>An instruktion whose files could not be updated. It is tried again every round.</summary>
public record SharePointProblemDto(int SolutionId, string Error);
