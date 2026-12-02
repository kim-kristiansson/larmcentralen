using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Larmcentralen.Api.Tests;

/// <summary>Votes, synpunkter and förslag from operators, and the admin's review, through the real API.</summary>
public sealed class FeedbackTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private record Created(int Id);
    private record Approved(int SolutionId);
    private record Solution(int Id, string Title, string? Content, List<int> AlarmIds);
    private record Suggestion(int Id, string Kind, string Status, int AlarmId, int? SolutionId, string Title, string? Content,
        string? Note, string? AuthorName, string? RejectReason, int? ResultingSolutionId);
    private record Review(int SolutionId, int? AlarmId, string Title, DateTime Since, int Yes, int No, int Feedback, int UnreadFeedback,
        int PendingSuggestions, bool NeedsReview);
    private record FeedbackItem(int Id, int? AlarmId, string? Reason, string? Text, string CreatedOn, bool IsRead);
    private record ReviewDetail(List<Review> Units, List<FeedbackItem> Feedback, List<Suggestion> PendingSuggestions);
    private record Counts(int PendingSuggestions, int NeedsReview);
    private record Alarm(int Id, int EquipmentId);

    private HttpClient Admin() => factory.ClientWithKey(ApiFactory.AdminKey);
    private HttpClient Reader() => factory.ClientWithKey(ApiFactory.ReadKey);

    /// <summary>Two furnaces with the same alarm, and one instruktion shared by both.</summary>
    private static async Task<(int A1, int A2, int Solution)> SeedAsync(HttpClient admin)
    {
        var area = await PostAsync(admin, "api/areas", new { title = $"Area {Guid.NewGuid():N}" });
        var t1 = await PostAsync(admin, "api/equipment", new { title = "T101", areaId = area, equipmentType = "Härdugn" });
        var t2 = await PostAsync(admin, "api/equipment", new { title = "T102", areaId = area, equipmentType = "Härdugn" });
        var a1 = await PostAsync(admin, "api/alarms", new { title = "Kylvatten", alarmCode = "M200.1", severity = "Hög", equipmentId = t1 });
        var a2 = await PostAsync(admin, "api/alarms", new { title = "Kylvatten", alarmCode = "M200.1", severity = "Hög", equipmentId = t2 });
        var s = await PostAsync(admin, "api/solutions", new { title = "Rensa filtret", content = "1. Stäng KV-1.", sortOrder = 10, alarmIds = new[] { a1, a2 } });
        return (a1, a2, s);
    }

    private static async Task<int> PostAsync(HttpClient c, string url, object body)
    {
        using var response = await c.PostAsJsonAsync(url, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<Created>(Json, Ct))!.Id;
    }

    private static async Task<HttpStatusCode> SendAsync(HttpClient c, string url, object? body)
    {
        using var response = await c.PostAsJsonAsync(url, body, Ct);
        return response.StatusCode;
    }

    private static async Task VoteAsync(HttpClient c, int solution, int alarm, bool helped, int times = 1)
    {
        for (var i = 0; i < times; i++)
            Assert.Equal(HttpStatusCode.NoContent, await SendAsync(c, $"api/solutions/{solution}/votes", new { helped, alarmId = alarm }));
    }

    /// <summary>The instruktion on one larm, from its detail.</summary>
    private static async Task<Review> ReviewOfAsync(HttpClient admin, int solution, int alarm)
        => Assert.Single((await admin.GetFromJsonAsync<ReviewDetail>($"api/feedback/solutions/{solution}", Json, Ct))!.Units, u => u.AlarmId == alarm);

    [Fact]
    public async Task Read_key_can_vote_send_a_synpunkt_and_suggest()
    {
        using var admin = Admin();
        using var reader = Reader();
        var (a1, _, s) = await SeedAsync(admin);

        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(reader, $"api/solutions/{s}/votes", new { helped = false, alarmId = a1 }));
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(reader, $"api/solutions/{s}/feedback", new { reason = "Unclear", text = "Var är KV-1?", alarmId = a1 }));
        Assert.Equal(HttpStatusCode.Created, await SendAsync(reader, "api/suggestions",
            new { kind = "Change", alarmId = a1, solutionId = s, content = "1. Stäng KV-1 bakom luckan.", note = "Var ventilen sitter", authorName = "Anna" }));
        Assert.Equal(HttpStatusCode.Created, await SendAsync(reader, "api/suggestions",
            new { kind = "New", alarmId = a1, title = "Kontrollera pumpen", content = "1. Lyssna på pumpen." }));
    }

    [Fact]
    public async Task Admin_key_can_suggest_too_and_the_forslag_waits_in_the_same_queue()
    {
        using var admin = Admin();
        var (a1, _, s) = await SeedAsync(admin);

        var change = await PostAsync(admin, "api/suggestions", new { kind = "Change", alarmId = a1, solutionId = s, content = "1. Stäng KV-1 försiktigt." });
        var created = await PostAsync(admin, "api/suggestions", new { kind = "New", alarmId = a1, title = "Kontrollera pumpen", content = "1. Lyssna på pumpen." });

        var pending = (await admin.GetFromJsonAsync<List<Suggestion>>("api/suggestions?status=Pending", Json, Ct))!;
        Assert.Contains(pending, p => p.Id == change);
        Assert.Contains(pending, p => p.Id == created);
        // There is no identity to check, so whoever reviews may approve their own förslag.
        using var approved = await admin.PostAsync($"api/suggestions/{created}/approve", null, Ct);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
    }

    [Theory]
    [InlineData("GET", "api/suggestions")]
    [InlineData("GET", "api/suggestions/1")]
    [InlineData("POST", "api/suggestions/1/approve")]
    [InlineData("POST", "api/suggestions/1/reject")]
    [InlineData("GET", "api/feedback/solutions")]
    [InlineData("GET", "api/feedback/solutions/1")]
    [InlineData("POST", "api/feedback/solutions/1/read")]
    [InlineData("GET", "api/feedback/counts")]
    public async Task Read_key_cannot_review(string method, string url)
    {
        using var reader = Reader();

        var response = await reader.SendAsync(new HttpRequestMessage(new HttpMethod(method), url) { Content = JsonContent.Create(new { }) }, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("api/solutions/1/votes")]
    [InlineData("api/solutions/1/feedback")]
    [InlineData("api/suggestions")]
    public async Task Without_a_key_nothing_can_be_sent(string url)
    {
        using var anonymous = factory.ClientWithKey(null);

        Assert.Equal(HttpStatusCode.Unauthorized, await SendAsync(anonymous, url, new { helped = true }));
    }

    [Fact]
    public async Task Synpunkt_and_suggestion_are_checked()
    {
        using var admin = Admin();
        using var reader = Reader();
        var (a1, _, s) = await SeedAsync(admin);

        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(reader, $"api/solutions/{s}/feedback", new { alarmId = a1 }));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(reader, $"api/solutions/{s}/feedback", new { reason = "Nonsense", alarmId = a1 }));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(reader, $"api/solutions/{s}/feedback", new { reason = "2", alarmId = a1 }));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(reader, $"api/solutions/{s}/feedback", new { text = new string('x', 1001), alarmId = a1 }));
        Assert.Equal(HttpStatusCode.NotFound, await SendAsync(reader, "api/solutions/987654/votes", new { helped = true, alarmId = a1 }));
        // The larm is required, and the instruktion must be on it.
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(reader, $"api/solutions/{s}/votes", new { helped = true }));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(reader, $"api/solutions/{s}/feedback", new { reason = "Unclear" }));
        var other = await PostAsync(admin, "api/alarms", new { title = "Annat", alarmCode = "M300.0", severity = "Låg",
            equipmentId = (await admin.GetFromJsonAsync<Alarm>($"api/alarms/{a1}", Json, Ct))!.EquipmentId });
        Assert.Equal(HttpStatusCode.NotFound, await SendAsync(reader, $"api/solutions/{s}/votes", new { helped = true, alarmId = other }));
        Assert.Equal(HttpStatusCode.NotFound, await SendAsync(reader, $"api/solutions/{s}/feedback", new { reason = "Unclear", alarmId = other }));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(reader, "api/suggestions", new { kind = "New", alarmId = a1, content = "text" }));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(reader, "api/suggestions", new { kind = "New", alarmId = a1, title = "x" }));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(reader, "api/suggestions", new { kind = "Other", alarmId = a1, title = "x", content = "y" }));
        Assert.Equal(HttpStatusCode.BadRequest, await SendAsync(reader, "api/suggestions",
            new { kind = "New", alarmId = a1, title = "x", content = "y", authorName = new string('a', 101) }));
        Assert.Equal(HttpStatusCode.NotFound, await SendAsync(reader, "api/suggestions", new { kind = "Change", alarmId = a1, solutionId = 987654, content = "y" }));
        Assert.Equal(HttpStatusCode.NotFound, await SendAsync(reader, "api/suggestions", new { kind = "New", alarmId = 987654, title = "x", content = "y" }));
    }

    [Fact]
    public async Task Approving_a_new_instruktion_adds_it_to_the_larm()
    {
        using var admin = Admin();
        using var reader = Reader();
        var (a1, _, _) = await SeedAsync(admin);
        var id = await PostAsync(reader, "api/suggestions", new { kind = "New", alarmId = a1, title = "Kontrollera pumpen", content = "1. Lyssna.", authorName = "Jonas" });

        var pending = await admin.GetFromJsonAsync<List<Suggestion>>("api/suggestions?status=Pending", Json, Ct);
        var listed = Assert.Single(pending!, x => x.Id == id);
        Assert.Equal(("New", "Jonas"), (listed.Kind, listed.AuthorName));

        using var response = await admin.PostAsync($"api/suggestions/{id}/approve", null, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var solutionId = (await response.Content.ReadFromJsonAsync<Approved>(Json, Ct))!.SolutionId;

        var onAlarm = await admin.GetFromJsonAsync<List<Solution>>($"api/solutions/by-alarm/{a1}", Json, Ct);
        var created = Assert.Single(onAlarm!, x => x.Id == solutionId);
        Assert.Equal(("Kontrollera pumpen", "1. Lyssna."), (created.Title, created.Content));
        Assert.Equal([a1], created.AlarmIds);
        var done = await admin.GetFromJsonAsync<Suggestion>($"api/suggestions/{id}", Json, Ct);
        Assert.Equal(("Approved", (int?)solutionId), (done!.Status, done.ResultingSolutionId));

        // Reviewed once: a second approve or a reject is refused.
        using var again = await admin.PostAsync($"api/suggestions/{id}/approve", null, Ct);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, await SendAsync(admin, $"api/suggestions/{id}/reject", new { reason = "x" }));
    }

    [Fact]
    public async Task Approving_a_change_updates_the_shared_instruktion_with_the_admins_edit()
    {
        using var admin = Admin();
        using var reader = Reader();
        var (a1, a2, s) = await SeedAsync(admin);
        var id = await PostAsync(reader, "api/suggestions", new { kind = "Change", alarmId = a2, solutionId = s, content = "1. Öppna luckan." });

        using var response = await admin.PostAsJsonAsync($"api/suggestions/{id}/approve", new { content = "1. Öppna vänstra luckan." }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var solution = await admin.GetFromJsonAsync<Solution>($"api/solutions/{s}", Json, Ct);
        Assert.Equal(("Rensa filtret", "1. Öppna vänstra luckan."), (solution!.Title, solution.Content));
        Assert.Equal([a1, a2], solution.AlarmIds);
    }

    [Fact]
    public async Task Rejecting_keeps_the_instruktion_and_the_reason()
    {
        using var admin = Admin();
        using var reader = Reader();
        var (a1, _, s) = await SeedAsync(admin);
        var id = await PostAsync(reader, "api/suggestions", new { kind = "Change", alarmId = a1, solutionId = s, content = "Fel." });

        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(admin, $"api/suggestions/{id}/reject", new { reason = "Stämmer inte" }));

        var rejected = await admin.GetFromJsonAsync<List<Suggestion>>("api/suggestions?status=Rejected", Json, Ct);
        Assert.Equal("Stämmer inte", Assert.Single(rejected!, x => x.Id == id).RejectReason);
        Assert.Equal("1. Stäng KV-1.", (await admin.GetFromJsonAsync<Solution>($"api/solutions/{s}", Json, Ct))!.Content);
    }

    [Fact]
    public async Task Needs_review_from_three_nej_and_more_nej_than_ja_and_the_count_restarts_after_an_edit()
    {
        using var admin = Admin();
        using var reader = Reader();
        var (a1, a2, s) = await SeedAsync(admin);

        await VoteAsync(reader, s, a1, helped: false, times: 2);
        Assert.False((await ReviewOfAsync(admin, s, a1)).NeedsReview);
        await VoteAsync(reader, s, a1, helped: false);
        await VoteAsync(reader, s, a1, helped: true);
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(reader, $"api/solutions/{s}/feedback", new { reason = "MissingStep", alarmId = a1 }));

        var review = await ReviewOfAsync(admin, s, a1);
        Assert.Equal((1, 3, 1, true), (review.Yes, review.No, review.Feedback, review.NeedsReview));
        var list = await admin.GetFromJsonAsync<List<Review>>("api/feedback/solutions", Json, Ct);
        Assert.Contains(list!, r => r.SolutionId == s && r.AlarmId == a1);

        // Linking it to the same larm set again (no new text) keeps the count.
        using (var relink = await admin.PutAsJsonAsync($"api/solutions/{s}",
                   new { title = "Rensa filtret", content = "1. Stäng KV-1.", sortOrder = 20, alarmIds = new[] { a1, a2 } }, Ct))
            Assert.Equal(HttpStatusCode.NoContent, relink.StatusCode);
        Assert.Equal(3, (await ReviewOfAsync(admin, s, a1)).No);

        // A new text starts again from zero.
        using (var edit = await admin.PutAsJsonAsync($"api/solutions/{s}",
                   new { title = "Rensa filtret", content = "1. Stäng KV-1 bakom luckan.", sortOrder = 20 }, Ct))
            Assert.Equal(HttpStatusCode.NoContent, edit.StatusCode);
        var after = await ReviewOfAsync(admin, s, a1);
        Assert.Equal((0, 0, 0, false), (after.Yes, after.No, after.Feedback, after.NeedsReview));
        Assert.DoesNotContain(await admin.GetFromJsonAsync<List<Review>>("api/feedback/solutions", Json, Ct) ?? [], r => r.SolutionId == s);
        Assert.Contains(await admin.GetFromJsonAsync<List<Review>>("api/feedback/solutions?all=true", Json, Ct) ?? [], r => r.SolutionId == s);
    }

    [Fact]
    public async Task A_shared_instruktion_that_fails_on_one_unit_is_listed_for_that_unit_only()
    {
        using var admin = Admin();
        using var reader = Reader();
        var (a1, a2, s) = await SeedAsync(admin);

        // Works on T101, fails on T102. Summed it would be 5 Ja and 3 Nej: no review.
        await VoteAsync(reader, s, a1, helped: true, times: 5);
        await VoteAsync(reader, s, a2, helped: false, times: 3);
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(reader, $"api/solutions/{s}/feedback", new { reason = "WrongForUnit", alarmId = a2 }));

        var listed = (await admin.GetFromJsonAsync<List<Review>>("api/feedback/solutions", Json, Ct))!.Where(r => r.SolutionId == s).ToList();
        var row = Assert.Single(listed);
        Assert.Equal((a2, 0, 3, 1, true), (row.AlarmId, row.Yes, row.No, row.Feedback, row.NeedsReview));

        // Alla instruktioner: a row per unit.
        var all = (await admin.GetFromJsonAsync<List<Review>>("api/feedback/solutions?all=true", Json, Ct))!.Where(r => r.SolutionId == s);
        Assert.Equal([(a1, 5, 0, false), (a2, 0, 3, true)],
            all.OrderBy(r => r.AlarmId).Select(r => (r.AlarmId!.Value, r.Yes, r.No, r.NeedsReview)));

        // The detail has both units, and each synpunkt says where it came from.
        var detail = (await admin.GetFromJsonAsync<ReviewDetail>($"api/feedback/solutions/{s}", Json, Ct))!;
        Assert.Equal([a1, a2], detail.Units.Select(u => u.AlarmId!.Value).Order());
        Assert.Equal(a2, Assert.Single(detail.Feedback).AlarmId);
    }

    [Fact]
    public async Task An_own_copy_takes_that_units_answers_with_it()
    {
        using var admin = Admin();
        using var reader = Reader();
        var (a1, a2, s) = await SeedAsync(admin);
        await VoteAsync(reader, s, a1, helped: true, times: 2);
        await VoteAsync(reader, s, a2, helped: false, times: 3);
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(reader, $"api/solutions/{s}/feedback", new { reason = "StepFailed", alarmId = a2 }));

        using var detach = await admin.PostAsync($"api/alarms/{a2}/solutions/{s}/detach", null, Ct);
        Assert.Equal(HttpStatusCode.OK, detach.StatusCode);
        var copy = (await detach.Content.ReadFromJsonAsync<Solution>(Json, Ct))!.Id;

        var original = (await admin.GetFromJsonAsync<ReviewDetail>($"api/feedback/solutions/{s}", Json, Ct))!;
        var left = Assert.Single(original.Units);
        Assert.Equal((a1, 2, 0), (left.AlarmId!.Value, left.Yes, left.No));
        Assert.Empty(original.Feedback);

        var moved = await ReviewOfAsync(admin, copy, a2);
        Assert.Equal((0, 3, 1, true), (moved.Yes, moved.No, moved.Feedback, moved.NeedsReview));
    }

    [Fact]
    public async Task Synpunkter_show_the_date_only_and_can_be_marked_read()
    {
        using var admin = Admin();
        using var reader = Reader();
        var (a1, a2, s) = await SeedAsync(admin);
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(reader, $"api/solutions/{s}/feedback", new { reason = "Unclear", text = "Var är KV-1?", alarmId = a1 }));
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(reader, $"api/solutions/{s}/feedback", new { reason = "StepFailed", alarmId = a2 }));

        var raw = await admin.GetStringAsync($"api/feedback/solutions/{s}", Ct);
        var detail = JsonSerializer.Deserialize<ReviewDetail>(raw, Json)!;
        var item = Assert.Single(detail.Feedback, f => f.AlarmId == a1);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", item.CreatedOn);
        Assert.Equal(("Unclear", "Var är KV-1?", false), (item.Reason, item.Text, item.IsRead));
        Assert.Equal(1, detail.Units.Single(u => u.AlarmId == a1).UnreadFeedback);

        // Read for one unit: the other unit's synpunkt stays unread.
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(admin, $"api/feedback/solutions/{s}/read?alarmId={a1}", null));
        var read = (await admin.GetFromJsonAsync<ReviewDetail>($"api/feedback/solutions/{s}", Json, Ct))!;
        Assert.True(read.Feedback.Single(f => f.AlarmId == a1).IsRead);
        Assert.False(read.Feedback.Single(f => f.AlarmId == a2).IsRead);

        // Without a larm: all of them.
        Assert.Equal(HttpStatusCode.NoContent, await SendAsync(admin, $"api/feedback/solutions/{s}/read", null));
        var all = (await admin.GetFromJsonAsync<ReviewDetail>($"api/feedback/solutions/{s}", Json, Ct))!;
        Assert.All(all.Feedback, f => Assert.True(f.IsRead));
        Assert.All(all.Units, u => Assert.Equal(0, u.UnreadFeedback));
    }

    [Fact]
    public async Task Counts_for_the_admin_menu()
    {
        using var admin = Admin();
        using var reader = Reader();
        var (a1, _, s) = await SeedAsync(admin);
        var before = (await admin.GetFromJsonAsync<Counts>("api/feedback/counts", Json, Ct))!;

        await PostAsync(reader, "api/suggestions", new { kind = "New", alarmId = a1, title = "Ny", content = "1. Gör så." });
        await VoteAsync(reader, s, a1, helped: false, times: 3);

        var after = (await admin.GetFromJsonAsync<Counts>("api/feedback/counts", Json, Ct))!;
        Assert.Equal(before.PendingSuggestions + 1, after.PendingSuggestions);
        Assert.Equal(before.NeedsReview + 1, after.NeedsReview);
    }

    [Fact]
    public async Task The_sync_carries_no_votes_or_feedback()
    {
        using var admin = Admin();
        using var reader = Reader();
        var (a1, _, s) = await SeedAsync(admin);
        await VoteAsync(reader, s, a1, helped: false, times: 3);

        var sync = await reader.GetStringAsync("api/sync", Ct);

        Assert.DoesNotContain("helped", sync, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("vote", sync, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("suggestion", sync, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Sending_is_rate_limited()
    {
        await using var limited = new ApiFactory();
        limited.Settings["RateLimits:ContributePerMinute"] = "2";
        using var admin = limited.ClientWithKey(ApiFactory.AdminKey);
        using var reader = limited.ClientWithKey(ApiFactory.ReadKey);
        var (a1, _, s) = await SeedAsync(admin);

        await VoteAsync(reader, s, a1, helped: true, times: 2);

        Assert.Equal(HttpStatusCode.TooManyRequests, await SendAsync(reader, $"api/solutions/{s}/votes", new { helped = true, alarmId = a1 }));
        // Admin work isn't limited.
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("api/feedback/counts", Ct)).StatusCode);
    }
}
