using ComicDeck.Core.Archives;
using VersOne.Epub;

namespace ComicDeck.Core.Tests;

public sealed class EpubClassifierTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "ComicDeckTests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string PathFor(string name) => Path.Combine(_dir, name);

    [Fact]
    public void Pure_prose_epub_is_classified_as_reflowable_text()
    {
        var path = new TestEpubBuilder()
            .AddImage("cover", "images/cover.png", isCover: true)
            .AddSpinePage("ch1", "text/ch1.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><h1>Chapter 1</h1><p>Once upon a time in a quiet town.</p></body></html>""")
            .Build(PathFor("novel.epub"));

        Assert.Equal(EpubContentKind.ReflowableText, EpubClassifier.DetectFromFile(path));
    }

    [Fact]
    public void Illustrated_light_novel_with_prose_and_images_is_reflowable_text()
    {
        var longProse = new string('a', 600);
        var path = new TestEpubBuilder()
            .AddImage("img1", "images/ill1.png")
            .AddSpinePage("ch1", "text/ch1.xhtml", $"""<html xmlns="http://www.w3.org/1999/xhtml"><body><p>{longProse}</p><img src="../images/ill1.png"/></body></html>""")
            .Build(PathFor("lightnovel.epub"));

        Assert.Equal(EpubContentKind.ReflowableText, EpubClassifier.DetectFromFile(path));
    }

    [Fact]
    public void Image_wrapper_comic_epub_is_classified_as_image_comic()
    {
        var path = new TestEpubBuilder()
            .AddImage("p1", "images/p1.png")
            .AddImage("p2", "images/p2.png")
            .AddSpinePage("s1", "text/p1.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><head><title>Page 1</title></head><body><img src="../images/p1.png"/></body></html>""")
            .AddSpinePage("s2", "text/p2.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><svg><image xlink:href="../images/p2.png"/></svg></body></html>""")
            .Build(PathFor("comic.epub"));

        Assert.Equal(EpubContentKind.ImageComic, EpubClassifier.DetectFromFile(path));
    }

    [Fact]
    public void Fixed_layout_pre_paginated_epub_with_images_is_image_comic()
    {
        var path = new TestEpubBuilder
        {
            ExtraMetadataXml = """<meta property="rendition:layout">pre-paginated</meta>"""
        }
        .AddImage("p1", "images/p1.png")
        .AddSpinePage("s1", "text/p1.xhtml", $"""<html xmlns="http://www.w3.org/1999/xhtml"><body><p>{new string('x', 500)}</p><img src="../images/p1.png"/></body></html>""")
        .Build(PathFor("fixed.epub"));

        Assert.Equal(EpubContentKind.ImageComic, EpubClassifier.DetectFromFile(path));
    }

    [Fact]
    public void Empty_epub_is_classified_as_empty()
    {
        var path = new TestEpubBuilder()
            .AddSpinePage("s1", "text/empty.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><head><title>Empty</title></head><body>   </body></html>""")
            .Build(PathFor("empty.epub"));

        Assert.Equal(EpubContentKind.Empty, EpubClassifier.DetectFromFile(path));
    }
}
