using System.Net.Http.Json;
using Larmcentralen.Client.Core.Models;

namespace Larmcentralen.Client.Core.Api;

/// <summary>
/// Typed HTTP client for the Larmcentralen API. Reads go through the local copy instead;
/// this client is used for sync, writes and Word export, which all need a connection.
/// </summary>
public class LarmApiClient(HttpClient http)
{
    public async Task<SyncSnapshot> GetSnapshotAsync(CancellationToken ct = default)
        => await http.GetFromJsonAsync<SyncSnapshot>("api/sync", ct)
           ?? throw new InvalidOperationException("The API returned an empty sync snapshot.");

    /// <summary>
    /// A cheap call to see whether the server answers at all. Returns the status code (any answer, even 401, means
    /// the server is there); throws when it cannot be reached.
    /// </summary>
    public async Task<System.Net.HttpStatusCode> PingAsync(CancellationToken ct = default)
    {
        using var response = await http.GetAsync("api/me", HttpCompletionOption.ResponseHeadersRead, ct);
        return response.StatusCode;
    }

    /// <summary>Asks the API what this app's key allows (read only, or edit too).</summary>
    public async Task<AccessInfo> GetAccessAsync(CancellationToken ct = default)
        => await http.GetFromJsonAsync<AccessInfo>("api/me", ct)
           ?? throw new InvalidOperationException("The API returned an empty answer for api/me.");

    public async Task<int> CreateAlarmAsync(SaveAlarmRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/alarms", request, ct);
        await EnsureSuccessAsync(response, ct);
        var created = await response.Content.ReadFromJsonAsync<CreatedEntity>(ct);
        return created?.Id ?? throw new InvalidOperationException("The API did not return the new alarm's id.");
    }

    public async Task UpdateAlarmAsync(int id, SaveAlarmRequest request, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync($"api/alarms/{id}", request, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>"Ändra även på": copies the given fields once to the same code on other units of the same type.</summary>
    public async Task CopyAlarmFieldsAsync(int sourceId, CopyAlarmFieldsRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync($"api/alarms/{sourceId}/copy-to", request, ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task DeleteAlarmAsync(int id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/alarms/{id}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task<int> CreateSolutionAsync(CreateSolutionRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/solutions", request, ct);
        await EnsureSuccessAsync(response, ct);
        var created = await response.Content.ReadFromJsonAsync<CreatedEntity>(ct);
        return created?.Id ?? throw new InvalidOperationException("The API did not return the new solution's id.");
    }

    public async Task UpdateSolutionAsync(int id, UpdateSolutionRequest request, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync($"api/solutions/{id}", request, ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task DeleteSolutionAsync(int id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/solutions/{id}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Removes a shared solution from one alarm; the other alarms keep it. The API refuses (409) the last link.</summary>
    public async Task UnlinkSolutionAsync(int alarmId, int solutionId, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/alarms/{alarmId}/solutions/{solutionId}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Gives one alarm its own copy of a shared solution. Returns the copy's id.</summary>
    public async Task<int> DetachSolutionAsync(int alarmId, int solutionId, CancellationToken ct = default)
    {
        using var response = await http.PostAsync($"api/alarms/{alarmId}/solutions/{solutionId}/detach", null, ct);
        await EnsureSuccessAsync(response, ct);
        var copy = await response.Content.ReadFromJsonAsync<CreatedEntity>(ct);
        return copy?.Id ?? throw new InvalidOperationException("The API did not return the copy's id.");
    }

    /// <summary>
    /// Adds a code to the shared list and returns its id. A code that is already there (in any case) is not an
    /// error: its id is returned.
    /// </summary>
    public async Task<int> CreateAlarmCodeAsync(string code, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/alarm-codes", new { code }, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            var conflict = await response.Content.ReadFromJsonAsync<CodeConflict>(ct);
            if (conflict?.Code is { } existing) return existing.Id;
        }
        await EnsureSuccessAsync(response, ct);
        var created = await response.Content.ReadFromJsonAsync<CreatedEntity>(ct);
        return created?.Id ?? throw new InvalidOperationException("The API did not return the new code's id.");
    }

    private sealed record CodeConflict(string? Error, CreatedEntity? Code);

    public async Task<int> CreateAreaAsync(SaveAreaRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/areas", request, ct);
        await EnsureSuccessAsync(response, ct);
        var created = await response.Content.ReadFromJsonAsync<CreatedEntity>(ct);
        return created?.Id ?? throw new InvalidOperationException("The API did not return the new area's id.");
    }

    public async Task UpdateAreaAsync(int id, SaveAreaRequest request, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync($"api/areas/{id}", request, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Moves the avdelning to the bin (Papperskorg) with its units, their alarms and solutions.</summary>
    public async Task DeleteAreaAsync(int id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/areas/{id}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task<int> CreateEquipmentAsync(SaveEquipmentRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/equipment", request, ct);
        await EnsureSuccessAsync(response, ct);
        var created = await response.Content.ReadFromJsonAsync<CreatedEntity>(ct);
        return created?.Id ?? throw new InvalidOperationException("The API did not return the new unit's id.");
    }

    public async Task UpdateEquipmentAsync(int id, SaveEquipmentRequest request, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync($"api/equipment/{id}", request, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Moves the unit to the bin (Papperskorg) with its alarms and solutions.</summary>
    public async Task DeleteEquipmentAsync(int id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/equipment/{id}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Adds a unit type (admin only). 409 (with a reason) when the name or the prefix is taken.</summary>
    public async Task<int> CreateEquipmentTypeAsync(SaveEquipmentTypeRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/equipment-types", request, ct);
        await EnsureSuccessAsync(response, ct);
        var created = await response.Content.ReadFromJsonAsync<CreatedEntity>(ct);
        return created?.Id ?? throw new InvalidOperationException("The API did not return the new type's id.");
    }

    /// <summary>A new name is given to the type's units too.</summary>
    public async Task UpdateEquipmentTypeAsync(int id, SaveEquipmentTypeRequest request, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync($"api/equipment-types/{id}", request, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Removes a unit type; its units become Övrigt. Returns how many units were moved.</summary>
    public async Task<int> DeleteEquipmentTypeAsync(int id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/equipment-types/{id}", ct);
        await EnsureSuccessAsync(response, ct);
        var result = await response.Content.ReadFromJsonAsync<DeletedType>(ct);
        return result?.MovedUnits ?? 0;
    }

    private sealed record DeletedType(int MovedUnits);

    /// <summary>What removing an avdelning (<paramref name="isArea"/>) or a unit would take with it.</summary>
    public async Task<TrashPreview> PreviewRemovalAsync(bool isArea, int id, CancellationToken ct = default)
        => await http.GetFromJsonAsync<TrashPreview>($"api/trash/preview/{(isArea ? "areas" : "equipment")}/{id}", ct)
           ?? throw new InvalidOperationException("The API returned an empty preview.");

    /// <summary>The bin (admin only). Not part of the sync: it needs a connection.</summary>
    public async Task<List<TrashItem>> GetTrashAsync(CancellationToken ct = default)
        => await http.GetFromJsonAsync<List<TrashItem>>("api/trash", ct) ?? [];

    /// <summary>Brings a removal back. 409 (with a reason) when its avdelning is in the bin too, or the name is taken.</summary>
    public async Task RestoreFromTrashAsync(int id, CancellationToken ct = default)
    {
        using var response = await http.PostAsync($"api/trash/{id}/restore", null, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Erases a removal for good, now.</summary>
    public async Task EraseFromTrashAsync(int id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/trash/{id}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Settings for incoming alarm SMS (admin only). Not part of the sync: it needs a connection.</summary>
    public async Task<SmsSettings> GetSmsSettingsAsync(CancellationToken ct = default)
        => await http.GetFromJsonAsync<SmsSettings>("api/settings/sms", ct)
           ?? throw new InvalidOperationException("The API returned empty SMS settings.");

    /// <summary>Saves them. 400 (with a reason) when a number isn't a Swedish phone number.</summary>
    public async Task<SmsSettings> UpdateSmsSettingsAsync(SmsSettingsRequest request, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync("api/settings/sms", request, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<SmsSettings>(ct)
               ?? throw new InvalidOperationException("The API returned empty SMS settings.");
    }

    /// <summary>
    /// The latest <paramref name="latest"/> SMS that reached the server (admin only), newest first, optionally of one
    /// result (<see cref="IncomingSms.Accepted"/>, <see cref="IncomingSms.Unrecognised"/>, <see cref="IncomingSms.Rejected"/>).
    /// </summary>
    public async Task<IncomingSmsList> GetIncomingSmsAsync(int latest = 100, string? result = null, CancellationToken ct = default)
        => await http.GetFromJsonAsync<IncomingSmsList>(
               $"api/settings/sms/incoming?latest={latest}" + (result is null ? "" : $"&result={Uri.EscapeDataString(result)}"), ct)
           ?? new IncomingSmsList([], 0, 0, 0);

    /// <summary>SMS from the alarm system that didn't match the alarm format, newest first (admin only).</summary>
    public async Task<List<UnrecognisedSms>> GetUnrecognisedSmsAsync(CancellationToken ct = default)
        => await http.GetFromJsonAsync<List<UnrecognisedSms>>("api/settings/sms/unrecognised", ct) ?? [];

    /// <summary>Removes one kept SMS, or all of them when <paramref name="id"/> is null.</summary>
    public async Task DeleteUnrecognisedSmsAsync(int? id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync(id is null ? "api/settings/sms/unrecognised" : $"api/settings/sms/unrecognised/{id}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Removes one turned-away SMS from the incoming log, or all of them when <paramref name="id"/> is null.</summary>
    public async Task DeleteRejectedSmsAsync(int? id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync(id is null ? "api/settings/sms/rejected" : $"api/settings/sms/rejected/{id}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Logs in to 46elks with the saved login and checks the 46elks number. Sends nothing.</summary>
    public async Task<SmsConnectionTest> TestSmsConnectionAsync(CancellationToken ct = default)
    {
        using var response = await http.PostAsync("api/settings/sms/test", null, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<SmsConnectionTest>(ct)
               ?? throw new InvalidOperationException("The API returned an empty test result.");
    }

    /// <summary>
    /// Alarms that came in by SMS after event <paramref name="after"/>, oldest first (a page at most). Null gives no
    /// events, only the latest id. Any key may read.
    /// </summary>
    public async Task<AlarmEventPage> GetAlarmEventsAsync(int? after, CancellationToken ct = default)
        => await http.GetFromJsonAsync<AlarmEventPage>(after is null ? "api/alarm-events" : $"api/alarm-events?after={after}", ct)
           ?? throw new InvalidOperationException("The API returned an empty answer for api/alarm-events.");

    /// <summary>Statistik for the last <paramref name="days"/> days, optionally for one avdelning and one unit type.</summary>
    public async Task<StatisticsReport> GetStatisticsAsync(int days, int? areaId, int? equipmentTypeId, CancellationToken ct = default)
    {
        var url = $"api/statistics?days={days}";
        if (areaId is { } area) url += $"&areaId={area}";
        if (equipmentTypeId is { } type) url += $"&equipmentTypeId={type}";
        return await http.GetFromJsonAsync<StatisticsReport>(url, ct)
               ?? throw new InvalidOperationException("The API returned empty statistics.");
    }

    /// <summary>Statistik for one unit over the last <paramref name="days"/> days, with the other units of its type.</summary>
    public async Task<UnitStatisticsReport> GetUnitStatisticsAsync(int equipmentId, int days, CancellationToken ct = default)
        => await http.GetFromJsonAsync<UnitStatisticsReport>($"api/statistics/equipment/{equipmentId}?days={days}", ct)
           ?? throw new InvalidOperationException("The API returned empty statistics.");

    /// <summary>The latest <paramref name="count"/> alarms that came in by SMS (at most 100), newest first.</summary>
    public async Task<AlarmEventPage> GetLatestAlarmEventsAsync(int count, CancellationToken ct = default)
        => await http.GetFromJsonAsync<AlarmEventPage>($"api/alarm-events?latest={count}", ct)
           ?? throw new InvalidOperationException("The API returned an empty answer for api/alarm-events.");

    /// <summary>Contact people (admin only). Not part of the sync: it needs a connection.</summary>
    public async Task<List<Contact>> GetContactsAsync(CancellationToken ct = default)
        => await http.GetFromJsonAsync<List<Contact>>("api/contacts", ct) ?? [];

    /// <summary>400 (with a Swedish reason) without a name or role, or when the number isn't Swedish.</summary>
    public async Task<Contact> CreateContactAsync(SaveContactRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/contacts", request, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<Contact>(ct)
               ?? throw new InvalidOperationException("The API did not return the new contact.");
    }

    public async Task<Contact> UpdateContactAsync(int id, SaveContactRequest request, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync($"api/contacts/{id}", request, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<Contact>(ct)
               ?? throw new InvalidOperationException("The API did not return the contact.");
    }

    public async Task DeleteContactAsync(int id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/contacts/{id}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>"Vem ringer man?" for an avdelning, unit or alarm (<paramref name="scope"/> from <see cref="ContactScopes"/>).</summary>
    public async Task<ContactOrder> GetContactOrderAsync(string scope, int id, CancellationToken ct = default)
        => await http.GetFromJsonAsync<ContactOrder>($"api/contact-orders/{scope}/{id}", ct)
           ?? throw new InvalidOperationException("The API returned an empty order.");

    /// <summary>Replaces the order, first called first. Empty makes a unit or alarm inherit again.</summary>
    public async Task<ContactOrder> SetContactOrderAsync(string scope, int id, IReadOnlyList<int> contactIds, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync($"api/contact-orders/{scope}/{id}", new { contactIds }, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<ContactOrder>(ct)
               ?? throw new InvalidOperationException("The API returned an empty order.");
    }

    /// <summary>Copies the alarm's own order once to the same code on other units of the same type (theirs is replaced).</summary>
    public async Task CopyAlarmContactOrderAsync(int alarmId, IReadOnlyList<int> alarmIds, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync($"api/contact-orders/alarms/{alarmId}/copy-to", new { alarmIds }, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Puts the contact last in the order (nothing changes if it is there already).</summary>
    public async Task AddToContactOrderAsync(string scope, int id, int contactId, CancellationToken ct = default)
    {
        using var response = await http.PostAsync($"api/contact-orders/{scope}/{id}/contacts/{contactId}", null, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Takes the contact out of the order; those after it move up.</summary>
    public async Task RemoveFromContactOrderAsync(string scope, int id, int contactId, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/contact-orders/{scope}/{id}/contacts/{contactId}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Every avdelning, unit and alarm the contact is called from, with the position there.</summary>
    public async Task<List<ContactUsage>> GetContactUsageAsync(int contactId, CancellationToken ct = default)
        => await http.GetFromJsonAsync<List<ContactUsage>>($"api/contact-orders/contacts/{contactId}", ct) ?? [];

    /// <summary>Roles for contact people (admin only), with how many people have each.</summary>
    public async Task<List<ContactRole>> GetContactRolesAsync(CancellationToken ct = default)
        => await http.GetFromJsonAsync<List<ContactRole>>("api/contact-roles", ct) ?? [];

    /// <summary>409 (with a reason) when another role already has the name.</summary>
    public async Task<ContactRole> CreateContactRoleAsync(string name, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/contact-roles", new { name }, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<ContactRole>(ct)
               ?? throw new InvalidOperationException("The API did not return the new role.");
    }

    public async Task<ContactRole> UpdateContactRoleAsync(int id, string name, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync($"api/contact-roles/{id}", new { name }, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<ContactRole>(ct)
               ?? throw new InvalidOperationException("The API did not return the role.");
    }

    /// <summary>409 (with a reason naming them) while contacts have the role.</summary>
    public async Task DeleteContactRoleAsync(int id, CancellationToken ct = default)
    {
        using var response = await http.DeleteAsync($"api/contact-roles/{id}", ct);
        await EnsureSuccessAsync(response, ct);
    }

    // ---- From the operators. Any key may send these; only an admin key may read and review them. ----

    /// <summary>
    /// Sends something an operator wrote (a vote, a synpunkt or a förslag) as JSON to <paramref name="path"/>. Used both
    /// straight away and when the outbox is sent later, so the same body goes either way.
    /// </summary>
    public async Task PostJsonAsync(string path, string json, CancellationToken ct = default)
    {
        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        using var response = await http.PostAsync(path, content, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Förslag (admin only), newest first. <paramref name="status"/> from <see cref="SuggestionStatuses"/>, null for all.</summary>
    public async Task<List<Suggestion>> GetSuggestionsAsync(string? status, CancellationToken ct = default)
        => await http.GetFromJsonAsync<List<Suggestion>>(status is null ? "api/suggestions" : $"api/suggestions?status={status}", ct) ?? [];

    public async Task<Suggestion> GetSuggestionAsync(int id, CancellationToken ct = default)
        => await http.GetFromJsonAsync<Suggestion>($"api/suggestions/{id}", ct)
           ?? throw new InvalidOperationException("The API returned an empty förslag.");

    /// <summary>Approves a förslag, optionally as edited. Returns the instruktion it became or changed.</summary>
    public async Task<int?> ApproveSuggestionAsync(int id, ApproveSuggestionRequest request, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync($"api/suggestions/{id}/approve", request, ct);
        await EnsureSuccessAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Approved>(ct))?.SolutionId;
    }

    private sealed record Approved(int? SolutionId);

    public async Task RejectSuggestionAsync(int id, string? reason, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync($"api/suggestions/{id}/reject", new { reason }, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Ja/Nej/synpunkter per instruktion and larm (admin only): those that need review, or every one with <paramref name="all"/>.</summary>
    public async Task<List<SolutionReview>> GetSolutionReviewsAsync(bool all, CancellationToken ct = default)
        => await http.GetFromJsonAsync<List<SolutionReview>>(all ? "api/feedback/solutions?all=true" : "api/feedback/solutions", ct) ?? [];

    public async Task<SolutionReviewDetail> GetSolutionReviewAsync(int solutionId, CancellationToken ct = default)
        => await http.GetFromJsonAsync<SolutionReviewDetail>($"api/feedback/solutions/{solutionId}", ct)
           ?? throw new InvalidOperationException("The API returned an empty review.");

    /// <summary>"Markera som läst": the synpunkter from one larm, or every one on the instruktion when it is null.</summary>
    public async Task MarkFeedbackReadAsync(int solutionId, int? alarmId, CancellationToken ct = default)
    {
        var path = alarmId is { } a ? $"api/feedback/solutions/{solutionId}/read?alarmId={a}" : $"api/feedback/solutions/{solutionId}/read";
        using var response = await http.PostAsync(path, null, ct);
        await EnsureSuccessAsync(response, ct);
    }

    public async Task<FeedbackCounts> GetFeedbackCountsAsync(CancellationToken ct = default)
        => await http.GetFromJsonAsync<FeedbackCounts>("api/feedback/counts", ct)
           ?? throw new InvalidOperationException("The API returned empty counts.");

    /// <summary>How the copy in SharePoint is doing (admin only). Not part of the sync: it needs a connection.</summary>
    public async Task<SharePointStatus> GetSharePointAsync(CancellationToken ct = default)
        => await http.GetFromJsonAsync<SharePointStatus>("api/sharepoint", ct)
           ?? throw new InvalidOperationException("The API returned an empty SharePoint status.");

    /// <summary>Starts a round in the background. <paramref name="everything"/> sends unchanged instruktioner too.</summary>
    public async Task SyncSharePointAsync(bool everything, CancellationToken ct = default)
    {
        using var response = await http.PostAsync($"api/sharepoint/sync?everything={(everything ? "true" : "false")}", null, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Makes a new certificate on the server.</summary>
    public async Task CreateSharePointCertificateAsync(CancellationToken ct = default)
    {
        using var response = await http.PostAsync("api/sharepoint/certificate", null, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>The zip for IT. 400 (with a reason) for a wrong address or name.</summary>
    public async Task<byte[]> GetSharePointPackageAsync(string siteUrl, string library, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/sharepoint/package", new { siteUrl, library }, ct);
        await EnsureSuccessAsync(response, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>Tests the file from IT, and turns the copy on when it works. 400 (with a reason) when it doesn't.</summary>
    public async Task ConnectSharePointAsync(SharePointAnswer answer, CancellationToken ct = default)
    {
        using var response = await http.PostAsJsonAsync("api/sharepoint/connect", answer, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Turns the copy off (the connection is kept) or on again.</summary>
    public async Task SetSharePointEnabledAsync(bool enabled, CancellationToken ct = default)
    {
        using var response = await http.PutAsJsonAsync("api/sharepoint/enabled", new { enabled }, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>A picture in an instruktion, or null when the server doesn't have it.</summary>
    public async Task<byte[]?> GetPictureAsync(string name, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"api/pictures/{name}", ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>Sends a JPG or PNG. One the server already has is fine too.</summary>
    public async Task SendPictureAsync(byte[] content, CancellationToken ct = default)
    {
        using var body = new ByteArrayContent(content);
        body.Headers.ContentType = new("application/octet-stream");
        using var response = await http.PostAsync("api/pictures", body, ct);
        await EnsureSuccessAsync(response, ct);
    }

    /// <summary>Downloads the alarm and its solutions as a .docx.</summary>
    public async Task<(byte[] Bytes, string FileName)> ExportAlarmAsync(int alarmId, CancellationToken ct = default)
    {
        using var response = await http.GetAsync($"api/alarms/{alarmId}/export", ct);
        await EnsureSuccessAsync(response, ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
                       ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
                       ?? $"larm-{alarmId}.docx";
        return (bytes, fileName);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        var body = await response.Content.ReadAsStringAsync(ct);
        throw new ApiException(response.StatusCode, body);
    }
}

public class ApiException(System.Net.HttpStatusCode status, string body)
    : Exception($"The API answered {(int)status} {status}. {body}".Trim())
{
    public System.Net.HttpStatusCode Status { get; } = status;

    /// <summary>
    /// The reason the API gave, for showing to the user: the "detail" of a problem response (the API writes it in
    /// Swedish), or null when the body has none.
    /// </summary>
    public string? Detail
    {
        get
        {
            if (string.IsNullOrWhiteSpace(body)) return null;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(body);
                return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                       && doc.RootElement.TryGetProperty("detail", out var detail)
                       && detail.ValueKind == System.Text.Json.JsonValueKind.String
                    ? detail.GetString()
                    : null;
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }
    }
}
