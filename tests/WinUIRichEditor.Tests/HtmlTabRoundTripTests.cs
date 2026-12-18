using System.Linq;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>A tab character in a run (pasted, inserted by a host, loaded from JSON or RTF) came back from HTML as a
/// space: HTML collapses it with the other whitespace. It goes out in a <c>white-space:pre</c> span, which a browser
/// renders as a tab, and the reader keeps the text of such a span as it is. Same cases and bytes as upstream's
/// test of the same name.</summary>
public class HtmlTabRoundTripTests
{
    private static FlowDocument Doc(params Block[] blocks)
    {
        var d = new FlowDocument();
        foreach (var b in blocks) d.Blocks.Add(b);
        return d;
    }

    private static Paragraph Para(params Run[] runs)
    {
        var p = new Paragraph();
        foreach (var r in runs) p.Inlines.Add(r);
        return p;
    }

    private static string Text(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));

    private static string Trip(FlowDocument doc, out FlowDocument back)
    {
        string html = HtmlDocumentFormatter.ToHtml(doc);
        back = HtmlDocumentFormatter.ParseHtml(html);
        return html;
    }

    [Theory]
    [InlineData("a\tb")]
    [InlineData("\ta")]
    [InlineData("a\t")]
    [InlineData("\t")]
    [InlineData("a\t\tb")]
    [InlineData("a \tb")]
    [InlineData("a\t b")]
    [InlineData("a\t\nb")]
    [InlineData("a\n\tb")]
    [InlineData("가\t나 다")]
    public void ATab_SurvivesTwoHtmlRoundTrips(string text)
    {
        Trip(Doc(Para(new Run { Text = text })), out var once);
        Trip(once, out var twice);
        Assert.Equal(text, Text(once.Blocks.OfType<Paragraph>().Single()));
        Assert.Equal(text, Text(twice.Blocks.OfType<Paragraph>().Single()));
    }

    [Fact]
    public void ATab_BetweenRunsOfDifferentFormat_Survives()
    {
        var doc = Doc(Para(new Run { Text = "a", FontSize = 8 }, new Run { Text = "\t" }, new Run { Text = "b", FontFamily = "Arial" }));
        Trip(doc, out var once);
        Trip(once, out var twice);
        Assert.Equal("a\tb", Text(once.Blocks.OfType<Paragraph>().Single()));
        Assert.Equal("a\tb", Text(twice.Blocks.OfType<Paragraph>().Single()));
    }

    [Fact]
    public void ATab_InATableCell_Survives()
    {
        var tb = new TableBlock(1, 1);
        ((Run)tb.Cells[0][0].Para.Inlines[0]).Text = "x\ty";
        Trip(Doc(new Paragraph(), tb, new Paragraph()), out var once);
        Assert.Equal("x\ty", Text(once.Blocks.OfType<TableBlock>().Single().Cells[0][0].Para));
    }

    // The bytes are the interchange contract with upstream.
    [Fact]
    public void ATab_IsWrittenAsAPreSpan()
    {
        string html = Trip(Doc(Para(new Run { Text = "a\tb" })), out _);
        Assert.Contains("a<span style=\"white-space:pre\">&#9;</span>b", html);
    }

    [Fact]
    public void TextWithoutATab_HasNoPreSpan()
    {
        string html = Trip(Doc(Para(new Run { Text = "a  b \n c" })), out _);
        Assert.DoesNotContain("white-space", html);
    }

    // Outside a pre span a tab is what HTML says it is: collapsible whitespace, a pretty-printer's indentation.
    [Theory]
    [InlineData("<p>a\tb</p>", "a b")]
    [InlineData("<p>a&#9;b</p>", "a b")]
    [InlineData("<p>\n\t\ta\n\t</p>", "a")]
    public void ATabOutsideAPreSpan_StaysCollapsibleWhitespace(string html, string expected)
        => Assert.Equal(expected, Text(HtmlDocumentFormatter.ParseHtml(html).Blocks.OfType<Paragraph>().Single()).Trim());

    [Theory]
    [InlineData("<p>a<span style=\"white-space:pre\">\t</span>b</p>")]
    [InlineData("<p>a<span style=\"white-space: pre-wrap\">&#9;</span>b</p>")]
    [InlineData("<p>a<span style='mso-tab-count:1;white-space:pre'>\t</span>b</p>")]
    public void AForeignPreSpan_KeepsItsTab(string html)
        => Assert.Equal("a\tb", Text(HtmlDocumentFormatter.ParseHtml(html).Blocks.OfType<Paragraph>().Single()));
}
