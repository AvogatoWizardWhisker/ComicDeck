using System;
using System.Collections.Generic;
using System.Text;
using System.IO.Compression;
using ComicDeck.Core.Archives;
using ComicDeck.Core.Data;
using ComicDeck.Core.Library;
using ComicDeck.Core.Metadata;
using ComicDeck.Core.Models;

namespace ComicDeck.Core.Tests;

public sealed class SqliteRepositoryTests : IAsyncLifetime
{
    private readonly string _dir = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "ComicDeckTests", Guid.NewGuid().ToString("N"))).FullName;

    private ComicDatabase _db = null!;
    private SqliteComicRepository _repo = null!;
    private SqliteLibraryFolderRepository _folders = null!;
    private SqliteRecentFileRepository _recents = null!;
    private SqliteReaderPrefsRepository _prefsRepo = null!;
    private SqliteBookmarkRepository _bookmarks = null!;
    public async ValueTask InitializeAsync()
    {
        _db = await ComicDatabase.OpenAsync(Path.Combine(_dir, "test.db"));
        _bookmarks = new SqliteBookmarkRepository(_db);
        _prefsRepo = new SqliteReaderPrefsRepository(_db);
        _repo = new SqliteComicRepository(_db);
        _folders = new SqliteLibraryFolderRepository(_db);
        _recents = new SqliteRecentFileRepository(_db);
    }

    public async ValueTask DisposeAsync()
    {
        await _db.DisposeAsync();
        Directory.Delete(_dir, recursive: true);
    }

    private static Comic NewComic(string path) => new()
    {
        FilePath = path,
        FileSize = 1234,
        FileModifiedUtc = new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc),
        Format = ArchiveFormat.Zip,
        PageCount = 20,
        AddedUtc = new DateTime(2026, 11, 6, 8, 0, 0, DateTimeKind.Utc)
    };

    [Fact]
    public async Task Saved_comic_gets_an_id_and_round_trips()
    {
        var comic = NewComic(@"D:\Comics\Batman 001.cbz");
        comic.Title = "Court of Owls";
        comic.Year = 2016;
        comic.ReadingDirection = ReadingDirection.RightToLeft;
        comic.IsFavorite = true;

        await _repo.SaveComicAsync(comic, TestContext.Current.CancellationToken);
        Assert.NotEqual(0, comic.Id);

        var loaded = Assert.Single(await _repo.GetComicsInFolderAsync(@"D:\Comics", TestContext.Current.CancellationToken));
        Assert.Equal(comic.Id, loaded.Id);
        Assert.Equal("Court of Owls", loaded.Title);
        Assert.Equal(2016, loaded.Year);
        Assert.Equal(ReadingDirection.RightToLeft, loaded.ReadingDirection);
        Assert.True(loaded.IsFavorite);
        Assert.Equal(ArchiveFormat.Zip, loaded.Format);
        Assert.Equal(comic.FileModifiedUtc, loaded.FileModifiedUtc);   // ticks keep full precision
        Assert.Null(loaded.Number);
        Assert.Null(loaded.SeriesId);
    }

    [Fact]
    public async Task Saving_an_existing_comic_updates_instead_of_inserting()
    {
        var comic = NewComic(@"D:\Comics\a.cbz");
        await _repo.SaveComicAsync(comic, TestContext.Current.CancellationToken);

        comic.PageCount = 99;
        await _repo.SaveComicAsync(comic, TestContext.Current.CancellationToken);

        var loaded = Assert.Single(await _repo.GetComicsInFolderAsync(@"D:\Comics", TestContext.Current.CancellationToken));
        Assert.Equal(99, loaded.PageCount);
    }

    [Fact]
    public async Task Folder_query_respects_directory_boundary_and_ignores_case()
    {
        await _repo.SaveComicAsync(NewComic(@"D:\Comics\a.cbz"), TestContext.Current.CancellationToken);
        await _repo.SaveComicAsync(NewComic(@"D:\Comics\Sub\b.cbz"), TestContext.Current.CancellationToken);
        await _repo.SaveComicAsync(NewComic(@"D:\Comics2\c.cbz"), TestContext.Current.CancellationToken);

        var result = await _repo.GetComicsInFolderAsync(@"d:\comics", TestContext.Current.CancellationToken);

        Assert.Equal(2, result.Count);
        Assert.DoesNotContain(result, c => c.FilePath.Contains("Comics2"));
    }

    [Fact]
    public async Task Folder_query_handles_like_wildcards_in_paths()
    {
        await _repo.SaveComicAsync(NewComic(@"D:\100%_Comics\a.cbz"), TestContext.Current.CancellationToken);
        await _repo.SaveComicAsync(NewComic(@"D:\100x\b.cbz"), TestContext.Current.CancellationToken);

        var result = await _repo.GetComicsInFolderAsync(@"D:\100%_Comics", TestContext.Current.CancellationToken);

        Assert.Single(result);
    }

    [Fact]
    public async Task Series_is_created_once_regardless_of_case()
    {
        var first = await _repo.GetOrCreateSeriesAsync("Batman", "DC", 2016, TestContext.Current.CancellationToken);
        var second = await _repo.GetOrCreateSeriesAsync("BATMAN", null, null, TestContext.Current.CancellationToken);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal("Batman", second.Name);
    }

    [Fact]
    public async Task Removing_comics_also_removes_their_progress()
    {
        var keep = NewComic(@"D:\Comics\keep.cbz");
        var drop = NewComic(@"D:\Comics\drop.cbz");
        await _repo.SaveComicAsync(keep, TestContext.Current.CancellationToken);
        await _repo.SaveComicAsync(drop, TestContext.Current.CancellationToken);
        await _repo.SaveProgressAsync(new ReadingProgress { ComicId = keep.Id, CurrentPage = 3 }, TestContext.Current.CancellationToken);
        await _repo.SaveProgressAsync(new ReadingProgress { ComicId = drop.Id, CurrentPage = 5 }, TestContext.Current.CancellationToken);

        await _repo.RemoveComicsAsync(new[] { drop.Id }, TestContext.Current.CancellationToken);

        Assert.Single(await _repo.GetComicsInFolderAsync(@"D:\Comics", TestContext.Current.CancellationToken));
        Assert.NotNull(await _repo.GetProgressAsync(keep.Id, TestContext.Current.CancellationToken));
        Assert.Null(await _repo.GetProgressAsync(drop.Id, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Removing_more_ids_than_one_chunk_works()
    {
        var ids = new List<int>();
        for (var i = 0; i < 1200; i++)
        {
            var c = NewComic($@"D:\Comics\{i}.cbz");
            await _repo.SaveComicAsync(c, TestContext.Current.CancellationToken);
            ids.Add(c.Id);
        }

        await _repo.RemoveComicsAsync(ids, TestContext.Current.CancellationToken);

        Assert.Empty(await _repo.GetComicsInFolderAsync(@"D:\Comics", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Progress_is_inserted_then_updated()
    {
        var comic = NewComic(@"D:\Comics\a.cbz");
        await _repo.SaveComicAsync(comic, TestContext.Current.CancellationToken);

        var progress = new ReadingProgress { ComicId = comic.Id };
        progress.UpdatePage(5, 20, DateTime.UtcNow);
        await _repo.SaveProgressAsync(progress, TestContext.Current.CancellationToken);
        Assert.NotEqual(0, progress.Id);

        progress.UpdatePage(19, 20, DateTime.UtcNow);
        await _repo.SaveProgressAsync(progress, TestContext.Current.CancellationToken);

        var loaded = await _repo.GetProgressAsync(comic.Id, TestContext.Current.CancellationToken);
        Assert.Equal(19, loaded!.CurrentPage);
        Assert.Equal(ReadStatus.Completed, loaded.Status);
    }

    [Fact]
    public async Task Adding_the_same_folder_twice_returns_the_same_entry()
    {
        var first = await _folders.AddFolderAsync(@"D:\Comics", TestContext.Current.CancellationToken);
        var second = await _folders.AddFolderAsync(@"d:\comics\", TestContext.Current.CancellationToken);

        Assert.Equal(first.Id, second.Id);
        Assert.Single(await _folders.GetFoldersAsync(TestContext.Current.CancellationToken));

        await _folders.RemoveFolderAsync(first.Id, TestContext.Current.CancellationToken);
        Assert.Empty(await _folders.GetFoldersAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Scanner_works_against_the_real_database()
    {
        var root = Path.Combine(_dir, "library");
        Directory.CreateDirectory(root);
        foreach (var name in new[] { "Batman 001.cbz", "Batman 002.cbz" })
        {
            using var zip = ZipFile.Open(Path.Combine(root, name), ZipArchiveMode.Create);
            using var writer = new StreamWriter(zip.CreateEntry("p1.jpg").Open());
            writer.Write("x");
        }

        var scanner = new LibraryScanner(_repo, new ComicArchiveFactory(), new MetadataService());

        var first = await scanner.ScanAsync(root, cancellationToken: TestContext.Current.CancellationToken);
        var second = await scanner.ScanAsync(root, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(2, first.Added);
        Assert.Equal(2, second.Unchanged);   // proves timestamps survive the database round trip
        Assert.Equal(0, second.Updated);
    }

    [Fact]
    public async Task Library_items_joins_series_and_progress()
    {
        var series = await _repo.GetOrCreateSeriesAsync("Batman", "DC", 2016, TestContext.Current.CancellationToken);
        var withSeries = NewComic(@"D:\Comics\Batman 001.cbz");
        withSeries.SeriesId = series.Id;
        withSeries.Number = "1";
        var standalone = NewComic(@"D:\Comics\Standalone.cbz");
        standalone.Title = "Watchmen";
        await _repo.SaveComicAsync(withSeries, TestContext.Current.CancellationToken);
        await _repo.SaveComicAsync(standalone, TestContext.Current.CancellationToken);

        var progress = new ReadingProgress { ComicId = withSeries.Id };
        progress.UpdatePage(5, 20, DateTime.UtcNow);
        await _repo.SaveProgressAsync(progress, TestContext.Current.CancellationToken);

        var items = await _repo.GetLibraryItemsAsync(TestContext.Current.CancellationToken);

        var a = items.Single(i => i.Id == withSeries.Id);
        Assert.Equal("Batman", a.SeriesName);
        Assert.Equal("1", a.Number);
        Assert.Equal(5, a.CurrentPage);
        Assert.Equal(ReadStatus.InProgress, a.Status);
        Assert.Equal("Batman 001", a.DisplayTitle);

        var b = items.Single(i => i.Id == standalone.Id);
        Assert.Null(b.SeriesName);
        Assert.Equal(ReadStatus.Unread, b.Status);
        Assert.Equal(0, b.CurrentPage);
        Assert.Equal("Watchmen", b.DisplayTitle);
    }

    [Fact]
    public async Task Continue_reading_lists_in_progress_comics_most_recent_first()
    {
        var older = NewComic(@"D:\Comics\older.cbz");
        var newer = NewComic(@"D:\Comics\newer.cbz");
        var finished = NewComic(@"D:\Comics\finished.cbz");
        var untouched = NewComic(@"D:\Comics\untouched.cbz");
        foreach (var c in new[] { older, newer, finished, untouched }) 
            await _repo.SaveComicAsync(c, TestContext.Current.CancellationToken);

        var t = new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc);

        async Task ReadAsync(Comic comic, int page, DateTime at)
        {
            var p = new ReadingProgress { ComicId = comic.Id };
            p.UpdatePage(page, 20, at);
            await _repo.SaveProgressAsync(p);
        }

        await ReadAsync(older, 5, t);
        await ReadAsync(newer, 5, t.AddHours(1));
        await ReadAsync(finished, 19, t.AddHours(2)); // last page = completed, so excluded

        var result = await _repo.GetContinueReadingAsync(10, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { newer.Id, older.Id }, result.Select(r => r.Id));
        Assert.Single(await _repo.GetContinueReadingAsync(1, TestContext.Current.CancellationToken));

    }

    [Fact]
    public async Task Favorite_flag_round_trips_without_touching_other_fields()
    {
        var comic = NewComic(@"D:\Comics\a.cbz");
        comic.Title = "Keep me";
        await _repo.SaveComicAsync(comic, TestContext.Current.CancellationToken);

        await _repo.SetFavoriteAsync(comic.Id, true, TestContext.Current.CancellationToken);
        var item = (await _repo.GetLibraryItemsAsync(TestContext.Current.CancellationToken)).Single();
        Assert.True(item.IsFavorite);
        Assert.Equal("Keep me", item.Title);

        await _repo.SetFavoriteAsync(comic.Id, false, TestContext.Current.CancellationToken);
        Assert.False((await _repo.GetLibraryItemsAsync(TestContext.Current.CancellationToken)).Single().IsFavorite);
    }

    [Fact]
    public async Task Finds_a_comic_id_by_path_ignoring_case()
    {
        var comic = NewComic(@"D:\Comics\a.cbz");
        await _repo.SaveComicAsync(comic, TestContext.Current.CancellationToken);

        Assert.Equal(comic.Id, await _repo.FindComicIdAsync(@"d:\comics\A.CBZ", TestContext.Current.CancellationToken));
        Assert.Equal(0, await _repo.FindComicIdAsync(@"D:\Comics\missing.cbz", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Recent_file_round_trips_and_updates_in_place()
    {
        var file = new RecentFile
        {
            FilePath = @"E:\Downloads\one.cbz",
            PageCount = 20,
            CurrentPage = 5,
            Status = ReadStatus.InProgress,
            LastReadUtc = DateTime.UtcNow
        };
        await _recents.SaveAsync(file, TestContext.Current.CancellationToken);
        Assert.NotEqual(0, file.Id);

        file.CurrentPage = 9;
        await _recents.SaveAsync(file, TestContext.Current.CancellationToken);

        var loaded = await _recents.GetByPathAsync(@"e:\downloads\ONE.cbz", TestContext.Current.CancellationToken);
        Assert.Equal(9, loaded!.CurrentPage);
        Assert.Single(await _recents.GetAllAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Recent_list_skips_library_files_and_unfinished_status_only()
    {
        await _repo.SaveComicAsync(NewComic(@"D:\Comics\inlib.cbz"), TestContext.Current.CancellationToken);
        var t = DateTime.UtcNow;

        await _recents.SaveAsync(new RecentFile { FilePath = @"D:\Comics\inlib.cbz", Status = ReadStatus.InProgress, LastReadUtc = t }, TestContext.Current.CancellationToken);
        await _recents.SaveAsync(new RecentFile { FilePath = @"E:\a.cbz", Status = ReadStatus.InProgress, LastReadUtc = t.AddMinutes(1) }, TestContext.Current.CancellationToken);
        await _recents.SaveAsync(new RecentFile { FilePath = @"E:\b.cbz", Status = ReadStatus.Completed, LastReadUtc = t.AddMinutes(2) }, TestContext.Current.CancellationToken);
        await _recents.SaveAsync(new RecentFile { FilePath = @"E:\c.cbz", Status = ReadStatus.InProgress, LastReadUtc = t.AddMinutes(3) }, TestContext.Current.CancellationToken);

        var recent = await _recents.GetRecentAsync(10, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { @"E:\c.cbz", @"E:\a.cbz" }, recent.Select(r => r.FilePath));
    }

    [Fact]
    public async Task Recent_table_keeps_only_the_newest_50()
    {
        var t = DateTime.UtcNow;
        for (var i = 0; i < 60; i++)
            await _recents.SaveAsync(new RecentFile
            {
                FilePath = $@"E:\{i}.cbz",
                Status = ReadStatus.InProgress,
                LastReadUtc = t.AddSeconds(i)
            }, TestContext.Current.CancellationToken);

        var all = await _recents.GetAllAsync(TestContext.Current.CancellationToken);

        Assert.Equal(50, all.Count);
        Assert.DoesNotContain(all, f => f.FilePath == @"E:\0.cbz");
    }

    [Fact]
    public async Task Clear_removes_everything()
    {
        await _recents.SaveAsync(new RecentFile { FilePath = @"E:\a.cbz", LastReadUtc = DateTime.UtcNow }, TestContext.Current.CancellationToken);
        await _recents.ClearAsync(TestContext.Current.CancellationToken);
        Assert.Empty(await _recents.GetAllAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Prefs_round_trip_with_nulls_and_seperate_keys()
    {
        var library = new ReaderPrefs { ComicId = 7, FitMode = FitMode.FitWidth, RightToLeft = true };
        var outside = new ReaderPrefs { FilePath = @"E:\a.cbz", DoublePage = true };
        await _prefsRepo.SaveAsync(library, TestContext.Current.CancellationToken);
        await _prefsRepo.SaveAsync(outside, TestContext.Current.CancellationToken);

        var a = await _prefsRepo.GetAsync(7, "", TestContext.Current.CancellationToken);
        Assert.Equal(FitMode.FitWidth, a!.FitMode);
        Assert.True(a.RightToLeft);
        Assert.Null(a.DoublePage);

        var b = await _prefsRepo.GetAsync(0, @"e:\A.CBZ", TestContext.Current.CancellationToken);
        Assert.True(b!.DoublePage);
        Assert.Null(b.FitMode);
    }

    [Fact]
    public async Task Removing_a_comic_removes_its_portal()
    {
        var comic = NewComic(@"D:\Comics\a.cbz");
        await _repo.SaveComicAsync(comic, TestContext.Current.CancellationToken);
        await _prefsRepo.SaveAsync(new ReaderPrefs { ComicId = comic.Id, DoublePage = true }, TestContext.Current.CancellationToken);

        await _repo.RemoveComicsAsync(new[] { comic.Id }, TestContext.Current.CancellationToken);

        Assert.Null(await _prefsRepo.GetAsync(comic.Id, "", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Clearing_file_prefs_keeps_library_prefs()
    {
        await _prefsRepo.SaveAsync(new ReaderPrefs { ComicId = 3, DoublePage =  true }, TestContext.Current.CancellationToken);
        await _prefsRepo.SaveAsync(new ReaderPrefs { FilePath = @"E:\x.cbz", DoublePage = true }, TestContext.Current.CancellationToken);

        await _prefsRepo.ClearForFilesAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(await _prefsRepo.GetAsync(3, "", TestContext.Current.CancellationToken));
        Assert.Null(await _prefsRepo.GetAsync(0, @"E:\x.cbz", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Bookmarks_round_trips_in_page_order_with_notes()
    {
        await _bookmarks.SaveAsync(new Bookmark { ComicId = 5, PageIndex = 9, Note = "twist", CreatedUtc = DateTime.UtcNow }, TestContext.Current.CancellationToken);
        await _bookmarks.SaveAsync(new Bookmark { ComicId = 5, PageIndex = 2, CreatedUtc = DateTime.UtcNow }, TestContext.Current.CancellationToken);
        await _bookmarks.SaveAsync(new Bookmark { FilePath = @"E:\a.cbz", PageIndex = 1, CreatedUtc = DateTime.UtcNow }, TestContext.Current.CancellationToken);

        var library = await _bookmarks.GetAsync(5, "", TestContext.Current.CancellationToken);
        Assert.Equal(new[] { 2, 9 }, library.Select(b => b.PageIndex));
        Assert.Equal("twist", library[1].Note);
        Assert.Null(library[0].Note);

        Assert.Single(await _bookmarks.GetAsync(0, @"e:\A.CBZ", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Updating_a_bookmark_keeps_one_row_per_page()
    {
        var b = new Bookmark { ComicId = 5, PageIndex = 3, CreatedUtc = DateTime.UtcNow };
        await _bookmarks.SaveAsync(b, TestContext.Current.CancellationToken);
        b.Note = "edited";
        await _bookmarks.SaveAsync(b, TestContext.Current.CancellationToken);

        var all = await _bookmarks.GetAsync(5, "", TestContext.Current.CancellationToken);
        Assert.Equal("edited", Assert.Single(all).Note);
    }

    [Fact]
    public async Task Removing_a_comic_removes_its_bookmarks_and_clear_keeps_library_ones()
    {
        var comic = NewComic(@"D:\Comics\a.cbz");
        await _repo.SaveComicAsync(comic, TestContext.Current.CancellationToken);
        await _bookmarks.SaveAsync(new Bookmark { ComicId = comic.Id, PageIndex = 1, CreatedUtc= DateTime.UtcNow }, TestContext.Current.CancellationToken);
        await _bookmarks.SaveAsync(new Bookmark { ComicId = 99, PageIndex = 1, CreatedUtc = DateTime.UtcNow }, TestContext.Current.CancellationToken);
        await _bookmarks.SaveAsync(new Bookmark { FilePath = @"E:\x.cbz", PageIndex = 1, CreatedUtc = DateTime.UtcNow }, TestContext.Current.CancellationToken);

        await _repo.RemoveComicsAsync([comic.Id], TestContext.Current.CancellationToken);
        await _bookmarks.ClearForFilesAsync(TestContext.Current.CancellationToken);

        Assert.Empty(await _bookmarks.GetAsync(comic.Id, "", TestContext.Current.CancellationToken));
        Assert.Empty(await _bookmarks.GetAsync(0, @"E:\x.cbz", TestContext.Current.CancellationToken));
        Assert.Single(await _bookmarks.GetAsync(99, "", TestContext.Current.CancellationToken));
    }
}

