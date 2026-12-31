using System.Text;
using ComicDeck.Core.Archives;

namespace ComicDeck.Core.Tests;

public sealed class EpubComicArchiveTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "ComicDeckTests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathFor(string name) => Path.Combine(_dir, name);

    [Fact]
    public async Task Reads_pages_in_spine_order_and_prepends_unlisted_cover()
    {
        var coverBytes = Encoding.ASCII.GetBytes("COVER");
        var firstBytes = Encoding.ASCII.GetBytes("FIRST");
        var secondBytes = Encoding.ASCII.GetBytes("SECOND");

        var epubPath = new TestEpubBuilder()
            .AddImage("img-cover", "images/cover.png", data: coverBytes, isCover: true)
            .AddImage("img-z", "images/zzz.png", data: firstBytes)
            .AddImage("img-a", "images/aaa.png", data: secondBytes)
            .AddSpinePage("p1", "text/p1.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><img src="../images/zzz.png"/></body></html>""")
            .AddSpinePage("p2", "text/p2.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml" xmlns:xlink="http://www.w3.org/1999/xlink"><body><svg><image xlink:href="../images/aaa.png"/></svg></body></html>""")
            .Build(PathFor("spine-order.epub"));

        using var archive = EpubComicArchive.Open(epubPath);

        Assert.Equal(
            ["OEBPS/images/cover.png", "OEBPS/images/zzz.png", "OEBPS/images/aaa.png"],
            archive.Pages.Select(p => p.EntryName));

        var expected = new[] { coverBytes, firstBytes, secondBytes };
        for (var i = 0; i < expected.Length; i++)
        {
            await using var stream = await archive.OpenPageAsync(i, TestContext.Current.CancellationToken);
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, TestContext.Current.CancellationToken);
            Assert.Equal(expected[i], ms.ToArray());
        }
    }

    [Fact]
    public void Does_not_duplicate_cover_when_already_in_spine()
    {
        var epubPath = new TestEpubBuilder()
            .AddImage("img-cover", "images/cover.png", isCover: true)
            .AddImage("img-2", "images/p2.png")
            .AddSpinePage("p0", "text/cover.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><img src="../images/cover.png"/></body></html>""")
            .AddSpinePage("p1", "text/p2.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><img src="../images/p2.png"/></body></html>""")
            .Build(PathFor("cover-in-spine.epub"));

        using var archive = EpubComicArchive.Open(epubPath);

        Assert.Equal(["OEBPS/images/cover.png", "OEBPS/images/p2.png"], archive.Pages.Select(p => p.EntryName));
    }

    [Fact]
    public void Supports_epub2_without_toc_and_skips_svg_only_images()
    {
        var builder = new TestEpubBuilder
        {
            EpubVersion = "2.0",
            IncludeToc = false
        }
        .AddImage("img-cover", "images/cover.png", isCover: true)
        .AddImage("img-svg", "images/vector.svg", mediaType: "image/svg+xml", data: Encoding.UTF8.GetBytes("<svg/>"))
        .AddImage("img-1", "images/p1.png")
        .AddSpinePage("p1", "text/p1.xhtml", """
            <html xmlns="http://www.w3.org/1999/xhtml">
              <body>
                <img src="../images/vector.svg"/>
                <img src="../images/p1.png"/>
              </body>
            </html>
            """);

        using var archive = EpubComicArchive.Open(builder.Build(PathFor("epub2-no-toc.epub")));

        Assert.Equal(["OEBPS/images/cover.png", "OEBPS/images/p1.png"], archive.Pages.Select(p => p.EntryName));
    }

    [Fact]
    public void Rejects_text_only_epub_even_when_cover_exists()
    {
        var epubPath = new TestEpubBuilder()
            .AddImage("img-cover", "images/cover.png", isCover: true)
            .AddSpinePage("ch1", "text/ch1.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><p>Just prose.</p></body></html>""")
            .Build(PathFor("novel.epub"));

        var ex = Assert.Throws<ArchiveException>(() => EpubComicArchive.Open(epubPath));
        Assert.Equal(ArchiveErrorKind.Unsupported, ex.Kind);
    }

    [Fact]
    public void Rejects_drm_protected_epub_as_password_protected()
    {
        var epubPath = new TestEpubBuilder
        {
            EncryptionXml = """
                <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container"
                            xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
                  <enc:EncryptedData>
                    <enc:EncryptionMethod Algorithm="http://www.w3.org/2001/04/xmlenc#aes128-cbc"/>
                    <enc:CipherData><enc:CipherReference URI="OEBPS/images/p1.png"/></enc:CipherData>
                  </enc:EncryptedData>
                </encryption>
                """
        }
        .AddImage("img-1", "images/p1.png")
        .AddSpinePage("p1", "text/p1.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><img src="../images/p1.png"/></body></html>""")
        .Build(PathFor("drm.epub"));

        var ex = Assert.Throws<ArchiveException>(() => EpubComicArchive.Open(epubPath));
        Assert.Equal(ArchiveErrorKind.PasswordProtected, ex.Kind);
    }

    [Fact]
    public void Corrupt_epub_throws_Corrupt_and_missing_throws_NotFound()
    {
        var corruptPath = PathFor("corrupt.epub");
        File.WriteAllText(corruptPath, "not a zip at all");

        var corruptEx = Assert.Throws<ArchiveException>(() => EpubComicArchive.Open(corruptPath));
        Assert.Equal(ArchiveErrorKind.Corrupt, corruptEx.Kind);

        var missingEx = Assert.Throws<ArchiveException>(() => EpubComicArchive.Open(PathFor("missing.epub")));
        Assert.Equal(ArchiveErrorKind.NotFound, missingEx.Kind);
    }

    [Fact]
    public async Task Concurrent_page_reads_and_OpenEntryAsync_work_safely()
    {
        var epubPath = new TestEpubBuilder
        {
            ComicInfoXml = "<ComicInfo><Series>Override</Series></ComicInfo>"
        }
        .AddImage("img-1", "images/p1.png")
        .AddImage("img-2", "images/p2.png")
        .AddSpinePage("p1", "text/p1.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><img src="../images/p1.png"/></body></html>""")
        .AddSpinePage("p2", "text/p2.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><img src="../images/p2.png"/></body></html>""")
        .Build(PathFor("concurrent.epub"));

        using var archive = EpubComicArchive.Open(epubPath);

        var tasks = Enumerable.Range(0, 8)
            .Select(i => archive.OpenPageAsync(i % 2, TestContext.Current.CancellationToken));
        var streams = await Task.WhenAll(tasks);
        foreach (var s in streams)
        {
            Assert.True(s.Length > 0);
            s.Dispose();
        }

        await using var xmlStream = await archive.OpenEntryAsync("ComicInfo.xml", TestContext.Current.CancellationToken);
        Assert.NotNull(xmlStream);
        Assert.Null(await archive.OpenEntryAsync("nope.xml", TestContext.Current.CancellationToken));
    }
}
