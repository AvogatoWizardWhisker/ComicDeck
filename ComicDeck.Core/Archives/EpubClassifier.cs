using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using VersOne.Epub;

namespace ComicDeck.Core.Archives;

public enum EpubContentKind
{
    Empty = 0,
    ImageComic = 1,
    ReflowableText = 2
}

/// <summary>
/// Classifies an EPUB as image-based comic/manga, reflowable text (including illustrated novels),
/// or empty using OPF rendition metadata and AngleSharp DOM inspection.
/// </summary>
public static partial class EpubClassifier
{
    private const double ImageDocRatioThreshold = 0.75;
    private const double MaxAvgCharsForComic = 250.0;

    private static readonly HashSet<string> IgnoredElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "head", "title", "style", "script", "noscript", "template"
    };

    private static readonly HtmlParser Parser = new();

    public static EpubContentKind Classify(EpubBookRef book)
    {
        var imagesByPath = EpubSupport.BuildImagesByPath(book);
        var readingOrder = book.GetReadingOrder();
        if (readingOrder.Count == 0)
            return EpubContentKind.Empty;

        var fixedLayout = EpubSupport.IsFixedLayout(book);
        var totalImages = 0;
        var totalChars = 0;
        var docsWithImages = 0;
        var inspectedDocs = 0;

        foreach (var spineItem in readingOrder)
        {
            string html;
            try
            {
                html = spineItem.ReadContent();
            }
            catch (EpubContentException)
            {
                continue;
            }

            inspectedDocs++;

            var docImages = EpubPageExtractor.ExtractImagePaths(html, spineItem.FilePath)
                .Count(imagesByPath.ContainsKey);

            totalImages += docImages;
            if (docImages > 0)
                docsWithImages++;

            // Fixed-layout EPUB with at least one image is always treated as a comic/manga.
            if (fixedLayout && totalImages > 0)
                return EpubContentKind.ImageComic;

            totalChars += CountVisibleCharacters(html);
        }

        if (inspectedDocs == 0 || (totalImages == 0 && totalChars == 0))
            return EpubContentKind.Empty;

        if (totalImages == 0)
            return EpubContentKind.ReflowableText;

        var imageDocRatio = docsWithImages / (double)inspectedDocs;
        var avgChars = totalChars / (double)inspectedDocs;

        return imageDocRatio >= ImageDocRatioThreshold && avgChars <= MaxAvgCharsForComic
            ? EpubContentKind.ImageComic
            : EpubContentKind.ReflowableText;
    }

    public static EpubContentKind DetectFromFile(string filePath)
    {
        if (!File.Exists(filePath))
            return EpubContentKind.Empty;

        try
        {
            using var book = EpubSupport.OpenBookRef(filePath);
            return Classify(book);
        }
        catch (Exception ex) when (ex is ArchiveException or EpubReaderException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return EpubContentKind.Empty;
        }
    }

    internal static int CountVisibleCharacters(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return 0;

        var document = Parser.ParseDocument(html);
        var root = (INode?)document.Body ?? document.DocumentElement;
        if (root is null)
            return 0;

        var count = 0;
        CountRecursive(root, ref count);
        return count;
    }

    private static void CountRecursive(INode node, ref int count)
    {
        if (node is IElement element)
        {
            if (IgnoredElements.Contains(element.TagName))
                return;

            var style = element.GetAttribute("style");
            if (!string.IsNullOrEmpty(style) && HiddenStyleRegex().IsMatch(style))
                return;
        }
        else if (node is IText text)
        {
            var value = text.Data;
            for (var i = 0; i < value.Length; i++)
            {
                if (!char.IsWhiteSpace(value[i]))
                    count++;
            }
            return;
        }

        for (var child = node.FirstChild; child is not null; child = child.NextSibling)
            CountRecursive(child, ref count);
    }

    [GeneratedRegex(@"(?:display\s*:\s*none|visibility\s*:\s*hidden)", RegexOptions.IgnoreCase)]
    private static partial Regex HiddenStyleRegex();
}
