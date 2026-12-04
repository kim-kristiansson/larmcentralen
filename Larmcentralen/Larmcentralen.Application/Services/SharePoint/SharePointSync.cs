using System.Globalization;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;

namespace Larmcentralen.Application.Services.SharePoint;

/// <summary>How many files were sent, moved to _Arkiv, and could not be handled.</summary>
public sealed record SharePointSyncResult(int Uploaded, int Archived, int Failed);

/// <summary>
/// Copies the instruktioner to SharePoint, one way. Each round compares the database with what was last sent
/// (<see cref="SharePointDocument"/>) and evens out the difference. Nothing else has to tell it what happened, so an
/// edit, a renamed unit, the Papperskorg, a restore, a lost connection and a restart all end up right.
///
/// The database is the original. Nothing is read back from SharePoint, and nothing is ever deleted there: a file whose
/// instruktion or larm is gone from the app is moved to _Arkiv, and so is a folder that is no longer used.
/// </summary>
public sealed class SharePointSync(ISharePointDocumentRepository repo, ISharePointLibrary library)
{
    /// <param name="everything">"Synka om allt": uploads every file again, also unchanged ones.</param>
    /// <exception cref="SharePointUnavailableException">SharePoint can't be used now. What was done so far is kept.</exception>
    public async Task<SharePointSyncResult> RunAsync(bool everything, CancellationToken ct)
    {
        var files = InstructionFile.All(await repo.GetActiveSolutionsAsync(ct));
        var rows = (await repo.GetAllAsync(ct)).ToDictionary(d => (d.SolutionId, d.AlarmId));
        SharePointDocument? RowOf(InstructionFile file) => rows.GetValueOrDefault((file.SolutionId, file.AlarmId));

        var active = files.Select(f => (f.SolutionId, f.AlarmId)).ToHashSet();
        // Files in a library that is no longer used are left alone.
        var gone = rows.Where(r => !active.Contains(r.Key) && !r.Value.Archived && IsHere(r.Value)).Select(r => r.Value).ToList();
        // The ones already there first: they may have to leave a name that a new one takes.
        var changed = files.Where(f => everything || NeedsUpload(RowOf(f), f))
            .OrderBy(f => RowOf(f) is { ItemId: not null, Archived: false } row && IsHere(row) ? 0 : 1).ToList();

        // Also with nothing to do: it shows that the login and the library still work.
        var run = new Run(await library.GetFoldersAsync(ct), rows, (await repo.GetFoldersAsync(ct)).ToDictionary(f => f.Key));
        int uploaded = 0, archived = 0, failed = 0;

        foreach (var row in gone)
        {
            if (await TryAsync(row, () => ArchiveAsync(run, row, ct))) archived++;
            else failed++;
        }
        foreach (var file in changed)
        {
            if (RowOf(file) is not { } row)
            {
                repo.Add(row = new SharePointDocument { SolutionId = file.SolutionId, AlarmId = file.AlarmId });
                rows.Add((file.SolutionId, file.AlarmId), row);
            }
            if (await TryAsync(row, () => UploadAsync(run, row, file, everything, ct))) uploaded++;
            else failed++;
        }
        // Not while a file is left behind: it would go along to _Arkiv.
        if (failed == 0) await ArchiveUnusedFoldersAsync(run, files.SelectMany(f => f.Folders).Select(f => f.Key).ToHashSet(), ct);
        return new SharePointSyncResult(uploaded, archived, failed);
    }

    private bool IsHere(SharePointDocument row) => row.DriveId == library.DriveId;

    private bool NeedsUpload(SharePointDocument? row, InstructionFile file)
        => row is null || row.Archived || row.Error is not null || !row.ColumnsSet || row.Hash != file.Hash || !IsHere(row);

    /// <summary>A problem with one file is kept on its row, and the others go on.</summary>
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

    private async Task UploadAsync(Run run, SharePointDocument row, InstructionFile file, bool everything, CancellationToken ct)
    {
        if (!IsHere(row))
        {
            row.DriveId = library.DriveId;
            row.ItemId = row.Hash = row.Path = null;
            row.Archived = false;
        }
        // When only the columns failed last time, the file itself isn't sent again: that would be a new version every round.
        if (everything || row.Archived || row.ItemId is null || row.Hash != file.Hash)
        {
            row.ColumnsSet = false;
            var folderId = run.Folders.Markdown;
            if (!file.IsText)
            {
                folderId = run.Folders.Root;
                foreach (var folder in file.Folders) folderId = await FolderAsync(run, folder, folderId, ct);
            }
            row.ItemId = await PutAsync(run, row, folderId, file, ct);
            if (row.Hash != file.Hash) row.Revision++;
            row.Hash = file.Hash;
            row.Path = file.Path;
            row.Archived = false;
        }
        await library.SetColumnsAsync(row.ItemId, file.Columns(row.Revision), ct);
        row.ColumnsSet = true;
    }

    /// <summary>A new version of the file we know, in its new place when it has one, or else a new file. Returns its id.</summary>
    private async Task<string> PutAsync(Run run, SharePointDocument row, string folderId, InstructionFile file, CancellationToken ct)
    {
        var pictures = await repo.GetPicturesAsync(Picture.NamesIn(file.Content), ct);
        if (file.IsText) await PutPicturesAsync(run, pictures, ct);
        var content = file.ToBytes(pictures);
        if (row.ItemId is { } id && await library.MoveAsync(id, folderId, file.Name, ct) && await library.UpdateAsync(id, content, ct))
            return id;
        // An upload replaces a file with the same name. That is right for one we have lost track of, but not for one of ours
        // that hasn't got its new name yet.
        if (run.Rows.Values.Any(r => r != row && IsHere(r) && !r.Archived && string.Equals(r.Path, file.Path, StringComparison.OrdinalIgnoreCase)))
            throw new SharePointFileException("En annan fil har fortfarande namnet i SharePoint. Servern försöker igen.");
        return await library.UploadNewAsync(folderId, file.Name, content, ct);
    }

    /// <summary>The .md shows its pictures from the folder bilder beside it. A name always has the same content, so once is enough.</summary>
    private async Task PutPicturesAsync(Run run, Dictionary<string, byte[]> pictures, CancellationToken ct)
    {
        if (pictures.Count == 0) return;
        var folderId = await library.GetOrCreateFolderAsync(run.Folders.Markdown, Picture.Folder, ct);
        foreach (var (name, content) in pictures)
            if (!await library.ExistsAsync(folderId, name, ct)) await library.UploadNewAsync(folderId, name, content, ct);
    }

    /// <summary>The folder's id. It is renamed, moved or made when it has to be, once a round.</summary>
    private async Task<string> FolderAsync(Run run, InstructionFolder folder, string parentId, CancellationToken ct)
    {
        if (run.Ready.TryGetValue(folder.Key, out var ready)) return ready;

        var row = run.FolderRows.GetValueOrDefault(folder.Key);
        if (row is null || row.DriveId != library.DriveId || !await library.MoveAsync(row.ItemId, parentId, folder.Name, ct))
        {
            var id = await library.GetOrCreateFolderAsync(parentId, folder.Name, ct);
            if (run.FolderRows.Values.Any(f => f != row && f.DriveId == library.DriveId && f.ItemId == id))
                throw new SharePointFileException($"En annan mapp heter fortfarande {folder.Name} i SharePoint. Servern försöker igen.");
            if (row is null)
            {
                repo.Add(row = new SharePointFolder { Key = folder.Key });
                run.FolderRows.Add(folder.Key, row);
            }
            row.DriveId = library.DriveId;
            row.ItemId = id;
        }
        row.Name = folder.Name;
        return run.Ready[folder.Key] = row.ItemId;
    }

    private async Task ArchiveAsync(Run run, SharePointDocument row, CancellationToken ct)
    {
        // Files from every unit lie together in _Arkiv, so there the name has the number too.
        var name = row.Path is { } path
            ? InstructionFile.WithKey(path[(path.LastIndexOf('/') + 1)..], InstructionFile.KeyOf(row.SolutionId, row.AlarmId))
            : null;
        // A file somebody removed in SharePoint has nothing left to archive.
        if (row.ItemId is { } id && await library.MoveAsync(id, run.Folders.Archive, name, ct))
            await library.SetColumnsAsync(id, new Dictionary<string, object?> { ["LcStatus"] = "Arkiverad" }, ct);
        row.Archived = true;
        row.Path = null;
    }

    /// <summary>The folder of a unit or avdelning without instruktioner, the units' first.</summary>
    private async Task ArchiveUnusedFoldersAsync(Run run, HashSet<string> used, CancellationToken ct)
    {
        foreach (var row in run.FolderRows.Values.Where(f => f.DriveId == library.DriveId && !used.Contains(f.Key))
                     .OrderByDescending(f => f.Key, StringComparer.Ordinal).ToList())
        {
            var name = $"{row.Name} (tom mapp {DateTime.UtcNow.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture)})";
            try
            {
                await library.MoveAsync(row.ItemId, run.Folders.Archive, name, ct);
            }
            catch (SharePointFileException)
            {
                continue; // tried again next round
            }
            repo.Remove(row);
            await repo.SaveChangesAsync(CancellationToken.None);
        }
    }

    private sealed record Run(
        SharePointFolders Folders,
        Dictionary<(int SolutionId, int AlarmId), SharePointDocument> Rows,
        Dictionary<string, SharePointFolder> FolderRows)
    {
        /// <summary>The folders already seen to in this round, by key.</summary>
        public Dictionary<string, string> Ready { get; } = [];
    }
}
