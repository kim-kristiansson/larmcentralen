namespace Larmcentralen.Domain.Entities;

/// <summary>
/// What the API last put in SharePoint for one instruktion: which two files (.docx and .md) and which version of the
/// text. Comparing this with the instruktioner is the whole sync (see SharePointSync). The row outlives its
/// instruktion, so <see cref="SolutionId"/> is not a foreign key: the files stay in _Arkiv for good.
/// </summary>
public class SharePointDocument
{
    /// <summary>The instruktion's id, which is also the number in INS-00042. Ids are never reused.</summary>
    public int SolutionId { get; set; }

    /// <summary>The library the files are in. Another one configured later (a new site) means: upload everything there.</summary>
    public string DriveId { get; set; } = string.Empty;

    /// <summary>SharePoint's own ids for the files. They survive renames and moves, and so does the version history.</summary>
    public string? DocxItemId { get; set; }
    public string? MarkdownItemId { get; set; }

    /// <summary>Hash of everything in the files, or null until both have been uploaded.</summary>
    public string? Hash { get; set; }

    /// <summary>Counts the versions sent to SharePoint (the column Revision).</summary>
    public int Revision { get; set; }

    /// <summary>The instruktion is gone from the app (Papperskorg or deleted) and its files are in _Arkiv.</summary>
    public bool Archived { get; set; }

    public DateTime? SyncedAt { get; set; }

    /// <summary>Why the last attempt failed (Swedish), or null. Tried again on every round.</summary>
    public string? Error { get; set; }
}
