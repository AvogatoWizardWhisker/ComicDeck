using System;
using System.Collections.Generic;
using System.Text;
using ComicDeck.Core.Models;

namespace ComicDeck.Core.Library
{
    public interface IBookmarkRepository
    {
        /// <summary>Library comic: it's id and empty path. Outside file: 0 and the path. Orderd by page. </summary>
        Task<IReadOnlyList<Bookmark>> GetAsync(int comicId, string filePath, CancellationToken cancellationToken = default);

        /// <summary> Inserts when Id is 0 (writing the new Id back), otherwise updates. </summary>
        Task SaveAsync(Bookmark bookmark, CancellationToken cancellationToken = default);

        Task DeleteAsync(int id, CancellationToken cancellationToken = default);

        /// <summary> Deletes the bookmarks of every file outside the library. </summary>
        Task ClearForFilesAsync(CancellationToken cancellationToken = default);
    }
}
