using ComicDeck.Core.Archives;
using ComicDeck.Core.Models;
using VersOne.Epub;

namespace ComicDeck.Core.Epub;

/// <summary>
/// Lazy, thread-safe reader for reflowable text-based EPUB books. Parses chapters on demand
/// via AngleSharp and streams embedded raster images without loading the entire archive into RAM.
/// </summary>
public sealed class EpubTextDocument : IDisposable
{
    private readonly EpubBookRef _book;
    private readonly List<EpubLocalTextContentFileRef> _spineRefs;
    private readonly Dictionary<string, int> _chapterIndexByPath;
    private readonly Dictionary<string, EpubLocalByteContentFileRef> _imagesByPath;
    private readonly Dictionary<string, EpubLocalContentFileRef> _filesByPath;
    private readonly Dictionary<int, EpubChapter> _chapterCache = new();
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string FilePath { get; }
    public ComicMetadata Metadata { get; }
    public IReadOnlyList<EpubChapterSummary> Chapters { get; }
    public IReadOnlyList<EpubTocItem> TableOfContents { get; }

    private EpubTextDocument(
        string filePath,
        EpubBookRef book,
        List<EpubLocalTextContentFileRef> spineRefs,
        Dictionary<string, int> chapterIndexByPath,
        Dictionary<string, EpubLocalByteContentFileRef> imagesByPath,
        Dictionary<string, EpubLocalContentFileRef> filesByPath,
        ComicMetadata metadata,
        List<EpubChapterSummary> chapters,
        List<EpubTocItem> toc)
    {
        FilePath = filePath;
        _book = book;
        _spineRefs = spineRefs;
        _chapterIndexByPath = chapterIndexByPath;
        _imagesByPath = imagesByPath;
        _filesByPath = filesByPath;
        Metadata = metadata;
        Chapters = chapters;
        TableOfContents = toc;
    }

    public static EpubTextDocument Open(string filePath)
    {
        if (!File.Exists(filePath))
            throw new ArchiveException(ArchiveErrorKind.NotFound, $"File not found: {filePath}");

        EpubBookRef? book = null;
        try
        {
            book = EpubSupport.OpenBookRef(filePath);
            var spineRefs = book.GetReadingOrder();
            if (spineRefs.Count == 0)
                throw new ArchiveException(ArchiveErrorKind.Empty, "This EPUB contains no chapters.");

            var chapterIndexByPath = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var chapters = new List<EpubChapterSummary>(spineRefs.Count);
            for (var i = 0; i < spineRefs.Count; i++)
            {
                var path = EpubPageExtractor.NormalizePath(spineRefs[i].FilePath);
                if (!chapterIndexByPath.ContainsKey(path))
                    chapterIndexByPath[path] = i;
                chapters.Add(new EpubChapterSummary(i, path, null));
            }

            var imagesByPath = EpubSupport.BuildImagesByPath(book);
            var filesByPath = EpubSupport.BuildFilesByPath(book);
            var metadata = EpubSupport.ExtractMetadata(book);

            var toc = BuildTableOfContents(book, chapterIndexByPath, chapters);

            return new EpubTextDocument(
                filePath, book, spineRefs, chapterIndexByPath, imagesByPath, filesByPath, metadata, chapters, toc);
        }
        catch (ArchiveException)
        {
            book?.Dispose();
            throw;
        }
        catch (FileNotFoundException ex)
        {
            book?.Dispose();
            throw new ArchiveException(ArchiveErrorKind.NotFound, $"File not found: {filePath}", ex);
        }
        catch (Exception ex) when (ex is EpubReaderException or InvalidDataException or EndOfStreamException or FormatException)
        {
            book?.Dispose();
            throw new ArchiveException(ArchiveErrorKind.Corrupt, $"Invalid or corrupt EPUB archive: {filePath}", ex);
        }
        catch
        {
            book?.Dispose();
            throw;
        }
    }

    public async Task<EpubChapter> LoadChapterAsync(int index, CancellationToken cancellationToken = default)
    {
        if ((uint)index >= (uint)_spineRefs.Count)
            throw new ArgumentOutOfRangeException(nameof(index), $"Index must be between 0 and {_spineRefs.Count - 1}.");

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_chapterCache.TryGetValue(index, out var cached))
                return cached;

            cancellationToken.ThrowIfCancellationRequested();
            var spineRef = _spineRefs[index];
            var html = await spineRef.ReadContentAsync();
            cancellationToken.ThrowIfCancellationRequested();

            var chapter = EpubHtmlParser.ParseChapter(index, spineRef.FilePath, html, _imagesByPath.ContainsKey);
            _chapterCache[index] = chapter;
            return chapter;
        }
        catch (Exception ex) when (ex is EpubReaderException or InvalidDataException or EndOfStreamException)
        {
            throw new ArchiveException(
                ArchiveErrorKind.Corrupt,
                $"Invalid or corrupt chapter entry: {_spineRefs[index].FilePath}",
                ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Stream?> OpenResourceAsync(string archivePath, CancellationToken cancellationToken = default)
    {
        var normalized = EpubPageExtractor.NormalizePath(archivePath);
        if (normalized.Length == 0)
            return null;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_imagesByPath.TryGetValue(normalized, out var imgRef))
            {
                var bytes = await imgRef.ReadContentAsBytesAsync();
                cancellationToken.ThrowIfCancellationRequested();
                return new MemoryStream(bytes, writable: false);
            }

            return await EpubSupport.OpenEntryCoreAsync(_book, _filesByPath, normalized, cancellationToken);
        }
        catch (Exception ex) when (ex is EpubReaderException or InvalidDataException or EndOfStreamException)
        {
            throw new ArchiveException(ArchiveErrorKind.Corrupt, $"Invalid or corrupt resource: {normalized}", ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Stream?> OpenCoverAsync(CancellationToken cancellationToken = default)
    {
        var cover = _book.Content.Cover;
        if (cover is null || !EpubSupport.IsSupportedRasterImage(cover))
            return null;

        await _gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = await cover.ReadContentAsBytesAsync();
            cancellationToken.ThrowIfCancellationRequested();
            return new MemoryStream(bytes, writable: false);
        }
        catch (Exception ex) when (ex is EpubReaderException or InvalidDataException or EndOfStreamException)
        {
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Resolves an internal relative EPUB link (e.g. "../text/ch2.xhtml#note1" or "#sec3")
    /// to a spine chapter index and optional anchor fragment. Returns null for external links.
    /// </summary>
    public (int ChapterIndex, string? Anchor)? ResolveLink(string currentChapterPath, string href)
    {
        if (string.IsNullOrWhiteSpace(href))
            return null;

        var trimmed = href.Trim();
        var hashIdx = trimmed.IndexOf('#');
        var anchor = hashIdx >= 0 && hashIdx < trimmed.Length - 1 ? trimmed[(hashIdx + 1)..] : null;
        var targetPart = hashIdx >= 0 ? trimmed[..hashIdx] : trimmed;

        if (targetPart.Length == 0)
        {
            var currentNorm = EpubPageExtractor.NormalizePath(currentChapterPath);
            return _chapterIndexByPath.TryGetValue(currentNorm, out var sameIdx)
                ? (sameIdx, anchor)
                : null;
        }

        var resolvedPath = EpubPageExtractor.ResolveRelativePath(currentChapterPath, targetPart);
        if (resolvedPath is null)
            return null;

        return _chapterIndexByPath.TryGetValue(resolvedPath, out var chapterIdx)
            ? (chapterIdx, anchor)
            : null;
    }

    private static List<EpubTocItem> BuildTableOfContents(
        EpubBookRef book,
        Dictionary<string, int> chapterIndexByPath,
        List<EpubChapterSummary> chapters)
    {
        var toc = new List<EpubTocItem>();

        List<EpubNavigationItemRef>? nav = null;
        try
        {
            nav = book.GetNavigation();
        }
        catch (EpubReaderException)
        {
            // Missing or broken navigation document: fall back to spine chapter list.
        }

        if (nav is { Count: > 0 })
        {
            foreach (var item in nav)
            {
                if (MapNavItem(item, chapterIndexByPath) is { } mapped)
                    toc.Add(mapped);
            }
        }

        if (toc.Count == 0)
        {
            for (var i = 0; i < chapters.Count; i++)
                toc.Add(new EpubTocItem($"Chapter {i + 1}", i, null, []));
        }

        return toc;
    }

    private static EpubTocItem? MapNavItem(
        EpubNavigationItemRef item,
        Dictionary<string, int> chapterIndexByPath)
    {
        var children = new List<EpubTocItem>();
        if (item.NestedItems is { Count: > 0 })
        {
            foreach (var child in item.NestedItems)
            {
                if (MapNavItem(child, chapterIndexByPath) is { } mappedChild)
                    children.Add(mappedChild);
            }
        }

        var chapterIndex = -1;
        if (item.HtmlContentFileRef is not null)
        {
            var path = EpubPageExtractor.NormalizePath(item.HtmlContentFileRef.FilePath);
            if (!chapterIndexByPath.TryGetValue(path, out chapterIndex))
                chapterIndex = -1;
        }

        if (chapterIndex < 0 && children.Count > 0)
            chapterIndex = children[0].ChapterIndex;

        if (chapterIndex < 0)
            return null;

        var title = string.IsNullOrWhiteSpace(item.Title) ? $"Chapter {chapterIndex + 1}" : item.Title.Trim();
        var anchor = string.IsNullOrWhiteSpace(item.Link?.Anchor) ? null : item.Link.Anchor.Trim();

        return new EpubTocItem(title, chapterIndex, anchor, children);
    }

    public void Dispose()
    {
        _chapterCache.Clear();
        _book.Dispose();
        _gate.Dispose();
    }
}
