namespace Larmcentralen.Client.Core.Models;

// Client-side copies of the API contract. Kept separate from the backend on purpose:
// the client depends on the HTTP API, not on the server's assemblies.

public static class Severity
{
    public const string Low = "Låg";
    public const string Medium = "Medel";
    public const string High = "Hög";
    public const string Critical = "Kritisk";

    public static readonly IReadOnlyList<string> All = [Low, Medium, High, Critical];

    /// <summary>Higher is more severe. Unknown values sort as Medel.</summary>
    public static int Rank(string? severity) => severity switch
    {
        Low => 0,
        Medium => 1,
        High => 2,
        Critical => 3,
        _ => 1
    };
}

public record Area(int Id, string Title, string? DisplayName, DateTime? UpdatedAt)
{
    public string Name => string.IsNullOrWhiteSpace(DisplayName) ? Title : DisplayName;
}

/// <summary>A unit. <see cref="EquipmentType"/> (e.g. "Härdugn") groups units in lists; older servers don't send it.</summary>
public record Equipment(int Id, string Title, string? DisplayName, int AreaId, DateTime? UpdatedAt, string? EquipmentType = null)
{
    /// <summary>What people call it, falling back to the technical title.</summary>
    public string Name => string.IsNullOrWhiteSpace(DisplayName) ? Title : DisplayName;
}

/// <summary>
/// An alarm on one unit, with its own text. <see cref="AlarmCode"/> is the code as text; <see cref="AlarmCodeId"/> points
/// to the shared code row (null from older servers, or for rows without a code).
/// <see cref="IsAcknowledgeOnly"/> marks a kvitteringslarm: acknowledge it on the panel first (false from older servers).
/// </summary>
public record Alarm(
    int Id,
    string Title,
    string? AlarmCode,
    string Severity,
    string? Description,
    int EquipmentId,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    int? AlarmCodeId = null,
    bool IsAcknowledgeOnly = false);

/// <summary>A PLC alarm code, listed once however many units use it.</summary>
public record AlarmCode(int Id, string Code, string? Description);

/// <summary>
/// A solution. It can be shared by several alarms: the links are in <see cref="SyncSnapshot.AlarmSolutions"/>.
/// <see cref="AlarmId"/> is one of them (the lowest), used only when the server sends no links.
/// </summary>
public record Solution(
    int Id,
    string Title,
    string? Content,
    int SortOrder,
    string? EstimatedTime,
    int AlarmId,
    DateTime CreatedAt,
    DateTime? UpdatedAt);

/// <summary>Links an alarm to a solution.</summary>
public record AlarmSolution(int AlarmId, int SolutionId);

/// <summary>
/// Response of GET /api/sync. <see cref="AlarmSolutions"/> is null from a server that predates shared
/// solutions; then each solution belongs to its <see cref="Solution.AlarmId"/> only.
/// <see cref="AlarmCodes"/> is null from a server without the shared code list.
/// <see cref="Contacts"/> and <see cref="ContactOrders"/> are null from a server without contacts in the sync.
/// </summary>
public record SyncSnapshot(
    DateTime GeneratedAt,
    List<Area> Areas,
    List<Equipment> Equipment,
    List<Alarm> Alarms,
    List<Solution> Solutions,
    List<AlarmSolution>? AlarmSolutions = null,
    List<AlarmCode>? AlarmCodes = null,
    List<EquipmentType>? EquipmentTypes = null,
    List<Contact>? Contacts = null,
    List<ContactOrderEntry>? ContactOrders = null);

/// <summary>
/// A unit type (Enhetstyper). Units carry its <see cref="Name"/>. <see cref="Prefix"/> picks the type for a new unit
/// from its designation ("T" gives T101 the type); <see cref="PluralName"/> is "härdugnar" in "Alla härdugnar med samma
/// kod". Övrigt is built in. Null in <see cref="SyncSnapshot.EquipmentTypes"/> from a server without the list.
/// </summary>
public record EquipmentType(int Id, string Name, string? PluralName, string? Prefix)
{
    public const string OtherName = "Övrigt";

    public bool IsOther => string.Equals(Name.Trim(), OtherName, StringComparison.CurrentCultureIgnoreCase);
}

/// <summary>Create or change a unit type (admin only). Empty plural or prefix means none.</summary>
public record SaveEquipmentTypeRequest(string Name, string? PluralName, string? Prefix);

/// <summary>An alarm with its equipment and area resolved, ready to show.</summary>
public record AlarmView(Alarm Alarm, Equipment Equipment, Area Area);

/// <summary>An alarm with everything the detail page needs.</summary>
public record AlarmDetails(Alarm Alarm, Equipment Equipment, Area Area, IReadOnlyList<Solution> Solutions);

/// <summary>What the operator should do for an alarm, as the search list shows it.</summary>
public enum GuidanceKind
{
    /// <summary>No åtgärd written yet, and not a kvitteringslarm.</summary>
    None,
    /// <summary>Follow the åtgärder.</summary>
    Solutions,
    /// <summary>Kvitteringslarm without åtgärder: acknowledge on the panel, nothing more.</summary>
    Acknowledge,
    /// <summary>Kvitteringslarm with åtgärder: acknowledge first, follow the åtgärder if that does not help.</summary>
    AcknowledgeThenSolutions
}

/// <summary>Whether an alarm is a kvitteringslarm and how many åtgärder it has, and what that means for the operator.</summary>
public readonly record struct AlarmGuidance(bool IsAcknowledgeOnly, int SolutionCount)
{
    public GuidanceKind Kind => (IsAcknowledgeOnly, SolutionCount > 0) switch
    {
        (true, true) => GuidanceKind.AcknowledgeThenSolutions,
        (true, false) => GuidanceKind.Acknowledge,
        (false, true) => GuidanceKind.Solutions,
        _ => GuidanceKind.None
    };
}

// Write contracts, matching the API's Create/Update DTOs.
/// <summary>Create or change an alarm. The code as <see cref="AlarmCodeId"/> (picked from the list), or as text.</summary>
public record SaveAlarmRequest(string Title, string? AlarmCode, string Severity, string? Description, int EquipmentId,
    int? AlarmCodeId = null, bool? IsAcknowledgeOnly = null);

/// <summary>
/// "Ändra även på": the fields to copy once to the same code on other units (null: not copied). The description is
/// copied only when <see cref="CopyDescription"/> is true, so a cleared one can be copied too.
/// </summary>
public record CopyAlarmFieldsRequest(IReadOnlyList<int> AlarmIds, string? Severity = null, bool? IsAcknowledgeOnly = null,
    bool CopyDescription = false, string? Description = null);

/// <summary><see cref="AlarmId"/> is for servers that predate shared solutions; newer ones use <see cref="AlarmIds"/>.</summary>
public record CreateSolutionRequest(string Title, string? Content, int SortOrder, string? EstimatedTime, int AlarmId, List<int>? AlarmIds = null);

/// <summary><see cref="AlarmIds"/> null leaves the links unchanged; a list replaces them.</summary>
public record UpdateSolutionRequest(string Title, string? Content, int SortOrder, string? EstimatedTime, List<int>? AlarmIds = null);

/// <summary>Create or change an area (admin only).</summary>
public record SaveAreaRequest(string Title, string? DisplayName = null, string? Description = null, string? Location = null);

/// <summary>Create or change a unit (admin only). An empty <see cref="EquipmentType"/> clears the type.</summary>
public record SaveEquipmentRequest(string Title, string? DisplayName, int AreaId, string? EquipmentType,
    string? Category = null, string? Description = null);

/// <summary>What removing an avdelning or unit would take with it (admin only). <see cref="Kind"/> is "Area" or "Equipment".</summary>
public record TrashPreview(string Kind, int ItemId, string Title, int EquipmentCount, int AlarmCount, int SolutionCount);

/// <summary>One removal in the bin (Papperskorg). Erased for good at <see cref="EraseAt"/> unless restored.</summary>
public record TrashItem(int Id, string Kind, int ItemId, string Title, string? AreaTitle,
    int EquipmentCount, int AlarmCount, int SolutionCount, DateTime DeletedAt, DateTime EraseAt)
{
    public bool IsArea => Kind == "Area";
}

public record CreatedEntity(int Id);

/// <summary>
/// Settings for incoming alarm SMS (admin only, not synced): the 46elks number the alarm system sends to and the
/// numbers it sends from, in international form (+46…). <see cref="LastSms"/> is null until an SMS has come in.
/// The company's 46elks login: the password never comes back, only whether one is saved.
/// </summary>
public record SmsSettings(string? ElksNumber, List<string> SenderNumbers, LastSms? LastSms, DateTime? UpdatedAt,
    LastFetch? LastFetch = null, string? ElksUsername = null, bool HasElksPassword = false, int? FetchIntervalSeconds = null,
    List<SmsSender>? Senders = null, SmsTest? LastTest = null, DateTime? LoginChangedAt = null)
{
    /// <summary>The name of the sender with this number (international form), or null for an unknown number.</summary>
    public string? NameOf(string? number) => number is null ? null : Senders?.FirstOrDefault(s => s.Number == number)?.Name;
}

/// <summary>A number the alarm system sends from, with its name ("OCSS SQ-linjen").</summary>
public record SmsSender(string Name, string Number);

/// <summary>The last "Testa anslutningen": when, whether it worked, and what it said (Swedish). Gone when the login or number changes.</summary>
public record SmsTest(DateTime At, bool Ok, List<string> Messages);

/// <summary>Result of "Testa anslutningen" (messages in Swedish).</summary>
public record SmsConnectionTest(bool Ok, List<string> Messages);

/// <summary>When the server last fetched new SMS from 46elks, and why it failed (in Swedish) when it did.</summary>
public record LastFetch(DateTime At, string? Error);

/// <summary>The last SMS the server got, and what happened to it (in Swedish).</summary>
public record LastSms(DateTime ReceivedAt, string? From, bool Accepted, string Result);

/// <summary>
/// A change to the SMS settings. Numbers may be written any Swedish way; the server normalises them.
/// <see cref="ElksPassword"/> null keeps the saved password; <see cref="ElksUsername"/> "" removes the saved login.
/// </summary>
public record SmsSettingsRequest(string ElksNumber, List<string> SenderNumbers, string? ElksUsername = null, string? ElksPassword = null,
    List<SmsSender>? Senders = null);

/// <summary>Response of GET /api/me: what this app's API key may do. Only admins can edit.</summary>
public record AccessInfo(string Role, bool CanEdit);

/// <summary>A role for contact people (admin only, not synced). <see cref="ContactCount"/>: how many people have it.</summary>
public record ContactRole(int Id, string Name, int ContactCount);

/// <summary>A contact person (admin only, not synced). <see cref="Phone"/> comes back in international form (+46…).</summary>
public record Contact(int Id, string Name, string Phone, int RoleId, string RoleName, string? Note);

/// <summary>Create or change a contact. The number may be written any Swedish way.</summary>
public record SaveContactRequest(string Name, string Phone, int RoleId, string? Note);

/// <summary>An SMS from the alarm system that didn't match the alarm format, word for word (admin only).</summary>
public record UnrecognisedSms(int Id, DateTime ReceivedAt, string? From, string Message);

/// <summary>
/// An SMS that reached the server (admin only). <see cref="Result"/>: "Accepted" (an alarm; the unit, code and title are
/// set when it was found), "Unrecognised" (not in the alarm format) or "Rejected" (turned away, see <see cref="ResultText"/>).
/// </summary>
public record IncomingSms(int Id, DateTime ReceivedAt, string? From, string Message, string Result, string ResultText,
    int? AlarmId, string? EquipmentTitle, string? AlarmCode, string? AlarmTitle)
{
    public const string Accepted = "Accepted";
    public const string Unrecognised = "Unrecognised";
    public const string Rejected = "Rejected";
}

/// <summary>The latest incoming SMS, newest first, and how many the server keeps of each result.</summary>
public record IncomingSmsList(List<IncomingSms> Items, int Accepted, int Unrecognised, int Rejected);

/// <summary>An alarm that came in by SMS, as it was then (GET /api/alarm-events). Listed under Aviseringar.</summary>
public record AlarmEvent(int Id, int AlarmId, DateTime ReceivedAt, string Severity, string EquipmentTitle, string AlarmCode,
    string Title, string? Description);

/// <summary>
/// Alarm events and the highest event id the server has handed out. After an id they come oldest first; as the
/// latest, newest first.
/// </summary>
public record AlarmEventPage(List<AlarmEvent> Events, int LatestId);

/// <summary>
/// Statistik for one period (GET /api/statistics), counted on the server from the alarm events it keeps a year: the
/// app keeps only the latest ones. Rows are per alarm (unit + code). Times are UTC; weeks, weekdays and hours are
/// Swedish time. See the API's StatisticsDto for each field.
/// </summary>
public record StatisticsReport(
    int Days,
    DateTime From,
    DateTime To,
    bool HasPrevious,
    DateTime? DataSince,
    StatisticsTotals Current,
    StatisticsTotals? Previous,
    List<StatisticsWeek> Weeks,
    List<int> Heatmap,
    List<StatisticsAlarm> TopAlarms,
    List<StatisticsUnitGroup> UnitGroups,
    List<StatisticsAlarm> MissingSolution,
    int MissingSolutionAlarmCount,
    List<StatisticsAlarm> NewAndRising);

/// <summary>Alarm events in a period; of them Hög or Kritisk when they came in, and those whose alarm has an åtgärd.</summary>
public record StatisticsTotals(int Total, int HighOrCritical, int WithSolution);

public record StatisticsWeek(int Year, int Week, DateTime Start, int Count, bool InProgress);

/// <summary>One alarm and how often it came in. <see cref="Trend"/>: "new", "rising" or null.</summary>
public record StatisticsAlarm(int AlarmId, string EquipmentTitle, string? AlarmCode, string Title, string Severity,
    string? EquipmentType, string AreaTitle, int Count, int? PreviousCount, int SolutionCount, DateTime FirstAt, DateTime LastAt,
    string? Trend, bool IsAcknowledgeOnly = false)
{
    public const string TrendNew = "new";
    public const string TrendRising = "rising";
}

public record StatisticsUnitGroup(string EquipmentType, string Label, int Total, List<StatisticsUnit> Units);

public record StatisticsUnit(int EquipmentId, string Title, int Count);

/// <summary>
/// Statistik for one unit (GET /api/statistics/equipment/{id}). <see cref="Peers"/> and <see cref="SameCode"/> are null
/// when the unit has no type of its own or is alone in its type.
/// </summary>
public record UnitStatisticsReport(
    int EquipmentId,
    string Title,
    string? EquipmentType,
    string? TypeLabel,
    int AreaId,
    string AreaTitle,
    int Days,
    DateTime From,
    DateTime To,
    bool HasPrevious,
    DateTime? DataSince,
    StatisticsTotals Current,
    StatisticsTotals? Previous,
    List<StatisticsWeek> Weeks,
    List<int> Heatmap,
    List<StatisticsUnitAlarm> Alarms,
    List<StatisticsUnit>? Peers,
    StatisticsCodeMatrix? SameCode);

/// <summary>An alarm on the unit and its count in each of the last 12 weeks, the current week last.</summary>
public record StatisticsUnitAlarm(StatisticsAlarm Alarm, List<int> LastWeeks);

/// <summary>The unit's top codes (rows) on each unit of its type (columns): Counts[row][column].</summary>
public record StatisticsCodeMatrix(List<string> Codes, List<StatisticsUnit> Units, List<List<int>> Counts);

/// <summary>Where a "Vem ringer man?" order belongs, as the API's address names it.</summary>
public static class ContactScopes
{
    public const string Areas = "areas";
    public const string Equipment = "equipment";
    public const string Alarms = "alarms";

    /// <summary>The address name for a scope as the API reports it ("Area", "Equipment", "Alarm").</summary>
    public static string FromApi(string scope) => scope switch
    {
        "Area" => Areas,
        "Equipment" => Equipment,
        _ => Alarms
    };
}

/// <summary>A person in a "Vem ringer man?" order (admin only, not synced). <see cref="Phone"/> is in +46 form.</summary>
public record ContactInOrder(int ContactId, string Name, string RoleName, string Phone, string? Note);

/// <summary>Where an inherited order comes from ("Area" or "Equipment") and who is in it (may be nobody).</summary>
public record ContactOrderSource(string Scope, int ScopeId, string Title, List<ContactInOrder> Contacts);

/// <summary>
/// The order of an avdelning, unit or alarm. <see cref="Contacts"/> is its own (empty: it inherits
/// <see cref="Inherited"/>, which is null for an avdelning).
/// </summary>
public record ContactOrder(string Scope, int ScopeId, string Title, List<ContactInOrder> Contacts, ContactOrderSource? Inherited);

/// <summary>One place a contact is called from: <see cref="Position"/> 1 is first; <see cref="NextName"/> moves up if it goes.</summary>
public record ContactUsage(string Scope, int ScopeId, string Title, int Position, string? NextName, string? UnitTitle);

/// <summary>
/// A contact's place in the "Vem ringer man?" order of an avdelning, unit or alarm (exactly one id set), as synced.
/// <see cref="Position"/> 0 is called first.
/// </summary>
public record ContactOrderEntry(int ContactId, int? AreaId, int? EquipmentId, int? AlarmId, int Position);

/// <summary>
/// Who to call for an alarm. The same rule as the server's ContactOrderService.Resolve: the alarm's own order, else its
/// unit's, else its avdelning's; an empty order is no order (it inherits). Contacts missing from the list are skipped.
/// </summary>
public static class ContactResolver
{
    public static IReadOnlyList<Contact> Resolve(int alarmId, int equipmentId, int areaId,
        IEnumerable<ContactOrderEntry> entries, IReadOnlyDictionary<int, Contact> contacts)
    {
        var all = entries as IReadOnlyCollection<ContactOrderEntry> ?? entries.ToList();
        foreach (var level in new Func<ContactOrderEntry, bool>[]
                 {
                     e => e.AlarmId == alarmId,
                     e => e.EquipmentId == equipmentId,
                     e => e.AreaId == areaId
                 })
        {
            var people = all.Where(level).OrderBy(e => e.Position)
                .Select(e => contacts.GetValueOrDefault(e.ContactId)).OfType<Contact>().ToList();
            if (people.Count > 0) return people;
        }
        return [];
    }
}

// ---- From the operators: "Hjälpte instruktionen?", synpunkter and förslag (see OperatorFeedback) ----

/// <summary>The quick reasons after Nej, as the API names them, with the text the operator taps.</summary>
public static class FeedbackReasons
{
    public const string StepFailed = "StepFailed";
    public const string Unclear = "Unclear";
    public const string MissingStep = "MissingStep";
    public const string WrongForUnit = "WrongForUnit";

    public static readonly IReadOnlyList<string> All = [StepFailed, Unclear, MissingStep, WrongForUnit];

    public static string Label(string? reason) => reason switch
    {
        StepFailed => "Ett steg fungerade inte",
        Unclear => "Svår att förstå",
        MissingStep => "Saknar ett steg",
        WrongForUnit => "Stämmer inte för den här enheten",
        _ => "Övrigt"
    };
}

public static class SuggestionKinds
{
    public const string New = "New";
    public const string Change = "Change";
}

public static class SuggestionStatuses
{
    public const string Pending = "Pending";
    public const string Approved = "Approved";
    public const string Rejected = "Rejected";
}

/// <summary>
/// A förslag: <see cref="SuggestionKinds.New"/> (a new instruktion for the larm, with a title) or
/// <see cref="SuggestionKinds.Change"/> (a new text for <see cref="SolutionId"/>). <see cref="AuthorName"/> is optional.
/// </summary>
public record SuggestionRequest(string Kind, int AlarmId, int? SolutionId, string? Title, string? Content, string? Note, string? AuthorName);

public record Suggestion(
    int Id,
    string Kind,
    string Status,
    int AlarmId,
    int? SolutionId,
    string Title,
    string? Content,
    string? Note,
    string? AuthorName,
    DateTime CreatedAt,
    DateTime? ReviewedAt,
    string? RejectReason,
    int? ResultingSolutionId);

/// <summary>Approve, optionally as edited. Null keeps what the förslag or instruktion has; an empty EstimatedTime clears it.</summary>
public record ApproveSuggestionRequest(
    string? Title = null,
    string? Content = null,
    int? SortOrder = null,
    string? EstimatedTime = null,
    List<int>? AlarmIds = null);

/// <summary>
/// Ja, Nej and synpunkter for an instruktion on one larm (so one enhet) since the instruktion last changed
/// (<see cref="Since"/>). <see cref="AlarmId"/> null: answers from before they were per larm ("okänd enhet").
/// </summary>
public record SolutionReview(
    int SolutionId,
    int? AlarmId,
    string Title,
    DateTime Since,
    int Yes,
    int No,
    int Feedback,
    int UnreadFeedback,
    int PendingSuggestions,
    bool NeedsReview);

/// <summary>A synpunkt: the date only, never the time of day.</summary>
public record FeedbackItem(int Id, int? AlarmId, string? Reason, string? Text, DateOnly CreatedOn, bool IsRead);

/// <summary>An instruktion: a row per larm it is on, its synpunkter (each with its larm) and the förslag waiting.</summary>
public record SolutionReviewDetail(List<SolutionReview> Units, List<FeedbackItem> Feedback, List<Suggestion> PendingSuggestions);

/// <summary>The admin menu's badges.</summary>
public record FeedbackCounts(int PendingSuggestions, int NeedsReview);

/// <summary>What is typed in "Föreslå ändring" so far. Never the name: that is not kept on the PC.</summary>
public record SuggestionDraft(string? Title, string? Content, string? Note);

/// <summary>
/// How the copy in SharePoint is doing (admin only). <see cref="Off"/> says why it is off (Swedish), null when it is on.
/// <see cref="Connected"/>: a library is set, also when turned off. <see cref="CanSetUp"/> is false on a test database.
/// <see cref="NewCertificateExpiresAt"/>: a certificate is made and waits for the file from IT.
/// </summary>
public record SharePointStatus(string? Off, bool Running, DateTime? LastRunAt, DateTime? LastOkAt, string? Error, string? LibraryUrl,
    DateTime? CertificateExpiresAt, int Synced, int Archived, List<SharePointProblem> Problems,
    bool CanSetUp, bool Connected, string? SiteUrl, string? Library, DateTime? NewCertificateExpiresAt);

/// <summary>An instruktion whose files could not be updated. The server tries again by itself.</summary>
public record SharePointProblem(int SolutionId, string Error);

/// <summary>What larmcentralen-sharepoint.json from IT holds: ids, no secrets.</summary>
public record SharePointAnswer(string? TenantId, string? ClientId, string? CertificateThumbprint, string? DriveId)
{
    public const string FileName = "larmcentralen-sharepoint.json";

    /// <summary>Null when the text isn't such a file.</summary>
    public static SharePointAnswer? Parse(string text)
    {
        try
        {
            var answer = System.Text.Json.JsonSerializer.Deserialize<SharePointAnswer>(text.TrimStart('\uFEFF'), System.Text.Json.JsonSerializerOptions.Web);
            return answer is { TenantId: not null, ClientId: not null, CertificateThumbprint: not null, DriveId: not null } ? answer : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
