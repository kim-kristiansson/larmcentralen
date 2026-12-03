using System.Net;
using System.Net.Http.Json;
using System.Text;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Validation;
using Larmcentralen.Api.Services.SharePoint;
using Larmcentralen.Application.DTOs;
using Larmcentralen.Application.Interfaces;
using Larmcentralen.Application.Services.SharePoint;
using Larmcentralen.Domain.Entities;
using Larmcentralen.Domain.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Larmcentralen.Api.Tests;

/// <summary>The one-way copy to SharePoint, with the real API and database and a library in memory.</summary>
public sealed class SharePointSyncTests : IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly ApiFactory _factory = new();
    private readonly FakeLibrary _library = new();
    private HttpClient _api = null!;
    private int _area, _unit, _alarm;

    private record Created(int Id);

    public async ValueTask InitializeAsync()
    {
        _api = _factory.ClientWithKey(ApiFactory.AdminKey);
        _area = await PostAsync("api/areas", new { title = "SQ-linjen" });
        _unit = await PostAsync("api/equipment", new { title = "T101", areaId = _area });
        _alarm = await PostAsync("api/alarms", new { title = "Termoelementfel", severity = "Hög", equipmentId = _unit, alarmCode = "M200.0" });
    }

    public async ValueTask DisposeAsync()
    {
        _api.Dispose();
        await _factory.DisposeAsync();
    }

    private async Task<int> PostAsync(string url, object body)
    {
        using var response = await _api.PostAsJsonAsync(url, body, Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<Created>(Ct))!.Id;
    }

    private Task<int> AddAsync(string title = "Byt termoelement", string content = "1. Stäng av")
        => PostAsync("api/solutions", new { title, content, sortOrder = 10, alarmIds = new[] { _alarm } });

    private async Task EditAsync(int id, string title, string content)
        => (await _api.PutAsJsonAsync($"api/solutions/{id}", new { title, content, sortOrder = 10 }, Ct)).EnsureSuccessStatusCode();

    private async Task<SharePointSyncResult> SyncAsync(bool everything = false)
    {
        using var scope = _factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ISharePointDocumentRepository>();
        return await new SharePointSync(repo, _library).RunAsync(everything, Ct);
    }

    private static string Key(int id) => InstructionFile.KeyOf(id);

    [Fact]
    public async Task A_new_instruktion_becomes_a_docx_and_an_md_with_columns_and_then_nothing_more_is_sent()
    {
        var id = await AddAsync();

        Assert.Equal(new SharePointSyncResult(1, 0, 0), await SyncAsync());

        Assert.Equal([$"/{Key(id)} T101 Byt termoelement.docx", $"_md/{Key(id)} T101 Byt termoelement.md"], _library.Paths);
        var md = _library.Files.Single(f => f.Name.EndsWith(".md"));
        Assert.Contains("1. Stäng av", Encoding.UTF8.GetString(md.Content));
        Assert.All(_library.Files, f =>
        {
            Assert.Equal((Key(id), "T101", "SQ-linjen", "M200.0", "Aktiv", 1),
                (f.Columns["LcId"], f.Columns["LcEnheter"], f.Columns["LcAvdelning"], f.Columns["LcKoder"], f.Columns["LcStatus"], f.Columns["LcRevision"]));
        });

        Assert.Equal(new SharePointSyncResult(0, 0, 0), await SyncAsync());
        Assert.Equal(2, _library.Uploads);
    }

    [Fact]
    public async Task An_edit_and_a_renamed_unit_update_the_same_files()
    {
        var id = await AddAsync();
        await SyncAsync();
        var ids = _library.Files.Select(f => f.Id).ToList();

        await EditAsync(id, "Byt givare", "Ny text");
        (await _api.PutAsJsonAsync($"api/equipment/{_unit}", new { title = "T102", areaId = _area }, Ct)).EnsureSuccessStatusCode();
        await SyncAsync();

        Assert.Equal([$"/{Key(id)} T102 Byt givare.docx", $"_md/{Key(id)} T102 Byt givare.md"], _library.Paths);
        Assert.Equal(ids, _library.Files.Select(f => f.Id));
        Assert.All(_library.Files, f => Assert.Equal(2, f.Columns["LcRevision"]));
    }

    [Fact]
    public async Task A_deleted_instruktion_is_moved_to_the_archive()
    {
        var id = await AddAsync();
        await SyncAsync();

        (await _api.DeleteAsync($"api/solutions/{id}", Ct)).EnsureSuccessStatusCode();

        Assert.Equal(new SharePointSyncResult(0, 1, 0), await SyncAsync());
        Assert.All(_library.Paths, p => Assert.StartsWith("_Arkiv/", p));
        Assert.Equal(2, _library.Files.Count);
        Assert.All(_library.Files, f => Assert.Equal("Arkiverad", f.Columns["LcStatus"]));
        Assert.Equal(new SharePointSyncResult(0, 0, 0), await SyncAsync());
    }

    [Fact]
    public async Task The_papperskorg_archives_a_restore_brings_back_and_an_erase_leaves_the_files_in_the_archive()
    {
        var id = await AddAsync();
        await SyncAsync();
        var ids = _library.Files.Select(f => f.Id).ToList();

        async Task<int> BinAsync()
        {
            using var response = await _api.DeleteAsync($"api/equipment/{_unit}", Ct);
            return (await response.Content.ReadFromJsonAsync<Created>(Ct))!.Id;
        }

        var batch = await BinAsync();
        await SyncAsync();
        Assert.All(_library.Paths, p => Assert.StartsWith("_Arkiv/", p));

        (await _api.PostAsync($"api/trash/{batch}/restore", null, Ct)).EnsureSuccessStatusCode();
        await SyncAsync();
        Assert.Equal([$"/{Key(id)} T101 Byt termoelement.docx", $"_md/{Key(id)} T101 Byt termoelement.md"], _library.Paths);
        Assert.Equal(ids, _library.Files.Select(f => f.Id));
        Assert.All(_library.Files, f => Assert.Equal("Aktiv", f.Columns["LcStatus"]));

        batch = await BinAsync();
        (await _api.DeleteAsync($"api/trash/{batch}", Ct)).EnsureSuccessStatusCode();
        await SyncAsync();
        Assert.Equal(2, _library.Files.Count);
        Assert.All(_library.Paths, p => Assert.StartsWith("_Arkiv/", p));
    }

    [Fact]
    public async Task A_problem_with_one_file_does_not_stop_the_others_and_is_tried_again()
    {
        var bad = await AddAsync("Trasig");
        await AddAsync("Hel");
        _library.Fail = name => name.Contains("Trasig") ? new SharePointFileException("Låst.") : null;

        Assert.Equal(new SharePointSyncResult(1, 0, 1), await SyncAsync());
        var status = await _api.GetFromJsonAsync<SharePointStatusDto>("api/sharepoint", Ct);
        Assert.Equal([new SharePointProblemDto(bad, "Låst.")], status!.Problems);

        _library.Fail = null;
        Assert.Equal(new SharePointSyncResult(1, 0, 0), await SyncAsync());
        Assert.Equal(4, _library.Files.Count);
    }

    [Fact]
    public async Task A_round_cut_off_half_way_continues_without_making_a_second_file()
    {
        await AddAsync();
        _library.Fail = name => name.EndsWith(".md") ? new SharePointUnavailableException("Nere.") : null;
        await Assert.ThrowsAsync<SharePointUnavailableException>(() => SyncAsync());
        Assert.Single(_library.Files);

        _library.Fail = null;
        await SyncAsync();

        Assert.Equal(2, _library.Files.Count);
    }

    [Fact]
    public async Task Files_the_database_has_lost_track_of_are_found_by_their_number()
    {
        var id = await AddAsync();
        _library.Put("", $"{Key(id)} T101 Gammal rubrik.docx");
        _library.Put("_Arkiv", $"{Key(id)} T101 Gammal rubrik.md");

        await SyncAsync();

        Assert.Equal([$"/{Key(id)} T101 Byt termoelement.docx", $"_md/{Key(id)} T101 Byt termoelement.md"], _library.Paths);
    }

    [Fact]
    public async Task A_file_removed_by_hand_is_uploaded_again_by_synka_om_allt()
    {
        await AddAsync();
        await SyncAsync();
        _library.Files.RemoveAll(f => f.Name.EndsWith(".docx"));

        Assert.Equal(new SharePointSyncResult(0, 0, 0), await SyncAsync());
        Assert.Equal(new SharePointSyncResult(1, 0, 0), await SyncAsync(everything: true));

        Assert.Equal(2, _library.Files.Count);
        Assert.All(_library.Files, f => Assert.Equal(1, f.Columns["LcRevision"])); // the text is the same version
    }

    [Fact]
    public async Task Another_library_gets_everything_and_the_old_one_is_left_alone()
    {
        await AddAsync();
        await SyncAsync();
        var old = _library.Files.ToList();
        _library.Files.Clear();
        _library.DriveId = "another";

        Assert.Equal(new SharePointSyncResult(1, 0, 0), await SyncAsync());

        Assert.Equal(2, _library.Files.Count);
        Assert.Empty(_library.Files.Select(f => f.Id).Intersect(old.Select(f => f.Id)));
    }

    [Fact]
    public async Task Without_settings_the_sync_is_off_and_says_so()
    {
        var status = await _api.GetFromJsonAsync<SharePointStatusDto>("api/sharepoint", Ct);
        using var sync = await _api.PostAsync("api/sharepoint/sync", null, Ct);
        using var reader = _factory.ClientWithKey(ApiFactory.ReadKey);
        using var forbidden = await reader.GetAsync("api/sharepoint", Ct);

        Assert.Equal("SharePoint är inte inställt.", status!.Off);
        Assert.Equal(HttpStatusCode.Conflict, sync.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public void A_database_in_the_temp_folder_never_reaches_sharepoint()
    {
        var options = new SharePointOptions { TenantId = "t", ClientId = "c", CertificateThumbprint = "p", DriveId = "d" };
        var temp = Path.GetTempPath();

        Assert.NotNull(options.WhyOff(Path.Combine(temp, "larm-demo", "larmcentralen.db"), temp));
        Assert.Null(options.WhyOff(Path.Combine(Path.GetPathRoot(temp)!, "larm", "larmcentralen.db"), temp));
        options.Enabled = false;
        Assert.NotNull(options.WhyOff(Path.Combine(Path.GetPathRoot(temp)!, "larm", "larmcentralen.db"), temp));
    }

    [Theory]
    [InlineData("Fel: \"A/B\" <test> 50% #1?", "INS-00042 T101 Fel A B test 50 1")]
    [InlineData("Byt säkring.", "INS-00042 T101 Byt säkring")]
    [InlineData("", "INS-00042 T101")]
    public void File_names_only_have_characters_sharepoint_takes(string title, string expected)
        => Assert.Equal(expected, File(title, "").Name);

    [Fact]
    public void Long_titles_are_cut_in_file_names_and_columns()
    {
        var file = File(new string('å', 300), "");

        Assert.Equal(100, file.Name.Length);
        Assert.Equal(255, ((string)file.Columns(1)["Title"]!).Length);
    }

    [Fact]
    public void The_word_file_is_valid_and_has_everything_the_editor_can_write()
    {
        const string markdown = """
            ## Felsökning

            Kontrollera **först** att *ugnen* är ~~av~~ i `manuellt` läge.\
            Se [manualen](https://example.com/m.pdf) och [larmet](/larm/12).

            > [!CAUTION]
            > Het yta!
            >
            > - Handskar

            > [!WARNING]
            > Bryt strömmen.

            > [!NOTE]
            > Vänta 10 minuter.

            > Citat

            3. Öppna skåpet
               - Mät spänningen

                 Mer om mätningen
            4. Stäng skåpet

            - [x] Klart
            - [ ] Kvar

            ![Skåp](https://example.com/skap.png)

            | Givare | Värde |
            | :- | -: |
            | TE-101 | 4–20 |

            ```
            RESET 1
            START
            ```

            ---

            <b>inte html</b> &amp; slut
            """;

        using var word = WordprocessingDocument.Open(new MemoryStream(InstructionDocx.Create(File("Byt \u0001givare", markdown))), false);

        Assert.Empty(new OpenXmlValidator().Validate(word, Ct).Select(e => $"{e.Path?.XPath}: {e.Description}"));
        var body = word.MainDocumentPart!.Document!.Body!;
        var styles = body.Descendants<DocumentFormat.OpenXml.Wordprocessing.ParagraphStyleId>().Select(s => s.Val!.Value).ToHashSet();
        Assert.Superset(new HashSet<string?> { "Title", "Heading2", "Fara", "Varning", "Info", "Quote", "Kod", "ListParagraph" }, styles);
        foreach (var text in new[] { "Byt givare", "Het yta!", "Handskar", "Vänta 10 minuter.", "Mer om mätningen", "☒ Klart", "☐ Kvar", "Bild: Skåp", "TE-101", "RESET 1", "<b>inte html</b> & slut", "larmet" })
            Assert.Contains(text, body.InnerText);
        Assert.Equal(["https://example.com/m.pdf", "https://example.com/skap.png"],
            word.MainDocumentPart.HyperlinkRelationships.Select(h => h.Uri.ToString()).Order());
    }

    private static InstructionFile File(string title, string content) => new(new Solution
    {
        Id = 42,
        Title = title,
        Content = content,
        Alarms = [new Alarm { Equipment = new Equipment { Title = "T101", Area = new Area { Title = "SQ" } } }]
    });

    private sealed class FakeFile(string id, string folder, string name)
    {
        public string Id { get; } = id;
        public string Folder { get; set; } = folder;
        public string Name { get; set; } = name;
        public byte[] Content { get; set; } = [];
        public Dictionary<string, object?> Columns { get; } = [];
    }

    private sealed class FakeLibrary : ISharePointLibrary
    {
        private int _next;
        public string DriveId { get; set; } = "drive";
        public List<FakeFile> Files { get; } = [];
        public int Uploads { get; private set; }
        public Func<string, Exception?>? Fail { get; set; }
        public List<string> Paths => Files.Select(f => $"{f.Folder}/{f.Name}").ToList();

        public FakeFile Put(string folder, string name)
        {
            var file = new FakeFile($"item{++_next}", folder, name);
            Files.Add(file);
            return file;
        }

        public Task<SharePointFolders> GetFoldersAsync(CancellationToken ct) => Task.FromResult(new SharePointFolders("", "_md", "_Arkiv"));

        public Task<List<SharePointFile>> ListFilesAsync(string folderId, CancellationToken ct)
            => Task.FromResult(Files.Where(f => f.Folder == folderId).Select(f => new SharePointFile(f.Id, f.Name)).ToList());

        public Task<string> UploadNewAsync(string folderId, string name, byte[] content, CancellationToken ct)
        {
            if (Fail?.Invoke(name) is { } error) throw error;
            Uploads++;
            var file = Put(folderId, name);
            file.Content = content;
            return Task.FromResult(file.Id);
        }

        public Task<bool> UpdateAsync(string itemId, byte[] content, CancellationToken ct)
        {
            if (Files.FirstOrDefault(f => f.Id == itemId) is not { } file) return Task.FromResult(false);
            Uploads++;
            file.Content = content;
            return Task.FromResult(true);
        }

        public Task<bool> MoveAsync(string itemId, string folderId, string? name, CancellationToken ct)
        {
            if (Files.FirstOrDefault(f => f.Id == itemId) is not { } file) return Task.FromResult(false);
            file.Folder = folderId;
            file.Name = name ?? file.Name;
            return Task.FromResult(true);
        }

        public Task SetColumnsAsync(string itemId, IReadOnlyDictionary<string, object?> columns, CancellationToken ct)
        {
            var file = Files.Single(f => f.Id == itemId);
            foreach (var (name, value) in columns) file.Columns[name] = value;
            return Task.CompletedTask;
        }
    }
}

/// <summary>What goes over the wire to Microsoft Graph, and what the answers turn into.</summary>
public sealed class GraphSharePointLibraryTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Graph(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("Bearer token", request.Headers.Authorization?.ToString());
            var body = request.Content is null ? "" : " " + await request.Content.ReadAsStringAsync(ct);
            Calls.Add($"{request.Method} {request.RequestUri!.AbsoluteUri.Replace("https://graph.microsoft.com/v1.0/drives/b%211/", "")}{body}");
            return answer(request);
        }
    }

    private static HttpResponseMessage Answer(HttpStatusCode status, string json = "{}")
        => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static GraphSharePointLibrary Library(Graph graph) => new(
        new HttpClient(new NeverDeleteHandler { InnerHandler = graph }),
        Options.Create(new SharePointOptions { DriveId = "b!1" }), _ => Task.FromResult("token"));

    [Fact]
    public async Task Missing_folders_are_created_and_files_go_by_id()
    {
        var graph = new Graph(r => r.Method == HttpMethod.Get && r.RequestUri!.AbsolutePath.EndsWith("_Arkiv")
            ? Answer(HttpStatusCode.NotFound)
            : Answer(HttpStatusCode.OK, r.Method == HttpMethod.Post ? """{"id":"new"}""" : """{"id":"x"}"""));
        var library = Library(graph);

        Assert.Equal(new SharePointFolders("x", "x", "new"), await library.GetFoldersAsync(Ct));
        await library.UploadNewAsync("x", "INS-00001 Å b.md", "hej"u8.ToArray(), Ct);
        Assert.True(await library.UpdateAsync("f", "hej"u8.ToArray(), Ct));
        Assert.True(await library.MoveAsync("f", "x", "n.md", Ct));
        await library.SetColumnsAsync("f", new Dictionary<string, object?> { ["LcRevision"] = 2 }, Ct);

        Assert.Equal(
        [
            "GET root?$select=id",
            "GET root:/_md?$select=id",
            "GET root:/_Arkiv?$select=id",
            """POST items/x/children {"name":"_Arkiv","folder":{},"@microsoft.graph.conflictBehavior":"fail"}""",
            "PUT items/x:/INS-00001%20%C3%85%20b.md:/content hej",
            "PUT items/f/content hej",
            """PATCH items/f {"parentReference":{"id":"x"},"name":"n.md"}""",
            """PATCH items/f/listItem/fields {"LcRevision":2}"""
        ], graph.Calls);
    }

    [Fact]
    public async Task Listing_follows_the_pages_and_skips_folders()
    {
        var graph = new Graph(r => Answer(HttpStatusCode.OK, r.RequestUri!.Query.Contains("page2")
            ? """{"value":[{"id":"2","name":"b.md","file":{}}]}"""
            : """{"value":[{"id":"1","name":"a.md","file":{}},{"id":"d","name":"_md"}],"@odata.nextLink":"https://graph.microsoft.com/v1.0/drives/b!1/items/x/children?page2"}"""));

        Assert.Equal([new SharePointFile("1", "a.md"), new SharePointFile("2", "b.md")], await Library(graph).ListFilesAsync("x", Ct));
    }

    [Fact]
    public async Task The_token_is_never_sent_to_another_address()
    {
        var graph = new Graph(_ => Answer(HttpStatusCode.OK, """{"value":[],"@odata.nextLink":"https://example.com/next"}"""));

        await Assert.ThrowsAsync<SharePointUnavailableException>(() => Library(graph).ListFilesAsync("x", Ct));
        Assert.Single(graph.Calls);
    }

    [Fact]
    public async Task A_missing_file_is_false_and_lost_access_stops_the_round()
    {
        Assert.False(await Library(new Graph(_ => Answer(HttpStatusCode.NotFound))).MoveAsync("f", "x", null, Ct));
        await Assert.ThrowsAsync<SharePointUnavailableException>(
            () => Library(new Graph(_ => Answer(HttpStatusCode.Forbidden))).MoveAsync("f", "x", null, Ct));
        await Assert.ThrowsAsync<SharePointFileException>(
            () => Library(new Graph(_ => Answer(HttpStatusCode.Locked))).UpdateAsync("f", [], Ct));
    }

    [Fact]
    public async Task Throttling_says_how_long_to_wait()
    {
        var graph = new Graph(_ =>
        {
            var response = Answer(HttpStatusCode.TooManyRequests);
            response.Headers.Add("Retry-After", "42");
            return response;
        });

        var ex = await Assert.ThrowsAsync<SharePointUnavailableException>(() => Library(graph).GetFoldersAsync(Ct));
        Assert.Equal(TimeSpan.FromSeconds(42), ex.RetryAfter);
    }

    [Theory]
    [InlineData("DELETE", "https://graph.microsoft.com/v1.0/drives/b!1/items/f")]
    [InlineData("POST", "https://graph.microsoft.com/v1.0/drives/b!1/items/f/permanentDelete")]
    public async Task Nothing_is_ever_deleted(string method, string url)
    {
        var graph = new Graph(_ => Answer(HttpStatusCode.NoContent));
        using var http = new HttpClient(new NeverDeleteHandler { InnerHandler = graph });

        await Assert.ThrowsAsync<InvalidOperationException>(() => http.SendAsync(new HttpRequestMessage(new HttpMethod(method), url), Ct));
        Assert.Empty(graph.Calls);
    }
}
