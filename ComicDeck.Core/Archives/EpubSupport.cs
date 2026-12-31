using System.Globalization;
using System.Text.RegularExpressions;
using ComicDeck.Core.Models;
using VersOne.Epub;
using VersOne.Epub.Options;
using VersOne.Epub.Schema;

namespace ComicDeck.Core.Archives;

/// <summary>
/// Shared EPUB opening options, DRM detection, raster image filtering, and OPF metadata mapping
/// used by image-based comics and reflowable text books.
/// </summary>
internal static partial class EpubSupport
{
    private const string EncryptionXmlPath = "META-INF/encryption.xml";

    private static readonly HashSet<string> SupportedImageMimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/jpg", "image/png", "image/gif",
        "image/bmp", "image/webp", "image/avif", "image/tiff"
    };

    public static readonly EpubReaderOptions ReaderOptions = new()
    {
        PackageReaderOptions = new PackageReaderOptions
        {
            IgnoreMissingToc = true,
            SkipDuplicateManifestHrefs = true,
            SkipDuplicateManifestItemIds = true,
            SkipInvalidGuideReferences = true,
            SkipInvalidCollections = true
        },
        SpineReaderOptions = new SpineReaderOptions
        {
            IgnoreMissingManifestItems = true,
            IgnoreMissingContentFiles = true,
            SkipSpineItemsReferencingRemoteContent = true
        },
        ContentReaderOptions = new ContentReaderOptions
        {
            IgnoreMissingFileError = true,
            SkipItemsWithDuplicateFilePaths = true,
            SkipItemsWithDuplicateHrefs = true,
            SkipItemsWithDuplicateUrls = true
        }
    };

    public static EpubBookRef OpenBookRef(string filePath)
    {
        if (!File.Exists(filePath))
            throw new ArchiveException(ArchiveErrorKind.NotFound, $"File not found: {filePath}");

        var book = EpubReader.OpenBook(filePath, ReaderOptions)
            ?? throw new ArchiveException(ArchiveErrorKind.Corrupt, $"Invalid or corrupt EPUB archive: {filePath}");

        if (HasDrmEncryption(book))
        {
            book.Dispose();
            throw new ArchiveException(
                ArchiveErrorKind.PasswordProtected,
                "This EPUB is DRM-protected and cannot be opened.");
        }

        return book;
    }

    public static bool HasDrmEncryption(EpubBookRef book)
    {
        var entry = book.EpubFile.GetEntry(EncryptionXmlPath);
        if (entry is null) return false;

        try
        {
            using var stream = entry.Open();
            using var reader = new StreamReader(stream);
            return EpubPageExtractor.IsEncryptedContentPresent(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
            return false;
        }
    }

    public static bool IsSupportedRasterImage(EpubLocalByteContentFileRef fileRef)
    {
        var mime = fileRef.ContentMimeType?.Trim();
        if (string.Equals(mime, "image/svg+xml", StringComparison.OrdinalIgnoreCase))
            return false;

        if (!string.IsNullOrEmpty(mime) && SupportedImageMimeTypes.Contains(mime))
            return true;

        return PageFilter.IsPage(fileRef.FilePath);
    }

    public static bool IsFixedLayout(EpubBookRef book)
    {
        var items = book.Schema?.Package?.Metadata?.MetaItems;
        if (items is null || items.Count == 0)
            return false;

        return items.Any(m =>
            string.Equals(m.Property?.Trim(), "rendition:layout", StringComparison.OrdinalIgnoreCase)
            && string.Equals(m.Content?.Trim(), "pre-paginated", StringComparison.OrdinalIgnoreCase));
    }

    public static Dictionary<string, EpubLocalByteContentFileRef> BuildImagesByPath(EpubBookRef book)
    {
        var imagesByPath = new Dictionary<string, EpubLocalByteContentFileRef>(StringComparer.OrdinalIgnoreCase);
        foreach (var image in book.Content.Images.Local)
        {
            if (!IsSupportedRasterImage(image)) continue;
            var path = EpubPageExtractor.NormalizePath(image.FilePath);
            if (path.Length > 0)
                imagesByPath[path] = image;
        }

        return imagesByPath;
    }

    public static Dictionary<string, EpubLocalContentFileRef> BuildFilesByPath(EpubBookRef book)
    {
        var filesByPath = new Dictionary<string, EpubLocalContentFileRef>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in book.Content.AllFiles.Local)
        {
            var path = EpubPageExtractor.NormalizePath(file.FilePath);
            if (path.Length > 0)
                filesByPath[path] = file;
        }

        return filesByPath;
    }

    public static async Task<Stream?> OpenEntryCoreAsync(
        EpubBookRef book,
        IReadOnlyDictionary<string, EpubLocalContentFileRef> filesByPath,
        string entryName,
        CancellationToken cancellationToken)
    {
        var normalized = EpubPageExtractor.NormalizePath(entryName);
        if (normalized.Length == 0)
            return null;

        cancellationToken.ThrowIfCancellationRequested();

        if (filesByPath.TryGetValue(normalized, out var contentRef))
        {
            var bytes = await contentRef.ReadContentAsBytesAsync();
            cancellationToken.ThrowIfCancellationRequested();
            return new MemoryStream(bytes, writable: false);
        }

        // Allow non-manifest root entries such as ComicInfo.xml.
        var entry = book.EpubFile.GetEntry(normalized);
        if (entry is null)
            return null;

        var buffer = new MemoryStream((int)Math.Clamp(entry.Length, 0, int.MaxValue));
        try
        {
            await using var source = entry.Open();
            await source.CopyToAsync(buffer, cancellationToken);
        }
        catch (InvalidDataException ex)
        {
            buffer.Dispose();
            throw new ArchiveException(ArchiveErrorKind.Corrupt, $"Invalid or corrupt entry: {normalized}", ex);
        }

        buffer.Position = 0;
        return buffer;
    }

    public static ComicMetadata ExtractMetadata(EpubBookRef book)
    {
        var package = book.Schema?.Package;
        var metadata = package?.Metadata;

        var title = metadata?.Titles?
            .Select(t => NullIfWhiteSpace(t.Title))
            .FirstOrDefault(t => t is not null)
            ?? NullIfWhiteSpace(book.Title);

        var writer = ExtractWriter(metadata);

        var publisher = metadata?.Publishers?
            .Select(p => NullIfWhiteSpace(p.Publisher))
            .FirstOrDefault(p => p is not null);

        var rawDescription = metadata?.Descriptions?
            .Select(d => NullIfWhiteSpace(d.Description))
            .FirstOrDefault(d => d is not null)
            ?? NullIfWhiteSpace(book.Description);

        var summary = rawDescription is not null ? NullIfWhiteSpace(EpubPageExtractor.StripHtml(rawDescription)) : null;

        var language = metadata?.Languages?
            .Select(l => NullIfWhiteSpace(l.Language))
            .FirstOrDefault(l => l is not null);

        var subjects = metadata?.Subjects?
            .Select(s => NullIfWhiteSpace(s.Subject))
            .Where(s => s is not null)
            .ToList();
        var tags = subjects is { Count: > 0 } ? string.Join(", ", subjects) : null;

        var (year, month, day) = ExtractDate(metadata);
        var (series, number) = ExtractSeriesAndNumber(metadata);

        var direction = package?.Spine?.PageProgressionDirection switch
        {
            EpubPageProgressionDirection.RIGHT_TO_LEFT => ReadingDirection.RightToLeft,
            EpubPageProgressionDirection.LEFT_TO_RIGHT => ReadingDirection.LeftToRight,
            _ => (ReadingDirection?)null
        };

        return new ComicMetadata
        {
            Title = title,
            Series = series,
            Number = number,
            Summary = summary,
            Year = year,
            Month = month,
            Day = day,
            Writer = writer,
            Publisher = publisher,
            Tags = tags,
            LanguageIsoCode = language,
            ReadingDirection = direction
        };
    }

    private static string? ExtractWriter(EpubMetadata? metadata)
    {
        var creators = metadata?.Creators;
        if (creators is null || creators.Count == 0)
            return null;

        var authors = creators
            .Where(c => !string.IsNullOrWhiteSpace(c.Creator)
                        && (string.Equals(c.Role?.Trim(), "aut", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(c.Role?.Trim(), "author", StringComparison.OrdinalIgnoreCase)))
            .Select(c => c.Creator.Trim())
            .ToList();

        var selected = authors.Count > 0
            ? authors
            : creators.Select(c => NullIfWhiteSpace(c.Creator)).Where(c => c is not null).Select(c => c!).ToList();

        return selected.Count > 0 ? string.Join(", ", selected) : null;
    }

    private static (int? Year, int? Month, int? Day) ExtractDate(EpubMetadata? metadata)
    {
        var dates = metadata?.Dates;
        if (dates is null || dates.Count == 0)
            return (null, null, null);

        var ordered = dates
            .OrderByDescending(d => string.Equals(d.Event?.Trim(), "publication", StringComparison.OrdinalIgnoreCase));

        foreach (var entry in ordered)
        {
            var raw = entry.Date?.Trim();
            if (string.IsNullOrEmpty(raw)) continue;

            var match = IsoDatePrefixRegex().Match(raw);
            if (!match.Success) continue;

            var year = ParseInRange(match.Groups["y"].Value, 1, 9999);
            var month = match.Groups["m"].Success ? ParseInRange(match.Groups["m"].Value, 1, 12) : null;
            var day = match.Groups["d"].Success ? ParseInRange(match.Groups["d"].Value, 1, 31) : null;
            if (year is not null)
                return (year, month, day);
        }

        return (null, null, null);
    }

    private static (string? Series, string? Number) ExtractSeriesAndNumber(EpubMetadata? metadata)
    {
        var items = metadata?.MetaItems;
        if (items is null || items.Count == 0)
            return (null, null);

        var collection = items.FirstOrDefault(m =>
            string.Equals(m.Property?.Trim(), "belongs-to-collection", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(m.Content));

        if (collection is not null)
        {
            var seriesName = collection.Content.Trim();
            string? position = null;

            if (!string.IsNullOrWhiteSpace(collection.Id))
            {
                var target = "#" + collection.Id.Trim();
                position = items
                    .FirstOrDefault(m =>
                        string.Equals(m.Property?.Trim(), "group-position", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(m.Refines?.Trim(), target, StringComparison.OrdinalIgnoreCase))
                    ?.Content;
            }

            return (seriesName, NullIfWhiteSpace(position));
        }

        var calibreSeries = items
            .FirstOrDefault(m => string.Equals(m.Name?.Trim(), "calibre:series", StringComparison.OrdinalIgnoreCase))
            ?.Content;
        var calibreIndex = items
            .FirstOrDefault(m => string.Equals(m.Name?.Trim(), "calibre:series_index", StringComparison.OrdinalIgnoreCase))
            ?.Content;

        return (NullIfWhiteSpace(calibreSeries), NullIfWhiteSpace(calibreIndex));
    }

    private static int? ParseInRange(string text, int min, int max) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
        && value >= min && value <= max
            ? value
            : null;

    private static string? NullIfWhiteSpace(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    [GeneratedRegex(@"^(?<y>\d{4})(?:-(?<m>\d{1,2})(?:-(?<d>\d{1,2}))?)?")]
    private static partial Regex IsoDatePrefixRegex();
}
