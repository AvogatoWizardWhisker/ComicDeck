using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using ComicDeck.Core.Archives;

namespace ComicDeck.Core.Epub;

/// <summary>
/// Parses EPUB XHTML/HTML documents into a UI-agnostic AST using AngleSharp (offline, no scripts,
/// lightweight inline style support).
/// </summary>
public static partial class EpubHtmlParser
{
    private static readonly HtmlParser Parser = new();

    private static readonly HashSet<string> IgnoredTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "head", "title", "style", "script", "noscript", "template", "meta", "link"
    };

    private static readonly HashSet<string> ContainerTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "body", "div", "section", "article", "main", "header", "footer", "aside", "figure", "figcaption", "nav", "center"
    };

    public static EpubChapter ParseChapter(
        int chapterIndex,
        string archivePath,
        string html,
        Func<string, bool>? imageExists = null)
    {
        var normalizedPath = EpubPageExtractor.NormalizePath(archivePath);
        if (string.IsNullOrWhiteSpace(html))
            return new EpubChapter(chapterIndex, normalizedPath, null, []);

        var document = Parser.ParseDocument(html);
        var headTitle = NullIfWhiteSpace(CollapseWhitespace(document.Title ?? string.Empty));
        var blocks = new List<EpubBlock>();

        if (document.Body is not null)
        {
            ParseBlocks(document.Body, normalizedPath, new EpubTextStyle(), new EpubInlineStyle(), imageExists, blocks);
        }
        else if (document.DocumentElement is not null)
        {
            ParseBlocks(document.DocumentElement, normalizedPath, new EpubTextStyle(), new EpubInlineStyle(), imageExists, blocks);
        }

        // Prefer the first non-empty h1–h3 heading inside the chapter as its display title.
        var headingTitle = blocks
            .OfType<EpubHeadingBlock>()
            .Where(h => h.Level <= 3)
            .Select(h => NullIfWhiteSpace(FlattenText(h.Inlines)))
            .FirstOrDefault(t => t is not null);

        return new EpubChapter(chapterIndex, normalizedPath, headingTitle ?? headTitle, blocks);
    }

    private static void ParseBlocks(
        IElement container,
        string docPath,
        EpubTextStyle inheritedBlock,
        EpubInlineStyle inheritedInline,
        Func<string, bool>? imageExists,
        List<EpubBlock> output)
    {
        var inlineBuffer = new List<EpubInline>();

        void FlushParagraph(EpubTextStyle style)
        {
            var trimmed = NormalizeInlines(inlineBuffer);
            inlineBuffer.Clear();
            if (trimmed.Count == 0) return;

            // Promote a paragraph containing only a single image into a block image.
            if (trimmed.Count == 1 && trimmed[0] is EpubInlineImage solo)
            {
                output.Add(new EpubImageBlock(solo.ArchivePath, solo.AltText, style.Align == EpubTextAlign.Left ? EpubTextAlign.Center : style.Align));
                return;
            }

            output.Add(new EpubParagraphBlock(trimmed, style));
        }

        for (var child = container.FirstChild; child is not null; child = child.NextSibling)
        {
            if (child is IText textNode)
            {
                AppendText(inlineBuffer, textNode.Data, inheritedInline, preserveWhitespace: false);
                continue;
            }

            if (child is not IElement el)
                continue;

            var tag = el.TagName.ToLowerInvariant();
            if (IgnoredTags.Contains(tag))
                continue;

            var (blockStyle, inlineStyle, hidden, isPreformatted) = ApplyInlineCss(el.GetAttribute("style"), inheritedBlock, inheritedInline);
            if (hidden)
                continue;

            if (tag == "svg")
            {
                FlushParagraph(inheritedBlock);
                ExtractSvgImages(el, docPath, imageExists, blockStyle.Align, output);
                continue;
            }

            if (tag == "img")
            {
                var imgPath = ResolveImage(el.GetAttribute("src"), docPath, imageExists);
                if (imgPath is null) continue;
                var alt = NullIfWhiteSpace(el.GetAttribute("alt"));

                if (inlineBuffer.Count == 0 && !HasTrailingInlineContent(child.NextSibling))
                    output.Add(new EpubImageBlock(imgPath, alt, blockStyle.Align == EpubTextAlign.Left ? EpubTextAlign.Center : blockStyle.Align));
                else
                    inlineBuffer.Add(new EpubInlineImage(imgPath, alt));
                continue;
            }

            if (tag is "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
            {
                FlushParagraph(inheritedBlock);
                var level = tag[1] - '0';
                var headingInlines = new List<EpubInline>();
                CollectInlines(el, docPath, inheritedBlock, inlineStyle with { IsBold = true }, imageExists, headingInlines, preserveWhitespace: false);
                var normalized = NormalizeInlines(headingInlines);
                if (normalized.Count > 0)
                    output.Add(new EpubHeadingBlock(level, normalized, blockStyle));
                continue;
            }

            if (tag == "p")
            {
                FlushParagraph(inheritedBlock);
                if (isPreformatted)
                {
                    var text = el.TextContent.Replace("\r\n", "\n").TrimEnd('\n');
                    if (text.Length > 0)
                        output.Add(new EpubPreformattedBlock(text));
                    continue;
                }

                var pInlines = new List<EpubInline>();
                CollectInlines(el, docPath, blockStyle, inlineStyle, imageExists, pInlines, preserveWhitespace: false);
                var normalized = NormalizeInlines(pInlines);
                if (normalized.Count == 1 && normalized[0] is EpubInlineImage soloImg)
                {
                    output.Add(new EpubImageBlock(soloImg.ArchivePath, soloImg.AltText, blockStyle.Align == EpubTextAlign.Left ? EpubTextAlign.Center : blockStyle.Align));
                }
                else if (normalized.Count > 0)
                {
                    output.Add(new EpubParagraphBlock(normalized, blockStyle));
                }
                continue;
            }

            if (tag == "blockquote")
            {
                FlushParagraph(inheritedBlock);
                var quoteChildren = new List<EpubBlock>();
                ParseBlocks(el, docPath, blockStyle, inlineStyle, imageExists, quoteChildren);
                if (quoteChildren.Count > 0)
                    output.Add(new EpubQuoteBlock(quoteChildren, blockStyle));
                continue;
            }

            if (tag is "ul" or "ol")
            {
                FlushParagraph(inheritedBlock);
                var ordered = tag == "ol";
                var start = 1;
                if (ordered && int.TryParse(el.GetAttribute("start"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s))
                    start = s;

                var items = new List<EpubListItem>();
                foreach (var li in el.Children.Where(c => c.TagName.Equals("LI", StringComparison.OrdinalIgnoreCase)))
                {
                    var itemBlocks = new List<EpubBlock>();
                    ParseBlocks(li, docPath, blockStyle, inlineStyle, imageExists, itemBlocks);
                    if (itemBlocks.Count > 0)
                        items.Add(new EpubListItem(itemBlocks));
                }

                if (items.Count > 0)
                    output.Add(new EpubListBlock(ordered, start, items));
                continue;
            }

            if (tag == "hr")
            {
                FlushParagraph(inheritedBlock);
                output.Add(EpubHorizontalRuleBlock.Instance);
                continue;
            }

            if (tag == "pre" || (isPreformatted && ContainerTags.Contains(tag)))
            {
                FlushParagraph(inheritedBlock);
                var text = el.TextContent.Replace("\r\n", "\n").TrimEnd('\n');
                if (text.Length > 0)
                    output.Add(new EpubPreformattedBlock(text));
                continue;
            }

            if (tag == "table")
            {
                FlushParagraph(inheritedBlock);
                var table = ParseTable(el, docPath, blockStyle, inlineStyle, imageExists);
                if (table is not null)
                    output.Add(table);
                continue;
            }

            if (ContainerTags.Contains(tag))
            {
                FlushParagraph(inheritedBlock);
                ParseBlocks(el, docPath, blockStyle, inlineStyle, imageExists, output);
                continue;
            }

            // Everything else is treated as inline inside the current paragraph buffer.
            CollectInlineElement(el, tag, docPath, blockStyle, inlineStyle, imageExists, inlineBuffer, preserveWhitespace: isPreformatted);
        }

        FlushParagraph(inheritedBlock);
    }

    private static void CollectInlines(
        IElement parent,
        string docPath,
        EpubTextStyle blockStyle,
        EpubInlineStyle currentStyle,
        Func<string, bool>? imageExists,
        List<EpubInline> output,
        bool preserveWhitespace)
    {
        for (var child = parent.FirstChild; child is not null; child = child.NextSibling)
        {
            if (child is IText textNode)
            {
                AppendText(output, textNode.Data, currentStyle, preserveWhitespace);
                continue;
            }

            if (child is not IElement el)
                continue;

            var tag = el.TagName.ToLowerInvariant();
            if (IgnoredTags.Contains(tag))
                continue;

            var (childBlock, childInline, hidden, childPre) = ApplyInlineCss(el.GetAttribute("style"), blockStyle, currentStyle);
            if (hidden)
                continue;

            CollectInlineElement(el, tag, docPath, childBlock, childInline, imageExists, output, preserveWhitespace || childPre);
        }
    }

    private static void CollectInlineElement(
        IElement el,
        string tag,
        string docPath,
        EpubTextStyle blockStyle,
        EpubInlineStyle currentStyle,
        Func<string, bool>? imageExists,
        List<EpubInline> output,
        bool preserveWhitespace)
    {
        if (tag == "br")
        {
            output.Add(EpubLineBreakInline.Instance);
            return;
        }

        if (tag == "img")
        {
            var imgPath = ResolveImage(el.GetAttribute("src"), docPath, imageExists);
            if (imgPath is not null)
                output.Add(new EpubInlineImage(imgPath, NullIfWhiteSpace(el.GetAttribute("alt"))));
            return;
        }

        if (tag == "svg")
        {
            foreach (var img in el.GetElementsByTagName("image"))
            {
                var raw = img.GetAttribute("href") ?? img.GetAttribute("xlink:href");
                var imgPath = ResolveImage(raw, docPath, imageExists);
                if (imgPath is not null)
                    output.Add(new EpubInlineImage(imgPath, null));
            }
            return;
        }

        var nextStyle = tag switch
        {
            "b" or "strong" => currentStyle with { IsBold = true },
            "i" or "em" or "cite" or "dfn" or "var" => currentStyle with { IsItalic = true },
            "u" or "ins" => currentStyle with { IsUnderline = true },
            "s" or "del" or "strike" => currentStyle with { IsStrikethrough = true },
            "sup" => currentStyle with { IsSuperscript = true, IsSubscript = false },
            "sub" => currentStyle with { IsSubscript = true, IsSuperscript = false },
            "code" or "kbd" or "samp" or "tt" => currentStyle with { IsMonospace = true },
            _ => currentStyle
        };

        if (tag == "a")
        {
            var href = el.GetAttribute("href")?.Trim();
            var children = new List<EpubInline>();
            CollectInlines(el, docPath, blockStyle, nextStyle, imageExists, children, preserveWhitespace);
            var normalized = NormalizeInlines(children);
            if (normalized.Count == 0) return;

            if (!string.IsNullOrEmpty(href))
                output.Add(new EpubLinkInline(href, normalized));
            else
                output.AddRange(normalized);
            return;
        }

        CollectInlines(el, docPath, blockStyle, nextStyle, imageExists, output, preserveWhitespace);
    }

    private static void ExtractSvgImages(
        IElement svg,
        string docPath,
        Func<string, bool>? imageExists,
        EpubTextAlign align,
        List<EpubBlock> output)
    {
        foreach (var img in svg.GetElementsByTagName("image"))
        {
            var raw = img.GetAttribute("href") ?? img.GetAttribute("xlink:href");
            var path = ResolveImage(raw, docPath, imageExists);
            if (path is not null)
                output.Add(new EpubImageBlock(path, null, align == EpubTextAlign.Left ? EpubTextAlign.Center : align));
        }
    }

    private static EpubTableBlock? ParseTable(
        IElement table,
        string docPath,
        EpubTextStyle blockStyle,
        EpubInlineStyle inlineStyle,
        Func<string, bool>? imageExists)
    {
        var rows = new List<IReadOnlyList<EpubTableCell>>();

        foreach (var tr in table.QuerySelectorAll("tr"))
        {
            // Avoid pulling rows belonging to nested tables.
            if (!ReferenceEquals(tr.Closest("table"), table))
                continue;

            var cells = new List<EpubTableCell>();
            foreach (var cell in tr.Children)
            {
                var isHeader = cell.TagName.Equals("TH", StringComparison.OrdinalIgnoreCase);
                if (!isHeader && !cell.TagName.Equals("TD", StringComparison.OrdinalIgnoreCase))
                    continue;

                var cellStyle = isHeader ? inlineStyle with { IsBold = true } : inlineStyle;
                var inlines = new List<EpubInline>();
                CollectInlines(cell, docPath, blockStyle, cellStyle, imageExists, inlines, preserveWhitespace: false);
                cells.Add(new EpubTableCell(NormalizeInlines(inlines), isHeader));
            }

            if (cells.Count > 0)
                rows.Add(cells);
        }

        return rows.Count > 0 ? new EpubTableBlock(rows) : null;
    }

    private static bool HasTrailingInlineContent(INode? next)
    {
        for (var node = next; node is not null; node = node.NextSibling)
        {
            if (node is IText t)
            {
                if (!string.IsNullOrWhiteSpace(t.Data)) return true;
            }
            else if (node is IElement e)
            {
                var tag = e.TagName.ToLowerInvariant();
                if (IgnoredTags.Contains(tag)) continue;
                if (ContainerTags.Contains(tag) || tag is "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "blockquote" or "ul" or "ol" or "hr" or "pre" or "table" or "svg")
                    return false;
                if (!string.IsNullOrWhiteSpace(e.TextContent))
                    return true;
            }
        }

        return false;
    }

    private static string? ResolveImage(string? raw, string docPath, Func<string, bool>? imageExists)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var resolved = EpubPageExtractor.ResolveRelativePath(docPath, raw);
        if (resolved is null)
            return null;

        // Skip vector SVGs because WinUI BitmapDecoder only decodes raster formats.
        if (resolved.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)
            || resolved.EndsWith(".svgz", StringComparison.OrdinalIgnoreCase))
            return null;

        if (imageExists is not null && !imageExists(resolved))
            return null;

        return resolved;
    }

    private static (EpubTextStyle Block, EpubInlineStyle Inline, bool Hidden, bool Preformatted) ApplyInlineCss(
        string? rawStyle,
        EpubTextStyle inheritedBlock,
        EpubInlineStyle inheritedInline)
    {
        if (string.IsNullOrWhiteSpace(rawStyle))
            return (inheritedBlock, inheritedInline, false, false);

        var block = inheritedBlock;
        var inline = inheritedInline;
        var hidden = false;
        var preformatted = false;

        foreach (var declaration in rawStyle.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = declaration.IndexOf(':');
            if (colon <= 0) continue;

            var prop = declaration[..colon].Trim().ToLowerInvariant();
            var value = declaration[(colon + 1)..].Replace("!important", string.Empty, StringComparison.OrdinalIgnoreCase).Trim().ToLowerInvariant();

            switch (prop)
            {
                case "display" when value == "none":
                case "visibility" when value == "hidden":
                    hidden = true;
                    break;
                case "font-weight":
                    if (value is "bold" or "bolder" or "600" or "700" or "800" or "900")
                        inline = inline with { IsBold = true };
                    else if (value is "normal" or "lighter" or "100" or "200" or "300" or "400" or "500")
                        inline = inline with { IsBold = false };
                    break;
                case "font-style":
                    if (value is "italic" or "oblique")
                        inline = inline with { IsItalic = true };
                    else if (value == "normal")
                        inline = inline with { IsItalic = false };
                    break;
                case "text-decoration" or "text-decoration-line":
                    if (value == "none")
                        inline = inline with { IsUnderline = false, IsStrikethrough = false };
                    else
                    {
                        if (value.Contains("underline")) inline = inline with { IsUnderline = true };
                        if (value.Contains("line-through")) inline = inline with { IsStrikethrough = true };
                    }
                    break;
                case "vertical-align":
                    if (value == "super") inline = inline with { IsSuperscript = true, IsSubscript = false };
                    else if (value == "sub") inline = inline with { IsSubscript = true, IsSuperscript = false };
                    break;
                case "text-align":
                    block = value switch
                    {
                        "center" => block with { Align = EpubTextAlign.Center },
                        "right" or "end" => block with { Align = EpubTextAlign.Right },
                        "justify" => block with { Align = EpubTextAlign.Justify },
                        "left" or "start" => block with { Align = EpubTextAlign.Left },
                        _ => block
                    };
                    break;
                case "text-indent":
                    if (TryParseEm(value, out var indent))
                        block = block with { IndentEm = Math.Clamp(indent, 0, 4) };
                    break;
                case "margin-top":
                    if (TryParseEm(value, out var mt))
                        block = block with { MarginTopEm = Math.Clamp(mt, 0, 3) };
                    break;
                case "margin-bottom":
                    if (TryParseEm(value, out var mb))
                        block = block with { MarginBottomEm = Math.Clamp(mb, 0, 3) };
                    break;
                case "white-space":
                    if (value is "pre" or "pre-wrap")
                        preformatted = true;
                    break;
            }
        }

        return (block, inline, hidden, preformatted);
    }

    private static bool TryParseEm(string value, out double em)
    {
        em = 0;
        var match = CssLengthRegex().Match(value);
        if (!match.Success) return false;

        if (!double.TryParse(match.Groups["num"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var num))
            return false;

        var unit = match.Groups["unit"].Value;
        em = unit switch
        {
            "em" or "rem" => num,
            "px" => num / 16.0,
            "pt" => num / 12.0,
            "%" => num / 100.0 * 10.0,
            _ => 0
        };
        return true;
    }

    private static void AppendText(List<EpubInline> output, string raw, EpubInlineStyle style, bool preserveWhitespace)
    {
        if (raw.Length == 0) return;

        var text = preserveWhitespace ? raw.Replace("\r\n", "\n") : CollapseWhitespace(raw);
        if (text.Length == 0) return;

        // Avoid double spaces across adjacent runs when collapsing whitespace.
        if (!preserveWhitespace && text.StartsWith(' ') && output.Count > 0 && EndsWithWhitespaceOrBreak(output[^1]))
        {
            text = text.TrimStart(' ');
            if (text.Length == 0) return;
        }

        // Coalesce adjacent text runs with identical styles.
        if (output.Count > 0 && output[^1] is EpubTextRun prev && prev.Style == style)
        {
            output[^1] = prev with { Text = prev.Text + text };
            return;
        }

        output.Add(new EpubTextRun(text, style));
    }

    private static bool EndsWithWhitespaceOrBreak(EpubInline inline) => inline switch
    {
        EpubLineBreakInline => true,
        EpubTextRun r => r.Text.Length > 0 && char.IsWhiteSpace(r.Text[^1]),
        _ => false
    };

    private static List<EpubInline> NormalizeInlines(List<EpubInline> raw)
    {
        if (raw.Count == 0) return [];

        var list = new List<EpubInline>(raw);

        // Trim leading whitespace runs.
        while (list.Count > 0 && list[0] is EpubTextRun lead)
        {
            var trimmed = lead.Text.TrimStart(' ');
            if (trimmed.Length == 0) list.RemoveAt(0);
            else { list[0] = lead with { Text = trimmed }; break; }
        }

        // Trim trailing whitespace runs.
        while (list.Count > 0 && list[^1] is EpubTextRun trail)
        {
            var trimmed = trail.Text.TrimEnd(' ');
            if (trimmed.Length == 0) list.RemoveAt(list.Count - 1);
            else { list[^1] = trail with { Text = trimmed }; break; }
        }

        return list;
    }

    private static string CollapseWhitespace(string input)
    {
        var sb = new StringBuilder(input.Length);
        var lastWasSpace = false;

        foreach (var ch in input)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace)
                {
                    sb.Append(' ');
                    lastWasSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                lastWasSpace = false;
            }
        }

        return sb.ToString();
    }

    private static string FlattenText(IEnumerable<EpubInline> inlines)
    {
        var sb = new StringBuilder();
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case EpubTextRun r: sb.Append(r.Text); break;
                case EpubLineBreakInline: sb.Append(' '); break;
                case EpubLinkInline l: sb.Append(FlattenText(l.Children)); break;
            }
        }
        return sb.ToString();
    }

    private static string? NullIfWhiteSpace(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    [GeneratedRegex(@"^(?<num>-?\d+(?:\.\d+)?)(?<unit>em|rem|px|pt|%)?$")]
    private static partial Regex CssLengthRegex();
}
