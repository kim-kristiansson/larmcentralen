namespace Larmcentralen.Application.Interfaces;

/// <summary>
/// The one SharePoint library the instruktioner are copied to. There is no way to delete anything here, on purpose:
/// what is removed in the app is moved to _Arkiv.
/// </summary>
public interface ISharePointLibrary
{
    /// <summary>Identifies the library (the Graph drive id).</summary>
    string DriveId { get; }

    /// <summary>The ids of the root, _Arkiv and _Arkiv/_md. Creates the last two when they are missing.</summary>
    Task<SharePointFolders> GetFoldersAsync(CancellationToken ct);

    /// <summary>The folder with that name in another folder. Creates it when it is missing.</summary>
    Task<string> GetOrCreateFolderAsync(string parentId, string name, CancellationToken ct);

    Task<bool> ExistsAsync(string folderId, string name, CancellationToken ct);

    /// <summary>Uploads a file by name (a file that already has the name gets a new version). Returns its id.</summary>
    Task<string> UploadNewAsync(string folderId, string name, byte[] content, CancellationToken ct);

    /// <summary>A new version of an existing file. False when the file is gone.</summary>
    Task<bool> UpdateAsync(string itemId, byte[] content, CancellationToken ct);

    /// <summary>Puts a file or folder in a folder, under a name when one is given. The history follows. False when it is gone.</summary>
    Task<bool> MoveAsync(string itemId, string folderId, string? name, CancellationToken ct);

    Task SetColumnsAsync(string itemId, IReadOnlyDictionary<string, object?> columns, CancellationToken ct);
}

public sealed record SharePointFolders(string Root, string Markdown, string Archive);

/// <summary>One file could not be handled (locked, a column is missing). The others go on. The message is Swedish.</summary>
public sealed class SharePointFileException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>SharePoint can't be used at all right now (login, access, network, throttling): stop and try later.</summary>
public sealed class SharePointUnavailableException(string message, Exception? inner = null, TimeSpan? retryAfter = null)
    : Exception(message, inner)
{
    /// <summary>How long SharePoint asked us to wait, when it did.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
