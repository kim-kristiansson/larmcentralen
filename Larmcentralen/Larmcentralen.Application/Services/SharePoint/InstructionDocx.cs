using System.Globalization;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Larmcentralen.Domain.Entities;
using Markdig;
using Markdig.Extensions.Alerts;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using A = DocumentFormat.OpenXml.Drawing;
using MdTable = Markdig.Extensions.Tables.Table;
using MdTableCell = Markdig.Extensions.Tables.TableCell;
using MdTableRow = Markdig.Extensions.Tables.TableRow;
using Pic = DocumentFormat.OpenXml.Drawing.Pictures;
using Picture = Larmcentralen.Domain.Entities.Picture;
using Table = DocumentFormat.OpenXml.Wordprocessing.Table;
using TableCell = DocumentFormat.OpenXml.Wordprocessing.TableCell;
using TableRow = DocumentFormat.OpenXml.Wordprocessing.TableRow;
using Wp = DocumentFormat.OpenXml.Drawing.Wordprocessing;

namespace Larmcentralen.Application.Services.SharePoint;

/// <summary>
/// The Word copy of an instruktion, for reading and for SharePoint's search. Covers what the app's editor can write
/// (see SolutionContent in Client.UI, which has the same Markdown pipeline). The Fara, Varning and Info boxes are
/// paragraph styles with those names. The app's own pictures are in the file, with their Bildtext under them. Pictures
/// and films from elsewhere become links, since only their address is in the text.
/// </summary>
public static class InstructionDocx
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAlertBlocks()
        .UsePipeTables()
        .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
        .UseTaskLists()
        .UseAutoLinks()
        .DisableHtml()
        .Build();

    private static readonly TimeZoneInfo Sweden = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

    public static byte[] Create(InstructionFile file, IReadOnlyDictionary<string, byte[]> pictures)
    {
        using var stream = new MemoryStream();
        using (var word = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            word.PackageProperties.Title = Clean(file.Heading);
            word.PackageProperties.Creator = "Larmcentralen";
            var main = word.AddMainDocumentPart();
            main.AddNewPart<StyleDefinitionsPart>().Styles = CreateStyles();
            var body = new Body();
            main.Document = new Document(body);
            new Writer(main, body, pictures).Write(file);
        }
        return stream.ToArray();
    }

    /// <summary>Without the control characters XML can't hold.</summary>
    private static string Clean(string text) => string.Concat(text.Where(c => XmlConvert.IsXmlChar(c) || char.IsSurrogate(c)));

    private sealed record Format(bool Bold = false, bool Italic = false, bool Strike = false, bool Code = false, bool Link = false);

    /// <summary>Where a block is: the paragraph style of the box around it, and how deep in lists.</summary>
    private sealed record Place(string? Style = null, int Depth = -1);

    private sealed class Writer(MainDocumentPart main, Body body, IReadOnlyDictionary<string, byte[]> pictures)
    {
        private const int BulletAbstract = 1, NumberAbstract = 2, BulletNumbering = 1;
        private readonly List<NumberingInstance> _numbered = [];
        private readonly Dictionary<string, string> _pictureParts = [];
        private int _drawings;

        public void Write(InstructionFile file)
        {
            var changed = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(file.ChangedAt, DateTimeKind.Utc), Sweden);
            body.Append(StyledText("Title", file.Heading));
            if (!file.Heading.EndsWith(file.Title, StringComparison.OrdinalIgnoreCase)) body.Append(StyledText("Subtitle", file.Title));
            body.Append(StyledText("Uppgifter", $"{file.Units} · {file.Areas} · Uppdaterad {changed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"));
            body.Append(StyledText("Uppgifter", "Kopia från Larmcentralen. Ändras bara i appen, så en utskrift kan vara gammal."));

            WriteBlocks(Markdown.Parse(file.Content, Pipeline), new Place());

            // Last, so there is no doubt at the top about which unit this is for.
            if (file.AlsoFor.Length > 0) body.Append(StyledText("Uppgifter", $"Samma instruktion gäller även: {file.AlsoFor}"));
            body.Append(StyledText("Uppgifter", file.SolutionKey));

            body.Append(new SectionProperties(
                new PageSize { Width = 11906, Height = 16838 },
                new PageMargin { Top = 1134, Bottom = 1134, Left = 1134, Right = 1134, Header = 567, Footer = 567, Gutter = 0 }));
            main.AddNewPart<NumberingDefinitionsPart>().Numbering = CreateNumbering();
        }

        private void WriteBlocks(IEnumerable<Block> blocks, Place place)
        {
            foreach (var block in blocks) WriteBlock(block, place);
        }

        private void WriteBlock(Block block, Place place)
        {
            switch (block)
            {
                case HeadingBlock heading:
                    body.Append(Para(heading.Inline, Properties(place.Style ?? $"Heading{Math.Min(heading.Level, 4)}"), new Format(Bold: place.Style is not null)));
                    break;
                case AlertBlock alert:
                    var style = alert.Kind.ToString().ToUpperInvariant() switch { "CAUTION" => "Fara", "WARNING" => "Varning", _ => "Info" };
                    body.Append(new Paragraph(Properties(style, keepNext: true), TextRun(style, new Format(Bold: true))));
                    WriteBlocks(alert, new Place(style));
                    break;
                case QuoteBlock quote:
                    WriteBlocks(quote, new Place(place.Style ?? "Quote"));
                    break;
                case ListBlock list:
                    WriteList(list, place with { Depth = Math.Min(place.Depth + 1, 8) });
                    break;
                case CodeBlock code:
                    var run = new Run();
                    for (var i = 0; i < code.Lines.Count; i++)
                    {
                        if (i > 0) run.Append(new Break());
                        run.Append(TextOf(code.Lines.Lines[i].Slice.ToString()));
                    }
                    body.Append(new Paragraph(Indented(place, "Kod"), run));
                    break;
                case ThematicBreakBlock:
                    body.Append(new Paragraph(new ParagraphProperties(new ParagraphBorders(
                        new BottomBorder { Val = BorderValues.Single, Size = 6, Color = "878787", Space = 1 }))));
                    break;
                case MdTable table:
                    WriteTable(table);
                    break;
                case LinkReferenceDefinitionGroup:
                    break;
                case ContainerBlock container:
                    WriteBlocks(container, place);
                    break;
                case LeafBlock leaf:
                    body.Append(Para(leaf.Inline, Indented(place, place.Style), new Format()));
                    break;
            }
        }

        private void WriteList(ListBlock list, Place place)
        {
            var numberingId = BulletNumbering;
            if (list.IsOrdered)
            {
                // Its own instance, so every list starts from its own first number.
                numberingId = BulletNumbering + 1 + _numbered.Count;
                var start = int.TryParse(list.OrderedStart, out var first) ? first : 1;
                _numbered.Add(new NumberingInstance(
                    new AbstractNumId { Val = NumberAbstract },
                    new LevelOverride(new StartOverrideNumberingValue { Val = start }) { LevelIndex = place.Depth })
                { NumberID = numberingId });
            }

            foreach (var item in list.OfType<ListItemBlock>())
            {
                var first = item.FirstOrDefault() as ParagraphBlock;
                // The bullet or number goes on the item's first paragraph; what follows is only indented. A task has a
                // box instead.
                var properties = Properties(place.Style ?? "ListParagraph");
                if (first?.Inline?.FirstChild is TaskList) properties.Append(new Indentation { Left = Indent(place.Depth), Hanging = "360" });
                else properties.Append(new NumberingProperties(
                    new NumberingLevelReference { Val = place.Depth }, new NumberingId { Val = numberingId }));

                body.Append(Para(first?.Inline, properties, new Format()));
                WriteBlocks(first is null ? item : item.Skip(1), place);
            }
        }

        private void WriteTable(MdTable source)
        {
            static T Line<T>(T border) where T : BorderType
            {
                border.Val = BorderValues.Single;
                border.Size = 4;
                border.Color = "C8C8C8";
                return border;
            }

            var rows = source.OfType<MdTableRow>().ToList();
            var columns = rows.Max(r => r.Count);
            var table = new Table(
                new TableProperties(
                    new TableWidth { Type = TableWidthUnitValues.Auto, Width = "0" },
                    new TableBorders(Line(new TopBorder()), Line(new LeftBorder()), Line(new BottomBorder()), Line(new RightBorder()),
                        Line(new InsideHorizontalBorder()), Line(new InsideVerticalBorder()))),
                new TableGrid(Enumerable.Range(0, columns).Select(_ => new GridColumn { Width = (9638 / columns).ToString(CultureInfo.InvariantCulture) })));

            foreach (var row in rows)
            {
                var target = new TableRow();
                if (row.IsHeader) target.Append(new TableRowProperties(new TableHeader()));
                for (var i = 0; i < columns; i++)
                {
                    var properties = new ParagraphProperties(new SpacingBetweenLines { Before = "40", After = "40" });
                    if (i < source.ColumnDefinitions.Count && source.ColumnDefinitions[i].Alignment is { } alignment)
                        properties.Append(new Justification
                        {
                            Val = alignment == TableColumnAlign.Center ? JustificationValues.Center
                                : alignment == TableColumnAlign.Right ? JustificationValues.Right
                                : JustificationValues.Left
                        });
                    var content = i < row.Count ? (row[i] as MdTableCell)?.OfType<LeafBlock>().FirstOrDefault()?.Inline : null;
                    target.Append(new TableCell(
                        new TableCellProperties(new TableCellWidth { Type = TableWidthUnitValues.Auto, Width = "0" }),
                        Para(content, properties, new Format(Bold: row.IsHeader))));
                }
                table.Append(target);
            }
            body.Append(table);
            // Word joins two tables that have nothing between them.
            body.Append(new Paragraph());
        }

        private Paragraph Para(ContainerInline? inlines, ParagraphProperties properties, Format format)
        {
            var paragraph = new Paragraph(properties);
            if (inlines is not null) WriteInlines(inlines, paragraph, format);
            return paragraph;
        }

        private void WriteInlines(ContainerInline inlines, OpenXmlElement to, Format format)
        {
            foreach (var inline in inlines)
                switch (inline)
                {
                    case LiteralInline literal:
                        to.Append(TextRun(literal.Content.ToString(), format));
                        break;
                    case HtmlEntityInline entity:
                        to.Append(TextRun(entity.Transcoded.ToString(), format));
                        break;
                    case CodeInline code:
                        to.Append(TextRun(code.Content, format with { Code = true }));
                        break;
                    case LineBreakInline line:
                        to.Append(line.IsHard ? new Run(new Break()) : TextRun(" ", format));
                        break;
                    case TaskList task:
                        to.Append(TextRun(task.Checked ? "☒" : "☐", format));
                        break;
                    case EmphasisInline { DelimiterChar: '~' } strike:
                        WriteInlines(strike, to, format with { Strike = true });
                        break;
                    case EmphasisInline emphasis:
                        WriteInlines(emphasis, to, emphasis.DelimiterCount >= 2 ? format with { Bold = true } : format with { Italic = true });
                        break;
                    case AutolinkInline auto:
                        WriteLink(auto.IsEmail ? null : auto.Url, to, format, (x, f) => x.Append(TextRun(auto.Url, f)));
                        break;
                    case LinkInline link:
                        var url = link.GetDynamicUrl?.Invoke() ?? link.Url;
                        if (link.IsImage && Picture.NameInUrl(url) is { } name && pictures.TryGetValue(name, out var content)
                            && Picture.SizeOf(content) is { } size)
                        {
                            WritePicture(name, content, size, link, to);
                            break;
                        }
                        WriteLink(url, to, format, (x, f) =>
                        {
                            if (link.IsImage) x.Append(TextRun(IsFilm(url) ? "Film: " : "Bild: ", f));
                            if (link.FirstChild is null) x.Append(TextRun(url ?? "", f));
                            WriteInlines(link, x, f);
                        });
                        break;
                    case ContainerInline container:
                        WriteInlines(container, to, format);
                        break;
                }
        }

        /// <summary>The picture, never wider than the text or higher than about half a page, and its Bildtext on the line below.</summary>
        private void WritePicture(string name, byte[] content, (int Width, int Height) size, LinkInline link, OpenXmlElement to)
        {
            if (!_pictureParts.TryGetValue(name, out var partId))
            {
                var part = main.AddImagePart(name.EndsWith(".png", StringComparison.Ordinal) ? ImagePartType.Png : ImagePartType.Jpeg);
                using var stream = new MemoryStream(content);
                part.FeedData(stream);
                _pictureParts.Add(name, partId = main.GetIdOfPart(part));
            }

            // Word measures in EMU: 360 000 a centimetre, 9 525 a pixel.
            const double maxWidth = 14 * 360_000, maxHeight = 12 * 360_000;
            var scale = Math.Min(9_525, Math.Min(maxWidth / size.Width, maxHeight / size.Height));
            long width = Math.Max(1, (long)(size.Width * scale)), height = Math.Max(1, (long)(size.Height * scale));
            var id = (uint)++_drawings;
            var text = Clean(PlainText(link));

            to.Append(new Run(new Drawing(new Wp.Inline(
                new Wp.Extent { Cx = width, Cy = height },
                new Wp.DocProperties { Id = id, Name = $"Bild {id}", Description = text },
                new Wp.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
                new A.Graphic(new A.GraphicData(new Pic.Picture(
                    new Pic.NonVisualPictureProperties(
                        new Pic.NonVisualDrawingProperties { Id = id, Name = name },
                        new Pic.NonVisualPictureDrawingProperties()),
                    new Pic.BlipFill(new A.Blip { Embed = partId }, new A.Stretch(new A.FillRectangle())),
                    new Pic.ShapeProperties(
                        new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = width, Cy = height }),
                        new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
                { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
            { DistanceFromTop = 0, DistanceFromBottom = 0, DistanceFromLeft = 0, DistanceFromRight = 0 })));

            if (text.Length > 0) to.Append(new Run(new Break()), TextRun(text, new Format(Italic: true)));
            // What follows in the same paragraph, such as another picture, goes on its own line.
            if (link.NextSibling is not null) to.Append(new Run(new Break()));
        }

        private static string PlainText(ContainerInline inlines) => string.Concat(inlines.Descendants().Select(i => i switch
        {
            LiteralInline literal => literal.Content.ToString(),
            CodeInline code => code.Content,
            HtmlEntityInline entity => entity.Transcoded.ToString(),
            LineBreakInline => " ",
            _ => ""
        })).Trim();

        /// <summary>Only http and https become links. Anything else, such as a link inside the app, is kept as text.</summary>
        private void WriteLink(string? url, OpenXmlElement to, Format format, Action<OpenXmlElement, Format> write)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                write(to, format);
                return;
            }
            var hyperlink = new Hyperlink { Id = main.AddHyperlinkRelationship(uri, true).Id };
            write(hyperlink, format with { Link = true });
            to.Append(hyperlink);
        }

        private static bool IsFilm(string? url)
            => url?.Split('?', '#')[0] is { } path
               && (path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".webm", StringComparison.OrdinalIgnoreCase));

        private static Run TextRun(string text, Format format)
        {
            // In the order the Word schema wants them.
            var properties = new RunProperties();
            if (format.Code) properties.Append(new RunFonts { Ascii = "Consolas", HighAnsi = "Consolas", ComplexScript = "Consolas" });
            if (format.Bold) properties.Append(new Bold());
            if (format.Italic) properties.Append(new Italic());
            if (format.Strike) properties.Append(new Strike());
            if (format.Link) properties.Append(new Color { Val = "0563C1" }, new Underline { Val = UnderlineValues.Single });
            return properties.HasChildren ? new Run(properties, TextOf(text)) : new Run(TextOf(text));
        }

        private static Text TextOf(string text) => new(Clean(text)) { Space = SpaceProcessingModeValues.Preserve };

        private static Paragraph StyledText(string style, string text) => new(Properties(style), TextRun(text, new Format()));

        private static ParagraphProperties Properties(string? style, bool keepNext = false)
        {
            var properties = new ParagraphProperties();
            if (style is not null) properties.Append(new ParagraphStyleId { Val = style });
            if (keepNext) properties.Append(new KeepNext());
            return properties;
        }

        private static ParagraphProperties Indented(Place place, string? style)
        {
            var properties = Properties(style);
            if (place.Depth >= 0) properties.Append(new Indentation { Left = Indent(place.Depth) });
            return properties;
        }

        private static string Indent(int depth) => (360 * (depth + 1)).ToString(CultureInfo.InvariantCulture);

        private Numbering CreateNumbering()
        {
            static AbstractNum Abstract(int id, Func<int, (NumberFormatValues Format, string Text)> level)
            {
                var definition = new AbstractNum(new MultiLevelType { Val = MultiLevelValues.HybridMultilevel }) { AbstractNumberId = id };
                for (var i = 0; i < 9; i++)
                {
                    var (format, text) = level(i);
                    definition.Append(new Level(
                        new StartNumberingValue { Val = 1 },
                        new NumberingFormat { Val = format },
                        new LevelText { Val = text },
                        new LevelJustification { Val = LevelJustificationValues.Left },
                        new PreviousParagraphProperties(new Indentation { Left = Indent(i), Hanging = "360" }))
                    { LevelIndex = i });
                }
                return definition;
            }

            var numbering = new Numbering(
                Abstract(BulletAbstract, i => (NumberFormatValues.Bullet, i % 2 == 0 ? "•" : "–")),
                Abstract(NumberAbstract, i => (i % 2 == 0 ? NumberFormatValues.Decimal : NumberFormatValues.LowerLetter, $"%{i + 1}.")),
                new NumberingInstance(new AbstractNumId { Val = BulletAbstract }) { NumberID = BulletNumbering });
            numbering.Append(_numbered);
            return numbering;
        }
    }

    private static Styles CreateStyles()
    {
        static Style Paragraph(string id, string name, StyleParagraphProperties? paragraph = null, StyleRunProperties? run = null)
        {
            var style = new Style(new StyleName { Val = name }) { Type = StyleValues.Paragraph, StyleId = id };
            if (id == "Normal") style.Default = true;
            else style.Append(new BasedOn { Val = "Normal" });
            style.Append(new PrimaryStyle());
            if (paragraph is not null) style.Append(paragraph);
            if (run is not null) style.Append(run);
            return style;
        }

        static Style Heading(int level, string size) => Paragraph($"Heading{level}", $"heading {level}",
            new StyleParagraphProperties(new KeepNext(), new SpacingBetweenLines { Before = "240", After = "80" }, new OutlineLevel { Val = level - 1 }),
            new StyleRunProperties(new Bold(), new FontSize { Val = size }));

        // A coloured bar to the left and a light background, as in the app.
        static Style Box(string name, string line, string fill) => Paragraph(name, name,
            new StyleParagraphProperties(
                new ParagraphBorders(new LeftBorder { Val = BorderValues.Single, Size = 24, Space = 8, Color = line }),
                new Shading { Val = ShadingPatternValues.Clear, Color = "auto", Fill = fill }));

        return new Styles(
            new DocDefaults(
                new RunPropertiesDefault(new RunPropertiesBaseStyle(
                    new RunFonts { Ascii = "Calibri", HighAnsi = "Calibri", ComplexScript = "Calibri" },
                    new FontSize { Val = "22" }, new Languages { Val = "sv-SE" })),
                new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(new SpacingBetweenLines { After = "120" }))),
            Paragraph("Normal", "Normal"),
            Paragraph("Title", "Title", new StyleParagraphProperties(new SpacingBetweenLines { After = "120" }),
                new StyleRunProperties(new Bold(), new FontSize { Val = "40" })),
            Paragraph("Subtitle", "Subtitle", run: new StyleRunProperties(new FontSize { Val = "28" })),
            Heading(1, "32"), Heading(2, "28"), Heading(3, "24"), Heading(4, "22"),
            Paragraph("ListParagraph", "List Paragraph", new StyleParagraphProperties(new SpacingBetweenLines { After = "60" })),
            Paragraph("Quote", "Quote", new StyleParagraphProperties(new Indentation { Left = "360" }), new StyleRunProperties(new Italic())),
            Paragraph("Uppgifter", "Uppgifter", new StyleParagraphProperties(new SpacingBetweenLines { After = "20" }),
                new StyleRunProperties(new Color { Val = "505050" }, new FontSize { Val = "20" })),
            Paragraph("Kod", "Kod", new StyleParagraphProperties(new Shading { Val = ShadingPatternValues.Clear, Color = "auto", Fill = "EDEDED" }),
                new StyleRunProperties(new RunFonts { Ascii = "Consolas", HighAnsi = "Consolas", ComplexScript = "Consolas" }, new FontSize { Val = "20" })),
            Box("Fara", "C00000", "FBE9E7"), Box("Varning", "E69500", "FFF4E0"), Box("Info", "2F6DA8", "E8F1FA"));
    }
}
