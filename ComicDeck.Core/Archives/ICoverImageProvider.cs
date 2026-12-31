namespace ComicDeck.Core.Archives;

/// <summary>
/// Optional interface for archive formats (such as reflowable text EPUBs) whose cover image
/// is separate from <see cref="IComicArchive.OpenPageAsync"/>.
/// </summary>
public interface ICoverImageProvider
{
    Task<Stream?> OpenCoverAsync(CancellationToken cancellationToken = default);
}
