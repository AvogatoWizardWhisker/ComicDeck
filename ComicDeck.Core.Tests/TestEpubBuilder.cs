using System.IO.Compression;
using System.Text;

namespace ComicDeck.Core.Tests;

internal sealed class TestEpubBuilder
{
    // Minimal 1x1 PNG bytes so tests use real decodable raster data.
    public static readonly byte[] MinimalPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    public string EpubVersion { get; set; } = "3.0";
    public string? Title { get; set; } = "Test Comic";
    public string? PageProgressionDirection { get; set; }
    public string? ExtraMetadataXml { get; set; }
    public bool IncludeMimetype { get; set; } = true;
    public bool IncludeToc { get; set; } = true;
    public string? EncryptionXml { get; set; }
    public string? ComicInfoXml { get; set; }

    private readonly List<(string Id, string Href, string MediaType, byte[] Data, string? Properties)> _manifest = new();
    private readonly List<string> _spineIds = new();
    private string? _coverMetaId;

    public TestEpubBuilder AddImage(string id, string href, string mediaType = "image/png", byte[]? data = null, bool isCover = false)
    {
        var props = isCover && EpubVersion.StartsWith('3') ? "cover-image" : null;
        if (isCover && !EpubVersion.StartsWith('3'))
            _coverMetaId = id;
        _manifest.Add((id, href, mediaType, data ?? MinimalPng, props));
        return this;
    }

    public TestEpubBuilder AddSpinePage(string id, string href, string xhtml)
    {
        _manifest.Add((id, href, "application/xhtml+xml", Encoding.UTF8.GetBytes(xhtml), null));
        _spineIds.Add(id);
        return this;
    }

    public string Build(string filePath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        if (File.Exists(filePath)) File.Delete(filePath);

        using var zip = ZipFile.Open(filePath, ZipArchiveMode.Create);

        if (IncludeMimetype)
        {
            var mime = zip.CreateEntry("mimetype", CompressionLevel.NoCompression);
            using var s = mime.Open();
            var bytes = Encoding.ASCII.GetBytes("application/epub+zip");
            s.Write(bytes);
        }

        WriteText(zip, "META-INF/container.xml", """
            <?xml version="1.0" encoding="UTF-8"?>
            <container version="1.0" xmlns="urn:oasis:names:tc:opendocument:xmlns:container">
              <rootfiles>
                <rootfile full-path="OEBPS/content.opf" media-type="application/oebps-package+xml"/>
              </rootfiles>
            </container>
            """);

        if (EncryptionXml is not null)
            WriteText(zip, "META-INF/encryption.xml", EncryptionXml);

        if (ComicInfoXml is not null)
            WriteText(zip, "ComicInfo.xml", ComicInfoXml);

        var manifestBuilder = new StringBuilder();
        foreach (var (id, href, mediaType, data, props) in _manifest)
        {
            var propsAttr = props is not null ? $" properties=\"{props}\"" : string.Empty;
            manifestBuilder.AppendLine($"    <item id=\"{id}\" href=\"{href}\" media-type=\"{mediaType}\"{propsAttr}/>");
            var entry = zip.CreateEntry($"OEBPS/{href}");
            using var es = entry.Open();
            es.Write(data);
        }

        var tocAttr = string.Empty;
        if (IncludeToc)
        {
            if (EpubVersion.StartsWith('3'))
            {
                manifestBuilder.AppendLine("    <item id=\"nav\" href=\"nav.xhtml\" media-type=\"application/xhtml+xml\" properties=\"nav\"/>");
                WriteText(zip, "OEBPS/nav.xhtml", """
                    <html xmlns="http://www.w3.org/1999/xhtml" xmlns:epub="http://www.idpf.org/2007/ops">
                      <body><nav epub:type="toc"><ol></ol></nav></body>
                    </html>
                    """);
            }
            else
            {
                tocAttr = " toc=\"ncx\"";
                manifestBuilder.AppendLine("    <item id=\"ncx\" href=\"toc.ncx\" media-type=\"application/x-dtbncx+xml\"/>");
                WriteText(zip, "OEBPS/toc.ncx", """
                    <ncx xmlns="http://www.daisy.org/z3986/2005/ncx/" version="2005-1">
                      <head/><docTitle><text>Test</text></docTitle><navMap/>
                    </ncx>
                    """);
            }
        }

        var spineBuilder = new StringBuilder();
        foreach (var id in _spineIds)
            spineBuilder.AppendLine($"    <itemref idref=\"{id}\"/>");

        var ppdAttr = PageProgressionDirection is not null
            ? $" page-progression-direction=\"{PageProgressionDirection}\""
            : string.Empty;
        var titleXml = Title is not null ? $"    <dc:title>{Title}</dc:title>" : string.Empty;
        var coverMeta = _coverMetaId is not null ? $"    <meta name=\"cover\" content=\"{_coverMetaId}\"/>" : string.Empty;

        var opf = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="{EpubVersion}" unique-identifier="uid">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:identifier id="uid">urn:uuid:00000000-0000-0000-0000-000000000001</dc:identifier>
            {titleXml}
            {coverMeta}
            {ExtraMetadataXml}
              </metadata>
              <manifest>
            {manifestBuilder}  </manifest>
              <spine{tocAttr}{ppdAttr}>
            {spineBuilder}  </spine>
            </package>
            """;

        WriteText(zip, "OEBPS/content.opf", opf);
        return filePath;
    }

    private static void WriteText(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName);
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write(content);
    }
}
