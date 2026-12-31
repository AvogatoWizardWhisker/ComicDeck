using ComicDeck.Core.Models;
using VersOne.Epub;

namespace ComicDeck.Core.Archives;

/// <summary>
/// Reads image-based comic and manga EPUB files via VersOne.Epub, exposing spine-ordered
/// raster image pages (with the OPF cover prepended when not already in the spine).
/// </summary>
public sealed class EpubComicArchive : IComicArchive, IArchiveMetadataProvider
{
    private readonly EpubBookRef _book;
    private readonly List<EpubLocalByteContentFileRef> _pageRefs;
    private readonly Dictionary<string, EpubLocalContentFileRef> _filesByPath;
    private readonly ComicMetadata _embeddedMetadata;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string FilePath { get; }
    public IReadOnlyList<ComicPage> Pages { get; }

    private EpubComicArchive(
        string filePath,
        EpubBookRef book,
        List<EpubLocalByteContentFileRef> pageRefs,
        Dictionary<string, EpubLocalContentFileRef> filesByPath,
        ComicMetadata embeddedMetadata)
    {
        FilePath = filePath;
        _book = book;
        _pageRefs = pageRefs;
        _filesByPath = filesByPath;
        _embeddedMetadata = embeddedMetadata;

        Pages = pageRefs
            .Select((r, i) => new ComicPage(i, EpubPageExtractor.NormalizePath(r.FilePath), r.ContentFileEntry?.Length ?? 0))
            .ToList();
    }

    public static EpubComicArchive Open(string filePath)
    {
        EpubBookRef? book = null;
        try
        {
            book = EpubSupport.OpenBookRef(filePath);
            return Open(filePath, book);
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

    internal static EpubComicArchive Open(string filePath, EpubBookRef book)
    {
        var imagesByPath = EpubSupport.BuildImagesByPath(book);
        var filesByPath = EpubSupport.BuildFilesByPath(book);

        var pageRefs = new List<EpubLocalByteContentFileRef>();
        var spinePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var doc in book.GetReadingOrder())
        {
            string xhtml;
            try
            {
                xhtml = doc.ReadContent();
            }
            catch (EpubContentException)
            {
                continue;
            }

            var imagePaths = EpubPageExtractor.ExtractImagePaths(xhtml, doc.FilePath);
            foreach (var imagePath in imagePaths)
            {
                if (!imagesByPath.TryGetValue(imagePath, out var imageRef)) continue;
                pageRefs.Add(imageRef);
                spinePaths.Add(imagePath);
            }
        }

        if (pageRefs.Count == 0)
            throw new ArchiveException(
                ArchiveErrorKind.Unsupported,
                "This EPUB contains no image pages. ComicDeck supports image-based comic and manga EPUBs.");

        // Include the OPF cover first when it isn't already referenced by the spine.
        if (book.Content.Cover is { } cover && EpubSupport.IsSupportedRasterImage(cover))
        {
            var coverPath = EpubPageExtractor.NormalizePath(cover.FilePath);
            if (coverPath.Length > 0 && !spinePaths.Contains(coverPath))
                pageRefs.Insert(0, cover);
        }

        var metadata = EpubSupport.ExtractMetadata(book);
        return new EpubComicArchive(filePath, book, pageRefs, filesByPath, metadata);
    }

    public ComicMetadata? ReadEmbeddedMetadata() => _embeddedMetadata;

    public async Task<Stream> OpenPageAsync(int index, CancellationToken cancellationToken = default)
    {
        if ((uint)index >= (uint)_pageRefs.Count)
            throw new ArgumentOutOfRangeException(nameof(index), $"Index must be between 0 and {_pageRefs.Count - 1}.");

        await _gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = await _pageRefs[index].ReadContentAsBytesAsync();
            cancellationToken.ThrowIfCancellationRequested();
            return new MemoryStream(bytes, writable: false);
        }
        catch (Exception ex) when (ex is EpubReaderException or InvalidDataException or EndOfStreamException)
        {
            throw new ArchiveException(
                ArchiveErrorKind.Corrupt,
                $"Invalid or corrupt page entry: {_pageRefs[index].FilePath}",
                ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Stream?> OpenEntryAsync(string entryName, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await EpubSupport.OpenEntryCoreAsync(_book, _filesByPath, entryName, cancellationToken);
        }
        catch (Exception ex) when (ex is EpubReaderException or InvalidDataException or EndOfStreamException)
        {
            throw new ArchiveException(ArchiveErrorKind.Corrupt, $"Invalid or corrupt entry: {entryName}", ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _book.Dispose();
        _gate.Dispose();
    }
}
