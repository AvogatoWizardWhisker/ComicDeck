using System;
using System.Collections.Generic;
using System.Text;
using ComicDeck.Core.Library;
using ComicDeck.Core.Models;
using SQLite;

namespace ComicDeck.Core.Data
{
    public sealed class SqliteRecentFileRepository : IRecentFileRepository
    {
        private const int MaxRows = 50;

        private readonly SQLiteAsyncConnection _db;

        public SqliteRecentFileRepository(ComicDatabase database) => _db = database.Connection;

        public async Task<RecentFile?> GetByPathAsync(string filePath, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rows = await _db.QueryAsync<RecentFile>(
                "SELECT * FROM RecentFile WHERE FilePath = ? COLLATE NOCASE LIMIT 1", filePath);
            return rows.FirstOrDefault();
        }

        public async Task SaveAsync(RecentFile file, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (file.Id == 0) await _db.InsertAsync(file);
            else await _db.UpdateAsync(file);

            await _db.ExecuteAsync(
                $"DELETE FROM RecentFile WHERE Id NOT IN (SELECT Id FROM RecentFile ORDER BY LastReadUtc DESC LIMIT {MaxRows})");
        }

        public async Task<IReadOnlyList<RecentFile>> GetRecentAsync(int limit, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Status 1 = ReadStatus.InProgress
            return await _db.QueryAsync<RecentFile>(
                """
                SELECT r.* FROM RecentFile r
                WHERE r.Status = 1
                AND NOT EXISTS (SELECT 1 FROM Comic c WHERE c.FilePath = r.FilePath COLLATE NOCASE)
                ORDER BY r.LastReadUtc DESC
                LIMIT ?
                """, limit);
        }

        public async Task<IReadOnlyList<RecentFile>> GetAllAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await _db.QueryAsync<RecentFile>("SELECT * FROM RecentFile");
        }

        public async Task ClearAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await _db.ExecuteAsync("DELETE FROM RecentFile");
        }
    }
}
