using ComicDeck.Core.Archives;

namespace ComicDeck.Core.Tests;

public sealed class EpubPageExtractorTests
{
    [Fact]
    public void Extracts_img_svg_image_and_object_in_document_order()
    {
        const string xhtml = """
            <html xmlns="http://www.w3.org/1999/xhtml" xmlns:xlink="http://www.w3.org/1999/xlink">
              <body>
                <img src="../images/p1.jpg" alt="1"/>
                <svg><image xlink:href="../images/p2.png"/></svg>
                <svg><image href="./p3.webp"/></svg>
                <object data="/OEBPS/images/p4.jpg" type="image/jpeg"/>
              </body>
            </html>
            """;

        var paths = EpubPageExtractor.ExtractImagePaths(xhtml, "OEBPS/text/ch1.xhtml");

        Assert.Equal(
            ["OEBPS/images/p1.jpg", "OEBPS/images/p2.png", "OEBPS/text/p3.webp", "OEBPS/images/p4.jpg"],
            paths);
    }

    [Fact]
    public void Unescapes_strips_fragments_queries_and_deduplicates()
    {
        const string xhtml = """
            <html>
              <body>
                <img src="../images/page%201.jpg#top"/>
                <img src="../images/page%201.jpg?v=2"/>
                <img src="data:image/png;base64,AAAA"/>
                <img src="https://example.com/remote.jpg"/>
              </body>
            </html>
            """;

        var paths = EpubPageExtractor.ExtractImagePaths(xhtml, "OEBPS/text/doc.xhtml");

        Assert.Equal(["OEBPS/images/page 1.jpg"], paths);
    }

    [Fact]
    public void Falls_back_to_regex_for_html5_entities_and_unclosed_tags()
    {
        const string html = """
            <!DOCTYPE html>
            <html>
              <head><meta charset="utf-8"></head>
              <body>
                <!-- <img src="../images/commented.jpg"> -->
                <p>&nbsp;</p>
                <img src="../images/real1.jpg">
                <svg><image xlink:href="../images/real2.png"></svg>
              </body>
            </html>
            """;

        var paths = EpubPageExtractor.ExtractImagePaths(html, "OEBPS/text/doc.html");

        Assert.Equal(["OEBPS/images/real1.jpg", "OEBPS/images/real2.png"], paths);
    }

    [Fact]
    public void Font_obfuscation_is_allowed_but_content_encryption_is_flagged()
    {
        const string fontObfuscationXml = """
            <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container"
                        xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
              <enc:EncryptedData>
                <enc:EncryptionMethod Algorithm="http://www.idpf.org/2008/embedding"/>
                <enc:CipherData><enc:CipherReference URI="OEBPS/fonts/font.otf"/></enc:CipherData>
              </enc:EncryptedData>
              <enc:EncryptedData>
                <enc:EncryptionMethod Algorithm="http://ns.adobe.com/pdf/enc#RC"/>
                <enc:CipherData><enc:CipherReference URI="OEBPS/fonts/font2.otf"/></enc:CipherData>
              </enc:EncryptedData>
            </encryption>
            """;

        const string drmXml = """
            <encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container"
                        xmlns:enc="http://www.w3.org/2001/04/xmlenc#">
              <enc:EncryptedData>
                <enc:EncryptionMethod Algorithm="http://www.w3.org/2001/04/xmlenc#aes128-cbc"/>
                <enc:CipherData><enc:CipherReference URI="OEBPS/images/p1.jpg"/></enc:CipherData>
              </enc:EncryptedData>
            </encryption>
            """;

        Assert.False(EpubPageExtractor.IsEncryptedContentPresent(fontObfuscationXml));
        Assert.True(EpubPageExtractor.IsEncryptedContentPresent(drmXml));
    }

    [Fact]
    public void StripHtml_decodes_entities_and_removes_tags()
    {
        const string html = "<p>Hello &amp; <b>world</b>!</p><script>bad()</script><p>Next line</p>";
        Assert.Equal("Hello & world!\n\nNext line", EpubPageExtractor.StripHtml(html));
    }
}
