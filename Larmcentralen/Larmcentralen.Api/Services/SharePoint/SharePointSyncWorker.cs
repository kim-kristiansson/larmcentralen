using Larmcentralen.Application.Interfaces;
using Larmcentralen.Application.Services.SharePoint;
using Microsoft.Extensions.Options;

namespace Larmcentralen.Api.Services.SharePoint;

/// <summary>How the sync is doing since the API started, and the way to ask for a round.</summary>
public sealed class SharePointSyncState
{
    private readonly SemaphoreSlim _wake = new(0, 1);
    private int _everything;

    /// <summary>Why the sync is off (Swedish), or null when it is on. Decided once, at start-up.</summary>
    public string? Off { get; init; }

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
    IOptions<SharePointOptions> options,
    SharePointSyncState state,
    ILogger<SharePointSyncWorker> logger) : BackgroundService
{
    /// <summary>Several changes in a row go in one round.</summary>
    private static readonly TimeSpan Gather = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxPause = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (state.Off is not null)
        {
            logger.LogInformation("The SharePoint sync is off: {Reason}", state.Off);
            return;
        }
        var interval = TimeSpan.FromSeconds(Math.Max(60, options.Value.IntervalSeconds));
        try
        {
            while (true)
            {
                var pause = await RunOnceAsync(stoppingToken);
                // SharePoint asked us to wait: a change in the app doesn't shorten that.
                if (pause > TimeSpan.Zero) await Task.Delay(pause < MaxPause ? pause : MaxPause, stoppingToken);
                else await state.WaitAsync(interval, stoppingToken);
                await Task.Delay(Gather, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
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
            state.LibraryUrl ??= await scope.ServiceProvider.GetRequiredService<GraphSharePointLibrary>().GetWebUrlAsync(ct);
            state.Error = null;
            state.LastOkAt = DateTime.UtcNow;
            if (result != new SharePointSyncResult(0, 0, 0))
                logger.LogInformation("SharePoint: {Uploaded} uploaded, {Archived} archived, {Failed} failed", result.Uploaded, result.Archived, result.Failed);
            return TimeSpan.Zero;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The SharePoint sync stopped");
            state.Error = ex is SharePointUnavailableException ? ex.Message : "Synken stannade på grund av ett oväntat fel. Se serverns logg.";
            if (everything) state.KeepEverything(); // the next round starts it over
            return (ex as SharePointUnavailableException)?.RetryAfter ?? TimeSpan.Zero;
        }
        finally
        {
            state.LastRunAt = DateTime.UtcNow;
            state.Running = false;
        }
    }
}
