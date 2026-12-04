using System.Text.RegularExpressions;
using Larmcentralen.Client.Core.Models;

namespace Larmcentralen.Client.UI.Services;

/// <summary>One line of a <see cref="FeedbackFormat.LineDiff"/>: unchanged, removed or added.</summary>
public enum DiffKind { Same, Removed, Added }

public readonly record struct DiffLine(DiffKind Kind, string Text);

/// <summary>Text for Från operatörerna (förslag, synpunkter) and the line diff of a förslag.</summary>
public static partial class FeedbackFormat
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

    /// <summary>
    /// A line diff of two Markdown texts (longest common subsequence of the lines), for "Skillnader" on a förslag.
    /// Blank lines are left out: Markdown uses them only to separate blocks. Within a changed stretch the removed
    /// lines come first, then the added ones. Our own pictures are shown as "[Bild: Bildtext]".
    /// </summary>
    public static IReadOnlyList<DiffLine> LineDiff(string? before, string? after)
    {
        var a = Lines(before);
        var b = Lines(after);
        // lcs[i, j]: length of the longest common subsequence of a[i..] and b[j..].
        var lcs = new int[a.Count + 1, b.Count + 1];
        for (var i = a.Count - 1; i >= 0; i--)
        for (var j = b.Count - 1; j >= 0; j--)
            lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        var result = new List<DiffLine>();
        int x = 0, y = 0;
        while (x < a.Count || y < b.Count)
        {
            if (x < a.Count && y < b.Count && a[x] == b[y])
            {
                result.Add(new DiffLine(DiffKind.Same, a[x]));
                x++;
                y++;
            }
            else if (y == b.Count || (x < a.Count && lcs[x + 1, y] >= lcs[x, y + 1]))
                result.Add(new DiffLine(DiffKind.Removed, a[x++]));
            else
                result.Add(new DiffLine(DiffKind.Added, b[y++]));
        }
        return result.ConvertAll(l => l with { Text = PictureInText().Replace(l.Text, m => m.Groups[1].Length > 0 ? $"[Bild: {m.Groups[1]}]" : "[Bild]") });
    }

    [GeneratedRegex(@"!\[((?:\\.|[^\]\\])*)\]\(bilder/[0-9a-f]{32}\.(?:jpg|png)\)")]
    private static partial Regex PictureInText();

    /// <summary>The editor writes a space at the edge of a text as "&amp;#x20;". It means nothing to the reader, so a
    /// space typed first or last in a step is neither shown as a code nor counted as a change.</summary>
    private static string WithoutSpaceCodes(string line)
        => Regex.Replace(line, @"(?<=^|\s)(&#x20;)+", "").Replace("&#x20;", " ");

    private static List<string> Lines(string? text)
        => (text ?? "").Replace("\r\n", "\n").Split('\n')
            .Select(l => WithoutSpaceCodes(l).TrimEnd())
            .Where(l => l.Length > 0)
            .ToList();
}
