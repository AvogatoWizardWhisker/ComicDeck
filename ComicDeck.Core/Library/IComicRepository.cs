using System;
using System.Collections.Generic;
using System.Text;
using ComicDeck.Core.Models;

namespace ComicDeck.Core.Library
{
    public interface IComicRepository
    {
        /// <summary>
        /// All comics whose path lies under <paramref name="folderPath"/>. Implementation must match on a directory
        /// boundary (so "D:\Comics" does not match "D:\Comics2\x.cbz") and ignore case.
        /// </summary>
        Task<IReadOnlyList<Comic>> GetComicsInFolderAsync(string folderPath, CancellationToken cancellationToken = default);

        /// <summary>Inserts the comic <c>Id == 0</c> and assigns the new Id, otherwise updates it.</summary>
        Task SaveComicAsync(Comic comic, CancellationToken cancellationToken = default);

        /// <summary>Removes the comics and their reading progress</summary>
        Task RemoveComicsAsync(IReadOnlyCollection<int> comicIds, CancellationToken cancellationToken = default);

        /// <summary>Finds a series by names (while ignoring cases) or creates it</summary>
        Task<Series> GetOrCreateSeriesAsync(string name, string? publisher, int? year, CancellationToken cancellationToken = default);

        Task<ReadingProgress?> GetProgressAsync(int comicId, CancellationToken cancellationToken = default);

        /// <summary>Inserts the progress when <c>Id == 0</c>, otherwise updates it.</summary>
        Task SaveProgressAsync(ReadingProgress progress, CancellationToken cancellationToken = default);

        ///<summary>Every comic with its series name and reading state, for the library grid.</summary>
        Task<IReadOnlyList<ComicListItem>> GetLibraryItemsAsync(CancellationToken cancellationToken = default);

        /// <summary> In-progress comics, most recently read first. </summary>
        Task<IReadOnlyList<ComicListItem>> GetContinueReadingAsync(int limit, CancellationToken cancellationToken = default);

        Task SetFavoriteAsync(int comicId, bool isFavorite, CancellationToken cancellationToken = default);

        ///<summary> The library id for this file path (ignoring case), or 0 if it isn't in the library.</summary>
        Task<int> FindComicIdAsync(string filePath, CancellationToken cancellationToken = default);

        ///<summary> The summary text for each comic id that has one</summary>
        Task<IReadOnlyDictionary<int, string>> GetSummariesAsync(IReadOnlyCollection<int> comicIds, CancellationToken cancellationToken = default);

        ///<summary>An exact path is fragile. Fall back to matching on file name and size, which almost never collides.</summary>
        Task<int> FindComicIdByFileAsync(string fileName, long fileSize, CancellationToken cancellationToken = default);
    }
}
