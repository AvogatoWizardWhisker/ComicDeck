using System;
using System.Collections.Generic;
using System.Text;
using System.IO.Compression;
using ComicDeck.Core.Archives;
using ComicDeck.Core.Library;
using ComicDeck.Core.Metadata;
using ComicDeck.Core.Models;

namespace ComicDeck.Core.Tests
{
    public sealed class LibraryScannerTests : IDisposable
    {
        private readonly string _root = Directory.CreateDirectory(
            Path.Combine(Path.GetTempPath(), "ComicDeckTests", Guid.NewGuid().ToString("N"))).FullName;

        private readonly FakeComicRepository _repo = new();
        private readonly LibraryScanner _scanner;

        public LibraryScannerTests()
        {
            _scanner = new LibraryScanner(_repo, new ComicArchiveFactory(), new MetadataService());
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);

        private string CreateCbz(string relativePath, int pages = 2)
        {
            var path = Path.Combine(_root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path)) File.Delete(path);

            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            for (var i = 1; i <= pages; i++)
            {
                using var writer = new StreamWriter(zip.CreateEntry($"p{i}.jpg").Open());
                writer.Write($"page {i}");
            }
            return path;
        }

        private sealed class SyncProgress<T>(Action<T> handler) : IProgress<T>
        {
            public void Report(T value) => handler(value);
        }

        [Fact]
        public async Task Adds_comics_from_subfolders_and_ignores_other_files()
        {
            CreateCbz("Batman 001.cbz");
            CreateCbz(Path.Combine("Indie", "Saga 002.cbz"));
            File.WriteAllText(Path.Combine(_root, "notes.txt"), "ignore me");

            var result = await _scanner.ScanAsync(_root, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(2, result.Added);
            Assert.Empty(result.Failures);
            Assert.Equal(2, _repo.Comics.Count);
            Assert.Equal(new[] { "Batman", "Saga" }, _repo.SeriesList.Select(s => s.Name).Order());

            var batman = _repo.Comics.Single(c => c.Number == "1");
            Assert.Equal(2, batman.PageCount);
            Assert.Equal(ArchiveFormat.Zip, batman.Format);
            Assert.NotNull(batman.SeriesId);
        }

        [Fact]
        public async Task Second_scan_skips_unchanged_files()
        {
            CreateCbz("Batman 001.cbz");
            CreateCbz("Batman 002.cbz");

            await _scanner.ScanAsync(_root, cancellationToken: TestContext.Current.CancellationToken);
            var result = await _scanner.ScanAsync(_root, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(0, result.Added);
            Assert.Equal(0, result.Updated);
            Assert.Equal(2, result.Unchanged);
        }

        [Fact]
        public async Task Changed_file_is_updated_and_keeps_user_stale()
        {
            CreateCbz("Batman 001.cbz", pages: 2);
            await _scanner.ScanAsync(_root, cancellationToken: TestContext.Current.CancellationToken);

            var comic = _repo.Comics.Single();
            var id = comic.Id;
            comic.IsFavorite = true;

            CreateCbz("Batman 001.cbz", pages: 3);
            var result = await _scanner.ScanAsync(_root, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(1, result.Updated);
            Assert.Equal(0, result.Added);
            Assert.Single(_repo.Comics);
            Assert.Equal(id, _repo.Comics[0].Id);
            Assert.Equal(3, _repo.Comics[0].PageCount);
            Assert.True(_repo.Comics[0].IsFavorite);
        }

        [Fact]
        public async Task Deleted_file_is_removed_from_the_library()
        {
            var path = CreateCbz("Batman 001.cbz");
            CreateCbz("Batman 002.cbz");
            await _scanner.ScanAsync(_root, cancellationToken: TestContext.Current.CancellationToken);

            File.Delete(path);
            var result = await _scanner.ScanAsync(_root, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(1, result.Removed);
            Assert.Single(_repo.Comics);
        }

        [Fact]
        public async Task Bad_file_is_reported_but_does_not_stop_the_scan()
        {
            File.WriteAllText(Path.Combine(_root, "bad.cbz"), "not a zip");
            CreateCbz("Good 001.cbz");

            var result = await _scanner.ScanAsync(_root, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(1, result.Added);
            var failure = Assert.Single(result.Failures);
            Assert.EndsWith("bad.cbz", failure.FilePath);
        }

        [Fact]
        public async Task Missing_folder_throws_and_removes_nothing()
        {
            CreateCbz("Batman 001.cbz");
            await _scanner.ScanAsync(_root, cancellationToken: TestContext.Current.CancellationToken);

            await Assert.ThrowsAsync<DirectoryNotFoundException>(
                () => _scanner.ScanAsync(Path.Combine(_root, "nope"), cancellationToken: TestContext.Current.CancellationToken));

            Assert.Single(_repo.Comics);
        }

        [Fact]
        public async Task Reports_progress_for_every_file()
        {
            CreateCbz("Batman 001.cbz");
            CreateCbz("Batman 002.cbz");
            var reports = new List<ScanProgress>();

            await _scanner.ScanAsync(_root, new SyncProgress<ScanProgress>(reports.Add), TestContext.Current.CancellationToken);

            Assert.Equal(2, reports.Count);
            Assert.Equal(2, reports[^1].Processed);
            Assert.Equal(2, reports[^1].Total);
        }

        [Fact]
        public async Task Cancelled_token_stops_the_scan()
        {
            CreateCbz("Batman 001.cbz");
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => _scanner.ScanAsync(_root, null, cts.Token));

        }

        [Fact]
        public async Task Scans_image_and_text_epubs_and_reports_empty_epubs_without_stopping()
        {
            new TestEpubBuilder
            {
                Title = "Manga One",
                PageProgressionDirection = "rtl",
                ExtraMetadataXml = """
                    <meta id="c1" property="belongs-to-collection">Manga Series</meta>
                    <meta refines="#c1" property="group-position">2</meta>
                    """
            }
            .AddImage("img-cover", "images/cover.png", isCover: true)
            .AddImage("img-1", "images/p1.png")
            .AddSpinePage("p1", "text/p1.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><img src="../images/p1.png"/></body></html>""")
            .Build(Path.Combine(_root, "manga.epub"));

            new TestEpubBuilder { Title = "My Novel" }
                .AddSpinePage("ch1", "text/ch1.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><p>Text only chapter one.</p></body></html>""")
                .AddSpinePage("ch2", "text/ch2.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><p>Text only chapter two.</p></body></html>""")
                .Build(Path.Combine(_root, "novel.epub"));

            new TestEpubBuilder()
                .AddSpinePage("empty", "text/empty.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body>   </body></html>""")
                .Build(Path.Combine(_root, "empty.epub"));

            var result = await _scanner.ScanAsync(_root, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(2, result.Added);
            var failure = Assert.Single(result.Failures);
            Assert.EndsWith("empty.epub", failure.FilePath);

            var manga = _repo.Comics.Single(c => c.Title == "Manga One");
            Assert.Equal(ArchiveFormat.Epub, manga.Format);
            Assert.Equal("2", manga.Number);
            Assert.Equal(ReadingDirection.RightToLeft, manga.ReadingDirection);
            Assert.Equal(2, manga.PageCount);

            var novel = _repo.Comics.Single(c => c.Title == "My Novel");
            Assert.Equal(ArchiveFormat.Epub, novel.Format);
            Assert.Equal(2, novel.PageCount); // chapter count
        }
    }
}
