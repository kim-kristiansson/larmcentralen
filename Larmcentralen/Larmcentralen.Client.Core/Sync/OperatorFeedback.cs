using System.Globalization;
using System.Net;
using System.Text.Json;
using Larmcentralen.Client.Core.Api;
using Larmcentralen.Client.Core.Models;
using Larmcentralen.Client.Core.Storage;
using Microsoft.Extensions.Logging;

namespace Larmcentralen.Client.Core.Sync;

/// <summary>What happened to something the operator sent.</summary>
public enum SendOutcome
{
    /// <summary>The server has it.</summary>
    Sent,
    /// <summary>The server couldn't be reached: it is kept on this PC and sent after the next successful sync.</summary>
    Saved
}

/// <summary>
/// What operators send about the instruktioner: "Hjälpte instruktionen?" Ja/Nej, a synpunkt after Nej, and förslag. Any
/// key may send them. Without a connection they go to the local outbox and are sent after the next successful sync
/// (which also runs when the live connection comes back). Nothing identifies the person or the PC; this PC only
/// remembers which instruktioner it answered today (per larm), to show "Tack!". Also keeps the förslag editor's drafts, and for
/// admins the badge counts of the Från operatörerna menu.
/// </summary>
public sealed class OperatorFeedback(
    KnowledgeBase kb,
    LarmApiClient api,
    LocalStore store,
    INetworkStatus network,
    ILogger<OperatorFeedback> logger,
    TimeProvider? time = null) : IDisposable
{
    private const string AnsweredSetting = "AnsweredToday";
    private const string DraftSettingPrefix = "SuggestionDraft:";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly SemaphoreSlim _flushLock = new(1, 1);
    private readonly HashSet<string> _answered = [];
    private DateOnly _answeredOn;
    private bool _initialized;

    /// <summary>Raised on the thread that made the change. UI components must marshal with InvokeAsync.</summary>
    public event EventHandler? Changed;

    /// <summary>How many are waiting in the outbox.</summary>
    public int PendingCount { get; private set; }

    /// <summary>Admins only: förslag waiting and instruktioner that need review. Null until fetched.</summary>
    public FeedbackCounts? AdminCounts { get; private set; }

    /// <summary>Loads what is kept. Call after <see cref="KnowledgeBase.InitializeAsync"/> (which opens the store).</summary>
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_initialized) return;
        await LoadAnsweredAsync(ct);
        PendingCount = (await store.LoadOutboxAsync(ct)).Count;
        _initialized = true;
        kb.Synced += OnSynced;
        RaiseChanged();
    }

    public static string VotePath(int solutionId) => $"api/solutions/{solutionId}/votes";
    public static string FeedbackPath(int solutionId) => $"api/solutions/{solutionId}/feedback";
    public const string SuggestionPath = "api/suggestions";

    /// <summary>
    /// "Hjälpte instruktionen?" Ja (true) or Nej (false), on the larm page <paramref name="alarmId"/>: answers are counted
    /// per larm (so per enhet), since a shared instruktion can work on one unit and not on another.
    /// </summary>
    public async Task<SendOutcome> VoteAsync(int alarmId, int solutionId, bool helped, CancellationToken ct = default)
    {
        var outcome = await SendAsync(VotePath(solutionId), new { helped, alarmId }, ct);
        await MarkAnsweredAsync(alarmId, solutionId, ct);
        return outcome;
    }

    /// <summary>A synpunkt after Nej on the larm page <paramref name="alarmId"/>: one of <see cref="FeedbackReasons"/> and/or a text.</summary>
    public async Task<SendOutcome> SendFeedbackAsync(int alarmId, int solutionId, string? reason, string? text, CancellationToken ct = default)
        => await SendAsync(FeedbackPath(solutionId), new { reason, text = string.IsNullOrWhiteSpace(text) ? null : text.Trim(), alarmId }, ct);

    public Task<SendOutcome> SuggestAsync(SuggestionRequest request, CancellationToken ct = default)
        => SendAsync(SuggestionPath, request, ct);

    /// <summary>
    /// True when this PC answered "Hjälpte instruktionen?" for it on this larm today (shows "Tack!" instead of the
    /// question). The same shared instruktion on another unit still asks.
    /// </summary>
    public bool AnsweredToday(int alarmId, int solutionId)
    {
        RollOverDay();
        return _answered.Contains(AnsweredKey(alarmId, solutionId));
    }

    /// <summary>
    /// Sends now when the server answers; otherwise keeps it in the outbox. A refusal that will never pass (a 4xx such
    /// as a deleted instruktion or a too long text) is thrown as <see cref="ApiException"/> instead.
    /// </summary>
    private async Task<SendOutcome> SendAsync(string path, object body, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(body, Json);
        if (network.HasNetwork && kb.IsOnline)
        {
            try
            {
                // Older items first, so the server gets them in the order they were written.
                if (PendingCount > 0) await FlushAsync(ct);
                if (PendingCount == 0)
                {
                    await api.PostJsonAsync(path, json, ct);
                    return SendOutcome.Sent;
                }
            }
            catch (Exception ex) when (IsWorthRetrying(ex, ct))
            {
                logger.LogInformation(ex, "Could not send {Path} now; keeping it in the outbox", path);
            }
        }
        await store.AddToOutboxAsync(path, json, _time.GetUtcNow(), ct);
        PendingCount++;
        RaiseChanged();
        return SendOutcome.Saved;
    }

    /// <summary>
    /// Sends what is waiting, oldest first. Stops at the first that can't be sent now (the rest wait for the next
    /// sync); drops one the server refuses for good. Returns how many were sent.
    /// </summary>
    public async Task<int> FlushAsync(CancellationToken ct = default)
    {
        await _flushLock.WaitAsync(ct);
        var sent = 0;
        try
        {
            var items = await store.LoadOutboxAsync(ct);
            foreach (var item in items)
            {
                try
                {
                    await api.PostJsonAsync(item.Path, item.Body, ct);
                    sent++;
                }
                catch (Exception ex) when (IsWorthRetrying(ex, ct))
                {
                    logger.LogInformation(ex, "Outbox: {Path} not sent, trying again after the next sync", item.Path);
                    break;
                }
                catch (ApiException ex)
                {
                    // 400/404: it will never pass (the instruktion was deleted, say). Don't block the rest.
                    logger.LogWarning(ex, "Outbox: the server refused {Path}; dropped", item.Path);
                }
                await store.RemoveFromOutboxAsync(item.Id, ct);
            }
            PendingCount = (await store.LoadOutboxAsync(ct)).Count;
        }
        finally
        {
            _flushLock.Release();
        }
        if (sent > 0) logger.LogInformation("Outbox: sent {Count}", sent);
        RaiseChanged();
        return sent;
    }

    /// <summary>No answer, a timeout, 429 or a 5xx: try again later. A 4xx otherwise is final.</summary>
    private static bool IsWorthRetrying(Exception ex, CancellationToken ct) => ex switch
    {
        HttpRequestException => true,
        OperationCanceledException => !ct.IsCancellationRequested,
        ApiException api => api.Status == HttpStatusCode.TooManyRequests || (int)api.Status >= 500
                            || api.Status is HttpStatusCode.Unauthorized or HttpStatusCode.RequestTimeout,
        _ => false
    };

    private void OnSynced(object? sender, EventArgs e) => _ = Task.Run(async () =>
    {
        try
        {
            if (PendingCount > 0) await FlushAsync();
            if (kb.CanEdit) await RefreshAdminCountsAsync();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Sending the outbox after a sync failed");
        }
    });

    /// <summary>Fetches the admin badge counts (admins only, needs a connection). Keeps the last ones on failure.</summary>
    public async Task RefreshAdminCountsAsync(CancellationToken ct = default)
    {
        if (!kb.CanEdit || !kb.IsOnline) return;
        try
        {
            AdminCounts = await api.GetFeedbackCountsAsync(ct);
            RaiseChanged();
        }
        catch (Exception ex) when (ex is HttpRequestException or ApiException or TaskCanceledException)
        {
            logger.LogInformation(ex, "Could not fetch the feedback counts");
        }
    }

    // ---- Answered today: only to show "Tack!". Kept as the date and "larm:instruktion" ids, nothing else. ----

    private DateOnly Today => DateOnly.FromDateTime(_time.GetLocalNow().DateTime);

    private async Task LoadAnsweredAsync(CancellationToken ct)
    {
        _answered.Clear();
        _answeredOn = Today;
        var value = await store.GetSettingAsync(AnsweredSetting, ct);
        var parts = value?.Split('|', 2);
        if (parts is not { Length: 2 } || !DateOnly.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var on)
            || on != _answeredOn)
            return;
        // "12:34" (larm:instruktion). A bare number from before answers were per larm is skipped: it just asks again.
        foreach (var key in parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (key.Contains(':')) _answered.Add(key);
    }

    private void RollOverDay()
    {
        if (_answeredOn == Today) return;
        _answered.Clear();
        _answeredOn = Today;
    }

    private static string AnsweredKey(int alarmId, int solutionId)
        => string.Create(CultureInfo.InvariantCulture, $"{alarmId}:{solutionId}");

    private async Task MarkAnsweredAsync(int alarmId, int solutionId, CancellationToken ct)
    {
        RollOverDay();
        _answered.Add(AnsweredKey(alarmId, solutionId));
        await store.SetSettingAsync(AnsweredSetting,
            $"{_answeredOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}|{string.Join(",", _answered.Order(StringComparer.Ordinal))}", ct);
        RaiseChanged();
    }

    // ---- Drafts of the förslag editor. Never the name. ----

    /// <summary>The key of a draft: the larm, and the instruktion for a change ("12:new" or "12:34").</summary>
    public static string DraftKey(int alarmId, int? solutionId)
        => $"{alarmId}:{(solutionId is { } id ? id.ToString(CultureInfo.InvariantCulture) : "new")}";

    public async Task<SuggestionDraft?> LoadDraftAsync(string key, CancellationToken ct = default)
    {
        var json = await store.GetSettingAsync(DraftSettingPrefix + key, ct);
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<SuggestionDraft>(json, Json); }
        catch (JsonException) { return null; }
    }

    public Task SaveDraftAsync(string key, SuggestionDraft draft, CancellationToken ct = default)
        => store.SetSettingAsync(DraftSettingPrefix + key, JsonSerializer.Serialize(draft, Json), ct);

    public Task DeleteDraftAsync(string key, CancellationToken ct = default)
        => store.RemoveSettingAsync(DraftSettingPrefix + key, ct);

    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "An OperatorFeedback.Changed handler failed");
        }
    }

    public void Dispose()
    {
        kb.Synced -= OnSynced;
        _flushLock.Dispose();
    }
}
