using Larmcentralen.Client.Core.Api;
using Larmcentralen.Client.Core.Storage;
using Microsoft.Extensions.Logging;

namespace Larmcentralen.Client.Core.Sync;

/// <summary>
/// Keeps this device's pictures (<see cref="PictureStore"/>) in step with the instruktioner. After every sync it fetches the
/// ones it lacks, in the background and one at a time: the text never waits for them.
/// </summary>
public sealed class Pictures(KnowledgeBase kb, LarmApiClient api, PictureStore store, ILogger<Pictures> logger) : IDisposable
{
    private readonly CancellationTokenSource _closing = new();
    private readonly SemaphoreSlim _fetching = new(1, 1);
    private bool _started;

    /// <summary>The fetching after the latest sync. For tests.</summary>
    public Task Fetching { get; private set; } = Task.CompletedTask;

    /// <summary>Starts listening for syncs. Call after <see cref="KnowledgeBase.InitializeAsync"/>.</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        kb.Synced += OnSynced;
    }

    /// <summary>
    /// The picture, from this device or else from the server. Null when neither has it, or the server can't be reached.
    /// </summary>
    public async Task<byte[]?> GetAsync(string name, CancellationToken ct = default)
    {
        if (!PictureStore.IsName(name)) return null;
        try
        {
            return await store.ReadAsync(name, ct) ?? (kb.IsOnline ? await FetchAsync(name, ct) : null);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            logger.LogInformation(ex, "Picture {Name} can't be shown yet", name);
            return null;
        }
    }

    /// <summary>A picture added in the editor. It is only on this device until <see cref="SendNewAsync"/>.</summary>
    public Task<string> AddAsync(byte[] content, CancellationToken ct = default) => store.SaveAsync(content, ct);

    /// <summary>Sends the pictures that are in the text but weren't before. Call before the text is saved.</summary>
    public async Task SendNewAsync(string? markdown, string? before, CancellationToken ct = default)
    {
        foreach (var name in PictureStore.NamesIn(markdown).Except(PictureStore.NamesIn(before)))
        {
            // Copied from an instruktion whose picture hasn't come here yet: then the server has it.
            if (await store.ReadAsync(name, ct) is not { } content) continue;
            await kb.CallApiAsync(async (client, token) =>
            {
                await client.SendPictureAsync(content, token);
                return true;
            }, ct);
        }
    }

    private void OnSynced(object? sender, EventArgs e) => Fetching = Task.Run(() => FetchMissingAsync(_closing.Token));

    private async Task FetchMissingAsync(CancellationToken ct)
    {
        // A sync while the last one's pictures are still coming: this round sees what is left.
        try
        {
            await _fetching.WaitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        try
        {
            var used = kb.Index.Solutions.SelectMany(s => PictureStore.NamesIn(s.Content)).ToHashSet();
            foreach (var name in used.Where(n => !store.Has(n))) await FetchAsync(name, ct);
            store.RemoveUnused(used, DateTime.UtcNow);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The app is closing.
        }
        catch (Exception ex)
        {
            // The next sync goes on with the rest.
            logger.LogWarning(ex, "Fetching pictures stopped");
        }
        finally
        {
            _fetching.Release();
        }
    }

    private async Task<byte[]?> FetchAsync(string name, CancellationToken ct)
    {
        var content = await api.GetPictureAsync(name, ct);
        if (content is null || PictureStore.NameOf(content) != name)
        {
            logger.LogWarning("The server has no picture {Name}", name);
            return null;
        }
        await store.SaveAsync(content, ct);
        return content;
    }

    public void Dispose()
    {
        kb.Synced -= OnSynced;
        _closing.Cancel();
    }
}
