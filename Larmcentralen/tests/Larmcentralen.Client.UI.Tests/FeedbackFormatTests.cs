using Larmcentralen.Client.UI.Services;

namespace Larmcentralen.Client.UI.Tests;

public class FeedbackFormatTests
{
    [Fact]
    public void Line_diff_keeps_unchanged_lines_and_shows_removed_before_added()
    {
        var diff = FeedbackFormat.LineDiff(
            "1. Stäng KV-1.\n2. Skruva loss kåpan under ugnen.\n3. Skölj filtret.",
            "1. Stäng KV-1.\n2. Öppna vänstra luckan.\n3. Skruva loss kåpan.\n4. Skölj filtret.\n5. Öppna KV-1.");

        Assert.Equal(
        [
            new(DiffKind.Same, "1. Stäng KV-1."),
            new(DiffKind.Removed, "2. Skruva loss kåpan under ugnen."),
            new(DiffKind.Removed, "3. Skölj filtret."),
            new(DiffKind.Added, "2. Öppna vänstra luckan."),
            new(DiffKind.Added, "3. Skruva loss kåpan."),
            new(DiffKind.Added, "4. Skölj filtret."),
            new(DiffKind.Added, "5. Öppna KV-1."),
        ], diff);
    }

    [Fact]
    public void Line_diff_ignores_blank_lines_and_line_endings()
    {
        var diff = FeedbackFormat.LineDiff("Rubrik\r\n\r\nText", "Rubrik\n\nText\n\nMer");

        Assert.Equal([new(DiffKind.Same, "Rubrik"), new(DiffKind.Same, "Text"), new(DiffKind.Added, "Mer")], diff);
    }

    [Fact]
    public void Line_diff_hides_the_editors_codes_for_spaces_at_the_edges()
    {
        var diff = FeedbackFormat.LineDiff("1. Stäng KV-1.\n2. Öppna luckan.",
            "1. Stäng KV-1.&#x20;\n2. &#x20;Öppna luckan.\n\n&#x20;Ring **skiftledaren**&#x20;sedan.\n\n&#x20;");

        Assert.Equal(
        [
            new(DiffKind.Same, "1. Stäng KV-1."),
            new(DiffKind.Same, "2. Öppna luckan."),
            new(DiffKind.Added, "Ring **skiftledaren** sedan."),
        ], diff);
    }

    [Fact]
    public void Line_diff_of_a_new_instruktion_is_all_added()
        => Assert.All(FeedbackFormat.LineDiff(null, "a\nb"), l => Assert.Equal(DiffKind.Added, l.Kind));

    [Theory]
    [InlineData(2026, 12, 2, "2 dec")]
    [InlineData(2025, 11, 14, "14 nov 2025")]
    public void Day_is_the_date_only(int year, int month, int day, string expected)
        => Assert.Equal(expected, FeedbackFormat.Day(new DateOnly(year, month, day), new DateOnly(2026, 12, 2)));

    [Fact]
    public void List_joins_with_och()
    {
        Assert.Equal("T101", FeedbackFormat.List(["T101"]));
        Assert.Equal("T101 och T103", FeedbackFormat.List(["T101", "T103"]));
        Assert.Equal("T101, T102 och T103", FeedbackFormat.List(["T101", "T102", "T103"]));
    }

    [Fact]
    public void A_picture_is_shown_by_its_bildtext_in_the_diff()
    {
        const string url = "bilder/0123456789abcdef0123456789abcdef.jpg";
        Assert.Equal([new DiffLine(DiffKind.Removed, "[Bild: Skåp]"), new DiffLine(DiffKind.Added, "[Bild]")],
            FeedbackFormat.LineDiff($"![Skåp]({url})", $"![]({url})"));
    }
}
