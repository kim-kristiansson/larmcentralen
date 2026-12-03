using System.Text;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;

namespace Larmcentralen.Application.Services.SharePoint;

public sealed record SharePointSyncResult(int Uploaded, int Archived, int Failed);

/// <summary>
/// Copies the instruktioner to SharePoint, one way. Each round compares the database with what was last sent
/// (<see cref="SharePointDocument"/>) and evens out the difference. Nothing else has to tell it what happened, so an
/// edit, a renamed unit, the Papperskorg, a restore, a lost connection and a restart all end up right.
///
/// The database is the original. Nothing is read back from SharePoint, and nothing is ever deleted there: an
/// instruktion that is gone from the app has its files moved to _Arkiv.
/// </summary>
public sealed class SharePointSync(ISharePointDocumentRepository repo, ISharePointLibrary library)
{
    /// <param name="everything">"Synka om allt": uploads every instruktion again, also unchanged ones.</param>
    /// <exception cref="SharePointUnavailableException">SharePoint can't be used now. What was done so far is kept.</exception>
    public async Task<SharePointSyncResult> RunAsync(bool everything, CancellationToken ct)
    {
        var files = (await repo.GetActiveSolutionsAsync(ct)).Select(s => new InstructionFile(s)).ToList();
        var rows = (await repo.GetAllAsync(ct)).ToDictionary(d => d.SolutionId);

        var changed = files.Where(f => everything || NeedsUpload(rows.GetValueOrDefault(f.SolutionId), f)).ToList();
        var active = files.Select(f => f.SolutionId).ToHashSet();
        // Files in a library that is no longer used are left alone.
        var gone = rows.Values.Where(r => !r.Archived && !active.Contains(r.SolutionId) && r.DriveId == library.DriveId).ToList();

        // Also with nothing to do: it shows that the login and the library still work.
        var run = new Run(await library.GetFoldersAsync(ct));
        int uploaded = 0, archived = 0, failed = 0;

        foreach (var file in changed)
        {
            if (!rows.TryGetValue(file.SolutionId, out var row))
                repo.Add(row = new SharePointDocument { SolutionId = file.SolutionId });
            if (await TryAsync(row, () => UploadAsync(run, row, file, ct))) uploaded++;
            else failed++;
        }
        foreach (var row in gone)
        {
            if (await TryAsync(row, () => ArchiveAsync(run, row, ct))) archived++;
            else failed++;
        }
        return new SharePointSyncResult(uploaded, archived, failed);
    }

    private bool NeedsUpload(SharePointDocument? row, InstructionFile file)
        => row is null || row.Archived || row.Error is not null || row.Hash != file.Hash || row.DriveId != library.DriveId;

    /// <summary>A problem with one instruktion's files is kept on its row, and the others go on.</summary>
    private async Task<bool> TryAsync(SharePointDocument row, Func<Task> action)
    {
        try
        {
            await action();
            row.Error = null;
            row.SyncedAt = DateTime.UtcNow;
            return true;
        }
        catch (SharePointFileException ex)
        {
            row.Error = ex.Message.Length <= 500 ? ex.Message : ex.Message[..500];
            return false;
        }
        finally
        {
            // Also when the round stops here: the ids of files already uploaded must not be lost.
            await repo.SaveChangesAsync(CancellationToken.None);
        }
    }

    private async Task UploadAsync(Run run, SharePointDocument row, InstructionFile file, CancellationToken ct)
    {
        if (row.DriveId != library.DriveId)
        {
            row.DriveId = library.DriveId;
            row.DocxItemId = row.MarkdownItemId = row.Hash = null;
        }
        var revision = row.Hash == file.Hash ? row.Revision : row.Revision + 1;
        var columns = file.Columns(revision);

        row.DocxItemId = await PutAsync(run, row.DocxItemId, run.Folders.Root, file, ".docx", InstructionDocx.Create(file), ct);
        await library.SetColumnsAsync(row.DocxItemId, columns, ct);
        row.MarkdownItemId = await PutAsync(run, row.MarkdownItemId, run.Folders.Markdown, file, ".md", Encoding.UTF8.GetBytes(file.Markdown), ct);
        await library.SetColumnsAsync(row.MarkdownItemId, columns, ct);

        row.Hash = file.Hash;
        row.Revision = revision;
        row.Archived = false;
    }

    /// <summary>A new version of the file we know, or of one with the same INS number, or else a new file. Returns its id.</summary>
    private async Task<string> PutAsync(Run run, string? knownId, string folderId, InstructionFile file, string extension, byte[] content, CancellationToken ct)
    {
        async Task<bool> ReplaceAsync(string id)
            => await library.MoveAsync(id, folderId, file.Name + extension, ct) && await library.UpdateAsync(id, content, ct);

        if (knownId is not null && await ReplaceAsync(knownId)) return knownId;
        // A file we have lost track of: a rebuilt database, or an upload whose answer never came.
        if (await FindAsync(run, file.Key, extension, ct) is { } found && await ReplaceAsync(found)) return found;
        return await library.UploadNewAsync(folderId, file.Name + extension, content, ct);
    }

    private async Task<string?> FindAsync(Run run, string key, string extension, CancellationToken ct)
    {
        if (run.Files is null)
        {
            var files = new List<SharePointFile>();
            foreach (var folder in new[] { run.Folders.Root, run.Folders.Markdown, run.Folders.Archive })
                files.AddRange(await library.ListFilesAsync(folder, ct));
            run.Files = files;
        }
        return run.Files.FirstOrDefault(f => (f.Name.StartsWith(key + " ", StringComparison.OrdinalIgnoreCase)
                                              || f.Name.Equals(key + extension, StringComparison.OrdinalIgnoreCase))
                                             && f.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))?.Id;
    }

    private async Task ArchiveAsync(Run run, SharePointDocument row, CancellationToken ct)
    {
        foreach (var id in new[] { row.DocxItemId, row.MarkdownItemId })
            // A file somebody removed in SharePoint has nothing left to archive.
            if (id is not null && await library.MoveAsync(id, run.Folders.Archive, null, ct))
                await library.SetColumnsAsync(id, new Dictionary<string, object?> { ["LcStatus"] = "Arkiverad" }, ct);
        row.Archived = true;
    }

    private sealed class Run(SharePointFolders folders)
    {
        public SharePointFolders Folders { get; } = folders;

        /// <summary>The files in the library, listed the first time they are needed.</summary>
        public List<SharePointFile>? Files { get; set; }
    }
}
