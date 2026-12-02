using Larmcentralen.Client.UI.Services;

namespace Larmcentralen.Client.UI.Tests;

/// <summary>"Skillnader" on a förslag: the whole instruktion, compared block by block and then word by word.</summary>
public class RichDiffTests
{
    private static List<(BlockChange, string)> Changes(string? before, string? after)
        => RichDiff.Compare(before, after).Select(b => (b.Change, b.Text)).ToList();

    [Fact]
    public void Removing_a_step_shows_only_that_step_removed_not_the_renumbered_ones_after_it()
    {
        var diff = Changes("1. Stäng KV-1.\n2. Vänta 3 minuter.\n3. Skölj filtret.\n", "1. Stäng KV-1.\n2. Skölj filtret.\n");

        Assert.Equal([(BlockChange.Same, "Stäng KV-1."), (BlockChange.Removed, "Vänta 3 minuter."), (BlockChange.Same, "Skölj filtret.")], diff);
    }

    [Fact]
    public void A_renumbered_list_is_unchanged()
        => Assert.All(RichDiff.Compare("1. a\n2. b\n3. c\n", "5. a\n6. b\n7. c\n"), b => Assert.Equal(BlockChange.Same, b.Change));

    [Fact]
    public void Numbers_are_the_new_ones_and_a_removed_step_keeps_its_old_number()
    {
        var diff = RichDiff.Compare("1. a\n2. borttaget steg\n3. c\n", "1. a\n2. c\n");

        Assert.Equal([1, 2, 2], diff.Select(b => b.Number!.Value));
        var html = RichDiff.ToHtml(diff);
        Assert.Contains("<li class=\"diff-del\" value=\"2\">", html);
        Assert.Equal(1, html.Split("<ol").Length - 1);
    }

    [Fact]
    public void A_changed_word_inside_a_step_is_marked_word_by_word()
    {
        var diff = RichDiff.Compare("1. Stäng KV-1.\n2. Skruva loss kåpan under ugnen.\n", "1. Stäng KV-1.\n2. Skruva loss luckan under ugnen.\n");

        var changed = Assert.Single(diff, b => b.Change != BlockChange.Same);
        Assert.Equal(BlockChange.Changed, changed.Change);
        Assert.Equal(
        [
            new(DiffKind.Same, "Skruva loss "),
            new(DiffKind.Removed, "kåpan"),
            new(DiffKind.Added, "luckan"),
            new(DiffKind.Same, " under ugnen."),
        ], changed.Words);
        var html = RichDiff.ToHtml(diff);
        Assert.Contains("<del class=\"word-del\">kåpan</del><ins class=\"word-ins\">luckan</ins>", html);
    }

    [Fact]
    public void A_new_box_is_added_whole_inside_its_box()
    {
        var diff = RichDiff.Compare("1. Stäng KV-1.\n", "> [!CAUTION]\n> Ugnen är het.\n\n1. Stäng KV-1.\n");

        Assert.Equal([(BlockChange.Added, "Ugnen är het."), (BlockChange.Same, "Stäng KV-1.")], diff.Select(b => (b.Change, b.Text)));
        Assert.Equal("caution", diff[0].Container);
        Assert.Contains("<div class=\"markdown-alert markdown-alert-caution\"><p class=\"diff-ins\">", RichDiff.ToHtml(diff));
    }

    [Fact]
    public void An_unrelated_new_text_is_removed_and_added_whole_not_mixed_word_by_word()
    {
        var diff = Changes("Ring elektrikern.", "Kontrollera säkringen i skåp 3.");

        Assert.Equal([(BlockChange.Removed, "Ring elektrikern."), (BlockChange.Added, "Kontrollera säkringen i skåp 3.")], diff);
    }

    [Fact]
    public void Formatting_is_kept_and_unchanged_parts_are_shown_as_operators_see_them()
    {
        var html = RichDiff.ToHtml(RichDiff.Compare("## Före start\n\n1. Lås i **Manuell**.\n", "## Före start\n\n1. Lås i **Manuell**.\n2. Ny rad.\n"));

        Assert.Contains("<h2>Före start</h2>", html);
        Assert.Contains("<li value=\"1\">Lås i <strong>Manuell</strong>.</li>", html);
        Assert.Contains("<li class=\"diff-ins\" value=\"2\">", html);
    }

    [Fact]
    public void Text_that_looks_like_html_stays_text()
    {
        var html = RichDiff.ToHtml(RichDiff.Compare("Steg <b>ett</b>", "Steg <script>x</script>"));

        Assert.DoesNotContain("<script>", html);
        Assert.DoesNotContain("<b>", html);
    }

    [Fact]
    public void Only_changes_folds_long_unchanged_stretches()
    {
        var before = string.Join("\n", Enumerable.Range(1, 8).Select(i => $"{i}. steg {i}")) + "\n";
        var after = before.Replace("steg 8", "sista steget");

        var html = RichDiff.ToHtml(RichDiff.Compare(before, after), onlyChanges: true);

        Assert.Contains("… 6 oförändrade rader", html);
        Assert.Contains("steg 7", html);
        Assert.DoesNotContain("steg 3", html);
    }

    [Fact]
    public void A_single_unchanged_block_is_not_folded()
    {
        // "Rubrik" is two blocks from the change: folding it alone would save nothing.
        var html = RichDiff.ToHtml(RichDiff.Compare("Rubrik\n\nIntro\n\n1. Stäng ventilen nu.\n", "Rubrik\n\nIntro\n\n1. Stäng ventilen sedan.\n"), onlyChanges: true);

        Assert.DoesNotContain("oförändrad", html);
        Assert.Contains("Rubrik", html);
    }

    [Fact]
    public void A_new_instruktion_is_all_added()
        => Assert.All(RichDiff.Compare(null, "1. a\n2. b\n"), b => Assert.Equal(BlockChange.Added, b.Change));
}
