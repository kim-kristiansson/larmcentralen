using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Application.Services.SharePoint;

/// <summary>A folder in the library. The key says whose it is, whatever it is called.</summary>
public sealed record InstructionFolder(string Key, string Name);

/// <summary>
/// One file as it looks in SharePoint. An instruktion becomes a .docx for every larm it is linked to, in
/// avdelning/enhet and named "T101 M200.1 Temperatur elskåp", so it can be found without the app. The text as it is
/// written in the app is kept once, as a .md.
/// </summary>
public sealed partial class InstructionFile
{
    /// <summary>Raise it when the .md or .docx layout changes, so every file is uploaded again.</summary>
    private const int FormatVersion = 2;

    private const int MaxNameLength = 120, MaxFolderLength = 80, MaxTitleInName = 50;

    /// <summary>The limit of a single line text column in SharePoint.</summary>
    private const int MaxColumnLength = 255;

    public int SolutionId { get; }

    /// <summary>The larm this .docx is for, or <see cref="SharePointDocument.TextCopy"/> for the .md.</summary>
    public int AlarmId { get; }

    /// <summary>INS-00042 for the .md, INS-00042-17 for the .docx of larm 17.</summary>
    public string Key { get; }

    /// <summary>The instruktion's number, INS-00042.</summary>
    public string SolutionKey { get; }

    /// <summary>The instruktion's own title.</summary>
    public string Title { get; }

    /// <summary>What the file is about: unit, code and larm, or the instruktion's title for the .md.</summary>
    public string Heading { get; }

    public string Content { get; }
    public string Areas { get; }
    public string Units { get; }
    public string Codes { get; }

    /// <summary>The other units, "T102; T103 M200.2": with the code when it is another one.</summary>
    public string AlsoFor { get; } = "";

    /// <summary>The unit as its folder is called, "T101 Härdugn".</summary>
    public string UnitName { get; } = "";

    public DateTime ChangedAt { get; }

    /// <summary>From the library's first page and down. Empty for the .md, which has a place of its own.</summary>
    public IReadOnlyList<InstructionFolder> Folders { get; } = [];

    /// <summary>With the extension.</summary>
    public string Name { get; private set; }

    public bool IsText => AlarmId == SharePointDocument.TextCopy;
    public string Path => string.Join('/', Folders.Select(f => f.Name).Append(Name));

    public string Hash => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(
        string.Join('\n', FormatVersion, Path, Heading, UnitName, Areas, AlsoFor, Markdown))));

    /// <summary>Every file there should be in SharePoint for these instruktioner.</summary>
    public static List<InstructionFile> All(IReadOnlyCollection<Solution> solutions)
    {
        var perAlarm = solutions.SelectMany(s => s.Alarms).CountBy(a => a.Id).ToDictionary();
        var files = new List<InstructionFile>();
        foreach (var solution in solutions)
        {
            files.AddRange(solution.Alarms.OrderBy(a => a.Id).Select(a => new InstructionFile(solution, a, perAlarm[a.Id] > 1)));
            files.Add(new InstructionFile(solution));
        }
        // Two files can't have the same name in a folder. Both get their number, so neither depends on the other.
        foreach (var same in files.GroupBy(f => f.Path, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).ToList())
            foreach (var file in same)
                file.Name = WithKey(file.Name, file.Key);
        return files;
    }

    /// <summary>INS-00042.</summary>
    public static string KeyOf(int solutionId) => $"INS-{solutionId:D5}";

    public static string KeyOf(int solutionId, int alarmId)
        => alarmId == SharePointDocument.TextCopy ? KeyOf(solutionId) : $"{KeyOf(solutionId)}-{alarmId}";

    /// <summary>The name with its number, for _Arkiv, where files from every unit lie together.</summary>
    public static string WithKey(string name, string key)
    {
        if (name.Contains(key, StringComparison.Ordinal)) return name;
        var dot = name.LastIndexOf('.');
        return $"{name[..dot]} ({key}){name[dot..]}";
    }

    /// <summary>The .md.</summary>
    private InstructionFile(Solution solution)
    {
        SolutionId = solution.Id;
        AlarmId = SharePointDocument.TextCopy;
        Key = SolutionKey = KeyOf(solution.Id);
        Title = Heading = solution.Title.Trim();
        Content = (solution.Content ?? "").ReplaceLineEndings("\n").Trim();
        ChangedAt = solution.UpdatedAt ?? solution.CreatedAt;
        Areas = Join(solution.Alarms.Select(a => a.Equipment.Area.Title));
        Units = Join(solution.Alarms.Select(a => a.Equipment.Title));
        Codes = Join(solution.Alarms.Select(a => a.AlarmCode?.Code));
        Name = Cut(Clean($"{Key} {Title}"), MaxNameLength) + ".md";
    }

    /// <summary>The .docx for one larm.</summary>
    private InstructionFile(Solution solution, Alarm alarm, bool severalOnAlarm) : this(solution)
    {
        var unit = alarm.Equipment;
        var code = alarm.AlarmCode?.Code.Trim() ?? "";
        AlarmId = alarm.Id;
        Key = KeyOf(solution.Id, alarm.Id);
        Areas = unit.Area.Title.Trim();
        Units = unit.Title.Trim();
        Codes = code;
        Heading = Spaced(Units, code, alarm.Title.Trim());
        UnitName = Spaced(Units, TypeOf(unit), DisplayNameOf(unit));
        AlsoFor = Join(solution.Alarms.Where(a => a.Id != alarm.Id).Select(a =>
        {
            var other = a.AlarmCode?.Code.Trim() ?? "";
            return other == code ? a.EquipmentId == alarm.EquipmentId ? null : a.Equipment.Title.Trim() : Spaced(a.Equipment.Title.Trim(), other);
        }));
        Folders =
        [
            new InstructionFolder($"avdelning-{unit.AreaId}", FolderName(Areas, $"Avdelning {unit.AreaId}")),
            new InstructionFolder($"enhet-{unit.Id}", FolderName(UnitName, $"Enhet {unit.Id}"))
        ];

        // The larm's text is what gives way in a long name, never the unit or the code.
        var title = severalOnAlarm ? Cut(Clean(Title), MaxTitleInName) : "";
        if (title.Length > 0) title = " - " + title;
        Name = Cut(Clean(Heading), MaxNameLength - title.Length) + title + ".docx";
    }

    /// <summary>The library's columns, created by scripts/sharepoint/2-Setup-SharePoint.ps1.</summary>
    public Dictionary<string, object?> Columns(int revision) => new()
    {
        ["Title"] = Fit(Heading),
        ["LcId"] = Key,
        ["LcInstruktion"] = Fit(Title),
        ["LcAvdelning"] = Fit(Areas),
        ["LcEnheter"] = Fit(Units),
        ["LcKoder"] = Fit(Codes),
        ["LcGallerAven"] = Fit(AlsoFor),
        // Without a status the .md stays out of a view that shows the active ones.
        ["LcStatus"] = IsText ? null : "Aktiv",
        ["LcRevision"] = revision,
        ["LcAndrad"] = Utc(ChangedAt),
        ["LcHash"] = Hash
    };

    public byte[] ToBytes() => IsText ? Encoding.UTF8.GetBytes(Markdown) : InstructionDocx.Create(this);

    /// <summary>The text exactly as in the app, after a small header so the file makes sense on its own.</summary>
    private string Markdown
    {
        get
        {
            var md = new StringBuilder("---\n");
            void Line(string name, string value) => md.Append(name).Append(": ").Append(Quote(value)).Append('\n');
            Line("id", SolutionKey);
            Line("titel", Title);
            Line("avdelning", Areas);
            Line("enheter", Units);
            Line("larmkoder", Codes);
            Line("andrad", Utc(ChangedAt));
            return md.Append("---\n\n").Append(Content).Append('\n').ToString();
        }
    }

    /// <summary>"Övrigt" says nothing, and a type that only repeats the unit's name neither.</summary>
    private static string TypeOf(Equipment unit)
        => unit.EquipmentType?.Trim() is { Length: > 0 } type && type != "Övrigt" && !Same(type, unit.Title) ? type : "";

    private static string DisplayNameOf(Equipment unit)
        => unit.DisplayName?.Trim() is { Length: > 0 } name && !Same(name, unit.Title) ? $"({name})" : "";

    private static bool Same(string a, string b) => a.Trim().Equals(b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string Utc(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>A double-quoted YAML string.</summary>
    private static string Quote(string value)
        => $"\"{Whitespace().Replace(value, " ").Replace("\\", @"\\").Replace("\"", "\\\"")}\"";

    /// <summary>An underscore first would put it among the library's own folders, like _Arkiv.</summary>
    private static string FolderName(string name, string fallback)
        => Cut(Clean(name).TrimStart('_', '~', ' ', '.'), MaxFolderLength) is { Length: > 0 } clean ? clean : fallback;

    /// <summary>Only what SharePoint takes in names. "104:an" becomes "104an", not "104 an".</summary>
    private static string Clean(string name)
        => Whitespace().Replace(NotInFileNames().Replace(ColonInWord().Replace(name, ""), " "), " ").Trim(' ', '.');

    private static string Cut(string name, int max)
    {
        if (name.Length <= max) return name;
        // Never half of a surrogate pair.
        return name[..(char.IsHighSurrogate(name[max - 1]) ? max - 1 : max)].TrimEnd(' ', '.');
    }

    private static string? Fit(string value)
        => value.Length == 0 ? null : value.Length <= MaxColumnLength ? value : value[..(MaxColumnLength - 1)] + "…";

    private static string Spaced(params string[] parts) => string.Join(' ', parts.Where(p => p.Length > 0));

    private static string Join(IEnumerable<string?> values)
        => string.Join("; ", values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim())
            .Distinct().Order(StringComparer.Ordinal));

    [GeneratedRegex("""["*:<>?/\\|#%\p{Cc}]""")]
    private static partial Regex NotInFileNames();

    [GeneratedRegex(@"(?<=[\p{L}\p{Nd}]):(?=[\p{L}\p{Nd}])")]
    private static partial Regex ColonInWord();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
