using System.Text;
using ComicDeck.Core.Archives;
using ComicDeck.Core.Epub;

namespace ComicDeck.Core.Tests;

public sealed class EpubTextDocumentTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "ComicDeckTests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathFor(string name) => Path.Combine(_dir, name);

    [Fact]
    public async Task Loads_chapters_caches_ast_loads_resources_and_resolves_links()
    {
        var coverBytes = Encoding.ASCII.GetBytes("COVERBYTES");
        var illBytes = Encoding.ASCII.GetBytes("ILLBYTES");

        var epubPath = new TestEpubBuilder
        {
            Title = "My Novel",
            IncludeToc = false
        }
        .AddImage("cover", "images/cover.png", data: coverBytes, isCover: true)
        .AddImage("ill1", "images/ill1.png", data: illBytes)
        .AddSpinePage("ch1", "text/ch1.xhtml", """
            <html xmlns="http://www.w3.org/1999/xhtml">
              <body>
                <h1>Chapter One</h1>
                <p>Hello world. <a href="ch2.xhtml#part2">Jump</a></p>
                <p><img src="../images/ill1.png"/></p>
              </body>
            </html>
            """)
        .AddSpinePage("ch2", "text/ch2.xhtml", """
            <html xmlns="http://www.w3.org/1999/xhtml">
              <body>
                <h1>Chapter Two</h1>
                <p>Second chapter content.</p>
              </body>
            </html>
            """)
        .Build(PathFor("novel.epub"));

        using var doc = EpubTextDocument.Open(epubPath);

        Assert.Equal("My Novel", doc.Metadata.Title);
        Assert.Equal(2, doc.Chapters.Count);
        Assert.Equal(2, doc.TableOfContents.Count); // fallback TOC when none exists

        var ch1 = await doc.LoadChapterAsync(0, TestContext.Current.CancellationToken);
        var ch1Again = await doc.LoadChapterAsync(0, TestContext.Current.CancellationToken);
        Assert.Same(ch1, ch1Again); // cached
        Assert.Equal("Chapter One", ch1.Title);

        var link = doc.ResolveLink(ch1.ArchivePath, "ch2.xhtml#part2");
        Assert.NotNull(link);
        Assert.Equal(1, link!.Value.ChapterIndex);
        Assert.Equal("part2", link.Value.Anchor);
        Assert.Null(doc.ResolveLink(ch1.ArchivePath, "https://example.com"));

        await using var coverStream = await doc.OpenCoverAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(coverStream);
        using var cms = new MemoryStream();
        await coverStream!.CopyToAsync(cms, TestContext.Current.CancellationToken);
        Assert.Equal(coverBytes, cms.ToArray());

        await using var illStream = await doc.OpenResourceAsync("OEBPS/images/ill1.png", TestContext.Current.CancellationToken);
        Assert.NotNull(illStream);
        using var ims = new MemoryStream();
        await illStream!.CopyToAsync(ims, TestContext.Current.CancellationToken);
        Assert.Equal(illBytes, ims.ToArray());
    }

    [Fact]
    public async Task Rejects_drm_epub_and_EpubTextArchive_exposes_cover_and_chapter_count()
    {
        var drmPath = new TestEpubBuilder
        {
            EncryptionXml = """
                <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container"
                            xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
                  <enc:EncryptedData>
                    <enc:EncryptionMethod Algorithm="http://www.w3.org/2001/04/xmlenc#aes128-cbc"/>
                    <enc:CipherData><enc:CipherReference URI="OEBPS/text/ch1.xhtml"/></enc:CipherData>
                  </enc:EncryptedData>
                </encryption>
                """
        }
        .AddSpinePage("ch1", "text/ch1.xhtml", "<html><body><p>Secret</p></body></html>")
        .Build(PathFor("drm-novel.epub"));

        var ex = Assert.Throws<ArchiveException>(() => EpubTextDocument.Open(drmPath));
        Assert.Equal(ArchiveErrorKind.PasswordProtected, ex.Kind);

        var okPath = new TestEpubBuilder()
            .AddImage("cover", "images/cover.png", isCover: true)
            .AddSpinePage("ch1", "text/ch1.xhtml", "<html><body><p>One</p></body></html>")
            .AddSpinePage("ch2", "text/ch2.xhtml", "<html><body><p>Two</p></body></html>")
            .Build(PathFor("ok-novel.epub"));

        using var archive = new ComicArchiveFactory().Open(okPath);
        var textArchive = Assert.IsType<EpubTextArchive>(archive);
        Assert.Equal(2, textArchive.Pages.Count);
        await using var cover = await textArchive.OpenCoverAsync(TestContext.Current.CancellationToken);
        Assert.NotNull(cover);
    }
}
