using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

// What a page costs goes by its length, however deep it nests (fixed in 1.5.0). The four on nesting in AvaloniaRichEditor's
// Audit20261225LimitsTests, and what this repository adds to them.
public class Release15NestingTests
{
    private const int Max = HtmlDocumentFormatter.MaxParseDepth;

    private static string Repeat(string s, int times) => new StringBuilder(s.Length * times).Insert(0, s, times).ToString();

    // On a stack as large as a window's thread has: what overflows it ends the process. Over the time it is read again, up to
    // three times: a machine that stands still for a while is no defect, and a reader that is slow is slow every time.
    private static FlowDocument Read(string html, double seconds = 30)
    {
        for (int tries = 1; ; tries++)
        {
            FlowDocument? doc = null; Exception? failed = null;
            var watch = Stopwatch.StartNew();
            var thread = new Thread(() => { try { doc = HtmlDocumentFormatter.ParseHtml(html, false, false); } catch (Exception ex) { failed = ex; } }, 1 << 20);
            thread.Start(); thread.Join();
            double took = watch.Elapsed.TotalSeconds;
            Assert.Null(failed);
            if (took > seconds && tries < 3) continue;
            Assert.InRange(took, 0, seconds);
            return doc!;
        }
    }

    private static string TextOf(FlowDocument doc) => string.Concat(BlockWalk.Paragraphs(doc.Blocks).SelectMany(p => p.Inlines.OfType<Run>()).Select(r => r.Text));

    private static string TextOf(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));

    // The parser's own time and stack went by how deep the page nests: every node it adds is announced to every element around
    // it, and closing the outermost one goes down through all of them.
    [Theory]
    [InlineData("<ul><li>", 20_000, "x")]
    [InlineData("<p><b>x", 10_000, "")]
    [InlineData("<table><tr><td>", 20_000, "x")]
    [InlineData("<div>", 20_000, "x</td></tr></table>", "<table><tr><td>")]
    [InlineData("<div>", 200_000, "x")]
    public void APageThatOnlyNests_IsReadByItsLength(string tags, int times, string end, string start = "")
    {
        var doc = Read(start + Repeat(tags, times) + end, 5);
        Assert.Equal((tags.EndsWith('x') ? times : 0) + (end.StartsWith('x') ? 1 : 0), TextOf(doc).Count(ch => ch == 'x'));
    }

    // Closed again as well, just under the limit and over it.
    [Theory]
    [InlineData(Max - 10)]
    [InlineData(Max + 10)]
    [InlineData(200_000)]
    public void ANestedCell_IsClosed(int depth)
        => Assert.Equal("x", TextOf(Read("<table><tr><td>" + Repeat("<div>", depth) + "x" + Repeat("</div>", depth) + "</td></tr></table>", 10)));

    // Past the depth the parser goes to, the source still gives all of its text and nothing that is none.
    [Theory]
    [InlineData("<b>one</b> two", "one two")]
    [InlineData("one<!-- a > b <i>c</i> --> two", "one two")]
    [InlineData("one<script>if (a > b) x('<b>');</script><STYLE>p > b {}</STYLE> two", "one two")]
    [InlineData("one<select><option>x</select><title>y</title> two", "one two")]
    [InlineData("1 < 2 &amp; 3", "1 < 2 & 3")]
    [InlineData("one<br/>two<img src=\"a.png\"><meta name=x> three", "onetwo three")]
    [InlineData("one<", "one<")]
    [InlineData("one<script>x", "one")]
    [InlineData("one<!-- x", "one")]
    [InlineData("one<b", "one")]
    public void PastTheDepthTheParserGoesTo_TheTextIsKept(string rest, string text)
    {
        foreach (int depth in new[] { Max - 1, Max, Max + 5 })
        {
            var p = Assert.IsType<Paragraph>(Assert.Single(Read("<div>" + Repeat("<span>", depth - 1) + rest).Blocks));
            Assert.Equal(text, TextOf(p));
        }
    }

    // What stands before the deep place is read as ever, and the words after it are all there.
    [Fact]
    public void WhatStandsBeforeTheDeepPlace_KeepsItsFormat()
    {
        var doc = Read("<h1>a</h1><p style=\"text-align:center\"><b>b</b></p><ul><li>c</li></ul><div>" + Repeat("<span>", 3 * Max) + "d</div><p>e</p>");
        var p = doc.Blocks.OfType<Paragraph>().ToList();
        Assert.Equal((1, "a"), (p[0].HeadingLevel, TextOf(p[0])));
        Assert.Equal(Microsoft.UI.Xaml.TextAlignment.Center, p[1].TextAlignment);
        Assert.Equal((ListKind.Bullet, "c"), (p[2].ListType, TextOf(p[2])));
        Assert.Equal("abcde", TextOf(doc));
    }

    // And a page as long that does not nest is read as before, however many of its tags are left open.
    [Theory]
    [InlineData("<p>x")]
    [InlineData("<ul><li>x</ul>")]
    [InlineData("<div><b>x</div>")]
    public void APageAsLongThatDoesNotNest_KeepsItsParagraphs(string item)
        => Assert.Equal(3 * Max, Read(Repeat(item, 3 * Max)).Blocks.OfType<Paragraph>().Count());

    // Tags that close in the wrong order: the parser looked through every one still open for each it closed. And they are read as
    // they were.
    [Theory]
    [InlineData("<b><i>x</b></i>", 1)]
    [InlineData("<p><b>x</p>", 50_000)]
    [InlineData("<div><i><b>x</i></b></div>", 50_000)]
    public void TagsClosedInTheWrongOrder_AreReadByTheirNumber(string item, int paragraphs)
    {
        var doc = Read(Repeat(item, 50_000), 6);
        Assert.Equal((paragraphs, 50_000), (doc.Blocks.Count, TextOf(doc).Length));
        Assert.All(BlockWalk.Paragraphs(doc.Blocks), p => Assert.All(p.Inlines.OfType<Run>(), r => Assert.True(r.FontWeight.Weight >= 600)));
    }
}
