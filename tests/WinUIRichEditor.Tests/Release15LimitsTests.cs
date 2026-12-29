using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Microsoft.UI.Xaml;
using Windows.UI.Text;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

// What a file may cost stays in proportion to its size (fixed in 1.5.0, from AvaloniaRichEditor's audit of 2026-12-25). The
// limits are far over what the reader takes now and far under what it took.
public class Release15LimitsTests
{
    private static string Repeat(string s, int times) => new StringBuilder(s.Length * times).Insert(0, s, times).ToString();

    // Over the time it is read again, up to three times: a machine that stands still for a while is no defect, and a reader
    // that is slow is slow every time.
    private static T Within<T>(double seconds, Func<T> read)
    {
        for (int tries = 1; ; tries++)
        {
            var watch = Stopwatch.StartNew();
            var result = read();
            double took = watch.Elapsed.TotalSeconds;
            if (took > seconds && tries < 3) continue;
            Assert.InRange(took, 0, seconds);
            return result;
        }
    }

    private static Run FirstRun(string html) => HtmlDocumentFormatter.ParseHtml(html).Blocks.OfType<Paragraph>().First().Inlines.OfType<Run>().First();

    [Fact]
    public void ALongStyle_IsReadInOneGo()
    {
        string style = Repeat("text-decoration", 300_000);
        var run = Within(8, () => FirstRun($"<p><span style=\"{style};font-style:italic\">x</span></p>"));
        Assert.Equal(("x", FontStyle.Italic), (run.Text, run.FontStyle));
        Assert.False(run.TextDecorations.HasFlag(TextDecorationFlags.Underline));
    }

    // Which declarations name a line, as before.
    [Theory]
    [InlineData("text-decoration:underline", true, false)]
    [InlineData("color:red; text-decoration : line-through ;x:y", false, true)]
    [InlineData("TEXT-DECORATION-LINE:Underline Line-Through", true, true)]
    [InlineData("text-decoration:none;text-decoration:underline", true, false)]
    [InlineData("text-decoration:none;x:underline", false, false)]
    [InlineData("mso-text-decoration:underline", false, false)]
    [InlineData("text-underline:single", false, false)]
    public void ATextDecoration_IsRead(string style, bool underline, bool strike)
    {
        var run = FirstRun($"<p><span style=\"{style}\">x</span></p>");
        Assert.Equal((underline, strike), (run.TextDecorations.HasFlag(TextDecorationFlags.Underline),
            run.TextDecorations.HasFlag(TextDecorationFlags.Strikethrough)));
    }

    // One element's style, and many things in the element.
    [Theory]
    [InlineData("a paragraph")]
    [InlineData("a span")]
    [InlineData("a row")]
    public void ALongStyle_IsReadOnce(string of)
    {
        string style = Repeat(of == "a span" ? "white-space;" : "a:b;", of == "a span" ? 25_000 : 150_000);
        const string picture = "a<img data-are-block=1 width=99 height=99 src='data:image/png;base64,"
            + "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=='>";
        string html = of switch
        {
            "a paragraph" => $"<p style=\"{style}text-align:center\">{Repeat(picture, 4_000)}</p>",
            "a span" => $"<p><span style=\"{style}white-space:pre\">{Repeat("a  b<b>c</b>", 20_000)}</span></p>",
            _ => $"<table>{Repeat($"<tr style=\"{style}text-align:center\">{Repeat("<td>a</td>", 1_000)}</tr>", 2)}</table>",
        };
        var doc = Within(12, () => HtmlDocumentFormatter.ParseHtml(html));
        if (of == "a paragraph")
            Assert.All(doc.Blocks.OfType<Paragraph>(), p => Assert.Equal(TextAlignment.Center, p.TextAlignment));
        else if (of == "a span") Assert.StartsWith("a  b", ((Run)((Paragraph)doc.Blocks[0]).Inlines[0]).Text);
        else Assert.Equal(TextAlignment.Center, doc.Blocks.OfType<TableBlock>().Single().Cells[1][999].Para.TextAlignment);
    }

    [Fact]
    public void MergesOverMerges_ArePlacedInOneGo()
    {
        var html = new StringBuilder("<table>");
        for (int r = 0; r < 990; r++) html.Append($"<tr><td colspan={998 - r}><td colspan=1000 rowspan=100000>");
        Within(20, () => HtmlDocumentFormatter.ParseHtml(html.Append(Repeat("<tr>", 12_000)).Append("</table>").ToString()));
    }

    // Where the cells of overlapping merges stand, as before.
    [Fact]
    public void MergedCells_StandWhereTheyDid()
    {
        const string html = "<table><tr><td rowspan=3>a<td colspan=2>b<td>c<tr><td>d<td rowspan=2 colspan=2>e<tr><td>f<tr><td colspan=3>g<td>h</table>";
        var table = HtmlDocumentFormatter.ParseHtml(html).Blocks.OfType<TableBlock>().Single();
        Assert.Equal("a0,0 1x3|b0,1 2x1|c0,3 1x1|d1,1 1x1|e1,2 2x2|f2,1 1x1|g3,0 3x1|h3,3 1x1", string.Join("|", table.LogicalCells().Select(x =>
            $"{((Run)x.cell.Para.Inlines[0]).Text}{x.r},{x.c} {table.SpanOf(x.r, x.c).cs}x{table.SpanOf(x.r, x.c).rs}")));
    }

    [Fact]
    public void AFooterOfManyPageCounts_IsReadInOneGo()
    {
        string rtf = @"{\rtf1\ansi{\footer\pard {\field{\*\fldinst PAGE}{\fldrslt 1}}"
            + Repeat(@"abcd{\field{\*\fldinst NUMPAGES}{\fldrslt 1}}", 60_000) + @"\par}\pard a\par}";
        Assert.StartsWith("abcdabcd", Within(8, () => RtfDocumentFormatter.Parse(rtf)).PageSetup!.Footer);
    }

    [Fact]
    public void ALineOfManyRunsAfterAnInlineTable_IsReadInOneGo()
    {
        string rtf = @"{\rtf1\ansi\pard a\par{\*\arinline}\trowd\cellx3000\pard\intbl a\cell\row\pard\plain\pard "
            + Repeat(@"{\b a}{\i b}", 250_000) + @"\par}";
        var line = Within(12, () => RtfDocumentFormatter.Parse(rtf)).Blocks.OfType<Paragraph>().First();
        Assert.Equal(500_002, line.Inlines.Count);
        Assert.IsType<InlineTable>(line.Inlines[1]);
        Assert.All(line.Inlines.Skip(1), i => Assert.Same(line, i.Parent));
    }
}
