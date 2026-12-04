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

    private Task<int> AddAsync(string title = "Byt termoelement", string content = "1. Stäng av", params int[] alarms)
        => PostAsync("api/solutions", new { title, content, sortOrder = 10, alarmIds = alarms.Length > 0 ? alarms : [_alarm] });

    /// <summary>The same larm on another unit.</summary>
    private async Task<int> AddUnitAsync(string unit, int? area = null, string title = "Termoelementfel", string code = "M200.0")
        => await PostAsync("api/alarms", new
        {
            title, severity = "Hög", alarmCode = code,
            equipmentId = await PostAsync("api/equipment", new { title = unit, areaId = area ?? _area })
        });

    private async Task RenameUnitAsync(string title)
        => (await _api.PutAsJsonAsync($"api/equipment/{_unit}", new { title, areaId = _area }, Ct)).EnsureSuccessStatusCode();

    private async Task EditAsync(int id, string title, string content)
        => (await _api.PutAsJsonAsync($"api/solutions/{id}", new { title, content, sortOrder = 10 }, Ct)).EnsureSuccessStatusCode();

    private async Task<SharePointSyncResult> SyncAsync(bool everything = false)
    {
        using var scope = _factory.Services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<ISharePointDocumentRepository>();
        return await new SharePointSync(repo, _library).RunAsync(everything, Ct);
    }

    private static string Key(int id) => InstructionFile.KeyOf(id);
    private const string Docx = "SQ-linjen/T101/T101 M200.0 Termoelementfel.docx";
    private static string Md(int id, string title = "Byt termoelement") => $"_Arkiv/_md/{Key(id)} {title}.md";

    [Fact]
    public async Task A_new_instruktion_becomes_a_docx_in_its_units_folder_and_an_md_and_then_nothing_more_is_sent()
    {
        var id = await AddAsync();

        Assert.Equal(new SharePointSyncResult(2, 0, 0), await SyncAsync());

        Assert.Equal([Docx, Md(id)], _library.Paths);
        var md = _library.Files.Single(f => f.Name.EndsWith(".md"));
        Assert.Contains("1. Stäng av", Encoding.UTF8.GetString(md.Content));
        Assert.Null(md.Columns["LcStatus"]);
        var docx = _library.Files.Single(f => f.Name.EndsWith(".docx"));
        Assert.Equal(("T101 M200.0 Termoelementfel", "Byt termoelement", $"{Key(id)}-{_alarm}", "T101", "SQ-linjen", "M200.0", "Aktiv", 1),
            (docx.Columns["Title"], docx.Columns["LcInstruktion"], docx.Columns["LcId"], docx.Columns["LcEnheter"], docx.Columns["LcAvdelning"],
                docx.Columns["LcKoder"], docx.Columns["LcStatus"], docx.Columns["LcRevision"]));

        Assert.Equal(new SharePointSyncResult(0, 0, 0), await SyncAsync());
        Assert.Equal(2, _library.Uploads);
    }

    [Fact]
    public async Task A_shared_instruktion_lies_in_every_units_folder_and_says_which_the_others_are()
    {
        var other = await AddUnitAsync("W2", code: "M200.6");
        var id = await AddAsync(alarms: [_alarm, other]);

        await SyncAsync();

        Assert.Equal([Docx, "SQ-linjen/W2/W2 M200.6 Termoelementfel.docx", Md(id)], _library.Paths);
        Assert.Equal(["W2 M200.6", "T101 M200.0"], _library.Files.Take(2).Select(f => f.Columns["LcGallerAven"]));

        (await _api.DeleteAsync($"api/alarms/{other}", Ct)).EnsureSuccessStatusCode();
        await SyncAsync();

        Assert.Equal([Docx, $"_Arkiv/W2 M200.6 Termoelementfel ({Key(id)}-{other}).docx", Md(id)], _library.Paths);
        Assert.Null(_library.Files[0].Columns["LcGallerAven"]);
        Assert.Contains(_library.Folders, f => f.Name.StartsWith("W2 (tom mapp") && f.Folder == "_Arkiv");
    }

    [Fact]
    public async Task Several_instruktioner_on_a_larm_have_their_titles_in_the_names_and_the_same_title_the_number()
    {
        var a = await AddAsync("Byt givare");
        var b = await AddAsync("Mät kabeln");
        var c = await AddAsync("Mät kabeln");

        Assert.Equal(new SharePointSyncResult(6, 0, 0), await SyncAsync());

        const string start = "SQ-linjen/T101/T101 M200.0 Termoelementfel - ";
        Assert.Equal(
            new[] { start + "Byt givare.docx", $"{start}Mät kabeln ({Key(b)}-{_alarm}).docx", $"{start}Mät kabeln ({Key(c)}-{_alarm}).docx" }.Order(),
            _library.Paths.Where(p => p.EndsWith(".docx")).Order());

        // Down to one again, and it takes the short name.
        foreach (var id in new[] { b, c }) (await _api.DeleteAsync($"api/solutions/{id}", Ct)).EnsureSuccessStatusCode();
        await SyncAsync();
        Assert.Contains(Docx, _library.Paths);
        Assert.Contains(Md(a, "Byt givare"), _library.Paths);
    }

    [Fact]
    public async Task An_edit_and_a_renamed_unit_update_the_same_files_and_folders()
    {
        var id = await AddAsync();
        await SyncAsync();
        var ids = _library.Files.Select(f => f.Id).ToList();
        var folders = _library.Folders.Select(f => f.Id).ToList();

        await EditAsync(id, "Byt givare", "Ny text");
        await RenameUnitAsync("T102");
        await SyncAsync();

        Assert.Equal(["SQ-linjen/T102/T102 M200.0 Termoelementfel.docx", Md(id, "Byt givare")], _library.Paths);
        Assert.Equal(ids, _library.Files.Select(f => f.Id));
        Assert.Equal(folders, _library.Folders.Select(f => f.Id));
        Assert.All(_library.Files, f => Assert.Equal(2, f.Columns["LcRevision"]));
    }

    [Fact]
    public async Task When_the_columns_are_missing_the_file_is_sent_once_and_only_the_columns_are_tried_again()
    {
        await AddAsync();
        _library.ColumnsMissing = true;
        Assert.Equal(new SharePointSyncResult(0, 0, 2), await SyncAsync());
        Assert.Equal(new SharePointSyncResult(0, 0, 2), await SyncAsync());
        Assert.Equal(2, _library.Uploads);

        _library.ColumnsMissing = false;
        Assert.Equal(new SharePointSyncResult(2, 0, 0), await SyncAsync());
        Assert.Equal(2, _library.Uploads);
        Assert.All(_library.Files, f => Assert.Equal(1, f.Columns["LcRevision"]));
    }

    [Fact]
    public async Task A_picture_is_in_the_docx_and_once_in_the_folder_bilder_beside_the_md()
    {
        using var sent = await _api.PostAsync("api/pictures", new ByteArrayContent(PictureTests.Png()), Ct);
        sent.EnsureSuccessStatusCode();
        var name = Picture.NameOf(PictureTests.Png())!;
        var id = await AddAsync(content: $"1. Stäng av\n\n   ![Brytaren](bilder/{name})");

        Assert.Equal(new SharePointSyncResult(2, 0, 0), await SyncAsync());

        Assert.Equal(PictureTests.Png(), _library.Files.Single(f => f.Name == name).Content);
        Assert.Contains($"_Arkiv/_md/bilder/{name}", _library.Paths);
        using (var word = WordprocessingDocument.Open(new MemoryStream(_library.Files.Single(f => f.Name.EndsWith(".docx")).Content), false))
            Assert.Single(word.MainDocumentPart!.ImageParts);

        var uploads = _library.Uploads;
        await EditAsync(id, "Byt termoelement", $"1. Bryt strömmen\n\n   ![Brytaren](bilder/{name})");
        await SyncAsync();
        Assert.Equal(uploads + 2, _library.Uploads);
    }

    [Fact]
    public async Task A_deleted_instruktion_is_moved_to_the_archive()
    {
        var id = await AddAsync();
        await SyncAsync();

        (await _api.DeleteAsync($"api/solutions/{id}", Ct)).EnsureSuccessStatusCode();

        Assert.Equal(new SharePointSyncResult(0, 2, 0), await SyncAsync());
        Assert.Equal([$"_Arkiv/T101 M200.0 Termoelementfel ({Key(id)}-{_alarm}).docx", $"_Arkiv/{Key(id)} Byt termoelement.md"], _library.Paths);
        Assert.All(_library.Folders, f => Assert.Equal("_Arkiv", f.Folder)); // nothing is left but _Arkiv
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
        Assert.Equal([Docx, Md(id)], _library.Paths);
        Assert.Equal(ids, _library.Files.Select(f => f.Id));
        Assert.All(_library.Files, f => Assert.Equal(f.Name.EndsWith(".md") ? null : "Aktiv", f.Columns["LcStatus"]));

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

        Assert.Equal(new SharePointSyncResult(2, 0, 2), await SyncAsync());
        var status = await _api.GetFromJsonAsync<SharePointStatusDto>("api/sharepoint", Ct);
        Assert.Equal([new SharePointProblemDto(bad, "Låst.")], status!.Problems); // once, though it is two files
        Assert.Equal(1, status.Synced);

        _library.Fail = null;
        Assert.Equal(new SharePointSyncResult(2, 0, 0), await SyncAsync());
        Assert.Equal(4, _library.Files.Count);
    }

    [Fact]
    public async Task An_instruktion_whose_files_have_different_problems_is_listed_once()
    {
        var id = await AddAsync();
        _library.Fail = name => name.EndsWith(".docx") ? new SharePointFileException("Låst.") : null;
        _library.ColumnsMissing = true;
        await SyncAsync();

        var status = await _api.GetFromJsonAsync<SharePointStatusDto>("api/sharepoint", Ct);

        Assert.Equal([new SharePointProblemDto(id, "Kolumner saknas. Låst.")], status!.Problems);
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
    public async Task Folders_and_files_the_database_has_lost_track_of_are_used_again()
    {
        var id = await AddAsync();
        var folder = await _library.GetOrCreateFolderAsync(await _library.GetOrCreateFolderAsync("", "SQ-linjen", Ct), "T101", Ct);
        await _library.UploadNewAsync(folder, "T101 M200.0 Termoelementfel.docx", [], Ct);

        await SyncAsync();

        Assert.Equal([Docx, Md(id)], _library.Paths);
        Assert.Equal(2, _library.Folders.Count);
    }

    [Fact]
    public async Task A_file_removed_by_hand_is_uploaded_again_by_synka_om_allt()
    {
        await AddAsync();
        await SyncAsync();
        _library.Files.RemoveAll(f => f.Name.EndsWith(".docx"));

        Assert.Equal(new SharePointSyncResult(0, 0, 0), await SyncAsync());
        Assert.Equal(new SharePointSyncResult(2, 0, 0), await SyncAsync(everything: true));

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
        _library.Folders.Clear();
        _library.DriveId = "another";

        Assert.Equal(new SharePointSyncResult(2, 0, 0), await SyncAsync());

        Assert.Equal(2, _library.Files.Count);
        Assert.Empty(_library.Files.Select(f => f.Id).Intersect(old.Select(f => f.Id)));
    }

    [Fact]
    public async Task On_a_test_database_the_sync_is_off_and_says_so()
    {
        var status = await _api.GetFromJsonAsync<SharePointStatusDto>("api/sharepoint", Ct);
        using var sync = await _api.PostAsync("api/sharepoint/sync", null, Ct);
        using var reader = _factory.ClientWithKey(ApiFactory.ReadKey);
        using var forbidden = await reader.GetAsync("api/sharepoint", Ct);

        Assert.Equal("Det här är en testdatabas, så inget skickas till SharePoint.", status!.Off);
        Assert.False(status.CanSetUp);
        Assert.Equal(HttpStatusCode.Conflict, sync.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public void A_database_in_the_temp_folder_never_reaches_sharepoint()
    {
        var temp = Path.GetTempPath();

        Assert.True(SharePointOptions.IsTestDatabase(Path.Combine(temp, "larm-demo", "larmcentralen.db"), temp));
        Assert.False(SharePointOptions.IsTestDatabase(Path.Combine(Path.GetPathRoot(temp)!, "larm", "larmcentralen.db"), temp));
    }

    [Theory]
    [InlineData("Fel: \"A/B\" <test> 50% #1?", "T101 M200.1 Fel A B test 50 1.docx")]
    [InlineData("Byt säkring.", "T101 M200.1 Byt säkring.docx")]
    [InlineData("", "T101 M200.1.docx")]
    public void File_names_only_have_characters_sharepoint_takes(string alarm, string expected)
        => Assert.Equal(expected, File("Titel", "", alarm).Name);

    [Fact]
    public void Folders_have_the_names_of_the_avdelning_and_the_unit()
    {
        var unit = new Equipment { Id = 5, Title = "T104", EquipmentType = "Härdugn", Area = new Area { Title = "_SQ/linan" } };
        var file = InstructionFile.All([new Solution { Id = 1, Title = "x", Alarms = [new Alarm { Id = 1, Title = "y", Equipment = unit }] }])[0];

        Assert.Equal(["SQ linan", "T104"], file.Folders.Select(f => f.Name));
    }

    [Fact]
    public void Long_titles_are_cut_in_file_names_and_columns()
    {
        var file = File(new string('ä', 300), "", new string('å', 300));

        Assert.Equal(125, file.Name.Length);
        Assert.Equal(255, ((string)file.Columns(1)["Title"]!).Length);
        Assert.Equal(255, ((string)file.Columns(1)["LcInstruktion"]!).Length);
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

            ![Plinten till höger](bilder/PICTURE) ![](bilder/PICTURE)

            ![Borta](bilder/0123456789abcdef0123456789abcdef.jpg)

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

        var name = Picture.NameOf(PictureTests.Png())!;
        var file = File("Byt \u0001givare", markdown.Replace("PICTURE", name));
        using var word = WordprocessingDocument.Open(
            new MemoryStream(InstructionDocx.Create(file, new Dictionary<string, byte[]> { [name] = PictureTests.Png() })), false);

        Assert.Empty(new OpenXmlValidator().Validate(word, Ct).Select(e => $"{e.Path?.XPath}: {e.Description}"));
        var body = word.MainDocumentPart!.Document!.Body!;
        var styles = body.Descendants<DocumentFormat.OpenXml.Wordprocessing.ParagraphStyleId>().Select(s => s.Val!.Value).ToHashSet();
        Assert.Superset(new HashSet<string?> { "Title", "Subtitle", "Heading2", "Fara", "Varning", "Info", "Quote", "Kod", "ListParagraph" }, styles);
        foreach (var text in new[] { "T101 M200.1 Hög temperatur", "Byt givare", "INS-00042", "Het yta!", "Handskar", "Vänta 10 minuter.", "Mer om mätningen", "☒ Klart", "☐ Kvar", "Bild: Skåp", "Plinten till höger", "Bild: Borta", "TE-101", "RESET 1", "<b>inte html</b> & slut", "larmet" })
            Assert.Contains(text, body.InnerText);
        Assert.Equal(["https://example.com/m.pdf", "https://example.com/skap.png"],
            word.MainDocumentPart.HyperlinkRelationships.Select(h => h.Uri.ToString()).Order());
        Assert.Equal(2, body.Descendants<DocumentFormat.OpenXml.Wordprocessing.Drawing>().Count());
        Assert.Single(word.MainDocumentPart.ImageParts);
    }

    private static InstructionFile File(string title, string content, string alarm = "Hög temperatur") => InstructionFile.All([new Solution
    {
        Id = 42,
        Title = title,
        Content = content,
        Alarms =
        [
            new Alarm
            {
                Id = 17, Title = alarm, AlarmCode = new AlarmCode { Code = "M200.1" },
                Equipment = new Equipment { Id = 5, Title = "T101", Area = new Area { Id = 1, Title = "SQ" } }
            }
        ]
    }])[0];

    /// <summary>A file or folder. The folder is the id of the one it lies in.</summary>
    private sealed class FakeItem(string id, string folder, string name)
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
        public List<FakeItem> Files { get; } = [];
        public List<FakeItem> Folders { get; } = [];
        public int Uploads { get; private set; }
        public Func<string, Exception?>? Fail { get; set; }
        public bool ColumnsMissing { get; set; }
        public List<string> Paths => Files.Select(f => PathOf(f.Folder) + f.Name).ToList();

        private string PathOf(string folder)
            => Folders.FirstOrDefault(f => f.Id == folder) is { } own ? $"{PathOf(own.Folder)}{own.Name}/" : folder.Length > 0 ? folder + "/" : "";

        private static FakeItem? Named(List<FakeItem> items, string folder, string name)
            => items.FirstOrDefault(f => f.Folder == folder && f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        public Task<SharePointFolders> GetFoldersAsync(CancellationToken ct) => Task.FromResult(new SharePointFolders("", "_Arkiv/_md", "_Arkiv"));

        public Task<string> GetOrCreateFolderAsync(string parentId, string name, CancellationToken ct)
        {
            if (Named(Folders, parentId, name) is not { } folder) Folders.Add(folder = new FakeItem($"folder{++_next}", parentId, name));
            return Task.FromResult(folder.Id);
        }

        public Task<string> UploadNewAsync(string folderId, string name, byte[] content, CancellationToken ct)
        {
            if (Fail?.Invoke(name) is { } error) throw error;
            Uploads++;
            if (Named(Files, folderId, name) is not { } file) Files.Add(file = new FakeItem($"item{++_next}", folderId, name));
            file.Content = content;
            return Task.FromResult(file.Id);
        }

        public Task<bool> ExistsAsync(string folderId, string name, CancellationToken ct) => Task.FromResult(Named(Files, folderId, name) is not null);

        public Task<bool> UpdateAsync(string itemId, byte[] content, CancellationToken ct)
        {
            if (Files.FirstOrDefault(f => f.Id == itemId) is not { } file) return Task.FromResult(false);
            Uploads++;
            file.Content = content;
            return Task.FromResult(true);
        }

        public Task<bool> MoveAsync(string itemId, string folderId, string? name, CancellationToken ct)
        {
            var items = Folders.Any(f => f.Id == itemId) ? Folders : Files;
            if (items.FirstOrDefault(f => f.Id == itemId) is not { } item) return Task.FromResult(false);
            if (Named(items, folderId, name ?? item.Name) is { } other && other != item) throw new SharePointFileException("Namnet är upptaget.");
            item.Folder = folderId;
            item.Name = name ?? item.Name;
            return Task.FromResult(true);
        }

        public Task SetColumnsAsync(string itemId, IReadOnlyDictionary<string, object?> columns, CancellationToken ct)
        {
            if (ColumnsMissing) throw new SharePointFileException("Kolumner saknas.");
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
        new SharePointOptions { DriveId = "b!1" }, _ => Task.FromResult("token"));

    [Fact]
    public async Task Missing_folders_are_created_and_files_go_by_id()
    {
        var graph = new Graph(r => r.Method == HttpMethod.Get && r.RequestUri!.AbsolutePath.Contains(":/_")
            ? Answer(HttpStatusCode.NotFound)
            : Answer(HttpStatusCode.OK, r.Method == HttpMethod.Post ? """{"id":"new"}""" : """{"id":"x"}"""));
        var library = Library(graph);

        Assert.Equal(new SharePointFolders("x", "new", "new"), await library.GetFoldersAsync(Ct));
        await library.UploadNewAsync("x", "INS-00001 Å b.md", "hej"u8.ToArray(), Ct);
        Assert.True(await library.UpdateAsync("f", "hej"u8.ToArray(), Ct));
        Assert.True(await library.MoveAsync("f", "x", "n.md", Ct));
        await library.SetColumnsAsync("f", new Dictionary<string, object?> { ["LcRevision"] = 2 }, Ct);

        Assert.Equal(
        [
            "GET root?$select=id",
            "GET items/x:/_Arkiv?$select=id",
            """POST items/x/children {"name":"_Arkiv","folder":{},"@microsoft.graph.conflictBehavior":"fail"}""",
            "GET items/new:/_md?$select=id",
            "GET items/x:/_md?$select=id",
            "GET items/new:/_md?$select=id",
            """POST items/new/children {"name":"_md","folder":{},"@microsoft.graph.conflictBehavior":"fail"}""",
            "PUT items/x:/INS-00001%20%C3%85%20b.md:/content hej",
            "PUT items/f/content hej",
            """PATCH items/f {"parentReference":{"id":"x"},"name":"n.md"}""",
            """PATCH items/f/listItem/fields {"LcRevision":2}"""
        ], graph.Calls);
    }

    [Fact]
    public async Task The_md_folder_on_the_first_page_is_moved_into_the_archive()
    {
        var graph = new Graph(r => r.RequestUri!.AbsolutePath switch
        {
            var p when p.EndsWith("/items/arkiv:/_md") => Answer(HttpStatusCode.NotFound),
            var p when p.EndsWith("/_Arkiv") => Answer(HttpStatusCode.OK, """{"id":"arkiv"}"""),
            var p when p.EndsWith("/_md") => Answer(HttpStatusCode.OK, """{"id":"md"}"""),
            _ => Answer(HttpStatusCode.OK, """{"id":"root"}""")
        });

        Assert.Equal(new SharePointFolders("root", "md", "arkiv"), await Library(graph).GetFoldersAsync(Ct));
        Assert.Equal("""PATCH items/md {"parentReference":{"id":"arkiv"}}""", graph.Calls[^1]);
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
