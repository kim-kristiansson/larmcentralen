using Larmcentralen.Client.Core.Api;
using Larmcentralen.Client.Core.Models;
using Larmcentralen.Client.Core.Storage;
using Microsoft.Extensions.Logging;

namespace Larmcentralen.Client.Core.Sync;

/// <summary>
/// The latest alarms that came in by SMS, for the Aviseringar page. Fetched from the API after every sync and when
/// the page asks (it refreshes while it is shown), and kept in the local store, so the page shows the last ones it
/// got when offline. Read only: nothing here changes the server.
/// </summary>
public sealed class AlarmFeed(KnowledgeBase kb, LarmApiClient api, LocalStore store, ILogger<AlarmFeed> logger) : IDisposable
{
    /// <summary>How many are fetched and kept.</summary>
    public const int Count = 50;

    private readonly SemaphoreSlim _lock = new(1, 1);
    private bool _initialized;

    /// <summary>Raised on the thread that made the change. UI components must marshal with InvokeAsync.</summary>
    public event EventHandler? Changed;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<AlarmEvent> Events { get; private set; } = [];

    /// <summary>When <see cref="Events"/> came from the server; null when never.</summary>
    public DateTimeOffset? FetchedAt { get; private set; }

    /// <summary>True when the last try didn't reach the server, so <see cref="Events"/> may be old.</summary>
    public bool LastRefreshFailed { get; private set; }

    /// <summary>Loads the kept copy. Call after <see cref="KnowledgeBase.InitializeAsync"/> (which opens the store).</summary>
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_initialized) return;
        (Events, FetchedAt) = await store.LoadAlarmEventsAsync(ct);
        _initialized = true;
        kb.Synced += OnSynced;
        RaiseChanged();
    }

    /// <summary>Fetches the latest from the API and keeps them. False offline or when the server didn't answer.</summary>
    public async Task<bool> RefreshAsync(CancellationToken ct = default)
    {
        if (!kb.IsOnline)
        {
            SetFailed(true);
            return false;
        }

        await _lock.WaitAsync(ct);
        try
        {
            var page = await api.GetLatestAlarmEventsAsync(Count, ct);
            var events = page.Events.OrderByDescending(e => e.Id).ToList();
            var at = DateTimeOffset.UtcNow;
            await store.ReplaceAlarmEventsAsync(events, at, ct);
            Events = events;
            FetchedAt = at;
            LastRefreshFailed = false;
            RaiseChanged();
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // KnowledgeBase's health check tells the status bar when the server is gone; here the page only says
            // that it shows the kept copy.
            logger.LogWarning(ex, "Fetching the latest alarm events failed");
            SetFailed(true);
            return false;
        }
        finally
        {
            _lock.Release();
        }
    }

    private void OnSynced(object? sender, EventArgs e) => _ = RefreshAsync();

    private void SetFailed(bool failed)
    {
        if (LastRefreshFailed == failed) return;
        LastRefreshFailed = failed;
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "An AlarmFeed.Changed handler failed");
        }
    }

    public void Dispose()
    {
        kb.Synced -= OnSynced;
        _lock.Dispose();
    }
}
