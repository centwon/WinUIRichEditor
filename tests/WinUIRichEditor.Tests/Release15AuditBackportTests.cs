using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.UI.Xaml;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>What upstream's audit before 1.5.0 found that this control had too (upstream docs/audit-2026-12-25.md, numbers 1,
/// 2, 4, 9, 16 and 17). Every test here failed on the code before it, except the rows and asserts marked "control".</summary>
public class Release15AuditBackportTests
{
    static Release15AuditBackportTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private const string Img = "<img width=20 height=20 src=\"data:image/png;base64,"
        + "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==\">";

    private static string Text(Paragraph p) => string.Concat(p.Inlines.Select(i => i switch
    {
        Run r => r.Text,
        InlineTable => "[table]",
        _ => "[picture]",
    }));

    private static string Shape(FlowDocument d) => string.Join("|", d.Blocks.Select(b => b is Paragraph p
        ? $"{Text(p)}({p.TextAlignment},{p.Indent},{p.ListType})".Replace("\n", "\\n") : b.GetType().Name));

    private static string Texts(string html)
        => string.Join("|", HtmlDocumentFormatter.ParseHtml(html).Blocks.OfType<Paragraph>().Select(Text));

    private static Paragraph P(params object[] parts)
    {
        var p = new Paragraph();
        foreach (var x in parts) p.Inlines.Add(x is string s ? new Run { Text = s } : (Inline)x);
        return p;
    }

    private static InlineTable Table() => new() { Table = new TableBlock(1, 1) };

    private static FlowDocument Doc(params Block[] blocks)
    {
        var d = new FlowDocument();
        d.Blocks.Clear();
        foreach (var b in blocks) { b.Parent = d; d.Blocks.Add(b); }
        return d;
    }

    // Twice over: a separator that becomes content shows on the second round only.
    private static void Survives(Paragraph p)
    {
        var d = Doc(p);
        string before = Shape(d);
        for (int i = 0; i < 2; i++)
        {
            d = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(d));
            Assert.Equal(before, Shape(d));
        }
    }

    // ---- HTML -------------------------------------------------------------------------------------------------

    // A web menu: the list under an item is wrapped in a <div> or a <span>, and all of it was dropped.
    [Theory]
    [InlineData("<ul><li><p>text</p><ul><li>nested</li></ul></li></ul>")] // control
    [InlineData("<ul><li><div>text<ul><li>nested</li></ul></div></li></ul>")]
    [InlineData("<ul><li><span>text</span><div><ul><li>nested</li></ul></div></li></ul>")]
    [InlineData("<ul><li><span>text<ul><li>nested</li></ul></span></li></ul>")]
    public void AListInsideAnElementOfAnItem_IsRead(string html)
    {
        var items = HtmlDocumentFormatter.ParseHtml(html).Blocks.OfType<Paragraph>().Select(p => (Text(p), p.ListType, p.ListLevel));
        Assert.Equal(new[] { ("text", ListKind.Bullet, 0), ("nested", ListKind.Bullet, 1) }, items);
    }

    [Fact]
    public void ABreakBeforeAnInlineTable_SurvivesOurHtml()
    {
        Survives(P("a\n", Table(), "b"));
        Survives(P("\n", Table()));
        Survives(P("a", Table(), "\n", Table(), "b"));
        var picture = new InlineImage { Width = 20, Height = 20 };
        picture.SetImageData(Convert.FromBase64String(Img.Split(',')[1].Split('"')[0]), "image/png");
        Survives(P("a", picture, "b\n", Table(), "c"));
    }

    // Control: the <br> before a table that opens a paragraph of its own, or is a page's block, still ends that line.
    [Fact]
    public void ABreakBeforeTheParagraphOfAnInlineTable_IsRead()
    {
        Assert.Equal("a\n|[table]b", Texts(HtmlDocumentFormatter.ToHtml(Doc(P("a\n"), P(Table(), "b")))));
        Assert.Equal("a", Texts("<p>a<br></p><table><tr><td>x</td></tr></table>"));
        Assert.Equal("a|[table]", Texts("<p>a<br></p><table data-are-inline=1 data-are-opens=1><tr><td>x</td></tr></table>"));
    }

    [Fact]
    public void TheClosingBreakOfAListItemWithAnInlineTable_SurvivesOurHtml()
    {
        var p = P("a", Table(), "\n");
        p.ListType = ListKind.Bullet;
        Survives(p);
        p.Inlines.Add(new Run { Text = "b" });
        Survives(p);
        Assert.Equal("a", Texts("<ul><li>a<br></li></ul>")); // control
    }

    // ---- RTF --------------------------------------------------------------------------------------------------

    private static IEnumerable<Paragraph> Paragraphs(string rtf) => RtfDocumentFormatter.Parse(rtf).Blocks.OfType<Paragraph>();

    private static string WithFont(string text, string family)
        => RtfDocumentFormatter.Write(Doc(new Paragraph { Inlines = { new Run { Text = text, FontFamily = family } } }));

    // Word 16 reads \uN? in the font table as "바?" and shows the text in the theme's font; RichEdit (WordPad) puts the names
    // into the text. In the bytes of the font's own character set both read them. Our own reader undoes the writer's
    // mistake, so what other programs need is asserted on the bytes.
    [Fact]
    public void AHangulFontName_IsWrittenAsWordReadsIt()
    {
        var rtf = WithFont("a", "바탕");
        var fonts = rtf[rtf.IndexOf(@"{\fonttbl")..rtf.IndexOf(@"{\colortbl")];
        Assert.DoesNotContain(@"\u-17388?", fonts);
        Assert.Contains(@"\fcharset129", fonts);
        Assert.Contains(@"\'b9\'d9\'c5\'c1", fonts.ToLowerInvariant());
    }

    [Theory]
    [InlineData("맑은 고딕", true)]
    [InlineData("HY헤드라인M", true)]
    [InlineData("똠방각하 A", true)] // letters whose second byte is an ASCII one
    [InlineData("Malgun Gothic", false)] // control, as the two below
    [InlineData("微软雅黑", false)] // no bytes in the Korean set: as before
    [InlineData("바탕 é", false)]
    public void AFontName_SurvivesOurRtf(string family, bool inBytes)
    {
        var rtf = WithFont("가a", family);
        Assert.Equal(inBytes, rtf.Contains(@"\fcharset129"));
        var run = Paragraphs(rtf).First().Inlines.OfType<Run>().First();
        Assert.Equal(("가a", family), (run.Text, run.FontFamily));
    }

    // Control: the files written up to 1.4.1.
    [Fact]
    public void AFontNameWrittenAsItWas_IsStillRead()
    {
        const string rtf = @"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\fnil Default;}{\f1\fnil \u-17388?\u-12075?;}}{\colortbl;}\pard {\f1\fs20 a}\par}";
        Assert.Equal("바탕", Paragraphs(rtf).First().Inlines.OfType<Run>().First().FontFamily);
    }

    [Fact]
    public void AFootnoteOfAHangulFile_HasTheLineSpacingItsBodyHas()
    {
        const string rtf = @"{\rtf1\ansi\ansicpg949\kis94\deff0{\fonttbl{\f0 Arial;}}\pard\sl384\slmult1 body\chftn"
            + @"{\footnote\pard\sl384\slmult1 \chftn  note\par}\par}";
        var ps = Paragraphs(rtf).ToList();
        Assert.Equal(1.6, ps.First(p => Text(p).Contains("body")).LineSpacing); // control
        Assert.Equal(1.6, ps.First(p => Text(p).Contains("note")).LineSpacing);
    }

    // ---- editing ----------------------------------------------------------------------------------------------

    // Shift+Down from the start of a line is how one takes a line; nothing of its paragraph is left, yet the paragraph below
    // took its format. (Two lines that both keep text keep the first one's: that is decided.)
    [Theory]
    [InlineData("heading", false)]
    [InlineData("heading", true)]
    [InlineData("list", false)]
    [InlineData("centered", false)]
    public void DeletingTheWholeLineAbove_KeepsTheFormatBelow(string kind, bool blank)
    {
        var next = P("Title");
        if (kind == "heading") next.HeadingLevel = 1;
        else if (kind == "list") next.ListType = ListKind.Bullet;
        else next.TextAlignment = TextAlignment.Center;
        var line = P(blank ? "" : "line");
        line.Background = Windows.UI.Color.FromArgb(255, 1, 2, 3); // its own goes with it
        var d = Doc(P("a"), line, next, P("z"));
        new TextRange(new TextPointer(line, 0), new TextPointer(next, 0)).Delete();
        Assert.Equal("a|Title|z", string.Join("|", d.Blocks.OfType<Paragraph>().Select(Text)));
        var kept = (Paragraph)d.Blocks[1];
        Assert.Equal(kind switch { "heading" => (1, ListKind.None, TextAlignment.Left), "list" => (0, ListKind.Bullet, TextAlignment.Left),
            _ => (0, ListKind.None, TextAlignment.Center) }, (kept.HeadingLevel, kept.ListType, kept.TextAlignment));
        Assert.Null(kept.Background);
    }

    // Control: with text left on both sides, the first one's format.
    [Fact]
    public void DeletingAcrossTwoLinesOfText_KeepsTheFirstOnesFormat()
    {
        var first = P("first");
        first.HeadingLevel = 2;
        var second = P("second");
        second.TextAlignment = TextAlignment.Right;
        var d = Doc(first, second);
        new TextRange(new TextPointer(first, 2), new TextPointer(second, 3)).Delete();
        var kept = Assert.IsType<Paragraph>(Assert.Single(d.Blocks));
        Assert.Equal(("fiond", 2, TextAlignment.Left), (Text(kept), kept.HeadingLevel, kept.TextAlignment));
    }
}
