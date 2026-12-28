using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.UI.Xaml;
using Windows.UI.Text;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>What the 2026-12-25 audit had left open, HTML, JSON and RTF: each states what was wrong when it was written.
/// The rows marked "control" were right all along.</summary>
public class Release15LeftoverFormatTests
{
    static Release15LeftoverFormatTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";
    private const string Img = "<img width=20 height=20 src=\"data:image/png;base64," + Png + "\">";

    private static string Text(Paragraph p) => string.Concat(p.Inlines.Select(i => i switch
    {
        Run r => r.Text, InlineTable => "[table]", _ => "[picture]",
    }));

    private static string Shape(FlowDocument d) => string.Join("|", d.Blocks.Select(b => b is Paragraph p
        ? $"{Text(p)}({p.TextAlignment},{p.Indent},{p.LineSpacing},{p.Background},{p.MarginTop},{p.HeadingLevel},{p.IsQuote},{p.ListType})".Replace("\n", "\\n")
        : b.GetType().Name));

    private static string Texts(string html)
        => string.Join("|", HtmlDocumentFormatter.ParseHtml(html).Blocks.Select(b => b is Paragraph p ? Text(p).Replace("\n", "\\n") : b.GetType().Name));

    private static FlowDocument Doc(params Block[] blocks)
    {
        var d = new FlowDocument();
        d.Blocks.Clear();
        foreach (var b in blocks) { b.Parent = d; d.Blocks.Add(b); }
        return d;
    }

    private static Paragraph P(params object[] parts)
    {
        var p = new Paragraph();
        foreach (var x in parts) p.Inlines.Add(x is string s ? new Run { Text = s } : (Inline)x);
        return p;
    }

    private static InlineTable Table(string text = "t")
    {
        var t = new TableBlock(1, 1);
        t.Cells[0][0].Blocks.Clear();
        t.Cells[0][0].Blocks.Add(P(text));
        return new InlineTable { Table = t };
    }

    private static InlineImage Picture(double size = 20)
    {
        var picture = new InlineImage { Width = size, Height = size };
        picture.SetImageData(Convert.FromBase64String(Png), "image/png");
        return picture;
    }

    // Twice: what is added at every save shows only on the second one.
    private static void SurvivesHtml(FlowDocument d)
    {
        string want = Shape(d);
        var once = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(d));
        Assert.Equal(want, Shape(once));
        Assert.Equal(want, Shape(HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(once))));
    }

    private static Run FirstRun(string html) => HtmlDocumentFormatter.ParseHtml(html).Blocks.OfType<Paragraph>().First().Inlines.OfType<Run>().First();

    // ---- HTML ----

    private static Paragraph Formatted(params object[] parts)
    {
        var p = P(parts);
        (p.TextAlignment, p.Indent, p.LineSpacing, p.MarginTop) = (TextAlignment.Center, 20, 1.5, 6);
        p.Background = Windows.UI.Color.FromArgb(255, 1, 2, 3);
        return p;
    }

    [Fact]
    public void AParagraphThatBeginsWithAnInlineTable_KeepsItsFormat()
    {
        SurvivesHtml(Doc(Formatted("x", Table()))); // control
        SurvivesHtml(Doc(Formatted(Table())));
        SurvivesHtml(Doc(P("above"), Formatted(Table(), "after", Table(), "end"), P("below")));
        SurvivesHtml(Doc(Formatted("above"), P(Table(), "after"), Formatted(Table()), Formatted(Table())));
        SurvivesHtml(Doc(Formatted(Table(), Picture(), "after")));
        SurvivesHtml(Doc(P(""), Formatted(Table()), P(""), Formatted("", Table(), "b"))); // a blank line above; an empty run first
    }

    [Fact]
    public void AParagraphInACellThatBeginsWithAnInlineTable_KeepsItsFormat()
    {
        var outer = new TableBlock(1, 1);
        outer.Cells[0][0].Blocks.Clear();
        outer.Cells[0][0].Blocks.Add(Formatted(Table(), "x"));
        outer.Cells[0][0].Blocks.Add(P("y"));
        var back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(Doc(outer)));
        back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(back));
        Assert.Equal(Shape(Doc(Formatted(Table(), "x"), P("y"))), Shape(Doc([.. back.Blocks.OfType<TableBlock>().Single().Cells[0][0].Blocks])));
    }

    // An empty <p> of a page, which is layout and no line, gives its format to nothing.
    [Fact]
    public void AnEmptyParagraphBeforeAnotherOnesTable_IsStillNothing()
        => Assert.Equal("a(Left,0,NaN,,0,0,False,None)|[table](Left,0,NaN,,0,0,False,None)", Shape(HtmlDocumentFormatter.ParseHtml(
            "<p>a</p><p style=\"text-align:center\"></p>\n<table data-are-inline=\"1\" data-are-opens=\"1\"><tr><td>t</td></tr></table>")));

    [Theory]
    [InlineData("<div><p>one</p><p>" + Img + " two</p></div>", "one|[picture] two")] // control
    [InlineData("<div><p>one</p>" + Img + " two</div>", "one|[picture] two")]
    [InlineData("<div><h2>one</h2>" + Img + " two</div>", "one|[picture] two")]
    [InlineData("<div><ul><li>one</li></ul>" + Img + " two</div>", "one|[picture] two")]
    [InlineData("<p>one</p>" + Img + Img, "one|[picture][picture]")]
    [InlineData("<div>one " + Img + " two</div>", "one [picture] two")] // control
    public void ASmallPictureAfterAParagraph_IsNoPartOfIt(string html, string want) => Assert.Equal(want, Texts(html));

    // The shapes this library wrote before its pictures said what they are (data-are-inline, 1.4): the picture of a line that
    // an inline table has cut stays on it, and the caption of a picture in a cell does not take the picture in.
    [Fact]
    public void AnOldFilesPictures_AreWhereTheyWere()
    {
        const string t = "<table data-are-inline=\"1\" border=\"1\"><tr>\n<td>t</td>\n</tr>\n</table>";
        Assert.Equal("a[table][picture]b", Texts($"<p style=\"text-align:left;\">a{t}{Img}b</p>\n"));
        Assert.Equal("[table][picture]b", Texts($"<p style=\"text-align:left;\">{t.Replace("inline=\"1\"", "inline=\"1\" data-are-opens=\"1\"")}{Img}b</p>\n"));
        Assert.Equal("a|[picture]b", Texts($"<p style=\"text-align:left;\">a</p>\n<p style=\"text-align:left;\">{Img}b</p>\n"));
        var cell = HtmlDocumentFormatter.ParseHtml($"<table><tr><td><p style=\"text-align:left;\">caption</p>{Img}<p style=\"text-align:left;\">under</p></td></tr></table>")
            .Blocks.OfType<TableBlock>().Single().Cells[0][0];
        Assert.Equal("caption|[picture]|under", string.Join("|", cell.Blocks.OfType<Paragraph>().Select(Text)));
    }

    [Theory]
    [InlineData("<p><span data-are-tag=\"k\">x y</span></p>")] // control
    [InlineData("<p><span data-are-tag=\"k\">x " + Img + " y</span></p>")]
    [InlineData("<p><span data-are-tag=\"k\"><b>x</b> <i>z</i><br>" + Img + " y</span></p>")]
    [InlineData("<p><b data-are-tag=\"k\"><i>x" + Img + "</i>y</b></p>")]
    [InlineData("<ul><li><span data-are-tag=\"k\">x " + Img + " y</span></li></ul>")]
    [InlineData("<span data-are-tag=\"k\">x " + Img + " y</span>")]
    public void ATaggedSpan_TagsItsText_WithAPictureInItToo(string html)
    {
        var runs = HtmlDocumentFormatter.ParseHtml(html).Blocks.OfType<Paragraph>().Single().Inlines.OfType<Run>().ToList();
        Assert.NotEmpty(runs);
        Assert.All(runs, r => Assert.Equal("k", r.Tag));
    }

    [Fact]
    public void ATaggedSpanWithAPicture_TagsNothingOutsideIt()
    {
        var p = HtmlDocumentFormatter.ParseHtml("<p>a<span data-are-tag=\"k\">b" + Img + "<i data-are-tag=\"m\">c" + Img + "</i>d</span>e</p>").Blocks.OfType<Paragraph>().Single();
        Assert.Equal("a:,b:k,c:m,d:k,e:", string.Join(",", p.Inlines.OfType<Run>().Select(r => $"{r.Text}:{r.Tag}")));
    }

    private const string GoogleDocs = "<b style=\"font-weight:normal;\"><p><span>one</span></p><p><span>two</span></p></b>";

    [Theory]
    [InlineData(GoogleDocs + "<br class=\"Apple-interchange-newline\">", "one|two")]
    [InlineData("<!--StartFragment-->" + GoogleDocs + "<br class=\"x Apple-interchange-newline\">\r\n<!--EndFragment-->", "one|two")]
    [InlineData("<div><p>one</p><br class=\"Apple-interchange-newline\"></div>\n", "one")]
    [InlineData("<p>one<br><br class=\"Apple-interchange-newline\"></p>", "one")]
    [InlineData("<p>one<br><b><br class=\"Apple-interchange-newline\"></b></p>", "one")]
    [InlineData("<p>one</p><br>", "one|")] // control: a blank line somebody made
    [InlineData("<ul><li>one<br class=\"Apple-interchange-newline\"></li></ul>", "one")] // control
    [InlineData("<br class=\"Apple-interchange-newline\"><p>two</p>", "|two")] // control: in front, it is where the copied text began
    public void TheMarkerABrowserPutsLast_IsNotABlankLine(string html, string want) => Assert.Equal(want, Texts(html));

    [Theory]
    [InlineData("<ul><li>text<ul><li>n</li></ul>after</li></ul>", "text\\nafter|n")]
    [InlineData("<ul><li>text<div><ul><li>n</li></ul></div>after</li></ul>", "text\\nafter|n")]
    [InlineData("<ul><li><div>text<ul><li>n</li></ul>after</div></li></ul>", "text\\nafter|n")]
    [InlineData("<ul><li>text<hr>after</li></ul>", "text\\nafter")]
    [InlineData("<ul><li>text<span><hr></span>after</li></ul>", "text\\nafter")]
    [InlineData("<ul><li>text<div></div>after</li></ul>", "text\\nafter")]
    [InlineData("<ul><li>text<br><ul><li>n</li></ul>after</li></ul>", "text\\nafter|n")]
    [InlineData("<ul><li>text\n<ul>\n<li>n</li>\n</ul>\n</li></ul>", "text|n")] // control
    [InlineData("<ul><li><ul><li>n</li></ul>after</li></ul>", "after|n")] // control
    [InlineData("<ul><li>text<div>\n <b> </b> </div>after</li></ul>", "text\\nafter")]
    [InlineData("<ul><li><div>text</div><b> </b>after</li></ul>", "text\\nafter")]
    [InlineData("<ul><li><div>text</div><span>af<b> </b></span>ter</li></ul>", "text\\naf ter")] // control
    [InlineData("<ul><li>text<b></b>after</li></ul>", "textafter")] // control
    [InlineData("<ul><li>text<ul><li>n</li></ul>after<table><tr><td>t</td></tr></table></li></ul>", "text\\nafter|TableBlock|n")]
    [InlineData("<ul><li>text<ul><li>n</li></ul>after<table data-are-inline=\"1\"><tr><td>t</td></tr></table></li></ul>", "text\\nafter[table]|n")]
    [InlineData("<ul><li><ul><li>n</li></ul>after<table data-are-inline=\"1\"><tr><td>t</td></tr></table></li></ul>", "after[table]|n")]
    [InlineData("<ul><li>text<div><div class=icon></div>after</div></li></ul>", "text\\nafter")]
    [InlineData("<ul><li>text<div><hr>after</div></li></ul>", "text\\nafter")]
    [InlineData("<ul><li>text<div></div></li></ul>", "text")] // control
    [InlineData("<ul><li>text<div></div><table><tr><td>t</td></tr></table></li></ul>", "text|TableBlock")]
    [InlineData("<ul><li>text<div></div><br>after</li></ul>", "text\\n\\nafter")]
    [InlineData("<ul><li>text<div></div><br><br></li></ul>", "text\\n\\n")]
    [InlineData("<ul><li>text<p></p><p>one</p><br><div></div></li></ul>", "text\\none\\n")]
    [InlineData("<ul><li>text<div><div></div></div><ul><li>n</li></ul></li></ul>", "text|n")] // control
    [InlineData("<ul><li>text<div><div>after</div></div></li></ul>", "text\\nafter")]
    [InlineData("<ul><li>text<div><p><span>after</span></p><p>end</p></div></li></ul>", "text\\nafter\\nend")]
    [InlineData("<ul><li>text<span><div>after</div></span></li></ul>", "text\\nafter")] // control
    [InlineData("<ul><li>text<div><br><div>after</div></div></li></ul>", "text\\n\\nafter")] // control: a blank line somebody made
    [InlineData("<ul><li>text<div><br></div><div>after</div></li></ul>", "text\\n\\nafter")] // control
    [InlineData("<ul><li>text<div>one</div><br></li></ul>", "text\\none\\n")] // control
    [InlineData("<ul><li>text<ul><li>n</li></ul><br></li><li>next</li></ul>", "text|n|next")]
    [InlineData("<ul><li>text<ul><li>n</li></ul><br>after</li></ul>", "text\\n\\nafter|n")]
    [InlineData("<ul><li>text<div><ul><li>n</li></ul></div><br></li><li>next</li></ul>", "text|n|next")]
    [InlineData("<ul><li>text<div><ul><li>n</li></ul><br></div></li><li>next</li></ul>", "text|n|next")]
    [InlineData("<ul><li>text<div><ul><li>n</li></ul><br></div>after</li></ul>", "text\\n\\nafter|n")]
    [InlineData("<ul><li>text<hr><br></li></ul>", "text\\n")] // a blank line under what is not there
    [InlineData("<ul><li>text<div></div><br></li></ul>", "text\\n")]
    public void WordsEitherSideOfAListOrARuleInAnItem_AreNotJoined(string html, string want) => Assert.Equal(want, Texts(html));

    [Fact]
    public void TheLastOfTwoDeclarationsOfOneCssProperty_Wins()
    {
        var run = FirstRun("<p><span style=\"font-size:10pt;color:red;font-weight:bold;font-family:Arial;background-color:lime;font-style:italic;text-decoration:underline;"
            + "FONT-SIZE : 14pt;Color:blue;font-weight:normal;font-family:Consolas;background:yellow;font-style:normal;text-decoration:line-through\">x</span></p>");
        Assert.Equal((14.0, Microsoft.UI.Colors.Blue, "Consolas", Microsoft.UI.Colors.Yellow), (run.FontSize, run.Foreground!.Value, run.FontFamily, run.Background!.Value));
        Assert.Equal((false, FontStyle.Normal, TextDecorationFlags.Strikethrough), (run.FontWeight.Weight >= 600, run.FontStyle, run.TextDecorations));
        var p = HtmlDocumentFormatter.ParseHtml("<p style=\"text-align:right;margin-left:10px;line-height:120%;text-align:center;margin-left:30px;line-height:150%\">x</p>").Blocks.OfType<Paragraph>().Single();
        Assert.Equal((TextAlignment.Center, 30.0, 1.5), (p.TextAlignment, p.Indent, p.LineSpacing));
    }

    [Theory]
    [InlineData("color:red !important;color:blue", "#FFFF0000")]
    [InlineData("color:red!IMPORTANT;color:blue ! important", "#FF0000FF")]
    [InlineData("color:blue;color:red !important;color:lime", "#FFFF0000")]
    [InlineData("color:red;color:var(--ink, blue)", "#FFFF0000")] // a value nothing here reads, after one for those that do not
    [InlineData("color:red;color:nosuchcolour", "#FFFF0000")]
    [InlineData("color:red;color:oklch(0.5 0.1 100)", "#FFFF0000")]
    [InlineData("color:red;color:transparent", "#FFFF0000")] // text painted by its background
    [InlineData("color:red;font-family:'a;color:blue'", "#FFFF0000")] // the second is in a name
    [InlineData("color:red;border-color:blue;--color:blue", "#FFFF0000")] // control
    public void OfTwoCssDeclarations_TheOneABrowserTakesIsRead(string style, string want)
        => Assert.Equal(want, FirstRun($"<p><span style=\"{style}\">x</span></p>").Foreground!.Value.ToString());

    // The value in front is there for a reader that does not know the one after it.
    [Theory]
    [InlineData("background-color:yellow;background-color:oklch(0.9 0.1 100)")]
    [InlineData("background:yellow;background:color-mix(in srgb, red, blue)")]
    [InlineData("background:yellow;background:linear-gradient(rgb(1,2,3), rgb(4,5,6))")]
    [InlineData("background:red;background:rgb(255, 255, 0)")] // control
    [InlineData("background:red;background:yellow url(data:image/svg+xml,scale(2))")]
    public void AFillAnOldBrowserIsGiven_IsRead(string style)
        => Assert.Equal(Microsoft.UI.Colors.Yellow, FirstRun($"<p><span style=\"{style}\">x</span></p>").Background);

    [Theory]
    [InlineData("font-size:16px;font-size:2vw", 12)]
    [InlineData("font-size:16px;font-size:1.2ch", 12)]
    [InlineData("font-size:16px;font-size:clamp(1rem, 2vw, 3rem)", 12)]
    [InlineData("font-size:16px;font-size:200%", 20)] // control
    [InlineData("font-size:16px;font-size:.5in", 36)] // control
    [InlineData("font-size:16px;font-size:large", 13.5)] // control
    public void ASizeAnOldBrowserIsGiven_IsRead(string style, double want)
        => Assert.Equal(want, FirstRun($"<p><span style=\"{style}\">x</span></p>").FontSize, 3);

    [Theory]
    [InlineData("width:200px;width:50%", 200)]
    [InlineData("width:200px;width:fit-content", 200)]
    [InlineData("width:200px;width:-webkit-fill-available", 200)]
    [InlineData("width:200px;width:150pt", 200)] // control: 200 px
    [InlineData("width:20px;width:200px", 200)] // control
    public void AWidthAnOldBrowserIsGiven_IsRead(string style, double want)
        => Assert.Equal(want, HtmlDocumentFormatter.ParseHtml($"<table><tr><td style=\"{style}\">x</td></tr></table>").Blocks.OfType<TableBlock>().Single().ColumnWidths[0], 1);

    [Theory]
    [InlineData("margin-left:40px;margin-left:5%", 40, 1.6)]
    [InlineData("margin-left:4px;margin-left:30pt", 40, 1.6)] // control
    [InlineData("margin-left:40px;line-height:1.5;line-height:20pt", 40, 1.5)]
    public void AnIndentAnOldBrowserIsGiven_IsRead(string style, double indent, double spacing)
    {
        var p = HtmlDocumentFormatter.ParseHtml($"<p style=\"{style}\">x</p>").Blocks.OfType<Paragraph>().Single();
        Assert.Equal((indent, spacing), (Math.Round(p.Indent, 3), double.IsNaN(p.LineSpacing) || p.LineSpacing == 0 ? 1.6 : p.LineSpacing));
    }

    [Theory]
    [InlineData("display:none;display:-webkit-box", "a|b")]
    [InlineData("display:none;display:var(--d)", "a|b")]
    [InlineData("display:none;display:block", "a|b")] // control
    [InlineData("display:-webkit-box;display:none", "a")] // control
    public void TextShownByTheLastDisplay_IsKept(string style, string want) => Assert.Equal(want, Texts($"<div>a</div><div style=\"{style}\">b</div>"));

    [Theory]
    [InlineData("background-color:yellow;background:none")]
    [InlineData("background:yellow;background-color:transparent")]
    public void AFillTakenOffAgain_IsNone(string style) => Assert.Null(FirstRun($"<p><span style=\"{style}\">x</span></p>").Background);

    [Theory]
    [InlineData("text-decoration:underline;text-decoration-line:none")]
    [InlineData("text-decoration-line:underline;text-decoration:none")]
    public void ALineTakenOffAgain_IsNone(string style) => Assert.Equal(TextDecorationFlags.None, FirstRun($"<p><span style=\"{style}\">x</span></p>").TextDecorations);

    // The style goes back into the source, where an entity's own characters are written as entities.
    [Fact]
    public void AStyleThatNamesAnEntity_IsReadOnce()
    {
        static string? Family(string rest) => FirstRun($"<p><span style=\"font-family:'A&amp;amp;B';{rest}\">x</span></p>").FontFamily;
        Assert.Equal(Family("color:red"), Family("color:red;color:blue"));
    }

    [Fact]
    public void AStyleWithEntitiesAndTwoDeclarations_KeepsBoth()
    {
        var run = FirstRun("<p><span style=\"font-family:&quot;A &amp; B&quot;;color:red;color:blue\">x</span></p>");
        Assert.Equal(("A & B", Microsoft.UI.Colors.Blue), (run.FontFamily, run.Foreground!.Value));
        Assert.Equal("shown", Texts("<p>shown</p><p style=\"display:block;display:none\">hidden</p><p style=\"display:none !important;display:block\">hidden</p>"));
        Assert.Equal("shown", Texts("<p style=\"display:none;display:block\">shown</p>"));
    }

    [Fact]
    public void TwoSpacesSplitOverTwoRuns_SurviveOurHtml()
    {
        SurvivesHtml(Doc(P("a ", " b")));
        SurvivesHtml(Doc(P("a ", "", "  b ", " ", " c")));
        SurvivesHtml(Doc(P("a ", " ", " b"), P("a", " b"), P("a ", "b")));
        var cell = new TableBlock(1, 1);
        cell.Cells[0][0].Blocks.Clear();
        cell.Cells[0][0].Blocks.Add(P("a ", " b"));
        var back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(Doc(cell)));
        Assert.Equal("a  b", Text(back.Blocks.OfType<TableBlock>().Single().Cells[0][0].Para));
        // A browser folds them however the runs are formatted.
        Assert.Contains("a </b>&nbsp;b", HtmlDocumentFormatter.ToHtml(Doc(P(new Run { Text = "a ", FontWeight = FontWeightsBold }, " b"))));
        Assert.Contains(">a b c<", HtmlDocumentFormatter.ToHtml(Doc(P("a ", "b", " c")))); // control: nothing else changes
    }

    private static FontWeight FontWeightsBold => new() { Weight = 700 };

    // ---- oblique, in every format ----

    [Fact]
    public void ObliqueText_IsSavedAsItalic()
    {
        var d = Doc(P(new Run { Text = "x", FontStyle = FontStyle.Oblique }));
        static Run One(FlowDocument of) => of.Blocks.OfType<Paragraph>().First().Inlines.OfType<Run>().First();
        Assert.Equal(FontStyle.Italic, One(DocumentSerializer.Deserialize(DocumentSerializer.Serialize(d))!).FontStyle);
        Assert.Equal(FontStyle.Italic, One(HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(d))).FontStyle);
        Assert.Equal(FontStyle.Italic, One(RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(d))).FontStyle);
        // No field of its own: what an italic run is written as.
        Assert.Equal(DocumentSerializer.Serialize(Doc(P(new Run { Text = "x", FontStyle = FontStyle.Italic }))), DocumentSerializer.Serialize(d));
    }

    // ---- RTF ----

    private static IEnumerable<Paragraph> Rtf(string rtf) => RtfDocumentFormatter.Parse(rtf).Blocks.OfType<Paragraph>();
    private static string? Address(string rtf) => Rtf(rtf).First().Inlines.OfType<Run>().First().NavigateUri;
    private static string Link(string instruction) => @"{\rtf1\ansi{\field{\*\fldinst{" + instruction + @"}}{\fldrslt x}}\par}";

    [Fact]
    public void AFilePathLink_IsWrittenAsWordReadsIt()
    {
        string Written(string uri) => RtfDocumentFormatter.Write(Doc(P(new Run { Text = "x", NavigateUri = uri })));
        Assert.Contains(@"HYPERLINK ""C:\\\\docs\\\\a.docx""", Written(@"C:\docs\a.docx"));
        Assert.Contains(@"HYPERLINK ""\\\\\\\\server\\\\share\\\\a.docx""", Written(@"\\server\share\a.docx"));
        Assert.Contains(@"HYPERLINK ""https://x/a?b=c""", Written("https://x/a?b=c")); // control
        foreach (var uri in new[] { @"C:\docs\a.docx", @"\\server\share\a.docx", @"\\server", @"\foo", @"\foo\bar", @"C:\docs\", @"C:\a\\b", "https://x/\uD55C", @"file:///C:/a b.docx" })
            Assert.Equal(uri, Address(RtfDocumentFormatter.Write(RtfDocumentFormatter.Parse(Written(uri)))));
    }

    [Theory]
    [InlineData(@"HYPERLINK ""C:\\\\docs\\\\a.docx""", @"C:\docs\a.docx")] // Word, RichEdit
    [InlineData(@"HYPERLINK ""\\\\\\\\server\\\\share\\\\a.docx""", @"\\server\share\a.docx")]
    [InlineData(@"HYPERLINK C:\\\\docs\\\\a.docx \\o ""tip""", @"C:\docs\a.docx")]
    [InlineData(@"HYPERLINK ""C:\\\\a.docx"" \\l ""mark""", @"C:\a.docx#mark")]
    [InlineData(@"HYPERLINK ""C:\\docs\\a.docx""", @"C:\docs\a.docx")] // control: as this editor wrote it up to 1.4.1
    [InlineData(@"HYPERLINK ""\\\\server\\share\\a.docx""", @"\\server\share\a.docx")] // control
    [InlineData(@"HYPERLINK ""\\\\server/share/a.docx""", @"\\server/share/a.docx")] // control
    [InlineData(@"HYPERLINK ""\\foo""", @"\foo")] // control
    [InlineData(@"HYPERLINK ""https://x/a""", "https://x/a")] // control
    public void AFilePathLink_IsReadHoweverItWasWritten(string instruction, string want) => Assert.Equal(want, Address(Link(instruction)));

    [Theory]
    [InlineData(@"HYPERLINK ""https://x/\f7\'c7\'d1""")]
    [InlineData(@"HYPERLINK ""https://x/{\f7\'c7\'d1}""")]
    [InlineData(@"\f7 HYPERLINK ""https://x/\'c7\'d1\plain """)]
    [InlineData(@"HYPERLINK ""https://x/\u54620?""")] // control
    public void ALinkAddress_IsReadInTheCharacterSetOfItsFont(string instruction)
        => Assert.Equal("https://x/\uD55C", Address(Link(instruction).Replace(@"\ansi{", @"\ansi\ansicpg1252{\fonttbl{\f0 Arial;}{\f7\fcharset129 Batang;}}{")));

    [Theory]
    [InlineData("Arial")] // control
    [InlineData("{x} Sans")]
    [InlineData(@"A\B")]
    [InlineData(@"\")]
    [InlineData("바탕 {가}")]
    public void AFontNameWithBraces_SurvivesOurRtf(string family)
    {
        var d = Doc(P(new Run { Text = "a", FontFamily = family }));
        for (int i = 0; i < 2; i++) d = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(d));
        Assert.Equal((family, "a"), (d.Blocks.OfType<Paragraph>().First().Inlines.OfType<Run>().First().FontFamily, Text(d.Blocks.OfType<Paragraph>().First())));
    }

    private static string Cell(TableCell c) => string.Join("|", c.Blocks.Select(b => b is Paragraph p ? Text(p).Replace("\n", "\\n")
        : b is TableBlock t ? "(" + string.Join(",", t.LogicalCells().Select(x => Cell(x.cell))) + ")" : b.GetType().Name));

    private static string Tables(string body) => string.Join("/", RtfDocumentFormatter.Parse(@"{\rtf1\ansi" + body + "}").Blocks.Select(b => b is TableBlock t
        ? "(" + string.Join(",", t.LogicalCells().Select(x => Cell(x.cell))) + ")" : Text((Paragraph)b)));

    private static string Box(string inside) => @"{\shp{\*\shpinst{\shptxt" + inside + "}}}";
    private const string Row = @"\trowd\cellx3000\cellx6000\pard\intbl ";
    private const string BoxTable = @"\trowd\cellx900\pard\intbl T\cell\row\pard box\par";

    [Theory]
    [InlineData(BoxTable, "a b|(T)|box")]
    [InlineData(@"\pard box\par", "a b|box")]
    [InlineData(@"\pard\qc box\par two\par", "a b|box|two")]
    [InlineData("", "a b")]
    public void ATextBoxAnchoredInACell_LeavesTheTableWhole(string box, string want)
    {
        Assert.Equal($"({want},c)/x", Tables(Row + "a" + Box(box) + @" b\cell c\cell\row\pard x\par"));
        Assert.Equal($"({want.Replace("a b|", "").Replace("a b", "")}{(box == "" ? "" : "|")}a b,c)/x".Replace("(|", "("),
            Tables(Row + Box(box) + @"a b\cell c\cell\row\pard x\par"));
    }

    [Fact]
    public void ATextBoxInACell_KeepsTheCellsFormatAndEveryWord()
    {
        var d = RtfDocumentFormatter.Parse(@"{\rtf1\ansi" + Row + @"\qc a" + Box(@"\pard\ql box" + Box(@"\pard inner\par") + @" more\par") + @" b\par next\cell c\cell\row"
            + Row + @"d\cell" + Box(BoxTable) + @"e\cell\row\pard x\par}");
        var t = d.Blocks.OfType<TableBlock>().Single();
        Assert.Equal((2, 2), (t.Rows, t.Columns));
        Assert.Equal(("d", "(T)|box|e"), (Cell(t.Cells[1][0]), Cell(t.Cells[1][1])));
        Assert.Equal(TextAlignment.Center, t.Cells[0][0].Blocks.OfType<Paragraph>().First().TextAlignment);
        foreach (var word in new[] { "a b", "box", "inner", "more", "next" }) Assert.Contains(word, Cell(t.Cells[0][0]));
        Assert.Equal("x", Text(d.Blocks.OfType<Paragraph>().Last()));
    }

    // In a nested cell, with a box in the box, a note in it, and a file that ends inside one.
    [Fact]
    public void TextBoxesAnywhereInATable_LoseNothing()
    {
        string nested = Row + @"o\pard\intbl\itap2 n" + Box(BoxTable) + @" m\nestcell{\*\nesttableprops\trowd\cellx900\nestrow}\pard\intbl\itap1 p\cell c\cell\row\pard x\par";
        Assert.Equal("(o|(n m|(T)|box)|p,c)/x", Tables(nested));
        string inBox = Row + "a" + Box(@"\trowd\cellx900\pard\intbl T" + Box(BoxTable.Replace("T", "U").Replace("box", "deep")) + @"\cell\row\pard box\par") + @" b\cell c\cell\row\pard x\par";
        Assert.Equal("(a b|(T|(U)|deep)|box,c)/x", Tables(inBox));
        Assert.Contains("[1] note", Tables(Row + "a" + Box(@"\pard box\chftn{\footnote\chftn  note\par}\par") + @" b\cell c\cell\row\pard x\par"));
        Assert.False(RtfDocumentFormatter.TryParse(@"{\rtf1\ansi" + Row + @"a{\shp{\*\shpinst{\shptxt\pard box", out _, out _));
        Assert.Contains("box", Tables(Row + @"a{\shp{\*\shpinst{\shptxt\pard box"));
    }

    // Boxes in the cells of boxes: each is one more round of the reader's recursion, and of the renderer's.
    [Fact]
    public void ManyTextBoxesInOneAnother_AreReadInTime()
    {
        const int depth = 20_000;
        var sb = new StringBuilder(@"{\rtf1\ansi ");
        for (int i = 0; i < depth; i++) sb.Append(@"\trowd\cellx900\pard\intbl w{\shp{\shptxt ");
        for (int i = 0; i < depth; i++) sb.Append("}}");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var d = RtfDocumentFormatter.Parse(sb.Append(@"\cell\row\pard x\par}").ToString());
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"{watch.Elapsed}");
        Assert.True(TableNesting.Height(d.Blocks) <= TableNesting.Max);
    }

    [Fact]
    public void ABoxInADeepTable_IsNoDeeperThanAnyTable()
    {
        const int levels = 20;
        string start = @"\trowd\cellx900\pard\intbl one", end = @"\cell\row\pard\par";
        for (int i = 2; i <= levels; i++)
        {
            start += $@"\pard\intbl\itap{i} t{i}";
            end = $@"\nestcell{{\*\nesttableprops\trowd\cellx900\nestrow}}\pard\intbl\itap{i - 1} e{i}" + end;
        }
        var d = RtfDocumentFormatter.Parse(@"{\rtf1\ansi" + start + Box(start + end) + end + "}");
        Assert.Equal(TableNesting.Max, TableNesting.Height(d.Blocks));
        string all = string.Join("/", d.Blocks.Select(b => b is TableBlock t ? string.Join(",", t.LogicalCells().Select(x => Cell(x.cell))) : ""));
        for (int i = 2; i <= levels; i++) Assert.Equal((3, 3), (all.Split($"t{i}").Length + (i == 2 ? -2 : 0), all.Split($"e{i}").Length + (i == 2 ? -2 : 0)));
    }
}
