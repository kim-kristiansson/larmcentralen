using System.Net;
using System.Net.Http.Json;
using Larmcentralen.Client.Core.Api;
using Larmcentralen.Client.Core.Models;
using Larmcentralen.Client.Core.Storage;
using Larmcentralen.Client.Core.Sync;
using Microsoft.Extensions.Logging.Abstractions;

namespace Larmcentralen.Client.Core.Tests;

/// <summary>
/// "Hjälpte instruktionen?", synpunkter and förslag: sent at once when the server answers, otherwise kept in the local
/// outbox and sent after the next successful sync. Nothing identifies the PC.
/// </summary>
public sealed class OperatorFeedbackTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"larm-feedback-test-{Guid.NewGuid():N}.db");
    private readonly FakeHandler _handler = new();
    private readonly FakeNetwork _network = new();
    private readonly FakeTime _time = new(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero));

    /// <summary>The server is up: snapshot and access answer, posts are accepted.</summary>
    private bool _serverUp = true;

    private (KnowledgeBase Kb, OperatorFeedback Feedback) Create()
    {
        var store = new LocalStore(_dbPath);
        var api = new LarmApiClient(new HttpClient(_handler) { BaseAddress = new Uri("https://api.test/") });
        var kb = new KnowledgeBase(store, api, _network, NullLogger<KnowledgeBase>.Instance);
        _handler.Respond = Respond;
        return (kb, new OperatorFeedback(kb, api, store, _network, NullLogger<OperatorFeedback>.Instance, _time));
    }

    private HttpResponseMessage Respond(HttpRequestMessage request)
    {
        if (!_serverUp) throw new HttpRequestException("server down");
        return request.RequestUri!.AbsolutePath switch
        {
            "/api/me" => JsonResponse(new AccessInfo("User", false)),
            "/api/sync" => JsonResponse(TestData.Snapshot()),
            _ when request.Method == HttpMethod.Post => new HttpResponseMessage(HttpStatusCode.NoContent),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        };
    }

    private List<string> Posts() { lock (_handler.Requests) return _handler.Requests.Where(r => r.StartsWith("POST ")).ToList(); }

    [Fact]
    public async Task Online_a_vote_is_sent_at_once_with_no_device_id()
    {
        var (kb, feedback) = Create();
        await using (kb)
        using (feedback)
        {
            await kb.InitializeAsync(Ct);
            await feedback.InitializeAsync(Ct);

            Assert.Equal(SendOutcome.Sent, await feedback.VoteAsync(100, 10, helped: true, Ct));

            Assert.Equal(["POST api/solutions/10/votes"], Posts());
            Assert.Equal("""{"helped":true,"alarmId":100}""", _handler.Bodies.Single());
            Assert.Equal(0, feedback.PendingCount);
            Assert.True(feedback.AnsweredToday(100, 10));
        }
    }

    [Fact]
    public async Task Offline_everything_waits_in_the_outbox_and_goes_in_order_after_the_next_sync()
    {
        var (kb, feedback) = Create();
        await using (kb)
        using (feedback)
        {
            await kb.InitializeAsync(Ct);
            await feedback.InitializeAsync(Ct);
            _network.HasNetwork = false;

            Assert.Equal(SendOutcome.Saved, await feedback.VoteAsync(100, 10, helped: false, Ct));
            Assert.Equal(SendOutcome.Saved, await feedback.SendFeedbackAsync(100, 10, FeedbackReasons.Unclear, " Var är KV-1? ", Ct));
            Assert.Equal(SendOutcome.Saved, await feedback.SuggestAsync(
                new SuggestionRequest(SuggestionKinds.Change, 100, 10, null, "1. Öppna luckan.", null, "Anna"), Ct));

            Assert.Empty(Posts());
            Assert.Equal(3, feedback.PendingCount);
            Assert.True(feedback.AnsweredToday(100, 10));
        }

        // The app is restarted: the outbox is still there, and the next successful sync sends it.
        _network.HasNetwork = true;
        var (kb2, feedback2) = Create();
        await using (kb2)
        using (feedback2)
        {
            await kb2.InitializeAsync(Ct);
            await feedback2.InitializeAsync(Ct);
            Assert.Equal(3, feedback2.PendingCount);

            var flushed = WaitForChange(feedback2, () => feedback2.PendingCount == 0);
            Assert.True(await kb2.SyncAsync(Ct));
            await flushed;

            Assert.Equal(["POST api/solutions/10/votes", "POST api/solutions/10/feedback", "POST api/suggestions"], Posts());
            // The larm page they were sent from goes with them, also after waiting in the outbox.
            Assert.Equal(100, System.Text.Json.JsonDocument.Parse(_handler.Bodies[0]).RootElement.GetProperty("alarmId").GetInt32());
            Assert.Equal(100, System.Text.Json.JsonDocument.Parse(_handler.Bodies[1]).RootElement.GetProperty("alarmId").GetInt32());
            Assert.Equal("Var är KV-1?", System.Text.Json.JsonDocument.Parse(_handler.Bodies[1]).RootElement.GetProperty("text").GetString());
            Assert.Equal("Anna", System.Text.Json.JsonDocument.Parse(_handler.Bodies[2]).RootElement.GetProperty("authorName").GetString());
            Assert.Empty(await new LocalStore(_dbPath).LoadOutboxAsync(Ct));
        }
    }

    [Fact]
    public async Task A_server_that_does_not_answer_keeps_it_for_later_and_a_refusal_is_dropped()
    {
        var (kb, feedback) = Create();
        await using (kb)
        using (feedback)
        {
            await kb.InitializeAsync(Ct);
            await feedback.InitializeAsync(Ct);

            _serverUp = false;
            Assert.Equal(SendOutcome.Saved, await feedback.VoteAsync(100, 10, helped: true, Ct));
            Assert.Equal(SendOutcome.Saved, await feedback.VoteAsync(100, 99, helped: true, Ct));
            Assert.Equal(2, feedback.PendingCount);

            // Back up, but instruktion 99 has been deleted since: that one is dropped, the other is sent.
            _serverUp = true;
            _handler.Override = r => r.RequestUri!.AbsolutePath == "/api/solutions/99/votes" ? new HttpResponseMessage(HttpStatusCode.NotFound) : null;
            Assert.Equal(1, await feedback.FlushAsync(Ct));

            Assert.Equal(0, feedback.PendingCount);
        }
    }

    [Fact]
    public async Task Sending_online_with_something_waiting_sends_the_older_first()
    {
        var (kb, feedback) = Create();
        await using (kb)
        using (feedback)
        {
            await kb.InitializeAsync(Ct);
            await feedback.InitializeAsync(Ct);
            _network.HasNetwork = false;
            await feedback.VoteAsync(100, 10, helped: false, Ct);
            _network.HasNetwork = true;

            Assert.Equal(SendOutcome.Sent, await feedback.VoteAsync(100, 11, helped: true, Ct));

            Assert.Equal(["POST api/solutions/10/votes", "POST api/solutions/11/votes"], Posts());
        }
    }

    [Fact]
    public async Task Answered_today_is_forgotten_the_next_day()
    {
        var (kb, feedback) = Create();
        await using (kb)
        using (feedback)
        {
            await kb.InitializeAsync(Ct);
            await feedback.InitializeAsync(Ct);
            await feedback.VoteAsync(100, 10, helped: true, Ct);
            Assert.True(feedback.AnsweredToday(100, 10));
            Assert.False(feedback.AnsweredToday(100, 11));
            // The same shared instruktion on another unit still asks.
            Assert.False(feedback.AnsweredToday(101, 10));

            _time.Now = _time.Now.AddDays(1);

            Assert.False(feedback.AnsweredToday(100, 10));
        }
    }

    [Fact]
    public async Task Drafts_are_kept_per_larm_and_instruktion()
    {
        var (kb, feedback) = Create();
        await using (kb)
        using (feedback)
        {
            await kb.InitializeAsync(Ct);
            await feedback.InitializeAsync(Ct);
            var key = OperatorFeedback.DraftKey(100, 10);

            await feedback.SaveDraftAsync(key, new SuggestionDraft(null, "1. Öppna luckan.", "Lade till luckan"), Ct);

            Assert.Equal(new SuggestionDraft(null, "1. Öppna luckan.", "Lade till luckan"), await feedback.LoadDraftAsync(key, Ct));
            Assert.Null(await feedback.LoadDraftAsync(OperatorFeedback.DraftKey(100, null), Ct));
            await feedback.DeleteDraftAsync(key, Ct);
            Assert.Null(await feedback.LoadDraftAsync(key, Ct));
        }
    }

    private static async Task WaitForChange(OperatorFeedback feedback, Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!done() && DateTime.UtcNow < deadline) await Task.Delay(20);
        Assert.True(done());
    }

    private static HttpResponseMessage JsonResponse<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _dbPath, _dbPath + "-wal", _dbPath + "-shm" })
            if (File.Exists(file)) File.Delete(file);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, HttpResponseMessage> Respond { get; set; } = _ => new HttpResponseMessage(HttpStatusCode.OK);
        /// <summary>Answers instead of <see cref="Respond"/> when it returns a response.</summary>
        public Func<HttpRequestMessage, HttpResponseMessage?> Override { get; set; } = _ => null;
        public List<string> Requests { get; } = [];
        public List<string> Bodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Requests) Requests.Add($"{request.Method} {request.RequestUri!.PathAndQuery.TrimStart('/')}");
            var response = Override(request) ?? Respond(request);
            if (request.Method == HttpMethod.Post && response.IsSuccessStatusCode && request.Content is not null)
            {
                var body = await request.Content.ReadAsStringAsync(ct);
                lock (Bodies) Bodies.Add(body);
            }
            return response;
        }
    }

    private sealed class FakeNetwork : INetworkStatus
    {
        public bool HasNetwork { get; set; } = true;
        public event EventHandler? Changed { add { } remove { } }
    }

    private sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
