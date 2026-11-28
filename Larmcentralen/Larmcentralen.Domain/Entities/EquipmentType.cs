using System.Text.RegularExpressions;

namespace Larmcentralen.Domain.Entities;

/// <summary>
/// A kind of unit, e.g. "Härdugn" or "Tvätt", kept by the admin under Enhetstyper. Units carry the type's name as text
/// (<see cref="Equipment.EquipmentType"/>), so older apps keep working; renaming a type renames it on its units too.
/// <see cref="Prefix"/> picks the type for a new unit from its designation: "T" gives T101 and T105 the type Härdugn.
/// <see cref="OtherName"/> (Övrigt) is built in: units no rule matches get it, and it can't be renamed, removed or given
/// a prefix. Names and prefixes are unique, ignoring case.
/// </summary>
public partial class EquipmentType
{
    public const string OtherName = "Övrigt";
    public const int NameMaxLength = 50;
    public const int PluralNameMaxLength = 60;
    public const int PrefixMaxLength = 10;

    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;

    /// <summary>"härdugnar", used in "Alla härdugnar med samma kod". Optional.</summary>
    public string? PluralName { get; set; }

    /// <summary>The letters a designation starts with, upper case (e.g. "T"). Optional; never on Övrigt.</summary>
    public string? Prefix { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public bool IsOther => IsOtherName(Name);

    public static bool IsOtherName(string? name)
        => string.Equals(name?.Trim(), OtherName, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>
    /// The letters a designation starts with when a digit follows them straight away: "T" for T105, "TA" for TA12.
    /// Null for TELEALARM, MAIN or Unilader (no number after the letters) and for 12A (no letters first).
    /// </summary>
    public static string? LeadingLetters(string? title)
    {
        var match = LeadingLettersRegex().Match(title?.Trim() ?? "");
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>True when the designation's leading letters are exactly this prefix, ignoring case (TA12 is not "T").</summary>
    public static bool Matches(string? title, string? prefix)
        => !string.IsNullOrWhiteSpace(prefix) && LeadingLetters(title) is { } letters
           && string.Equals(letters, prefix.Trim(), StringComparison.CurrentCultureIgnoreCase);

    /// <summary>The type whose prefix the designation matches; null when none does (the unit is then Övrigt).</summary>
    public static EquipmentType? Resolve(string? title, IEnumerable<EquipmentType> types)
        => types.FirstOrDefault(t => !t.IsOther && Matches(title, t.Prefix));

    /// <summary>Letters only (å, ä and ö included), no spaces or digits.</summary>
    public static bool IsValidPrefix(string prefix) => PrefixRegex().IsMatch(prefix);

    [GeneratedRegex(@"^(\p{L}+)\d")]
    private static partial Regex LeadingLettersRegex();

    [GeneratedRegex(@"^\p{L}+$")]
    private static partial Regex PrefixRegex();
}
