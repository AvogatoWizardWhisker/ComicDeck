using System;
using System.Collections.Generic;
using System.Text;
using ComicDeck.Core.Models;

namespace ComicDeck.Core.Library
{
    public interface IReaderPrefsRepository
    {
        ///<summary> Library comic: pass its id and an empty path. Outside file: pass 0 and the path. </summary>
        Task<ReaderPrefs?> GetAsync(int comicId, string filePath, CancellationToken cancellationToken = default);

        /// <summary> Insderts when Id is 0 (writing the new Id back), otherwise updates.</summary>
        Task SaveAsync(ReaderPrefs prefs, CancellationToken cancellationToken = default);

        Task DeleteAsync(int id, CancellationToken cancellationToken = default);

        /// <summary> Deletes the prefs of every file outside the library.</summary>
        Task ClearForFilesAsync(CancellationToken cancellationToken = default);
    }
}
