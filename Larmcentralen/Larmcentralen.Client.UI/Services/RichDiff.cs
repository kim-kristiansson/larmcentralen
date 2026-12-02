using System.Text;
using System.Text.RegularExpressions;
using Markdig.Extensions.Alerts;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Larmcentralen.Client.UI.Services;

/// <summary>How a block of the instruktion differs in a förslag.</summary>
public enum BlockChange { Same, Removed, Added, Changed }

/// <summary>A run of words in a changed block: unchanged, removed or added.</summary>
public readonly record struct WordPart(DiffKind Kind, string Text);

/// <summary>
/// One block of the compared instruktion: a paragraph, heading, list item, table row, code block or line, inside a
/// box (<see cref="Container"/>, e.g. "caution") or not. <see cref="Html"/> is the block's own rendering (the new
/// one, or the old one for a removed block); <see cref="Words"/> the word diff of a changed one.
/// </summary>
public sealed record DiffBlock(
    BlockChange Change,
    string Kind,
    string Container,
    int Depth,
    bool Ordered,
    int? Number,
    string Text,
    string Html,
    IReadOnlyList<WordPart>? Words = null);

/// <summary>
/// A GitHub-style rich diff of two instruktioner (Markdown): the whole text as operators see it, with the changes
/// marked. Compares block by block (paragraph, heading, list item, table row, box content) and then word by word inside
/// a changed block. List items are compared by their text, not their number: numbers in an ordered list are automatic,
/// so removing step 2 shows only step 2 as removed, not every step after it as changed.
/// </summary>
public static partial class RichDiff
{
    /// <summary>Removed and added blocks next to each other count as one changed block from this share of common words.</summary>
    private const double SameBlockSimilarity = 0.3;

    public static IReadOnlyList<DiffBlock> Compare(string? before, string? after)
    {
        var a = Blocks(before);
        var b = Blocks(after);
        var lcs = new int[a.Count + 1, b.Count + 1];
        for (var i = a.Count - 1; i >= 0; i--)
        for (var j = b.Count - 1; j >= 0; j--)
            lcs[i, j] = a[i].Key == b[j].Key ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        var result = new List<DiffBlock>();
        var removed = new List<Block>();
        var added = new List<Block>();
        int x = 0, y = 0;
        while (x < a.Count || y < b.Count)
        {
            if (x < a.Count && y < b.Count && a[x].Key == b[y].Key)
            {
                Flush(result, removed, added);
                result.Add(b[y].ToDiff(BlockChange.Same));
                x++;
                y++;
            }
            else if (y == b.Count || (x < a.Count && lcs[x + 1, y] >= lcs[x, y + 1]))
                removed.Add(a[x++]);
            else
                added.Add(b[y++]);
        }
        Flush(result, removed, added);
        return result;
    }

    /// <summary>
    /// A stretch of removed and added blocks: pairs that are the same kind of block with enough words in common become
    /// one changed block (diffed word by word); the rest stay removed or added. Pairs keep their order.
    /// </summary>
    private static void Flush(List<DiffBlock> result, List<Block> removed, List<Block> added)
    {
        var pairOf = new int?[removed.Count];
        var next = 0;
        for (var r = 0; r < removed.Count; r++)
        for (var j = next; j < added.Count; j++)
        {
            if (removed[r].Shape != added[j].Shape || !added[j].CanPair) continue;
            if (Similarity(removed[r].Text, added[j].Text) < SameBlockSimilarity) continue;
            pairOf[r] = j;
            next = j + 1;
            break;
        }

        int ri = 0, ai = 0;
        while (ri < removed.Count || ai < added.Count)
        {
            if (ri < removed.Count && pairOf[ri] is null)
                result.Add(removed[ri++].ToDiff(BlockChange.Removed));
            else if (ai < added.Count && (ri == removed.Count || pairOf[ri] != ai))
                result.Add(added[ai++].ToDiff(BlockChange.Added));
            else
            {
                var words = WordDiff(removed[ri].Text, added[ai].Text);
                result.Add(added[ai].ToDiff(BlockChange.Changed) with { Words = words });
                ri++;
                ai++;
            }
        }
        removed.Clear();
        added.Clear();
    }

    /// <summary>Common words over the words of the longer text.</summary>
    private static double Similarity(string a, string b)
    {
        var wa = Words(a);
        var wb = Words(b);
        if (wa.Count == 0 && wb.Count == 0) return 1;
        var common = Lcs(wa, wb);
        return (double)common / Math.Max(wa.Count, wb.Count);
    }

    private static List<string> Words(string text) => WordRegex().Matches(text).Select(m => m.Value.ToLowerInvariant()).ToList();

    private static int Lcs(List<string> a, List<string> b)
    {
        var row = new int[b.Count + 1];
        for (var i = a.Count - 1; i >= 0; i--)
        {
            var diagonal = 0;
            for (var j = b.Count - 1; j >= 0; j--)
            {
                var keep = row[j];
                row[j] = a[i] == b[j] ? diagonal + 1 : Math.Max(row[j], row[j + 1]);
                diagonal = keep;
            }
        }
        return row[0];
    }

    /// <summary>A word diff: words, punctuation and spaces as tokens, merged into runs.</summary>
    public static IReadOnlyList<WordPart> WordDiff(string before, string after)
    {
        var a = TokenRegex().Matches(before).Select(m => m.Value).ToList();
        var b = TokenRegex().Matches(after).Select(m => m.Value).ToList();
        var lcs = new int[a.Count + 1, b.Count + 1];
        for (var i = a.Count - 1; i >= 0; i--)
        for (var j = b.Count - 1; j >= 0; j--)
            lcs[i, j] = a[i] == b[j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        var parts = new List<WordPart>();
        void Add(DiffKind kind, string text)
        {
            if (parts.Count > 0 && parts[^1].Kind == kind) parts[^1] = new WordPart(kind, parts[^1].Text + text);
            else parts.Add(new WordPart(kind, text));
        }
        int x = 0, y = 0;
        while (x < a.Count || y < b.Count)
        {
            if (x < a.Count && y < b.Count && a[x] == b[y])
            {
                Add(DiffKind.Same, a[x]);
                x++;
                y++;
            }
            else if (y == b.Count || (x < a.Count && lcs[x + 1, y] >= lcs[x, y + 1]))
                Add(DiffKind.Removed, a[x++]);
            else
                Add(DiffKind.Added, b[y++]);
        }
        return Tidy(parts);
    }

    /// <summary>
    /// A lone space between two changes belongs to the change ("−a b− +c d+" reads better than "−a− −b− …"), and
    /// removed runs come before added ones.
    /// </summary>
    private static List<WordPart> Tidy(List<WordPart> parts)
    {
        var result = new List<WordPart>();
        for (var i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            if (p.Kind == DiffKind.Same && string.IsNullOrWhiteSpace(p.Text) && i > 0 && i < parts.Count - 1
                && parts[i - 1].Kind != DiffKind.Same && parts[i + 1].Kind != DiffKind.Same)
            {
                // Into both sides: removed text and added text each keep their space.
                result.Add(new WordPart(DiffKind.Removed, p.Text));
                result.Add(new WordPart(DiffKind.Added, p.Text));
                continue;
            }
            result.Add(p);
        }

        // Within each stretch of changes: all removed first, then all added, each merged.
        var merged = new List<WordPart>();
        var del = new StringBuilder();
        var ins = new StringBuilder();
        void FlushChange()
        {
            if (del.Length > 0) merged.Add(new WordPart(DiffKind.Removed, del.ToString()));
            if (ins.Length > 0) merged.Add(new WordPart(DiffKind.Added, ins.ToString()));
            del.Clear();
            ins.Clear();
        }
        foreach (var p in result)
        {
            if (p.Kind == DiffKind.Removed) del.Append(p.Text);
            else if (p.Kind == DiffKind.Added) ins.Append(p.Text);
            else
            {
                FlushChange();
                merged.Add(p);
            }
        }
        FlushChange();
        return merged;
    }

    // ---- HTML ----

    /// <summary>
    /// The diff as HTML inside a .rich-content element. With <paramref name="onlyChanges"/>, long unchanged stretches
    /// fold to "… 5 oförändrade rader" (one block of context is kept next to each change).
    /// </summary>
    public static string ToHtml(IReadOnlyList<DiffBlock> blocks, bool onlyChanges = false)
    {
        var shown = new bool[blocks.Count];
        for (var i = 0; i < blocks.Count; i++)
            shown[i] = !onlyChanges || blocks[i].Change != BlockChange.Same
                       || (i > 0 && blocks[i - 1].Change != BlockChange.Same)
                       || (i < blocks.Count - 1 && blocks[i + 1].Change != BlockChange.Same);
        // Folding a single block saves nothing: show it.
        for (var i = 0; i < blocks.Count; i++)
            if (!shown[i] && (i == 0 || shown[i - 1]) && (i == blocks.Count - 1 || shown[i + 1]))
                shown[i] = true;

        var html = new StringBuilder();
        string? container = null;
        (bool Ordered, int Depth)? list = null;
        var inTable = false;

        void CloseList()
        {
            if (list is { } l) html.Append(l.Ordered ? "</ol>" : "</ul>");
            list = null;
        }
        void CloseTable()
        {
            if (inTable) html.Append("</tbody></table>");
            inTable = false;
        }
        void CloseContainer()
        {
            CloseList();
            CloseTable();
            if (container is { Length: > 0 }) html.Append("</div>");
            container = null;
        }

        for (var i = 0; i < blocks.Count; i++)
        {
            if (!shown[i])
            {
                var hidden = 0;
                while (i < blocks.Count && !shown[i])
                {
                    hidden++;
                    i++;
                }
                i--;
                CloseContainer();
                html.Append("<p class=\"diff-fold\">… ").Append(hidden).Append(hidden == 1 ? " oförändrad rad" : " oförändrade rader").Append("</p>");
                continue;
            }

            var block = blocks[i];
            if (container != block.Container)
            {
                CloseContainer();
                container = block.Container;
                if (container.Length > 0)
                    html.Append("<div class=\"markdown-alert markdown-alert-").Append(Escape(container)).Append("\">");
            }

            if (block.Kind == "li")
            {
                CloseTable();
                if (list != (block.Ordered, block.Depth))
                {
                    CloseList();
                    list = (block.Ordered, block.Depth);
                    html.Append(block.Ordered ? "<ol" : "<ul").Append(DepthClass(block.Depth)).Append('>');
                }
            }
            else if (block.Kind is "tr" or "th")
            {
                CloseList();
                if (!inTable)
                {
                    html.Append("<table><tbody>");
                    inTable = true;
                }
            }
            else
            {
                CloseList();
                CloseTable();
            }

            AppendBlock(html, block);
        }
        CloseContainer();
        return html.ToString();
    }

    private static string DepthClass(int depth) => depth > 0 ? $" class=\"diff-depth-{Math.Min(depth, 4)}\"" : "";

    private static string ChangeClass(BlockChange change) => change switch
    {
        BlockChange.Removed => "diff-del",
        BlockChange.Added => "diff-ins",
        BlockChange.Changed => "diff-chg",
        _ => ""
    };

    /// <summary>Screen readers get the change in words; the colours and lines are only for the eye.</summary>
    private static string ChangeLabel(BlockChange change) => change switch
    {
        BlockChange.Removed => "<span class=\"visually-hidden\">Borttaget: </span>",
        BlockChange.Added => "<span class=\"visually-hidden\">Nytt: </span>",
        BlockChange.Changed => "<span class=\"visually-hidden\">Ändrat: </span>",
        _ => ""
    };

    private static void AppendBlock(StringBuilder html, DiffBlock block)
    {
        var css = ChangeClass(block.Change);
        var inner = ChangeLabel(block.Change) + (block.Words is { } words ? WordsHtml(words) : block.Html);
        var classAttr = css.Length > 0 ? $" class=\"{css}\"" : "";
        switch (block.Kind)
        {
            case "li":
                html.Append("<li").Append(classAttr);
                if (block.Ordered && block.Number is { } n) html.Append(" value=\"").Append(n).Append('"');
                html.Append('>').Append(inner).Append("</li>");
                break;
            case "tr" or "th":
                html.Append("<tr").Append(classAttr).Append('>').Append(block.Html).Append("</tr>");
                break;
            case "pre":
                html.Append("<pre").Append(classAttr).Append("><code>").Append(inner).Append("</code></pre>");
                break;
            case "hr":
                html.Append("<hr").Append(classAttr).Append('>');
                break;
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                html.Append('<').Append(block.Kind).Append(classAttr).Append('>').Append(inner).Append("</").Append(block.Kind).Append('>');
                break;
            case "p":
                html.Append("<p").Append(DepthAndChange(block.Depth, css)).Append('>').Append(inner).Append("</p>");
                break;
            default:
                html.Append("<div").Append(classAttr).Append('>').Append(inner).Append("</div>");
                break;
        }
    }

    private static string DepthAndChange(int depth, string css)
    {
        var classes = string.Join(' ', new[] { depth > 0 ? $"diff-depth-{Math.Min(depth, 4)}" : "", css }.Where(c => c.Length > 0));
        return classes.Length > 0 ? $" class=\"{classes}\"" : "";
    }

    private static string WordsHtml(IReadOnlyList<WordPart> words)
    {
        var html = new StringBuilder();
        foreach (var w in words)
        {
            var text = Escape(w.Text);
            html.Append(w.Kind switch
            {
                DiffKind.Removed => $"<del class=\"word-del\">{text}</del>",
                DiffKind.Added => $"<ins class=\"word-ins\">{text}</ins>",
                _ => text
            });
        }
        return html.ToString();
    }

    // ---- Blocks ----

    /// <summary>A block of one version. <see cref="Key"/> decides "the same block"; <see cref="Shape"/> "the same kind of block".</summary>
    private sealed record Block(string Kind, string Container, int Depth, bool Ordered, int? Number, string Text, string Html, string Compare)
    {
        public string Shape => $"{Kind}|{Container}|{Depth}|{Ordered}";

        /// <summary>The text with its formatting (rendered), not the list number.</summary>
        public string Key => $"{Shape}|{Compare}";

        /// <summary>Table rows and lines are shown removed and added, not word by word.</summary>
        public bool CanPair => Kind is not ("tr" or "th" or "hr");

        public DiffBlock ToDiff(BlockChange change) => new(change, Kind, Container, Depth, Ordered, Number, Text, Html);
    }

    private static List<Block> Blocks(string? content)
    {
        var blocks = new List<Block>();
        if (SolutionContent.IsEmpty(content)) return blocks;
        var document = SolutionContent.ParseSafe(content!);
        Collect(document, "", 0, blocks);
        return blocks;
    }

    private static void Collect(ContainerBlock parent, string container, int depth, List<Block> blocks)
    {
        foreach (var child in parent)
        {
            switch (child)
            {
                case AlertBlock alert:
                    Collect(alert, alert.Kind.ToString().ToLowerInvariant(), depth, blocks);
                    break;
                case QuoteBlock quote:
                    Collect(quote, container.Length > 0 ? container : "quote", depth, blocks);
                    break;
                case ListBlock list:
                    CollectList(list, container, depth, blocks);
                    break;
                case Table table:
                    foreach (var row in table.OfType<TableRow>())
                    {
                        var cells = row.OfType<TableCell>().ToList();
                        var tag = row.IsHeader ? "th" : "td";
                        var html = string.Concat(cells.Select(c =>
                            $"<{tag}>{string.Concat(c.OfType<LeafBlock>().Select(InlineHtml))}</{tag}>"));
                        var text = string.Join(" | ", cells.Select(c => string.Join(" ", c.OfType<LeafBlock>().Select(PlainText))));
                        blocks.Add(new Block(row.IsHeader ? "th" : "tr", container, depth, false, null, text, html, html));
                    }
                    break;
                case ContainerBlock other:
                    Collect(other, container, depth, blocks);
                    break;
                case LeafBlock leaf:
                    AddLeaf(leaf, container, depth, blocks);
                    break;
            }
        }
    }

    /// <summary>Each item's first paragraph is the item; what else it holds (a nested list, more paragraphs) goes one level deeper.</summary>
    private static void CollectList(ListBlock list, string container, int depth, List<Block> blocks)
    {
        var number = int.TryParse(list.OrderedStart, out var start) ? start : 1;
        foreach (var item in list.OfType<ListItemBlock>())
        {
            var first = item.FirstOrDefault() as LeafBlock;
            var text = first is null ? "" : PlainText(first);
            var html = first is null ? "" : InlineHtml(first);
            blocks.Add(new Block("li", container, depth, list.IsOrdered, list.IsOrdered ? number : null, text, html, html));
            number++;
            foreach (var rest in item.Skip(first is null ? 0 : 1))
            {
                switch (rest)
                {
                    case ListBlock nested: CollectList(nested, container, depth + 1, blocks); break;
                    case ContainerBlock other: Collect(other, container, depth + 1, blocks); break;
                    case LeafBlock leaf: AddLeaf(leaf, container, depth + 1, blocks); break;
                }
            }
        }
    }

    private static void AddLeaf(LeafBlock leaf, string container, int depth, List<Block> blocks)
    {
        switch (leaf)
        {
            case HeadingBlock heading:
            {
                var html = InlineHtml(heading);
                blocks.Add(new Block($"h{Math.Clamp(heading.Level, 1, 6)}", container, depth, false, null, PlainText(heading), html, html));
                break;
            }
            case CodeBlock code:
            {
                var text = code.Lines.ToString();
                var html = Escape(text);
                blocks.Add(new Block("pre", container, depth, false, null, text, html, html));
                break;
            }
            case ThematicBreakBlock:
                blocks.Add(new Block("hr", container, depth, false, null, "", "", "---"));
                break;
            default:
            {
                var html = InlineHtml(leaf);
                if (html.Length == 0 && PlainText(leaf).Length == 0) break;
                blocks.Add(new Block("p", container, depth, false, null, PlainText(leaf), html, html));
                break;
            }
        }
    }

    /// <summary>The block's text with its formatting, as the reader shows it (links already made safe).</summary>
    private static string InlineHtml(LeafBlock leaf)
    {
        using var writer = new StringWriter();
        var renderer = SolutionContent.CreateRenderer(writer);
        renderer.WriteLeafInline(leaf);
        writer.Flush();
        return writer.ToString();
    }

    /// <summary>The words only, for the word diff.</summary>
    private static string PlainText(LeafBlock leaf)
    {
        var text = new StringBuilder();
        void Walk(Inline? inline)
        {
            for (var node = inline; node is not null; node = node.NextSibling)
            {
                switch (node)
                {
                    case LiteralInline literal: text.Append(literal.Content.ToString()); break;
                    case CodeInline code: text.Append(code.Content); break;
                    case LineBreakInline: text.Append(' '); break;
                    case AutolinkInline auto: text.Append(auto.Url); break;
                    case ContainerInline container: Walk(container.FirstChild); break;
                }
            }
        }
        Walk(leaf.Inline?.FirstChild);
        return text.ToString().Trim();
    }

    /// <summary>Escapes the five HTML characters and nothing else, so letters like å stay readable.</summary>
    private static string Escape(string text)
        => text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&#39;");

    [GeneratedRegex(@"\w+", RegexOptions.CultureInvariant)]
    private static partial Regex WordRegex();

    [GeneratedRegex(@"\w+|\s+|[^\w\s]", RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();
}
