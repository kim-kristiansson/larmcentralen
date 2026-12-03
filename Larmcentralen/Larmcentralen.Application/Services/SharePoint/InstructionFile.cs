using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Larmcentralen.Domain.Entities;

namespace Larmcentralen.Application.Services.SharePoint;

/// <summary>An instruktion as it looks in SharePoint: file name, Markdown file, column values and a hash of it all.</summary>
public sealed partial class InstructionFile
{
    /// <summary>Raise it when the .md or .docx layout changes, so every file is uploaded again.</summary>
    private const int FormatVersion = 1;

    private const int MaxNameLength = 100;

    /// <summary>The limit of a single line text column in SharePoint.</summary>
    private const int MaxColumnLength = 255;

    public int SolutionId { get; }
    public string Key { get; }
    public string Title { get; }
    public string Content { get; }
    public string Areas { get; }
    public string Units { get; }
    public string Codes { get; }
    public DateTime ChangedAt { get; }

    /// <summary>Without extension: "INS-00042 T101 Termoelementfel".</summary>
    public string Name { get; }
    public string Markdown { get; }
    public string Hash { get; }

    public InstructionFile(Solution solution)
    {
        SolutionId = solution.Id;
        Key = KeyOf(solution.Id);
        Title = solution.Title.Trim();
        Content = (solution.Content ?? "").ReplaceLineEndings("\n").Trim();
        var units = Distinct(solution.Alarms.Select(a => a.Equipment.Title));
        Areas = string.Join("; ", Distinct(solution.Alarms.Select(a => a.Equipment.Area.Title)));
        Units = string.Join("; ", units);
        Codes = string.Join("; ", Distinct(solution.Alarms.Select(a => a.AlarmCode?.Code)));
        ChangedAt = solution.UpdatedAt ?? solution.CreatedAt;
        Name = NameOf(Key, units.FirstOrDefault(), Title);
        Markdown = ToMarkdown();
        Hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{FormatVersion}\n{Name}\n{Markdown}")));
    }

    /// <summary>INS-00042. Every file name starts with it, which is how a file is found again.</summary>
    public static string KeyOf(int solutionId) => $"INS-{solutionId:D5}";

    /// <summary>The library's columns, created by scripts/sharepoint/2-Setup-SharePoint.ps1.</summary>
    public Dictionary<string, object?> Columns(int revision) => new()
    {
        ["Title"] = Fit(Title),
        ["LcId"] = Key,
        ["LcAvdelning"] = Fit(Areas),
        ["LcEnheter"] = Fit(Units),
        ["LcKoder"] = Fit(Codes),
        ["LcStatus"] = "Aktiv",
        ["LcRevision"] = revision,
        ["LcAndrad"] = Utc(ChangedAt),
        ["LcHash"] = Hash
    };

    /// <summary>The text exactly as in the app, after a small header so the file makes sense on its own.</summary>
    private string ToMarkdown()
    {
        var md = new StringBuilder("---\n");
        void Line(string name, string value) => md.Append(name).Append(": ").Append(Quote(value)).Append('\n');
        Line("id", Key);
        Line("titel", Title);
        Line("avdelning", Areas);
        Line("enheter", Units);
        Line("larmkoder", Codes);
        Line("andrad", Utc(ChangedAt));
        return md.Append("---\n\n").Append(Content).Append('\n').ToString();
    }

    private static string Utc(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>A double-quoted YAML string.</summary>
    private static string Quote(string value)
        => $"\"{Whitespace().Replace(value, " ").Replace("\\", @"\\").Replace("\"", "\\\"")}\"";

    private static string NameOf(string key, string? unit, string title)
    {
        var name = string.Join(' ', new[] { key, unit, title }.Where(p => !string.IsNullOrWhiteSpace(p)));
        name = Whitespace().Replace(NotInFileNames().Replace(name, " "), " ").Trim(' ', '.');
        if (name.Length <= MaxNameLength) return name;
        // Never half of a surrogate pair.
        var length = char.IsHighSurrogate(name[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
        return name[..length].TrimEnd(' ', '.');
    }

    private static string Fit(string value) => value.Length <= MaxColumnLength ? value : value[..(MaxColumnLength - 1)] + "…";

    private static List<string> Distinct(IEnumerable<string?> values)
        => values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim())
            .Distinct().Order(StringComparer.Ordinal).ToList();

    [GeneratedRegex("""["*:<>?/\\|#%\p{Cc}]""")]
    private static partial Regex NotInFileNames();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
