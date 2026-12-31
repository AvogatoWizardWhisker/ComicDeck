namespace ComicDeck.Core.Epub;

public enum EpubTextAlign
{
    Left = 0,
    Center = 1,
    Right = 2,
    Justify = 3
}

public readonly record struct EpubTextStyle(
    EpubTextAlign Align = EpubTextAlign.Left,
    double IndentEm = 0,
    double MarginTopEm = 0,
    double MarginBottomEm = 0);

public readonly record struct EpubInlineStyle(
    bool IsBold = false,
    bool IsItalic = false,
    bool IsUnderline = false,
    bool IsStrikethrough = false,
    bool IsSuperscript = false,
    bool IsSubscript = false,
    bool IsMonospace = false);

public abstract record EpubInline;

public sealed record EpubTextRun(string Text, EpubInlineStyle Style) : EpubInline;

public sealed record EpubLineBreakInline : EpubInline
{
    public static readonly EpubLineBreakInline Instance = new();
}

public sealed record EpubLinkInline(string Href, IReadOnlyList<EpubInline> Children) : EpubInline;

public sealed record EpubInlineImage(string ArchivePath, string? AltText) : EpubInline;

public abstract record EpubBlock;

public sealed record EpubHeadingBlock(
    int Level,
    IReadOnlyList<EpubInline> Inlines,
    EpubTextStyle Style) : EpubBlock;

public sealed record EpubParagraphBlock(
    IReadOnlyList<EpubInline> Inlines,
    EpubTextStyle Style) : EpubBlock;

public sealed record EpubQuoteBlock(
    IReadOnlyList<EpubBlock> Children,
    EpubTextStyle Style) : EpubBlock;

public sealed record EpubListItem(IReadOnlyList<EpubBlock> Blocks);

public sealed record EpubListBlock(
    bool Ordered,
    int StartIndex,
    IReadOnlyList<EpubListItem> Items) : EpubBlock;

public sealed record EpubImageBlock(
    string ArchivePath,
    string? AltText,
    EpubTextAlign Alignment) : EpubBlock;

public sealed record EpubHorizontalRuleBlock : EpubBlock
{
    public static readonly EpubHorizontalRuleBlock Instance = new();
}

public sealed record EpubPreformattedBlock(string Text) : EpubBlock;

public sealed record EpubTableCell(IReadOnlyList<EpubInline> Inlines, bool IsHeader);

public sealed record EpubTableBlock(
    IReadOnlyList<IReadOnlyList<EpubTableCell>> Rows) : EpubBlock;

public sealed record EpubChapter(
    int Index,
    string ArchivePath,
    string? Title,
    IReadOnlyList<EpubBlock> Blocks);

public sealed record EpubChapterSummary(
    int Index,
    string ArchivePath,
    string? Title);

public sealed record EpubTocItem(
    string Title,
    int ChapterIndex,
    string? Anchor,
    IReadOnlyList<EpubTocItem> Children);
