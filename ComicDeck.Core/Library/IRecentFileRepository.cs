using System;
using System.Collections.Generic;
using System.Text;
using ComicDeck.Core.Models;

namespace ComicDeck.Core.Library
{
    public interface IRecentFileRepository
    {
        Task<RecentFile?> GetByPathAsync(string filePath, CancellationToken cancellationToken = default);

        /// <summary>Inserts when Id is 0 (writing the new Id back), otherwise updates. Keeps only the 50 newest rows.</summary>
        Task SaveAsync(RecentFile file, CancellationToken cancellationToken = default);

        /// <summary>In-progress files that are not in the library, most recent first.</summary>
        Task<IReadOnlyList<RecentFile>> GetRecentAsync(int limit, CancellationToken cancellationToken = default);

        Task<IReadOnlyList<RecentFile>> GetAllAsync(CancellationToken cancellationToken = default);

        Task ClearAsync(CancellationToken cancellationToken = default);
    }
}
