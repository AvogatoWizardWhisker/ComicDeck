using ComicDeck.Core.Epub;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;
using Windows.UI.Text;

namespace ComicDeck.Services;

public sealed record TextReaderPalette(
    ElementTheme RequestedTheme,
    Color Background,
    Color Foreground,
    Color SecondaryForeground,
    Color LinkForeground,
    Color QuoteBorder,
    Color SurfaceTint,
    Color Divider);

public sealed record TextRenderOptions(
    double FontSize,
    string FontFamily,
    double LineHeightMultiplier,
    double ColumnWidth,
    TextReaderPalette Palette);

/// <summary>Renders parsed EPUB AST blocks into native WinUI 3 controls (no WebView2).</summary>
public static class TextBlockRenderer
{
    public static TextReaderPalette ResolvePalette(TextReaderTheme theme, ElementTheme appTheme)
    {
        var effective = theme == TextReaderTheme.App
            ? (appTheme == ElementTheme.Light ? TextReaderTheme.Light : TextReaderTheme.Dark)
            : theme;

        return effective switch
        {
            TextReaderTheme.Light => new TextReaderPalette(
                ElementTheme.Light,
                Color.FromArgb(255, 0xFA, 0xF9, 0xF6),
                Color.FromArgb(255, 0x1A, 0x1A, 0x1A),
                Color.FromArgb(255, 0x5A, 0x5A, 0x5A),
                Color.FromArgb(255, 0x00, 0x67, 0xC0),
                Color.FromArgb(255, 0x00, 0x67, 0xC0),
                Color.FromArgb(16, 0x00, 0x00, 0x00),
                Color.FromArgb(40, 0x00, 0x00, 0x00)),

            TextReaderTheme.Sepia => new TextReaderPalette(
                ElementTheme.Light,
                Color.FromArgb(255, 0xF4, 0xEC, 0xD8),
                Color.FromArgb(255, 0x3B, 0x2F, 0x1E),
                Color.FromArgb(255, 0x6E, 0x5B, 0x42),
                Color.FromArgb(255, 0x8B, 0x45, 0x13),
                Color.FromArgb(255, 0xA0, 0x6A, 0x32),
                Color.FromArgb(18, 0x3B, 0x2F, 0x1E),
                Color.FromArgb(45, 0x3B, 0x2F, 0x1E)),

            _ => new TextReaderPalette(
                ElementTheme.Dark,
                Color.FromArgb(255, 0x18, 0x18, 0x18),
                Color.FromArgb(255, 0xE6, 0xE6, 0xE6),
                Color.FromArgb(255, 0xA8, 0xA8, 0xA8),
                Color.FromArgb(255, 0x6C, 0xB4, 0xEE),
                Color.FromArgb(255, 0x6C, 0xB4, 0xEE),
                Color.FromArgb(20, 0xFF, 0xFF, 0xFF),
                Color.FromArgb(45, 0xFF, 0xFF, 0xFF))
        };
    }

    public static UIElement RenderChapter(
        EpubChapter chapter,
        TextRenderOptions options,
        Func<string, CancellationToken, Task<Stream?>> loadResource,
        Action<string> onLinkClicked,
        CancellationToken cancellationToken)
    {
        var panel = new StackPanel
        {
            Spacing = 0,
            MaxWidth = options.ColumnWidth,
            HorizontalAlignment = HorizontalAlignment.Center
        };

        var font = new FontFamily(options.FontFamily);
        var mono = new FontFamily("Cascadia Mono, Consolas");
        var fg = new SolidColorBrush(options.Palette.Foreground);
        var link = new SolidColorBrush(options.Palette.LinkForeground);

        foreach (var block in chapter.Blocks)
        {
            var element = RenderBlock(block, options, font, mono, fg, link, loadResource, onLinkClicked, cancellationToken);
            if (element is not null)
                panel.Children.Add(element);
        }

        if (panel.Children.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "This chapter has no displayable content.",
                FontFamily = font,
                FontSize = options.FontSize,
                Foreground = new SolidColorBrush(options.Palette.SecondaryForeground),
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 48, 0, 48)
            });
        }

        return panel;
    }

    private static UIElement? RenderBlock(
        EpubBlock block,
        TextRenderOptions options,
        FontFamily font,
        FontFamily mono,
        Brush fg,
        Brush link,
        Func<string, CancellationToken, Task<Stream?>> loadResource,
        Action<string> onLinkClicked,
        CancellationToken ct)
    {
        var baseSize = options.FontSize;

        switch (block)
        {
            case EpubHeadingBlock h:
            {
                var scale = h.Level switch
                {
                    1 => 1.75,
                    2 => 1.45,
                    3 => 1.25,
                    4 => 1.12,
                    _ => 1.05
                };
                var headingSize = baseSize * scale;
                var rtb = CreateRichTextBlock(headingSize, font, fg, h.Style.Align, lineHeight: headingSize * 1.28);
                rtb.Margin = new Thickness(
                    0,
                    Math.Max(baseSize * (h.Level == 1 ? 1.0 : 0.9), h.Style.MarginTopEm * baseSize),
                    0,
                    Math.Max(baseSize * 0.45, h.Style.MarginBottomEm * baseSize));

                var p = new Paragraph { TextAlignment = MapAlign(h.Style.Align) };
                AppendInlines(p.Inlines, h.Inlines, headingSize, font, mono, fg, link, loadResource, onLinkClicked, ct);
                rtb.Blocks.Add(p);
                return rtb;
            }

            case EpubParagraphBlock para:
            {
                var rtb = CreateRichTextBlock(baseSize, font, fg, para.Style.Align, lineHeight: baseSize * options.LineHeightMultiplier);
                rtb.Margin = new Thickness(
                    0,
                    Math.Max(0, para.Style.MarginTopEm * baseSize),
                    0,
                    Math.Max(baseSize * 0.65, para.Style.MarginBottomEm * baseSize));

                var p = new Paragraph
                {
                    TextAlignment = MapAlign(para.Style.Align),
                    TextIndent = Math.Clamp(para.Style.IndentEm * baseSize, 0, baseSize * 4)
                };
                AppendInlines(p.Inlines, para.Inlines, baseSize, font, mono, fg, link, loadResource, onLinkClicked, ct);
                rtb.Blocks.Add(p);
                return rtb;
            }

            case EpubQuoteBlock q:
            {
                var inner = new StackPanel { Spacing = 0 };
                var secondaryFg = new SolidColorBrush(options.Palette.SecondaryForeground);
                foreach (var child in q.Children)
                {
                    var el = RenderBlock(child, options, font, mono, secondaryFg, link, loadResource, onLinkClicked, ct);
                    if (el is not null) inner.Children.Add(el);
                }

                return new Border
                {
                    BorderBrush = new SolidColorBrush(options.Palette.QuoteBorder),
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(16, 4, 0, 4),
                    Margin = new Thickness(8, baseSize * 0.5, 0, baseSize * 0.75),
                    Child = inner
                };
            }

            case EpubListBlock list:
            {
                var stack = new StackPanel
                {
                    Spacing = baseSize * 0.35,
                    Margin = new Thickness(0, baseSize * 0.3, 0, baseSize * 0.75)
                };

                for (var i = 0; i < list.Items.Count; i++)
                {
                    var row = new Grid { ColumnSpacing = 10 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(24, baseSize * 1.4)) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var marker = new TextBlock
                    {
                        Text = list.Ordered ? $"{list.StartIndex + i}." : "•",
                        FontFamily = font,
                        FontSize = baseSize,
                        Foreground = fg,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Margin = new Thickness(0, 1, 0, 0)
                    };
                    row.Children.Add(marker);

                    var itemStack = new StackPanel { Spacing = 0 };
                    foreach (var child in list.Items[i].Blocks)
                    {
                        var el = RenderBlock(child, options, font, mono, fg, link, loadResource, onLinkClicked, ct);
                        if (el is not null) itemStack.Children.Add(el);
                    }

                    Grid.SetColumn(itemStack, 1);
                    row.Children.Add(itemStack);
                    stack.Children.Add(row);
                }

                return stack;
            }

            case EpubImageBlock img:
            {
                var image = new Image
                {
                    Stretch = Stretch.Uniform,
                    MaxWidth = options.ColumnWidth,
                    MaxHeight = 760,
                    HorizontalAlignment = img.Alignment switch
                    {
                        EpubTextAlign.Left => HorizontalAlignment.Left,
                        EpubTextAlign.Right => HorizontalAlignment.Right,
                        _ => HorizontalAlignment.Center
                    },
                    Margin = new Thickness(0, baseSize * 0.65, 0, baseSize * 0.85)
                };

                if (!string.IsNullOrEmpty(img.AltText))
                    ToolTipService.SetToolTip(image, img.AltText);

                _ = LoadImageAsync(image, img.ArchivePath, loadResource, ct);
                return image;
            }

            case EpubHorizontalRuleBlock:
                return new Border
                {
                    Height = 1,
                    Background = new SolidColorBrush(options.Palette.Divider),
                    Margin = new Thickness(32, baseSize * 0.9, 32, baseSize * 0.9)
                };

            case EpubPreformattedBlock pre:
                return new Border
                {
                    Background = new SolidColorBrush(options.Palette.SurfaceTint),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(14, 12, 14, 12),
                    Margin = new Thickness(0, baseSize * 0.45, 0, baseSize * 0.85),
                    Child = new ScrollViewer
                    {
                        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                        Content = new TextBlock
                        {
                            Text = pre.Text,
                            FontFamily = mono,
                            FontSize = Math.Max(11, baseSize * 0.85),
                            Foreground = fg,
                            IsTextSelectionEnabled = true,
                            TextWrapping = TextWrapping.NoWrap
                        }
                    }
                };

            case EpubTableBlock table:
                return RenderTable(table, options, font, mono, fg, link, loadResource, onLinkClicked, ct);

            default:
                return null;
        }
    }

    private static UIElement RenderTable(
        EpubTableBlock table,
        TextRenderOptions options,
        FontFamily font,
        FontFamily mono,
        Brush fg,
        Brush link,
        Func<string, CancellationToken, Task<Stream?>> loadResource,
        Action<string> onLinkClicked,
        CancellationToken ct)
    {
        var maxCols = table.Rows.Max(r => r.Count);
        var grid = new Grid
        {
            Margin = new Thickness(0, options.FontSize * 0.5, 0, options.FontSize * 0.85)
        };

        for (var c = 0; c < maxCols; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var dividerBrush = new SolidColorBrush(options.Palette.Divider);
        var headerBg = new SolidColorBrush(options.Palette.SurfaceTint);
        var cellFontSize = Math.Max(12, options.FontSize * 0.9);

        for (var r = 0; r < table.Rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var row = table.Rows[r];
            var isHeaderRow = row.All(c => c.IsHeader);

            for (var c = 0; c < row.Count; c++)
            {
                var cell = row[c];
                var rtb = CreateRichTextBlock(cellFontSize, font, fg, EpubTextAlign.Left, lineHeight: cellFontSize * 1.4);
                var p = new Paragraph();
                AppendInlines(p.Inlines, cell.Inlines, cellFontSize, font, mono, fg, link, loadResource, onLinkClicked, ct);
                rtb.Blocks.Add(p);

                var border = new Border
                {
                    Padding = new Thickness(8, 6, 8, 6),
                    BorderBrush = dividerBrush,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Background = isHeaderRow || cell.IsHeader ? headerBg : null,
                    Child = rtb
                };

                Grid.SetRow(border, r);
                Grid.SetColumn(border, c);
                grid.Children.Add(border);
            }
        }

        return grid;
    }

    private static RichTextBlock CreateRichTextBlock(
        double fontSize,
        FontFamily font,
        Brush foreground,
        EpubTextAlign align,
        double lineHeight) => new()
    {
        FontFamily = font,
        FontSize = fontSize,
        Foreground = foreground,
        LineHeight = lineHeight,
        LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        TextWrapping = TextWrapping.Wrap,
        IsTextSelectionEnabled = true,
        TextAlignment = MapAlign(align)
    };

    private static void AppendInlines(
        InlineCollection target,
        IReadOnlyList<EpubInline> inlines,
        double fontSize,
        FontFamily font,
        FontFamily mono,
        Brush fg,
        Brush linkBrush,
        Func<string, CancellationToken, Task<Stream?>> loadResource,
        Action<string> onLinkClicked,
        CancellationToken ct)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case EpubLineBreakInline:
                    target.Add(new LineBreak());
                    break;

                case EpubTextRun run:
                    target.Add(BuildRun(run, fontSize, font, mono, fg));
                    break;

                case EpubLinkInline linkInline:
                {
                    var hyperlink = new Hyperlink
                    {
                        Foreground = linkBrush,
                        UnderlineStyle = UnderlineStyle.Single
                    };
                    var href = linkInline.Href;
                    hyperlink.Click += (_, _) => onLinkClicked(href);
                    AppendInlines(hyperlink.Inlines, linkInline.Children, fontSize, font, mono, linkBrush, linkBrush, loadResource, onLinkClicked, ct);
                    target.Add(hyperlink);
                    break;
                }

                case EpubInlineImage inlineImg:
                {
                    var img = new Image
                    {
                        Stretch = Stretch.Uniform,
                        MaxHeight = Math.Max(24, fontSize * 1.8),
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(2, 0, 2, 0)
                    };
                    if (!string.IsNullOrEmpty(inlineImg.AltText))
                        ToolTipService.SetToolTip(img, inlineImg.AltText);
                    _ = LoadImageAsync(img, inlineImg.ArchivePath, loadResource, ct);
                    target.Add(new InlineUIContainer { Child = img });
                    break;
                }
            }
        }
    }

    private static Inline BuildRun(
        EpubTextRun run,
        double fontSize,
        FontFamily font,
        FontFamily mono,
        Brush fg)
    {
        var s = run.Style;
        if (s.IsSuperscript || s.IsSubscript)
        {
            var tb = new TextBlock
            {
                Text = run.Text,
                FontFamily = s.IsMonospace ? mono : font,
                FontSize = Math.Max(9, fontSize * 0.72),
                FontWeight = s.IsBold ? FontWeights.Bold : FontWeights.Normal,
                FontStyle = s.IsItalic ? FontStyle.Italic : FontStyle.Normal,
                Foreground = fg,
                TextDecorations = BuildDecorations(s),
                Margin = s.IsSuperscript ? new Thickness(0, -fontSize * 0.3, 0, 0) : new Thickness(0, fontSize * 0.18, 0, 0)
            };
            return new InlineUIContainer { Child = tb };
        }

        var r = new Run
        {
            Text = run.Text,
            FontFamily = s.IsMonospace ? mono : font,
            FontSize = s.IsMonospace ? Math.Max(11, fontSize * 0.9) : fontSize,
            FontWeight = s.IsBold ? FontWeights.Bold : FontWeights.Normal,
            FontStyle = s.IsItalic ? FontStyle.Italic : FontStyle.Normal,
            Foreground = fg,
            TextDecorations = BuildDecorations(s)
        };

        return r;
    }

    private static TextDecorations BuildDecorations(EpubInlineStyle s)
    {
        var dec = TextDecorations.None;
        if (s.IsUnderline) dec |= TextDecorations.Underline;
        if (s.IsStrikethrough) dec |= TextDecorations.Strikethrough;
        return dec;
    }

    private static TextAlignment MapAlign(EpubTextAlign align) => align switch
    {
        EpubTextAlign.Center => TextAlignment.Center,
        EpubTextAlign.Right => TextAlignment.Right,
        EpubTextAlign.Justify => TextAlignment.Justify,
        _ => TextAlignment.Left
    };

    private static async Task LoadImageAsync(
        Image target,
        string archivePath,
        Func<string, CancellationToken, Task<Stream?>> loadResource,
        CancellationToken ct)
    {
        try
        {
            using var stream = await Task.Run(() => loadResource(archivePath, ct), ct);
            if (stream is null || ct.IsCancellationRequested) return;

            using var ras = stream.AsRandomAccessStream();
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(ras);
            if (!ct.IsCancellationRequested)
                target.Source = bitmap;
        }
        catch (Exception)
        {
            // Missing or undecodable inline image should never break reading prose.
        }
    }
}
