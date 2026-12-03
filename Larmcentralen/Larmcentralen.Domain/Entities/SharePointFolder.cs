namespace Larmcentralen.Domain.Entities;

/// <summary>The folder of an avdelning or a unit in SharePoint, so a renamed one keeps its folder (and the links to it).</summary>
public class SharePointFolder
{
    /// <summary>"avdelning-1" or "enhet-5". Not foreign keys: the folder outlives them.</summary>
    public string Key { get; set; } = string.Empty;

    public string DriveId { get; set; } = string.Empty;
    public string ItemId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}
