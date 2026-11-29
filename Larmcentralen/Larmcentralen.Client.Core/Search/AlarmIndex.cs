using Larmcentralen.Client.Core.Models;

namespace Larmcentralen.Client.Core.Search;

/// <summary>
/// A search. <see cref="AlarmCode"/>: only alarms with that code (any case), or <see cref="WithoutCode"/> for alarms
/// that have none; null for all.
/// </summary>
public record AlarmSearchQuery(
    string? Text,
    int? AreaId = null,
    int? EquipmentId = null,
    string? Severity = null,
    int Skip = 0,
    int Take = AlarmSearchQuery.PageSize,
    string? AlarmCode = null)
{
    public const int PageSize = 10;

    /// <summary>The code filter value for "Utan larmkod". Never a real code: codes have no spaces.</summary>
    public const string WithoutCode = "utan larmkod";

    /// <summary>True when the alarm passes the code filter.</summary>
    public bool MatchesCode(string? alarmCode)
        => AlarmCode is null
           || (AlarmCode == WithoutCode
               ? string.IsNullOrWhiteSpace(alarmCode)
               : string.Equals(alarmCode?.Trim(), AlarmCode.Trim(), StringComparison.OrdinalIgnoreCase));
}

public record AlarmSearchResult(IReadOnlyList<AlarmView> Items, int TotalCount)
{
    public static readonly AlarmSearchResult Empty = new([], 0);
    public bool HasMore(int shown) => shown < TotalCount;
}

/// <summary>
/// An immutable in-memory index over the local copy. Search runs here, not in SQLite:
/// a few hundred alarms search in well under a millisecond, and .NET's case folding
/// handles å, ä and ö correctly where SQLite's LIKE only folds ASCII.
/// </summary>
public sealed class AlarmIndex
{
    private readonly Dictionary<int, Area> _areas;
    private readonly Dictionary<int, Equipment> _equipment;
    private readonly Dictionary<int, IndexedAlarm> _alarms;
    private readonly ILookup<int, Solution> _solutionsByAlarm;
    private readonly ILookup<int, int> _alarmIdsBySolution;
    private readonly Dictionary<int, Solution> _solutions;
    private readonly Dictionary<int, AlarmCode> _codes;

    public static readonly AlarmIndex Empty = new(new SyncSnapshot(DateTime.MinValue, [], [], [], []));

    public AlarmIndex(SyncSnapshot snapshot)
    {
        _areas = snapshot.Areas.ToDictionary(a => a.Id);
        _equipment = snapshot.Equipment.ToDictionary(e => e.Id);
        _solutions = snapshot.Solutions.ToDictionary(s => s.Id);
        _codes = (snapshot.AlarmCodes ?? []).ToDictionary(c => c.Id);
        _contacts = (snapshot.Contacts ?? []).ToDictionary(c => c.Id);
        _contactOrders = snapshot.ContactOrders ?? [];
        _contactsSynced = snapshot.Contacts is not null;
        SupportsAlarmCodes = snapshot.AlarmCodes is not null;

        // A server without shared solutions sends no links: each solution then belongs to its AlarmId only,
        // and the app hides everything about sharing.
        SupportsSharing = snapshot.AlarmSolutions is not null;
        var links = (snapshot.AlarmSolutions ?? snapshot.Solutions.Select(s => new AlarmSolution(s.AlarmId, s.Id)).ToList())
            .Where(l => _solutions.ContainsKey(l.SolutionId))
            .Distinct()
            .ToList();
        _solutionsByAlarm = links.ToLookup(l => l.AlarmId, l => _solutions[l.SolutionId]);
        _alarmIdsBySolution = links.ToLookup(l => l.SolutionId, l => l.AlarmId);

        _alarms = new Dictionary<int, IndexedAlarm>(snapshot.Alarms.Count);
        foreach (var alarm in snapshot.Alarms)
        {
            // An alarm whose equipment or area is missing is skipped rather than shown half-empty.
            if (!_equipment.TryGetValue(alarm.EquipmentId, out var equipment)) continue;
            if (!_areas.TryGetValue(equipment.AreaId, out var area)) continue;
            _alarms[alarm.Id] = new IndexedAlarm(new AlarmView(alarm, equipment, area));
        }

        Areas = snapshot.Areas.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Equipment = snapshot.Equipment.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        SupportsEquipmentTypes = snapshot.EquipmentTypes is not null;
        Types = (snapshot.EquipmentTypes ?? [])
            .OrderBy(t => t.IsOther ? 1 : 0)
            .ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<Area> Areas { get; }
    public IReadOnlyList<Equipment> Equipment { get; }
    public int AlarmCount => _alarms.Count;

    public IEnumerable<Equipment> EquipmentInArea(int? areaId)
        => areaId is null ? Equipment : Equipment.Where(e => e.AreaId == areaId);

    /// <summary>Orders unit titles and codes the way people expect: T2 before T10.</summary>
    public static IComparer<string> NaturalOrder => NaturalComparer.Instance;

    /// <summary>How many alarms the unit has (a unit with alarms cannot be removed).</summary>
    public int AlarmCountFor(int equipmentId) => _alarms.Values.Count(a => a.View.Equipment.Id == equipmentId);

    /// <summary>Every unit type in use, trimmed, each once, alphabetically.</summary>
    public IReadOnlyList<string> EquipmentTypesInUse()
        => Equipment.Select(TypeOf).OfType<string>()
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>
    /// The unit types kept under Enhetstyper, alphabetically with Övrigt last. Empty from a server without the list
    /// (see <see cref="SupportsEquipmentTypes"/>).
    /// </summary>
    public IReadOnlyList<EquipmentType> Types { get; }

    /// <summary>True when the server sends the list of unit types with their prefix rules.</summary>
    public bool SupportsEquipmentTypes { get; private init; }

    /// <summary>The type a new unit with this designation gets from the prefix rules; null means Övrigt.</summary>
    public EquipmentType? TypeForTitle(string? title) => EquipmentTypeRule.Resolve(title, Types);

    /// <summary>How many units have the type. Övrigt counts units with no type, or one not in the list, too.</summary>
    public int UnitCountForType(EquipmentType type)
        => Equipment.Count(e => TypeOf(e) is { } name
            ? string.Equals(name, type.Name.Trim(), StringComparison.CurrentCultureIgnoreCase)
              || (type.IsOther && !Types.Any(t => string.Equals(t.Name.Trim(), name, StringComparison.CurrentCultureIgnoreCase)))
            : type.IsOther);

    /// <summary>
    /// The plural for "Alla härdugnar med samma kod": the type's own (Flertal under Enhetstyper), else "enheter av typen
    /// Pump"; "enheter" for a unit without a type.
    /// </summary>
    public string PluralOf(Equipment equipment)
    {
        if (TypeOf(equipment) is not { } name) return "enheter";
        var type = Types.FirstOrDefault(t => string.Equals(t.Name.Trim(), name, StringComparison.CurrentCultureIgnoreCase));
        return string.IsNullOrWhiteSpace(type?.PluralName) ? $"enheter av typen {name}" : type.PluralName.Trim();
    }

    public AlarmDetails? GetDetails(int alarmId)
    {
        if (!_alarms.TryGetValue(alarmId, out var indexed)) return null;
        var view = indexed.View;
        var solutions = _solutionsByAlarm[alarmId].OrderBy(s => s.SortOrder).ThenBy(s => s.Id).ToList();
        return new AlarmDetails(view.Alarm, view.Equipment, view.Area, solutions);
    }

    /// <summary>Kvitteringslarm or not, and how many åtgärder: what the search list shows under "Gör så här".</summary>
    private readonly Dictionary<int, Contact> _contacts;
    private readonly IReadOnlyList<ContactOrderEntry> _contactOrders;
    private readonly bool _contactsSynced;

    /// <summary>
    /// Who to call for the alarm, first called first: its own order, else its unit's, else its avdelning's (see
    /// <see cref="ContactResolver"/>). Empty when none of them has anyone, or the server doesn't sync contacts.
    /// </summary>
    public IReadOnlyList<Contact> ContactsFor(int alarmId)
        => _alarms.TryGetValue(alarmId, out var a)
            ? ContactResolver.Resolve(alarmId, a.View.Equipment.Id, a.View.Area.Id, _contactOrders, _contacts)
            : [];

    /// <summary>The avdelning's own order (its "Kontaktordning", the default for everything on it), first called first.</summary>
    public IReadOnlyList<Contact> AreaOrder(int areaId)
        => _contactOrders.Where(e => e.AreaId == areaId).OrderBy(e => e.Position)
            .Select(e => _contacts.GetValueOrDefault(e.ContactId)).OfType<Contact>().ToList();

    /// <summary>The unit's own order, first called first; empty when it inherits its avdelning's.</summary>
    public IReadOnlyList<Contact> UnitOrder(int equipmentId)
        => _contactOrders.Where(e => e.EquipmentId == equipmentId).OrderBy(e => e.Position)
            .Select(e => _contacts.GetValueOrDefault(e.ContactId)).OfType<Contact>().ToList();

    /// <summary>How many contact people are synced (0 from a server that doesn't sync contacts).</summary>
    public int ContactCount => _contacts.Count;

    /// <summary>True when the server sends contacts with the sync (summaries can then be shown offline).</summary>
    public bool SupportsContacts => _contactsSynced;

    /// <summary>
    /// The unit's alarms that still need an åtgärd: no åtgärd and not a kvitteringslarm (those need none). Ordered by
    /// code (natural order, codeless last), then title.
    /// </summary>
    public IReadOnlyList<AlarmView> AlarmsWithoutSolution(int equipmentId)
        => _alarms.Values.Select(a => a.View)
            .Where(v => v.Equipment.Id == equipmentId && !v.Alarm.IsAcknowledgeOnly && !_solutionsByAlarm[v.Alarm.Id].Any())
            .OrderBy(v => string.IsNullOrWhiteSpace(v.Alarm.AlarmCode) ? 1 : 0)
            .ThenBy(v => v.Alarm.AlarmCode ?? "", NaturalComparer.Instance)
            .ThenBy(v => v.Alarm.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public AlarmGuidance GuidanceFor(Alarm alarm)
        => new(alarm.IsAcknowledgeOnly, _solutionsByAlarm[alarm.Id].Count());

    public Solution? GetSolution(int solutionId)
        => _solutions.GetValueOrDefault(solutionId);

    public IReadOnlyList<AlarmView> GetByIds(IEnumerable<int> ids)
        => ids.Select(id => _alarms.TryGetValue(id, out var a) ? a.View : null).OfType<AlarmView>().ToList();

    /// <summary>
    /// True when the server sends which alarms each solution belongs to. False for a server that
    /// predates shared solutions; then the app shows no sharing features.
    /// </summary>
    public bool SupportsSharing { get; private init; }

    /// <summary>True when the server sends the shared list of alarm codes (then the code is picked from it).</summary>
    public bool SupportsAlarmCodes { get; private init; }

    public AlarmCode? GetCode(int codeId) => _codes.GetValueOrDefault(codeId);

    /// <summary>
    /// The same alarm code on other units of the same type: for M200.0 on T101, M200.0 on T102, T103 and T104 (with their
    /// own text). Units with no type, or "Övrigt", are never related to other units. Alarms without a code have none.
    /// Ordered by unit (natural order).
    /// </summary>
    public IReadOnlyList<AlarmView> SameCode(int alarmId)
    {
        if (!_alarms.TryGetValue(alarmId, out var current)) return [];
        var type = TypeOf(current.View.Equipment);
        var code = NormaliseCode(current.View.Alarm.AlarmCode);
        if (code is null || type is null || type == OtherType) return [];

        return _alarms.Values
            .Select(a => a.View)
            .Where(v => v.Equipment.Id != current.View.Equipment.Id && TypeOf(v.Equipment) == type
                        && NormaliseCode(v.Alarm.AlarmCode) == code)
            .OrderBy(v => v.Equipment.Title, NaturalComparer.Instance)
            .ToList();
    }

    /// <summary>
    /// Alarm codes to pick from for an alarm on <paramref name="equipmentId"/>: each code once, filtered by what is typed
    /// (anywhere in the code, any case), ordered by code (natural order: M2.1 before M10.1). A code the unit already has on
    /// another alarm than <paramref name="editingAlarmId"/> is listed with the reason it cannot be picked.
    /// </summary>
    public IReadOnlyList<CodeOption> SearchCodes(string? text, int equipmentId, int? editingAlarmId = null, int take = 50)
    {
        var term = NormaliseCode(text);
        var used = _alarms.Values.Select(a => a.View.Alarm)
            .Where(a => a.AlarmCodeId is not null)
            .ToLookup(a => a.AlarmCodeId!.Value);

        return _codes.Values
            .Where(c => term is null || c.Code.Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => term is not null && !c.Code.StartsWith(term, StringComparison.OrdinalIgnoreCase) ? 1 : 0)
            .ThenBy(c => c.Code, NaturalComparer.Instance)
            .Take(Math.Max(0, take))
            .Select(c =>
            {
                var alarms = used[c.Id].ToList();
                var taken = alarms.Any(a => a.EquipmentId == equipmentId && a.Id != editingAlarmId);
                return new CodeOption(c, alarms.Select(a => a.EquipmentId).Distinct().Count(),
                    taken ? "Finns redan på den här enheten" : null);
            })
            .ToList();
    }

    /// <summary>The type name units without a type are grouped under, and that gets no suggestions.</summary>
    public const string OtherType = EquipmentType.OtherName;

    /// <summary>Every alarm a solution belongs to, ordered by unit (natural order: T2 before T10).</summary>
    public IReadOnlyList<AlarmView> AlarmsForSolution(int solutionId)
        => _alarmIdsBySolution[solutionId]
            .Select(id => _alarms.TryGetValue(id, out var a) ? a.View : null)
            .OfType<AlarmView>()
            .OrderBy(v => v.Equipment.Title, NaturalComparer.Instance)
            .ThenBy(v => v.Alarm.Id)
            .ToList();

    /// <summary>
    /// Units grouped by type for lists such as the unit filter: types alphabetically, <see cref="OtherType"/>
    /// last (units without a type go there). One group with a null name when no unit has a type.
    /// </summary>
    public IReadOnlyList<(string? Type, IReadOnlyList<Equipment> Units)> EquipmentByType(int? areaId)
    {
        var units = EquipmentInArea(areaId).ToList();
        if (units.All(e => TypeOf(e) is null)) return [(null, units)];

        return units
            .GroupBy(e => TypeOf(e) ?? OtherType)
            .OrderBy(g => g.Key == OtherType ? 1 : 0)
            .ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => ((string?)g.Key, (IReadOnlyList<Equipment>)g.OrderBy(e => e.Title, NaturalComparer.Instance).ToList()))
            .ToList();
    }

    /// <summary>The unit's type, trimmed; null when it has none.</summary>
    public static string? TypeOf(Equipment equipment)
        => string.IsNullOrWhiteSpace(equipment.EquipmentType) ? null : equipment.EquipmentType.Trim();

    private static string? NormaliseCode(string? code)
        => string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant();

    /// <summary>
    /// Searches the alarms. Every typed term must match the start of a word in the alarm's
    /// code, title, equipment (technical or everyday name), area or description.
    /// Empty text with no filter returns nothing. Empty text with at least one filter lists every
    /// matching alarm, ordered by alarm code (natural order), alarms without a code last, then title.
    /// </summary>
    /// <summary>
    /// The codes that alarms in this area or on this unit have, each once (upper case), in natural order (M2.1 before
    /// M10.1), for the code filter. <paramref name="withoutCode"/> is true when some alarm there has no code.
    /// </summary>
    public IReadOnlyList<string> CodesIn(int? areaId, int? equipmentId, out bool withoutCode)
    {
        var views = _alarms.Values.Select(a => a.View)
            .Where(v => areaId is not { } area || v.Area.Id == area)
            .Where(v => equipmentId is not { } unit || v.Equipment.Id == unit)
            .ToList();
        withoutCode = views.Any(v => string.IsNullOrWhiteSpace(v.Alarm.AlarmCode));
        return views.Select(v => NormaliseCode(v.Alarm.AlarmCode)).OfType<string>().Distinct()
            .Order(NaturalComparer.Instance).ToList();
    }

    public AlarmSearchResult Search(AlarmSearchQuery query)
    {
        var terms = Tokenize(query.Text);
        if (terms.Count == 0)
        {
            var hasFilter = query.AreaId is not null || query.EquipmentId is not null
                || !string.IsNullOrEmpty(query.Severity) || query.AlarmCode is not null;
            return hasFilter ? ListFiltered(query) : AlarmSearchResult.Empty;
        }

        var matches = new List<(IndexedAlarm Alarm, int Score)>();
        foreach (var alarm in _alarms.Values)
        {
            var view = alarm.View;
            if (query.AreaId is { } areaId && view.Area.Id != areaId) continue;
            if (query.EquipmentId is { } equipmentId && view.Equipment.Id != equipmentId) continue;
            if (!string.IsNullOrEmpty(query.Severity) && view.Alarm.Severity != query.Severity) continue;
            if (!query.MatchesCode(view.Alarm.AlarmCode)) continue;

            var total = 0;
            var all = true;
            foreach (var term in terms)
            {
                var score = alarm.Score(term);
                if (score == 0) { all = false; break; }
                total += score;
            }
            if (all) matches.Add((alarm, total));
        }

        var ordered = matches
            .OrderByDescending(m => m.Score)
            .ThenByDescending(m => Severity.Rank(m.Alarm.View.Alarm.Severity))
            .ThenBy(m => m.Alarm.View.Alarm.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(m => m.Alarm.View.Alarm.Id)
            .Skip(Math.Max(0, query.Skip))
            .Take(Math.Max(0, query.Take))
            .Select(m => m.Alarm.View)
            .ToList();

        return new AlarmSearchResult(ordered, matches.Count);
    }

    private AlarmSearchResult ListFiltered(AlarmSearchQuery query)
    {
        var matches = _alarms.Values
            .Select(a => a.View)
            .Where(v => query.AreaId is not { } areaId || v.Area.Id == areaId)
            .Where(v => query.EquipmentId is not { } equipmentId || v.Equipment.Id == equipmentId)
            .Where(v => string.IsNullOrEmpty(query.Severity) || v.Alarm.Severity == query.Severity)
            .Where(v => query.MatchesCode(v.Alarm.AlarmCode))
            .OrderBy(v => string.IsNullOrWhiteSpace(v.Alarm.AlarmCode) ? 1 : 0)
            .ThenBy(v => v.Alarm.AlarmCode ?? "", NaturalComparer.Instance)
            .ThenBy(v => v.Alarm.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(v => v.Alarm.Id)
            .ToList();

        var page = matches.Skip(Math.Max(0, query.Skip)).Take(Math.Max(0, query.Take)).ToList();
        return new AlarmSearchResult(page, matches.Count);
    }

    /// <summary>Compares strings so that digit runs are ordered by numeric value (M2.1 &lt; M10.1).</summary>
    private sealed class NaturalComparer : IComparer<string>
    {
        public static readonly NaturalComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            x ??= ""; y ??= "";
            int i = 0, j = 0;
            while (i < x.Length && j < y.Length)
            {
                if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
                {
                    var si = i; var sj = j;
                    while (i < x.Length && char.IsDigit(x[i])) i++;
                    while (j < y.Length && char.IsDigit(y[j])) j++;
                    var a = x.AsSpan(si, i - si).TrimStart('0');
                    var b = y.AsSpan(sj, j - sj).TrimStart('0');
                    if (a.Length != b.Length) return a.Length.CompareTo(b.Length);
                    var c = a.CompareTo(b, StringComparison.Ordinal);
                    if (c != 0) return c;
                    // Equal value: fewer leading zeros first, to keep the order deterministic.
                    var lead = (i - si).CompareTo(j - sj);
                    if (lead != 0) return lead;
                }
                else
                {
                    var c = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                    if (c != 0) return c;
                    i++; j++;
                }
            }
            return (x.Length - i).CompareTo(y.Length - j);
        }
    }

    internal static List<string> Tokenize(string? text)
        => string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Fold)
                .Distinct()
                .ToList();

    internal static string Fold(string s) => s.ToLowerInvariant();

    private sealed class IndexedAlarm
    {
        private readonly string _code;
        private readonly string _title;
        private readonly string _equipmentTitle;
        private readonly string _equipmentDisplayName;
        private readonly string _area;
        private readonly string _description;

        public IndexedAlarm(AlarmView view)
        {
            View = view;
            _code = Fold(view.Alarm.AlarmCode ?? "");
            _title = Fold(view.Alarm.Title);
            _equipmentTitle = Fold(view.Equipment.Title);
            _equipmentDisplayName = Fold(view.Equipment.DisplayName ?? "");
            _area = Fold($"{view.Area.Title} {view.Area.DisplayName}");
            _description = Fold(view.Alarm.Description ?? "");
        }

        public AlarmView View { get; }

        /// <summary>How well one term matches. 0 means no match. Higher ranks first.</summary>
        public int Score(string term)
        {
            // Alarm codes are matched anywhere, so "200.4" finds M200.4.
            if (_code.Length > 0)
            {
                if (_code == term) return 100;
                if (_code.StartsWith(term, StringComparison.Ordinal)) return 80;
                if (_code.Contains(term, StringComparison.Ordinal)) return 60;
            }

            if (_title.StartsWith(term, StringComparison.Ordinal)) return 50;
            if (_equipmentTitle == term || _equipmentDisplayName == term) return 45;
            if (StartsWord(_equipmentTitle, term) || StartsWord(_equipmentDisplayName, term)) return 40;
            if (StartsWord(_title, term)) return 30;
            if (StartsWord(_area, term)) return 20;
            if (StartsWord(_description, term)) return 10;
            return 0;
        }

        /// <summary>True when term starts the text or starts a word in it (after a space, dash, slash and so on).</summary>
        internal static bool StartsWord(string text, string term)
        {
            if (text.Length == 0) return false;
            var index = text.IndexOf(term, StringComparison.Ordinal);
            while (index >= 0)
            {
                if (index == 0 || !char.IsLetterOrDigit(text[index - 1])) return true;
                index = text.IndexOf(term, index + 1, StringComparison.Ordinal);
            }
            return false;
        }
    }
}

/// <summary>An alarm code offered in the code picker, with how many units use it.</summary>
public sealed record CodeOption(AlarmCode Code, int UnitCount, string? DisabledReason)
{
    public bool Disabled => DisabledReason is not null;
}
