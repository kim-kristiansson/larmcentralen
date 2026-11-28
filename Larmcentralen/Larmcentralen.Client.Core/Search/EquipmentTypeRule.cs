using System.Text.RegularExpressions;
using Larmcentralen.Client.Core.Models;

namespace Larmcentralen.Client.Core.Search;

/// <summary>
/// Picks a new unit's type from its designation, the same rule the server uses (Domain EquipmentType): the letters the
/// designation starts with, when a digit follows them straight away, must equal a type's prefix exactly, ignoring case.
/// T105 matches "T"; TA12 matches only "TA", never "T"; TELEALARM, MAIN and Unilader match nothing (no number).
/// No match means Övrigt. Used to preselect the type in the unit form; the server decides when no type is sent.
/// </summary>
public static partial class EquipmentTypeRule
{
    /// <summary>"T" for T105, "TA" for TA12; null when the designation doesn't start with letters and then a digit.</summary>
    public static string? LeadingLetters(string? title)
    {
        var match = LeadingLettersRegex().Match(title?.Trim() ?? "");
        return match.Success ? match.Groups[1].Value : null;
    }

    public static bool Matches(string? title, string? prefix)
        => !string.IsNullOrWhiteSpace(prefix) && LeadingLetters(title) is { } letters
           && string.Equals(letters, prefix.Trim(), StringComparison.CurrentCultureIgnoreCase);

    /// <summary>The type whose prefix the designation matches, or null (then the unit is Övrigt).</summary>
    public static EquipmentType? Resolve(string? title, IEnumerable<EquipmentType> types)
        => types.FirstOrDefault(t => !t.IsOther && Matches(title, t.Prefix));

    /// <summary>Letters only (å, ä and ö included).</summary>
    public static bool IsValidPrefix(string prefix) => PrefixRegex().IsMatch(prefix);

    [GeneratedRegex(@"^(\p{L}+)\d")]
    private static partial Regex LeadingLettersRegex();

    [GeneratedRegex(@"^\p{L}+$")]
    private static partial Regex PrefixRegex();
}
