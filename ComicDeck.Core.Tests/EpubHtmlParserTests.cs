using ComicDeck.Core.Epub;

namespace ComicDeck.Core.Tests;

public sealed class EpubHtmlParserTests
{
    [Fact]
    public void Parses_headings_paragraphs_inline_styles_and_extracts_title()
    {
        const string html = """
            <!DOCTYPE html>
            <html>
              <head><title>Fallback Title</title><style>.x { color: red; }</style></head>
              <body>
                <script>alert('ignore')</script>
                <h1 style="text-align: center">Chapter One</h1>
                <p style="text-indent: 1.5em; text-align: justify">
                  Hello <strong>bold</strong>, <em>italic</em>, <u>under</u>, <s>strike</s>,
                  H<sub>2</sub>O, x<sup>2</sup>, and <code>code</code>.
                </p>
                <p style="display: none">Hidden text</p>
              </body>
            </html>
            """;

        var chapter = EpubHtmlParser.ParseChapter(0, "OEBPS/text/ch1.xhtml", html);

        Assert.Equal("Chapter One", chapter.Title);
        Assert.Equal(2, chapter.Blocks.Count);

        var heading = Assert.IsType<EpubHeadingBlock>(chapter.Blocks[0]);
        Assert.Equal(1, heading.Level);
        Assert.Equal(EpubTextAlign.Center, heading.Style.Align);

        var para = Assert.IsType<EpubParagraphBlock>(chapter.Blocks[1]);
        Assert.Equal(1.5, para.Style.IndentEm, 2);
        Assert.Equal(EpubTextAlign.Justify, para.Style.Align);

        var runs = para.Inlines.OfType<EpubTextRun>().ToList();
        Assert.Contains(runs, r => r.Text == "bold" && r.Style.IsBold);
        Assert.Contains(runs, r => r.Text == "italic" && r.Style.IsItalic);
        Assert.Contains(runs, r => r.Text == "under" && r.Style.IsUnderline);
        Assert.Contains(runs, r => r.Text == "strike" && r.Style.IsStrikethrough);
        Assert.Contains(runs, r => r.Text == "2" && r.Style.IsSubscript);
        Assert.Contains(runs, r => r.Text == "2" && r.Style.IsSuperscript);
        Assert.Contains(runs, r => r.Text == "code" && r.Style.IsMonospace);
    }

    [Fact]
    public void Parses_quotes_lists_hr_pre_and_tables()
    {
        const string html = """
            <html><body>
              <blockquote><p>Quoted line.</p></blockquote>
              <ol start="3"><li>Third</li><li>Fourth</li></ol>
              <hr/>
              <pre>line 1
                indented 2</pre>
              <table>
                <tr><th>Name</th><th>Role</th></tr>
                <tr><td>Ada</td><td>Engineer</td></tr>
              </table>
            </body></html>
            """;

        var chapter = EpubHtmlParser.ParseChapter(0, "OEBPS/ch.xhtml", html);

        Assert.IsType<EpubQuoteBlock>(chapter.Blocks[0]);

        var list = Assert.IsType<EpubListBlock>(chapter.Blocks[1]);
        Assert.True(list.Ordered);
        Assert.Equal(3, list.StartIndex);
        Assert.Equal(2, list.Items.Count);

        Assert.IsType<EpubHorizontalRuleBlock>(chapter.Blocks[2]);

        var pre = Assert.IsType<EpubPreformattedBlock>(chapter.Blocks[3]);
        Assert.Contains("    indented 2", pre.Text);

        var table = Assert.IsType<EpubTableBlock>(chapter.Blocks[4]);
        Assert.Equal(2, table.Rows.Count);
        Assert.True(table.Rows[0][0].IsHeader);
        Assert.False(table.Rows[1][0].IsHeader);
    }

    [Fact]
    public void Distinguishes_block_and_inline_images_and_skips_svg_and_remote()
    {
        const string html = """
            <html><body>
              <p><img src="../images/full.png" alt="Scene"/></p>
              <p>Text with <img src="../images/icon.png"/> inline.</p>
              <p><img src="../images/vec.svg"/></p>
              <p><img src="https://example.com/remote.png"/></p>
              <p><a href="../text/ch2.xhtml#sec">Next</a></p>
            </body></html>
            """;

        var chapter = EpubHtmlParser.ParseChapter(0, "OEBPS/text/ch1.xhtml", html);

        var blockImg = Assert.IsType<EpubImageBlock>(chapter.Blocks[0]);
        Assert.Equal("OEBPS/images/full.png", blockImg.ArchivePath);
        Assert.Equal("Scene", blockImg.AltText);

        var inlinePara = Assert.IsType<EpubParagraphBlock>(chapter.Blocks[1]);
        Assert.Contains(inlinePara.Inlines, i => i is EpubInlineImage { ArchivePath: "OEBPS/images/icon.png" });

        var linkPara = Assert.IsType<EpubParagraphBlock>(chapter.Blocks[2]);
        var link = Assert.IsType<EpubLinkInline>(Assert.Single(linkPara.Inlines));
        Assert.Equal("../text/ch2.xhtml#sec", link.Href);
    }

    [Fact]
    public void Handles_messy_html5_and_falls_back_to_head_title()
    {
        const string html = """
            <!DOCTYPE html>
            <html>
              <head><title>Prologue</title></head>
              <body>
                <p>First&nbsp;line<br>Second   line
              </body>
            </html>
            """;

        var chapter = EpubHtmlParser.ParseChapter(0, "OEBPS/p.html", html);

        Assert.Equal("Prologue", chapter.Title);
        var para = Assert.IsType<EpubParagraphBlock>(Assert.Single(chapter.Blocks));
        Assert.Contains(para.Inlines, i => i is EpubLineBreakInline);
    }
}
