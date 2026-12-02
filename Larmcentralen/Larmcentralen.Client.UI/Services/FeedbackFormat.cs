using Larmcentralen.Client.Core.Models;

namespace Larmcentralen.Client.UI.Services;

/// <summary>A run of words in a <see cref="RichDiff"/>: unchanged, removed or added.</summary>
public enum DiffKind { Same, Removed, Added }

/// <summary>Text for Från operatörerna (förslag, synpunkter).</summary>
public static class FeedbackFormat
{
    /// <summary>"2 dec", or "2 dec 2025" in another year. Never the time of day.</summary>
    public static string Day(DateOnly date, DateOnly? today = null)
    {
        var now = today ?? DateOnly.FromDateTime(DateTime.Now);
        var month = date.ToString("MMM", Format.Swedish).TrimEnd('.');
        return date.Year == now.Year ? $"{date.Day} {month}" : $"{date.Day} {month} {date.Year}";
    }

    /// <summary>The local date of a UTC time, as <see cref="Day(DateOnly, DateOnly?)"/>.</summary>
    public static string Day(DateTime utc, DateOnly? today = null)
        => Day(DateOnly.FromDateTime(DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime()), today);

    public static string KindLabel(string kind) => kind == SuggestionKinds.New ? "Ny instruktion" : "Ändring";

    /// <summary>"T101 och T103", "T101, T102 och T103".</summary>
    public static string List(IReadOnlyList<string> items) => items.Count switch
    {
        0 => "",
        1 => items[0],
        _ => $"{string.Join(", ", items.Take(items.Count - 1))} och {items[^1]}"
    };
}
