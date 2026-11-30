using Larmcentralen.Client.Core.Api;
using Larmcentralen.Client.Core.Models;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;

namespace Larmcentralen.Client.Core.Sync;

/// <summary>
/// The live connection to the API's hub (hubs/larm), so the app hears at once when an alarm came in or the knowledge
/// base changed, instead of at its next poll. It only listens: on "an alarm came in" it refreshes the incoming alarms
/// (<see cref="AlarmFeed"/>), on "the data changed" it runs the normal sync (<see cref="KnowledgeBase.SyncAsync"/>).
/// Every time it connects or reconnects it syncs too, so whatever happened while it was away is caught up. Nothing
/// comes over the connection but those taps: reading and offline work exactly as without it, and the 5-minute sync
/// stays as a safety net. It keeps trying to connect for as long as the app runs.
/// </summary>
public sealed class LiveUpdates : IAsyncDisposable
{
    /// <summary>The hub's path on the API, and the two events it sends (see the API's LarmHub).</summary>
    public const string HubPath = "hubs/larm";
    public const string AlarmReceivedEvent = "AlarmReceived";
    public const string DataChangedEvent = "DataChanged";

    private readonly KnowledgeBase _kb;
    private readonly AlarmFeed _feed;
    private readonly ILogger<LiveUpdates> _logger;
    private readonly HubConnection _connection;
    private readonly CancellationTokenSource _stop = new();
    private Task? _connectLoop;
    private bool _started;

    public LiveUpdates(KnowledgeBase kb, AlarmFeed feed, ApiClientOptions options, ILogger<LiveUpdates> logger)
        : this(kb, feed, options, logger, null)
    {
    }

    /// <summary><paramref name="configure"/> lets tests reach an in-memory server.</summary>
    internal LiveUpdates(KnowledgeBase kb, AlarmFeed feed, ApiClientOptions options, ILogger<LiveUpdates> logger,
        Action<HttpConnectionOptions>? configure)
    {
        _kb = kb;
        _feed = feed;
        _logger = logger;
        _connection = new HubConnectionBuilder()
            .WithUrl(new Uri(options.BaseAddress, HubPath), o =>
            {
                // The key goes in the header, as for every other call: never in the URL, where proxy logs keep it.
                if (!string.IsNullOrWhiteSpace(options.ApiKey))
                    o.Headers[ServiceCollectionExtensions.ApiKeyHeader] = options.ApiKey;
                configure?.Invoke(o);
            })
            .WithAutomaticReconnect(new RetryForever())
            .Build();

        _connection.On<AlarmEvent>(AlarmReceivedEvent, OnAlarmReceivedAsync);
        _connection.On(DataChangedEvent, OnDataChangedAsync);
        _connection.Reconnecting += _ =>
        {
            _logger.LogInformation("Live connection lost, reconnecting");
            RaiseChanged();
            return Task.CompletedTask;
        };
        _connection.Reconnected += _ => OnConnectedAsync();
        _connection.Closed += _ =>
        {
            RaiseChanged();
            // Only after Stop, or when the server ends it for good: start over unless the app is closing.
            if (!_stop.IsCancellationRequested) _connectLoop = ConnectLoopAsync(_stop.Token);
            return Task.CompletedTask;
        };
    }

    /// <summary>Raised when the connection comes or goes, on any thread. UI components must marshal with InvokeAsync.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised when the API says an alarm came in, before the incoming alarms are refreshed.</summary>
    public event EventHandler<AlarmEvent>? AlarmReceived;

    /// <summary>True while the app hears the API live. When false, pages poll as before.</summary>
    public bool IsConnected => _connection.State == HubConnectionState.Connected;

    /// <summary>Starts connecting in the background and keeps trying. Call once, after <see cref="AlarmFeed.InitializeAsync"/>.</summary>
    public void Start()
    {
        if (_started) return;
        _started = true;
        _connectLoop = ConnectLoopAsync(_stop.Token);
    }

    /// <summary>Waits until connected (for tests). False when <paramref name="timeout"/> passes first.</summary>
    internal async Task<bool> WaitUntilConnectedAsync(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (!IsConnected && DateTime.UtcNow < until) await Task.Delay(50);
        return IsConnected;
    }

    /// <summary>The first connection, and again after the server closed it: tries until it is in.</summary>
    private async Task ConnectLoopAsync(CancellationToken ct)
    {
        for (var attempt = 0; !ct.IsCancellationRequested; attempt++)
        {
            try
            {
                await _connection.StartAsync(ct);
                _logger.LogInformation("Live connection to the API is up");
                await OnConnectedAsync();
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (InvalidOperationException) when (_connection.State != HubConnectionState.Disconnected)
            {
                return; // Already connecting or connected (a reconnect got there first).
            }
            catch (Exception ex)
            {
                // Offline, the server is down or the key is wrong: KnowledgeBase tells the user. Here, just try again.
                _logger.LogDebug(ex, "Live connection failed (attempt {Attempt})", attempt + 1);
            }

            try { await Task.Delay(RetryForever.Delay(attempt), ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Connected or reconnected: catch up on what was missed meanwhile.</summary>
    internal async Task OnConnectedAsync()
    {
        RaiseChanged();
        try
        {
            await _kb.SyncAsync(_stop.Token);
        }
        catch (OperationCanceledException)
        {
            // Closing.
        }
    }

    internal async Task OnDataChangedAsync()
    {
        try
        {
            await _kb.SyncAsync(_stop.Token);
        }
        catch (OperationCanceledException)
        {
            // Closing.
        }
    }

    internal async Task OnAlarmReceivedAsync(AlarmEvent alarm)
    {
        try
        {
            AlarmReceived?.Invoke(this, alarm);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "A LiveUpdates.AlarmReceived handler failed");
        }

        try
        {
            await _feed.RefreshAsync(_stop.Token);
        }
        catch (OperationCanceledException)
        {
            // Closing.
        }
    }

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "A LiveUpdates.Changed handler failed");
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try
        {
            if (_connectLoop is not null) await _connectLoop;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Live connection loop ended with an error");
        }
        await _connection.DisposeAsync();
        _stop.Dispose();
    }

    /// <summary>Reconnects soon at first, then every 30 seconds for as long as it takes.</summary>
    internal sealed class RetryForever : IRetryPolicy
    {
        private static readonly TimeSpan[] Steps =
            [TimeSpan.Zero, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)];

        public static TimeSpan Delay(long attempt) => attempt < Steps.Length ? Steps[attempt] : TimeSpan.FromSeconds(30);

        public TimeSpan? NextRetryDelay(RetryContext retryContext) => Delay(retryContext.PreviousRetryCount);
    }
}
