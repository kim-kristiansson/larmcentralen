using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Larmcentralen.Application.Interfaces;

namespace Larmcentralen.Api.Services.SharePoint;

/// <summary>
/// Lets through only what the sync needs: reading, uploading, changing, and creating a folder. A DELETE (or any other
/// POST, such as permanentDelete) never leaves this computer, whatever the code above it does.
/// </summary>
public sealed class NeverDeleteHandler : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var allowed = request.Method == HttpMethod.Get || request.Method == HttpMethod.Put || request.Method == HttpMethod.Patch
                      || (request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.EndsWith("/children", StringComparison.Ordinal));
        return allowed
            ? base.SendAsync(request, ct)
            : throw new InvalidOperationException($"{request.Method} is not allowed against SharePoint: the app never deletes anything there.");
    }
}

/// <summary>
/// The library through Microsoft Graph (v1.0), always by drive and item id, so the app registration needs access to
/// this library only.
/// </summary>
public sealed class GraphSharePointLibrary(HttpClient http, SharePointOptions options, Func<CancellationToken, Task<string>> token)
    : ISharePointLibrary
{
    private static readonly Uri BaseAddress = new("https://graph.microsoft.com/v1.0/");
    private const string MarkdownFolder = "_md", ArchiveFolder = "_Arkiv";

    public string DriveId => options.DriveId.Trim();

    private string Drive => $"drives/{Uri.EscapeDataString(DriveId)}";
    private string Item(string id) => $"{Drive}/items/{Uri.EscapeDataString(id)}";

    /// <summary>The library's address, for people.</summary>
    public async Task<string?> GetWebUrlAsync(CancellationToken ct)
        => (string?)(await ReadAsync(HttpMethod.Get, $"{Drive}/root?$select=id,webUrl", null, ct))["webUrl"];

    /// <summary>Whether the app reaches the company's main site too. It shouldn't: then it was given too much.</summary>
    public async Task<bool> CanOpenMainSiteAsync(CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, "sites/root/drive/root/children?$select=id&$top=1", null, ct);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound) return false;
        await ThrowIfFailedAsync(response, ct);
        return true;
    }

    public async Task<SharePointFolders> GetFoldersAsync(CancellationToken ct)
    {
        var root = IdOf(await ReadAsync(HttpMethod.Get, $"{Drive}/root?$select=id", null, ct));
        var archive = await GetOrCreateFolderAsync(root, ArchiveFolder, ct);
        if (await FindAsync(archive, MarkdownFolder, ct) is { } markdown) return new SharePointFolders(root, markdown, archive);
        // It used to lie on the library's first page.
        if (await FindAsync(root, MarkdownFolder, ct) is { } old && await MoveAsync(old, archive, null, ct))
            return new SharePointFolders(root, old, archive);
        return new SharePointFolders(root, await GetOrCreateFolderAsync(archive, MarkdownFolder, ct), archive);
    }

    public async Task<string> GetOrCreateFolderAsync(string parentId, string name, CancellationToken ct)
        => await FindAsync(parentId, name, ct) ?? IdOf(await ReadAsync(HttpMethod.Post, $"{Item(parentId)}/children",
            Json(new JsonObject { ["name"] = name, ["folder"] = new JsonObject(), ["@microsoft.graph.conflictBehavior"] = "fail" }), ct));

    public async Task<bool> ExistsAsync(string folderId, string name, CancellationToken ct) => await FindAsync(folderId, name, ct) is not null;

    private async Task<string?> FindAsync(string parentId, string name, CancellationToken ct)
    {
        using var found = await SendAsync(HttpMethod.Get, $"{Item(parentId)}:/{Uri.EscapeDataString(name)}?$select=id", null, ct);
        return found.StatusCode == HttpStatusCode.NotFound ? null : IdOf(await JsonAsync(found, ct));
    }

    public async Task<string> UploadNewAsync(string folderId, string name, byte[] content, CancellationToken ct)
        => IdOf(await ReadAsync(HttpMethod.Put, $"{Item(folderId)}:/{Uri.EscapeDataString(name)}:/content", Bytes(content), ct));

    public Task<bool> UpdateAsync(string itemId, byte[] content, CancellationToken ct)
        => TryChangeAsync(HttpMethod.Put, $"{Item(itemId)}/content", Bytes(content), ct);

    public Task<bool> MoveAsync(string itemId, string folderId, string? name, CancellationToken ct)
    {
        var body = new JsonObject { ["parentReference"] = new JsonObject { ["id"] = folderId } };
        if (name is not null) body["name"] = name;
        return TryChangeAsync(HttpMethod.Patch, Item(itemId), Json(body), ct);
    }

    public async Task SetColumnsAsync(string itemId, IReadOnlyDictionary<string, object?> columns, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Patch, $"{Item(itemId)}/listItem/fields",
            new StringContent(JsonSerializer.Serialize(columns), new MediaTypeHeaderValue("application/json")), ct);
        if (response.StatusCode == HttpStatusCode.BadRequest)
            throw new SharePointFileException($"Filen är på plats, men kolumnerna kunde inte fyllas i. Be IT köra skriptet ur ett nytt paket, så läggs de som saknas till. ({await ErrorAsync(response, ct)})");
        await ThrowIfFailedAsync(response, ct);
    }

    private async Task<bool> TryChangeAsync(HttpMethod method, string url, HttpContent content, CancellationToken ct)
    {
        using var response = await SendAsync(method, url, content, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return false;
        await ThrowIfFailedAsync(response, ct);
        return true;
    }

    private async Task<JsonNode> ReadAsync(HttpMethod method, string url, HttpContent? content, CancellationToken ct)
    {
        using var response = await SendAsync(method, url, content, ct);
        return await JsonAsync(response, ct);
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri(BaseAddress, url)) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await token(ct));
        try
        {
            return await http.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new SharePointUnavailableException("Servern når inte SharePoint. Kontrollera nätverket.", ex);
        }
    }

    private static async Task<JsonNode> JsonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await ThrowIfFailedAsync(response, ct);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))
               ?? throw new SharePointUnavailableException("SharePoint gav ett tomt svar.");
    }

    private static async Task ThrowIfFailedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var status = (int)response.StatusCode;
        var detail = await ErrorAsync(response, ct);
        throw status switch
        {
            401 or 403 => new SharePointUnavailableException($"Appen har inte åtkomst till biblioteket. IT kan ge den tillbaka. ({detail})"),
            404 => new SharePointUnavailableException($"Biblioteket finns inte, eller så har appen inte åtkomst till det. ({detail})"),
            429 or >= 500 => new SharePointUnavailableException("SharePoint är upptaget just nu. Servern försöker igen.", null, RetryAfter(response)),
            409 => new SharePointFileException("Det finns redan något med samma namn i SharePoint. Servern försöker igen."),
            423 => new SharePointFileException("Filen är låst i SharePoint, kanske för att någon har den öppen."),
            _ => new SharePointFileException($"SharePoint tog inte emot filen ({status}, {detail}).")
        };
    }

    private static TimeSpan? RetryAfter(HttpResponseMessage response)
        => response.Headers.RetryAfter is { } after ? after.Delta ?? after.Date - DateTimeOffset.UtcNow : null;

    /// <summary>Graph's own error code and message.</summary>
    private static async Task<string> ErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var error = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))?["error"];
            return $"{error?["code"]}: {error?["message"]}";
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return $"HTTP {(int)response.StatusCode}";
        }
    }

    private static string IdOf(JsonNode item) => (string)item["id"]!;

    private static StringContent Json(JsonObject body) => new(body.ToJsonString(), new MediaTypeHeaderValue("application/json"));

    private static ByteArrayContent Bytes(byte[] content)
        => new(content) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } };
}
