using System;
using System.Collections.Generic;
using System.Text;
using System.IO.Compression;
using ComicDeck.Core.Metadata;
using ComicDeck.Core.Archives;
using ComicDeck.Core.Models;

namespace ComicDeck.Core.Tests;

public sealed class MetadataServiceTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "ComicDeckTests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string CreateZip(string fileName, params (string name, string content)[] entries)
    {
        var path = Path.Combine(_dir, fileName);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = zip.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }
        return path;
    }

    [Fact]
    public async Task ComicInfo_wins_and_file_name_fills_the_gaps()
    {
        var path = CreateZip("Batman 012 (2016).cbz",
            ("p1.jpg", "x"), ("p2.jpg", "x"),
            ("ComicInfo.xml", "<ComicInfo><Series>Detective</Series><Number>3</Number><PageCount>99</PageCount></ComicInfo>"));

        using var archive = ZipComicArchive.Open(path);
        var m = await new MetadataService().ReadAsync(archive, TestContext.Current.CancellationToken);

        Assert.Equal("Detective", m.Series);   // from XML, not the file name
        Assert.Equal("3", m.Number);
        Assert.Equal(2016, m.Year);            // XML has no year, so the file name supplies it
        Assert.Equal(2, m.PageCount);          // the archive wins over the XML's 99
    }

    [Fact]
    public async Task Falls_back_to_file_name_without_ComicInfo()
    {
        var path = CreateZip("Saga 007 (2012).cbz", ("p1.jpg", "x"));

        using var archive = ZipComicArchive.Open(path);
        var m = await new MetadataService().ReadAsync(archive, TestContext.Current.CancellationToken);

        Assert.Equal("Saga", m.Series);
        Assert.Equal("7", m.Number);
        Assert.Equal(2012, m.Year);
    }

    [Fact]
    public async Task Broken_xml_falls_back_to_file_name()
    {
        var path = CreateZip("Saga 007.cbz", ("p1.jpg", "x"), ("ComicInfo.xml", "<ComicInfo><oops"));

        using var archive = ZipComicArchive.Open(path);
        var m = await new MetadataService().ReadAsync(archive, TestContext.Current.CancellationToken);

        Assert.Equal("Saga", m.Series);
    }

    [Fact]
    public async Task Reads_epub_opf_metadata_and_rtl_direction()
    {
        var epubPath = new TestEpubBuilder
        {
            Title = "Akira Vol. 1",
            PageProgressionDirection = "rtl",
            ExtraMetadataXml = """
                <dc:creator id="c1">Katsuhiro Otomo</dc:creator>
                <dc:publisher>Kodansha</dc:publisher>
                <dc:description>&lt;p&gt;Neo-Tokyo &amp;amp; cyberpunks.&lt;/p&gt;</dc:description>
                <dc:date>1984-10-02</dc:date>
                <dc:language>en</dc:language>
                <dc:subject>Cyberpunk</dc:subject>
                <dc:subject>Sci-Fi</dc:subject>
                <meta id="col1" property="belongs-to-collection">Akira</meta>
                <meta refines="#col1" property="group-position">1</meta>
                """
        }
        .AddImage("img-1", "images/p1.png")
        .AddSpinePage("p1", "text/p1.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><img src="../images/p1.png"/></body></html>""")
        .Build(Path.Combine(_dir, "akira.epub"));

        using var archive = EpubComicArchive.Open(epubPath);
        var m = await new MetadataService().ReadAsync(archive, TestContext.Current.CancellationToken);

        Assert.Equal("Akira Vol. 1", m.Title);
        Assert.Equal("Akira", m.Series);
        Assert.Equal("1", m.Number);
        Assert.Equal("Katsuhiro Otomo", m.Writer);
        Assert.Equal("Kodansha", m.Publisher);
        Assert.Equal("Neo-Tokyo & cyberpunks.", m.Summary);
        Assert.Equal(1984, m.Year);
        Assert.Equal(10, m.Month);
        Assert.Equal(2, m.Day);
        Assert.Equal("en", m.LanguageIsoCode);
        Assert.Equal("Cyberpunk, Sci-Fi", m.Tags);
        Assert.Equal(ReadingDirection.RightToLeft, m.ReadingDirection);
        Assert.Equal(1, m.PageCount);
    }

    [Fact]
    public async Task ComicInfo_overrides_epub_opf_metadata_and_calibre_series_fallback_works()
    {
        var epubPath = new TestEpubBuilder
        {
            EpubVersion = "2.0",
            Title = "OPF Title",
            PageProgressionDirection = "ltr",
            ComicInfoXml = "<ComicInfo><Title>XML Title</Title><Manga>YesAndRightToLeft</Manga></ComicInfo>",
            ExtraMetadataXml = """
                <meta name="calibre:series" content="Calibre Series"/>
                <meta name="calibre:series_index" content="4"/>
                """
        }
        .AddImage("img-1", "images/p1.png")
        .AddSpinePage("p1", "text/p1.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><body><img src="../images/p1.png"/></body></html>""")
        .Build(Path.Combine(_dir, "override.epub"));

        using var archive = EpubComicArchive.Open(epubPath);
        var m = await new MetadataService().ReadAsync(archive, TestContext.Current.CancellationToken);

        Assert.Equal("XML Title", m.Title);
        Assert.Equal("Calibre Series", m.Series);
        Assert.Equal("4", m.Number);
        Assert.Equal(ReadingDirection.RightToLeft, m.ReadingDirection);
    }
}
