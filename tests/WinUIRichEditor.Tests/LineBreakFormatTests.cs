using System.Collections.Generic;
using System.Linq;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>HTML's line break took no part of the formatting around it: a plain 10 pt run between the 30 pt lines. The caret
/// at the start of the line below read — and typed — at that size, and the text was cut into three runs.</summary>
[Collection(UiTests.Collection)]
public class LineBreakFormatTests
{
    private static List<Run> Runs(IEnumerable<Block> blocks) => blocks.SelectMany(b => b switch
    {
        Paragraph p => p.Inlines.OfType<Run>(),
        TableBlock t => t.Cells.SelectMany(r => r).SelectMany(c => Runs(c.Blocks)),
        _ => Enumerable.Empty<Run>(),
    }).ToList();

    [Theory]
    [InlineData("<p style=\"font-size:30pt\"><b>one<br>two</b></p>")]
    [InlineData("<p style=\"font-size:30pt;font-weight:bold\">one<br>two</p>")]
    [InlineData("<p style=\"font-size:30pt\"><a href=\"https://example.com/\"><b>one<br>two</b></a></p>")]
    [InlineData("<p style=\"font-size:30pt;font-weight:bold\">one<br>two<img src=\"data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==\"></p>")]
    [InlineData("<p style=\"font-size:30pt;font-weight:bold\"><br></p>")]
    [InlineData("<ul><li><b style=\"font-size:30pt\"><div>one</div><div>two</div></b></li></ul>")]
    [InlineData("<table><tr><td><b style=\"font-size:30pt\">one<br>two</b></td></tr></table>")]
    public void ALineBreak_CarriesTheFormatAroundIt(string html) => UiThread.Run(() =>
    {
        var runs = Runs(HtmlDocumentFormatter.ParseHtml(html).Blocks).ToList();
        Assert.NotEmpty(runs);
        Assert.All(runs, r => Assert.Equal((30d, (ushort)700), (r.FontSize, r.FontWeight.Weight)));
        Assert.Single(runs.Select(r => r.NavigateUri).Distinct());
    });

    // Saved and opened again, a soft break inside formatted text leaves the text in one piece.
    [Fact]
    public void ASoftBreakInFormattedText_IsOneRunAfterTwoCycles() => UiThread.Run(() =>
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "one\ntwo", FontSize = 30, NavigateUri = "https://example.com/" } } });
        for (int i = 0; i < 2; i++) doc = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var ed = new RichEditor { Document = doc };
        Assert.All(Runs(doc.Blocks), r => Assert.Equal((30d, "https://example.com/"), (r.FontSize, r.NavigateUri)));
        Assert.Equal("one\ntwo", ed.GetPlainText().Replace("\r", "").Trim());
    });
}
