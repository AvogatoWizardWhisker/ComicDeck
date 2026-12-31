using ComicDeck.Core.Models;
using VersOne.Epub;

namespace ComicDeck.Core.Archives;

/// <summary>
/// Lightweight <see cref="IComicArchive"/> adapter for reflowable text-based EPUBs so
/// LibraryScanner, MetadataService, and CoverThumbnailService work with zero schema changes.
/// Each <see cref="ComicPage"/> represents a spine chapter.
/// </summary>
public sealed class EpubTextArchive : IComicArchive, IArchiveMetadataProvider, ICoverImageProvider
{
    private readonly EpubBookRef _book;
    private readonly List<EpubLocalTextContentFileRef> _chapters;
    private readonly Dictionary<string, EpubLocalContentFileRef> _filesByPath;
    private readonly ComicMetadata _embeddedMetadata;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string FilePath { get; }
    public IReadOnlyList<ComicPage> Pages { get; }

    private EpubTextArchive(
        string filePath,
        EpubBookRef book,
        List<EpubLocalTextContentFileRef> chapters,
        Dictionary<string, EpubLocalContentFileRef> filesByPath,
        ComicMetadata embeddedMetadata)
    {
        FilePath = filePath;
        _book = book;
        _chapters = chapters;
        _filesByPath = filesByPath;
        _embeddedMetadata = embeddedMetadata;

        Pages = chapters
            .Select((c, i) => new ComicPage(i, EpubPageExtractor.NormalizePath(c.FilePath), c.ContentFileEntry?.Length ?? 0))
            .ToList();
    }

    public static EpubTextArchive Open(string filePath)
    {
        var book = EpubSupport.OpenBookRef(filePath);
        try
        {
            return Open(filePath, book);
        }
        catch
        {
            book.Dispose();
            throw;
        }
    }

    internal static EpubTextArchive Open(string filePath, EpubBookRef book)
    {
        try
        {
            var chapters = book.GetReadingOrder();
            if (chapters.Count == 0)
                throw new ArchiveException(ArchiveErrorKind.Empty, "This EPUB contains no readable chapters.");

            var filesByPath = EpubSupport.BuildFilesByPath(book);
            var metadata = EpubSupport.ExtractMetadata(book);
            return new EpubTextArchive(filePath, book, chapters, filesByPath, metadata);
        }
        catch (ArchiveException)
        {
            throw;
        }
        catch (Exception ex) when (ex is EpubReaderException or InvalidDataException or EndOfStreamException or FormatException)
        {
            throw new ArchiveException(ArchiveErrorKind.Corrupt, $"Invalid or corrupt EPUB archive: {filePath}", ex);
        }
    }

    public ComicMetadata? ReadEmbeddedMetadata() => _embeddedMetadata;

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

    public async Task<Stream> OpenPageAsync(int index, CancellationToken cancellationToken = default)
    {
        if ((uint)index >= (uint)_chapters.Count)
            throw new ArgumentOutOfRangeException(nameof(index), $"Index must be between 0 and {_chapters.Count - 1}.");

        await _gate.WaitAsync(cancellationToken);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = await _chapters[index].ReadContentAsBytesAsync();
            cancellationToken.ThrowIfCancellationRequested();
            return new MemoryStream(bytes, writable: false);
        }
        catch (Exception ex) when (ex is EpubReaderException or InvalidDataException or EndOfStreamException)
        {
            throw new ArchiveException(
                ArchiveErrorKind.Corrupt,
                $"Invalid or corrupt chapter entry: {_chapters[index].FilePath}",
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
