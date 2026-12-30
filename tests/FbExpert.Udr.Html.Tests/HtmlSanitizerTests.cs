using FbExpert.Udr.Html;

namespace FbExpert.Udr.Html.Tests;

public class HtmlSanitizerTests
{
    [Fact]
    public void Clean_RemovesScriptsLinksClassesImagesAndHandlers()
    {
        const string html =
            "<p class=\"x\" onclick=\"evil()\">Hello <a href=\"http://x\" class=\"l\">world</a>" +
            "<script>alert(1)</script><img src=\"x\" alt=\"y\"></p>";

        var options = new HtmlSanitizeOptions(SuppressImages: true, SuppressLinks: true);

        Assert.Equal("<p>Hello world</p>", HtmlSanitizer.Clean(html, options));
    }

    [Fact]
    public void Clean_KeepsSafeLinksAndImagesByDefault()
    {
        const string html =
            "<p>Hello <a href=\"http://x\" class=\"l\" target=\"_blank\">world</a>" +
            "<img src=\"x\" alt=\"y\" class=\"z\"></p>";

        Assert.Equal(
            "<p>Hello <a href=\"http://x\">world</a><img src=\"x\" alt=\"y\"></p>",
            HtmlSanitizer.Clean(html));
    }

    [Fact]
    public void Clean_RejectsUnsafeUrls()
    {
        const string html =
            "<p><a href=\"javascript:alert(1)\">A</a>" +
            "<a href=\"java&#115;cript:alert(2)\">B</a>" +
            "<img src=\"data:image/png;base64,AAAA\"></p>";

        Assert.Equal("<p>AB</p>", HtmlSanitizer.Clean(html));
    }

    [Fact]
    public void Clean_SuppressesTablesListsAndHeadings()
    {
        const string html =
            "<h1>T</h1><ul><li>A</li><li>B</li></ul>" +
            "<table><tr><td>X</td></tr></table>";

        var options = new HtmlSanitizeOptions(
            SuppressTables: true,
            SuppressLists: true,
            SuppressHeadings: true);

        Assert.Equal("TABX", HtmlSanitizer.Clean(html, options));
    }

    [Fact]
    public void Clean_KeepsAllowedTagsAndCellSpan()
    {
        const string html =
            "<table class=\"t\"><tr><td colspan=\"2\" class=\"c\" style=\"x\">X</td></tr></table>";

        Assert.Equal(
            "<table><tr><td colspan=\"2\">X</td></tr></table>",
            HtmlSanitizer.Clean(html));
    }

    [Fact]
    public void Clean_RemovesCommentsAndFullDocumentHead()
    {
        const string html =
            "<html><head><title>T</title><style>p{}</style></head><body>" +
            "<!-- secret --><h1 id=\"x\">Title</h1></body></html>";

        Assert.Equal("<h1>Title</h1>", HtmlSanitizer.Clean(html));
    }

    [Fact]
    public void Clean_UnwrapsUnknownTagsAndKeepsText()
    {
        const string html = "<section><article>Texte <mark>important</mark></article></section>";

        Assert.Equal("Texte important", HtmlSanitizer.Clean(html));
    }

    [Fact]
    public void Clean_RemovesFormControls()
    {
        const string html = "<form><input name=\"x\"><button>Go</button></form><p>Ok</p>";

        Assert.Equal("<p>Ok</p>", HtmlSanitizer.Clean(html));
    }

    [Fact]
    public void Clean_HandlesEmptyAndPlainText()
    {
        Assert.Equal(string.Empty, HtmlSanitizer.Clean(string.Empty));
        Assert.Equal("Texte &amp; suite", HtmlSanitizer.Clean("Texte &amp; suite"));
    }

    [Fact]
    public void Clean_ClosesOnlyAllowedOpenTags()
    {
        const string html = "<p>Hello</p></section></article><br><hr>";

        Assert.Equal("<p>Hello</p><br><hr>", HtmlSanitizer.Clean(html));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(1024)]
    public void Stream_MatchesWholeDocument(int chunkSize)
    {
        const string html =
            "<p class=\"x\">Hello <a href=\"http://x\">world</a>" +
            "<script>if (a < b) { alert(1); }</script>" +
            "<img src=\"x\" alt=\"y\"><!-- comment -->" +
            "<table><tr><td colspan=\"2\">X</td></tr></table> café";

        var expected = HtmlSanitizer.Clean(html);
        var output = new System.Text.StringBuilder();
        var stream = new HtmlStreamSanitizer(null, text => output.Append(text));

        for (var i = 0; i < html.Length; i += chunkSize)
        {
            stream.Write(html.AsSpan(i, Math.Min(chunkSize, html.Length - i)));
        }

        stream.Flush();

        Assert.Equal(expected, output.ToString());
    }

    [Fact]
    public void Stream_AppliesOptionsAcrossChunks()
    {
        const string html = "<p>Hello <a href=\"http://x\">world</a><img src=\"x\"></p>";
        var options = new HtmlSanitizeOptions(SuppressImages: true, SuppressLinks: true);
        var output = new System.Text.StringBuilder();
        var stream = new HtmlStreamSanitizer(options, text => output.Append(text));

        foreach (var c in html)
        {
            stream.Write(new[] { c });
        }

        stream.Flush();

        Assert.Equal("<p>Hello world</p>", output.ToString());
    }

    [Fact]
    public void Clean_DropsEmptyInlineTags()
    {
        Assert.Equal(
            "<div> Essais F1</div>",
            HtmlSanitizer.Clean("<div><i class=\"flag flag-fr\"></i> Essais F1</div>"));

        Assert.Equal(
            "<p>Hello</p>",
            HtmlSanitizer.Clean("<p><span><b></b></span>Hello</p>"));

        Assert.Equal(
            "<div>Texte</div>",
            HtmlSanitizer.Clean("<div><span> </span>Texte</div>"));
    }

    [Fact]
    public void Clean_KeepsInlineTagsThatHaveContent()
    {
        Assert.Equal(
            "<p><i>Texte</i></p>",
            HtmlSanitizer.Clean("<p><i class=\"flag\">Texte</i></p>"));

        Assert.Equal(
            "<p><i><br></i></p>",
            HtmlSanitizer.Clean("<p><i><br></i></p>"));
    }

    [Fact]
    public void Clean_KeepsEmptyTableCells()
    {
        Assert.Equal(
            "<table><tr><td></td></tr></table>",
            HtmlSanitizer.Clean("<table><tr><td></td></tr></table>"));
    }

    [Fact]
    public void Clean_RemovesFlagWrapper_WhenLinksAndImagesAreSuppressed()
    {
        const string html =
            "<div class=\"wa-sub-block-title\">\n" +
            "<a href=\"?p=autre-video&amp;id=13589\"><i class=\"flag flag-fr\"></i> Essais F1 Mexique 2026</a>\n" +
            "</div>";

        var options = new HtmlSanitizeOptions(SuppressImages: true, SuppressLinks: true);
        var cleaned = HtmlSanitizer.Clean(html, options);

        Assert.Equal("<div>\n Essais F1 Mexique 2026\n</div>", cleaned);
        Assert.DoesNotContain("<i", cleaned);
    }

    [Fact]
    public void Clean_IncompleteHtml_KeepsTextEscapesMarkupAndClosesTags()
    {
        Assert.Equal("Essais F1 Mexique 2026", HtmlSanitizer.Clean("Essais F1 Mexique 2026"));
        Assert.Equal("Essais", HtmlSanitizer.Clean("Essais</div>"));
        Assert.Equal("a &lt; b", HtmlSanitizer.Clean("a < b"));
        Assert.Equal("&lt;div class=\"x\"", HtmlSanitizer.Clean("<div class=\"x\""));
        Assert.Equal("<div>Texte</div>", HtmlSanitizer.Clean("<div>Texte"));
        Assert.Equal("Hello", HtmlSanitizer.Clean("Hello<script>alert(1)"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(11)]
    public void Stream_DropsEmptyInlineTagsAcrossChunks(int chunkSize)
    {
        const string html =
            "<div><i class=\"flag\"></i><span> </span>Essais <b>F1</b></div>";

        var expected = HtmlSanitizer.Clean(html);
        Assert.Equal("<div>Essais <b>F1</b></div>", expected);

        var output = new System.Text.StringBuilder();
        var stream = new HtmlStreamSanitizer(null, text => output.Append(text));

        for (var i = 0; i < html.Length; i += chunkSize)
        {
            stream.Write(html.AsSpan(i, Math.Min(chunkSize, html.Length - i)));
        }

        stream.Flush();

        Assert.Equal(expected, output.ToString());
    }

    [Fact]
    public void Clean_ClosesUnclosedTags_FromInnermostToOutermost()
    {
        Assert.Equal("<p>Hello</p>", HtmlSanitizer.Clean("<p>Hello"));
        Assert.Equal("<div><b>Texte</b></div>", HtmlSanitizer.Clean("<div><b>Texte"));
        Assert.Equal(
            "<table><tr><td>X</td></tr></table>",
            HtmlSanitizer.Clean("<table><tr><td>X"));
        Assert.Equal(
            "<p><a href=\"http://x\">lien</a></p>",
            HtmlSanitizer.Clean("<p><a href=\"http://x\">lien"));
    }

    [Fact]
    public void Clean_DropsUnclosedEmptyInlineTag_ButClosesItsBlock()
    {
        Assert.Equal("<div></div>", HtmlSanitizer.Clean("<div><i>"));
        Assert.Equal("<p></p>", HtmlSanitizer.Clean("<p><span> "));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void Stream_ClosesUnclosedTagsAcrossChunks(int chunkSize)
    {
        const string html = "<div><b>Texte <a href=\"http://x\">lien";

        var expected = HtmlSanitizer.Clean(html);
        Assert.Equal(
            "<div><b>Texte <a href=\"http://x\">lien</a></b></div>",
            expected);

        var output = new System.Text.StringBuilder();
        var stream = new HtmlStreamSanitizer(null, text => output.Append(text));

        for (var i = 0; i < html.Length; i += chunkSize)
        {
            stream.Write(html.AsSpan(i, Math.Min(chunkSize, html.Length - i)));
        }

        stream.Flush();

        Assert.Equal(expected, output.ToString());
    }

    [Theory]
    [InlineData("UTF8", "utf-8")]
    [InlineData("UNICODE_FSS", "utf-8")]
    [InlineData("NONE", "iso-8859-1")]
    [InlineData("WIN1252", "windows-1252")]
    public void CharsetResolver_MapsFirebirdNames(string name, string webName)
    {
        Assert.Equal(webName, CharsetResolver.Resolve(name).WebName);
    }

    [Fact]
    public void CharsetResolver_Win1252UsesSingleByteE9()
    {
        var bytes = CharsetResolver.Resolve("WIN1252").GetBytes("é");

        Assert.Equal(new byte[] { 0xE9 }, bytes);
    }
}
