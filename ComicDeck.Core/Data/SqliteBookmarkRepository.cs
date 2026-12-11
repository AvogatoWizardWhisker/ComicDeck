using System;
using System.Collections.Generic;
using System.Text;
using ComicDeck.Core.Library;
using ComicDeck.Core.Models;
using SQLite;

namespace ComicDeck.Core.Data
{
    public sealed class SqliteBookmarkRepository : IBookmarkRepository
    {
        private readonly SQLiteAsyncConnection _db;

        public SqliteBookmarkRepository(ComicDatabase database) => _db = database.Connection;

        public async Task<IReadOnlyList<Bookmark>> GetAsync(int comicId, string filePath, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await _db.QueryAsync<Bookmark>(
                "SELECT * FROM Bookmark WHERE ComicId = ? AND FilePath = ? COLLATE NOCASE ORDER BY PageIndex",
                comicId, filePath);
        }

        public async Task SaveAsync(Bookmark bookmark, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (bookmark.Id == 0) await _db.InsertAsync(bookmark);
            else await _db.UpdateAsync(bookmark);
        }

        public async Task DeleteAsync(int id, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _db.DeleteAsync<Bookmark>(id);
        }

        public async Task ClearForFilesAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _db.ExecuteAsync("DELETE FROM Bookmark WHERE ComicId = 0");
        }
    }
}
