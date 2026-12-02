using System;
using System.Collections.Generic;
using System.Text;
using ComicDeck.Core.Library;
using ComicDeck.Core.Models;
using SQLite;

namespace ComicDeck.Core.Data
{
    public sealed class SqliteReaderPrefsRepository : IReaderPrefsRepository
    {
        private readonly SQLiteAsyncConnection _db;

        public SqliteReaderPrefsRepository(ComicDatabase database) => _db = database.Connection;

        public async Task<ReaderPrefs?> GetAsync(int comicId, string filePath, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rows = await _db.QueryAsync<ReaderPrefs>(
                "SELECT * FROM ReaderPrefs WHERE ComicId = ? AND FilePath = ? COLLATE NOCASE LIMIT 1",
                comicId, filePath);
            return rows.FirstOrDefault();
        }

        public async Task SaveAsync(ReaderPrefs prefs, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (prefs.Id == 0) await _db.InsertAsync(prefs);
            else await _db.UpdateAsync(prefs);
        }

        public async Task DeleteAsync(int id, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _db.DeleteAsync<ReaderPrefs>(id);
        }

        public async Task ClearForFilesAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _db.ExecuteAsync("DELETE FROM ReaderPrefs WHERE ComicId = 0");
        }
    }
}
