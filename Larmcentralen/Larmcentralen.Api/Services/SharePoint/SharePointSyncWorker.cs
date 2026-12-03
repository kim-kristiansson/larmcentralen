using Larmcentralen.Application.Interfaces;
using Larmcentralen.Application.Services.SharePoint;

namespace Larmcentralen.Api.Services.SharePoint;

/// <summary>How the sync is doing since the API started, and the way to ask for a round.</summary>
public sealed class SharePointSyncState(SharePointConnection connection)
{
    private readonly SemaphoreSlim _wake = new(0, 1);
    private int _everything;
    private CancellationTokenSource _connection = new();

    /// <summary>Why the sync is off (Swedish), or null when it is on.</summary>
    public string? Off => connection.Off;

    public bool Running { get; set; }
    public DateTime? LastRunAt { get; set; }
    public DateTime? LastOkAt { get; set; }

    /// <summary>Why the last round stopped (Swedish), or null.</summary>
    public string? Error { get; set; }
    public string? LibraryUrl { get; set; }

    /// <summary>Something was changed in the app, or an admin asked: run soon. Never waits, and does nothing when the sync is off.</summary>
    public void Request(bool everything = false)
    {
        if (Off is not null) return;
        if (everything) Interlocked.Exchange(ref _everything, 1);
        try { _wake.Release(); }
        catch (SemaphoreFullException) { } // already asked for
    }

    /// <summary>Cancelled when the connection is changed or turned on or off: a round under way stops.</summary>
    internal CancellationToken Connection => _connection.Token;

    internal void ConnectionChanged()
    {
        var old = Interlocked.Exchange(ref _connection, new CancellationTokenSource());
        LastRunAt = LastOkAt = null;
        Error = LibraryUrl = null;
        old.Cancel();
    }

    internal bool TakeEverything() => Interlocked.Exchange(ref _everything, 0) == 1;
    internal void KeepEverything() => Interlocked.Exchange(ref _everything, 1);
    internal Task WaitAsync(TimeSpan atMost, CancellationToken ct) => _wake.WaitAsync(atMost, ct);
}

/// <summary>
/// Runs <see cref="SharePointSync"/> in the background: at start-up, shortly after a change in the app and every
/// <see cref="SharePointOptions.IntervalSeconds"/>. Saving in the app never waits for SharePoint and never fails because
/// of it.
/// </summary>
public sealed class SharePointSyncWorker(
    IServiceScopeFactory scopes,
    SharePointConnection connection,
    SharePointSyncState state,
    ILogger<SharePointSyncWorker> logger) : BackgroundService
{
    /// <summary>Several changes in a row go in one round.</summary>
    private static readonly TimeSpan Gather = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxPause = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            // Taken before the connection is read, so a change in between isn't missed.
            var changed = state.Connection;
            using var either = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, changed);
            try
            {
                if (state.Off is { } reason)
                {
                    logger.LogInformation("The SharePoint sync is off: {Reason}", reason);
                    await Task.Delay(Timeout.Infinite, either.Token);
                }
                await RunAsync(either.Token);
            }
            catch (Exception) when (either.IsCancellationRequested) { } // stopping, or on to the new connection
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(60, connection.Current.IntervalSeconds));
        while (true)
        {
            var pause = await RunOnceAsync(ct);
            // SharePoint asked us to wait: a change in the app doesn't shorten that.
            if (pause > TimeSpan.Zero) await Task.Delay(pause < MaxPause ? pause : MaxPause, ct);
            else await state.WaitAsync(interval, ct);
            await Task.Delay(Gather, ct);
        }
    }

    /// <summary>One round. Returns how long SharePoint asked us to stay away (zero when it didn't).</summary>
    private async Task<TimeSpan> RunOnceAsync(CancellationToken ct)
    {
        var everything = state.TakeEverything();
        state.Running = true;
        try
        {
            using var scope = scopes.CreateScope();
            var result = await scope.ServiceProvider.GetRequiredService<SharePointSync>().RunAsync(everything, ct);
            var url = state.LibraryUrl ?? await scope.ServiceProvider.GetRequiredService<GraphSharePointLibrary>().GetWebUrlAsync(ct);
            ct.ThrowIfCancellationRequested();
            state.LibraryUrl = url;
            state.Error = null;
            state.LastRunAt = state.LastOkAt = DateTime.UtcNow;
            if (result != new SharePointSyncResult(0, 0, 0))
                logger.LogInformation("SharePoint: {Uploaded} uploaded, {Archived} archived, {Failed} failed", result.Uploaded, result.Archived, result.Failed);
            return TimeSpan.Zero;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The SharePoint sync stopped");
            state.LastRunAt = DateTime.UtcNow;
            state.Error = ex is SharePointUnavailableException ? ex.Message : "Synken stannade på grund av ett oväntat fel. Se serverns logg.";
            if (everything) state.KeepEverything(); // the next round starts it over
            return (ex as SharePointUnavailableException)?.RetryAfter ?? TimeSpan.Zero;
        }
        finally
        {
            state.Running = false;
        }
    }
}
