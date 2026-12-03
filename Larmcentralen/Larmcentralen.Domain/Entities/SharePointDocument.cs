namespace Larmcentralen.Domain.Entities;

/// <summary>
/// One file the API has put in SharePoint, and which version of the text it holds. An instruktion has one .docx for every
/// larm it is linked to (in that unit's folder) and one .md. Comparing these with the instruktioner is the whole sync (see
/// SharePointSync). The row outlives its instruktion and larm, so the ids are not foreign keys: the files stay in _Arkiv
/// for good.
/// </summary>
public class SharePointDocument
{
    /// <summary><see cref="AlarmId"/> of the .md, which belongs to no larm.</summary>
    public const int TextCopy = 0;

    /// <summary>The instruktion's id, which is also the number in INS-00042. Ids are never reused.</summary>
    public int SolutionId { get; set; }

    /// <summary>The larm this .docx is for, or <see cref="TextCopy"/>.</summary>
    public int AlarmId { get; set; }

    /// <summary>The library the file is in. Another one configured later (a new site) means: upload everything there.</summary>
    public string DriveId { get; set; } = string.Empty;

    /// <summary>SharePoint's own id for the file. It survives renames and moves, and so does the version history.</summary>
    public string? ItemId { get; set; }

    /// <summary>Folders and name, "SQ-linan/T101 Härdugn/T101 M200.1 Temperatur elskåp.docx". Null in _Arkiv.</summary>
    public string? Path { get; set; }

    /// <summary>Hash of the file and where it lies, or null until it has been uploaded.</summary>
    public string? Hash { get; set; }

    /// <summary>The columns hold the same version as the file.</summary>
    public bool ColumnsSet { get; set; }

    /// <summary>Counts the versions sent to SharePoint (the column Revision).</summary>
    public int Revision { get; set; }

    /// <summary>Gone from the app (Papperskorg, deleted, or no longer linked to the larm), and the file is in _Arkiv.</summary>
    public bool Archived { get; set; }

    public DateTime? SyncedAt { get; set; }

    /// <summary>Why the last attempt failed (Swedish), or null. Tried again on every round.</summary>
    public string? Error { get; set; }
}
