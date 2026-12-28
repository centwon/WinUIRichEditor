using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>What was settled for 1.5.0 on 2026-12-27, formatters half: a big table is read whole, code keeps its indentation,
/// and a footer the text after its page number. The rows marked "control" were right before.</summary>
public class Release15ChoiceFormatTests
{
    static Release15ChoiceFormatTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private const string Img = "<img width=20 height=20 src=\"data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==\">";

    private static string Text(Paragraph p) => string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : i is InlineTable ? "[table]" : "[picture]"));

    private static string Texts(string html) => Texts(HtmlDocumentFormatter.ParseHtml(html));

    private static string Texts(FlowDocument d)
        => string.Join("|", d.Blocks.Select(b => b is Paragraph p ? Text(p) : b is ImageBlock ? "[picture]" : b.GetType().Name));

    private static FlowDocument Doc(params Block[] blocks)
    {
        var d = new FlowDocument();
        d.Blocks.Clear();
        foreach (var b in blocks) { b.Parent = d; d.Blocks.Add(b); }
        return d;
    }

    // ---- a big table ------------------------------------------------------------------------------------------

    private static FlowDocument Trip(FlowDocument d, string format) => format switch
    {
        "rtf" => RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(d)),
        "html" => HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(d)),
        _ => DocumentSerializer.DeserializeDocument(DocumentSerializer.Serialize(d)),
    };

    // 10,000 rows of 26 came back as 25 columns, the last one's text gone, whatever format they were saved in.
    [Theory]
    [InlineData("rtf", 10_000, 26)]
    [InlineData("html", 10_000, 26)]
    [InlineData("json", 10_000, 26)]
    [InlineData("rtf", 30_000, 10)]
    [InlineData("json", 260_000, 1)] // the rows as well: the last 10,000 were dropped
    public void ABigTable_IsReadWhole(string format, int rows, int columns)
    {
        var table = new TableBlock(rows, columns);
        for (int r = 0; r < rows; r += 999) ((Run)table.Cells[r][columns - 1].Para.Inlines[0]).Text = "r" + r;
        ((Run)table.Cells[rows - 1][columns - 1].Para.Inlines[0]).Text = "last";
        var back = Trip(Doc(new Paragraph(), table, new Paragraph()), format).Blocks.OfType<TableBlock>().Single();
        Assert.Equal((rows, columns), (back.Rows, back.Columns));
        for (int r = 0; r < rows - 1; r += 999) Assert.Equal("r" + r, Text(back.Cells[r][columns - 1].Para));
        Assert.Equal("last", Text(back.Cells[rows - 1][columns - 1].Para));
    }

    // Rows that differ in length, and cells merged over most of the grid, are no reason to cut either.
    [Fact]
    public void Budget_NeverCutsABigTablesOwnCells()
    {
        Assert.Equal(26, new ImportCellBudget().Columns(10_000, 26, 260_000));
        Assert.Equal(26, new ImportCellBudget().Columns(10_000, 26, 80_000));
        Assert.Equal(10, new ImportCellBudget().Columns(30_000, 10, 300_000));
        Assert.Equal(63, new ImportCellBudget().Columns(100_000, 63, 3_200_000));
    }

    // Control: what the file does not hold stays bounded, by one table and by all of them, and so do rows with nothing in them.
    [Theory]
    [InlineData(250, 1000, 250)]
    [InlineData(10_000, 1000, 10_000)]
    [InlineData(250_000, 1000, 251_000)]
    [InlineData(2_000_000, 1000, 2_000_999)]
    public void Budget_StillBoundsWhatIsMadeUp(int rows, int columns, long own)
    {
        var budget = new ImportCellBudget();
        long made = 0;
        for (int i = 0; i < 5; i++) made += Math.Max(0, (long)rows * budget.Columns(rows, columns, own) - own);
        Assert.InRange(made, 0, TableBlock.MaxImportCells + 5 * own);
        Assert.True(new ImportCellBudget().Columns(1, 100_000, 100_000) <= TableBlock.MaxImportColumns);
    }

    [Fact]
    public void RowsWithNothingInThem_AreStillBounded()
    {
        var html = HtmlDocumentFormatter.ParseHtml("<table><tr><td>a</td></tr>" + string.Concat(Enumerable.Repeat("<tr></tr>", 260_000)) + "</table>");
        Assert.InRange(html.Blocks.OfType<TableBlock>().Single().Rows, 1, TableBlock.MaxImportCells + 1);
        var json = DocumentSerializer.DeserializeDocument("{\"Blocks\":[{\"Type\":\"Table\",\"Cells\":[[{}]" + string.Concat(Enumerable.Repeat(",[]", 260_000)) + "]}]}");
        Assert.InRange(json.Blocks.OfType<TableBlock>().Single().Rows, 1, TableBlock.MaxImportCells + 1);
    }

    // ---- code copied from an editor -----------------------------------------------------------------------------

    // white-space is inherited, and an editor states it once around all the code it copies. It was looked for on a span only.
    [Fact]
    public void CodeCopiedFromVsCode_KeepsItsIndentation()
    {
        const string html = "<html>\r\n<body>\r\n<!--StartFragment--><div style=\"color: #cccccc;background-color: #1f1f1f;font-family: Consolas, 'Courier New', monospace;font-weight: normal;font-size: 14px;line-height: 19px;white-space: pre;\">"
            + "<div><span style=\"color: #569cd6;\">void</span><span style=\"color: #cccccc;\"> F()</span></div><div><span style=\"color: #cccccc;\">{</span></div>"
            + "<div><span style=\"color: #cccccc;\">    </span><span style=\"color: #c586c0;\">if</span><span style=\"color: #cccccc;\"> (a)  b();</span></div><br><div><span style=\"color: #cccccc;\">}</span></div></div><!--EndFragment-->\r\n</body>\r\n</html>";
        var once = HtmlDocumentFormatter.ParseHtml(html);
        Assert.Equal("void F()|{|    if (a)  b();||}", Texts(once));
        foreach (string format in new[] { "html", "rtf", "json" }) Assert.Equal(Texts(once), Texts(Trip(Trip(once, format), format)));
    }

    [Theory]
    [InlineData("<div style=\"font-family:Consolas;white-space: pre;\"><div><span>if (a)</span></div><div><span>    b</span><span>(1);</span></div><div><span>  </span><span>c</span></div><div>\td</div></div>",
        "if (a)|    b(1);|  c|\td")]
    [InlineData("<div style=\"white-space:pre-wrap\">\n  <p>a</p>\n  <p>  b</p>\n</div>", "a|  b")] // between the blocks it is layout
    [InlineData("<div style=\"white-space:pre-wrap\">  a<p>b</p>\n  c</div>", "  a|b|\n  c")]
    [InlineData("<div style=\"white-space:pre-wrap\">a\n  b</div>", "a\n  b")]
    [InlineData("<div style=\"white-space:break-spaces\"><b>  a</b>  <i>b</i></div>", "  a  b")]
    [InlineData("<ul style=\"white-space:pre\">\n<li>  a</li>\n<li>b</li>\n</ul>", "  a|b")]
    [InlineData("<div style=\"white-space:pre\"><span>  a</span>  <span>b</span>\n<p>c</p> <p>d</p></div>", "  a  b|c|d")]
    [InlineData("<div style=\"white-space:pre-wrap\"><div>  a\n</div><div>b</div>\n</div>", "  a|b")] // the last line end makes no line
    [InlineData("<div style=\"white-space:pre\"><a href=\"http://x/\"><div>a</div></a>\n<b><p>b</p></b></div>", "a|b")]
    [InlineData("<div style=\"white-space:pre\"><b>a</b>  " + Img + "</div>", "a  [picture]")]
    // VS Code on Windows writes every other space as &#160;: kept as that character, code pasted on into a source file is broken
    [InlineData("<div style=\"white-space: pre;\"><div><span>if</span></div><div><span> &#160; &#160;</span><span>b</span><span> &#160;1</span></div><div> &#160;</div></div>", "if|    b  1|  ")]
    [InlineData("<pre>a &nbsp; b&nbsp;c</pre>", "a   b c")]
    [InlineData("<p><span style=\"white-space:pre\">a&nbsp;</span><b>&nbsp;b</b></p>", "a  b")]
    [InlineData("<pre><div>  a</div><div>b</div></pre>", "  a|b")]
    [InlineData("<div style=\"white-space:pre;white-space:var(--w)\"><p>  a</p></div>", "  a")]
    [InlineData("<div style=\"white-space:pre\"><p style=\"white-space:normal\">  a  b</p><p style=\"white-space:inherit\">  c</p></div>", " a b|  c")]
    [InlineData("<div style=\"white-space:pre\"><p style=\"white-space:nowrap\">a <span>  b</span></p></div>", "a  b")] // control: folded, as elsewhere
    [InlineData("<div style=\"white-space:pre-line\"><p>a  b</p></div>", "a b")] // control
    [InlineData("<div style=\"white-space:pre;white-space:normal\"><p>a  b</p></div>", "a b")]
    [InlineData("<div><p>a  b</p>\n<p>c</p></div>", "a b|c")] // control
    public void SpacesInAnElementThatKeepsThem_AreKept_HoweverFarIn(string html, string texts) => Assert.Equal(texts, Texts(html));

    [Fact]
    public void SpacesInACellOfATableThatKeepsThem_AreKept()
    {
        var table = HtmlDocumentFormatter.ParseHtml("<div style=\"white-space:pre\"><table>\n<tr>\n<td>  a\n</td>\n<td>b\n c</td>\n</tr>\n</table></div>").Blocks.OfType<TableBlock>().Single();
        Assert.Equal(new[] { "  a", "b\n c" }, table.Cells[0].Select(c => Text((Paragraph)c.Blocks.Single())));
    }

    // Control: the code face is what a <pre> says, not what keeping the spaces does.
    [Fact]
    public void OnlyAPre_IsInACodeFace()
    {
        static string? Face(string html) => ((Paragraph)HtmlDocumentFormatter.ParseHtml(html).Blocks[0]).Inlines.OfType<Run>().First().FontFamily;
        Assert.Equal("Courier New", Face("<pre>  a</pre>"));
        Assert.Equal(Face("<div>a</div>"), Face("<div style=\"white-space:pre\">  a</div>"));
    }

    // ---- a footer's text on either side of its page number ----------------------------------------------------------

    // What came after \chpgn was dropped, a company's name with it, where a PAGE field's was kept. Only a separator belongs to
    // the number.
    [Theory]
    [InlineData(@"\chpgn  Contoso Ltd", "Contoso Ltd")]
    [InlineData(@"Report \chpgn  Contoso Ltd", "Report Contoso Ltd")]
    [InlineData(@"Page \chpgn  of {\field{\*\fldinst NUMPAGES}{\fldrslt 9}}\tab Contoso", "Page Contoso")]
    [InlineData(@"\chpgn\tab Contoso\tab {\field{\*\fldinst NUMPAGES}{\fldrslt 9}}", "Contoso")]
    [InlineData(@"\chpgn {\b 2026}", "2026")]
    [InlineData(@"- \chpgn  -", "-")] // control, and the rest
    [InlineData(@"Page \chpgn .", "Page")]
    [InlineData(@"Confidential\tab \chpgn / {\field{\*\fldinst NUMPAGES}{\fldrslt }}", "Confidential")] // this writer's
    [InlineData(@"\chpgn", null)]
    public void WhatFollowsThePageNumber_IsTheFootersText(string band, string? footer)
    {
        var ps = RtfDocumentFormatter.Parse(@"{\rtf1\ansi{\footer\pard " + band + @"\par}\pard Body\par}").PageSetup!;
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal((footer, true), (ps.Footer, ps.ShowPageNumbers));
            var d = Doc(new Paragraph { Inlines = { new Run { Text = "Body" } } });
            d.PageSetup = ps;
            var back = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(d));
            Assert.Equal("Body", Texts(back));
            ps = back.PageSetup!;
        }
    }

    [Fact]
    public void WhatFollowsThePageNumberInAHeader_IsItsText()
        => Assert.Equal("Report 2026", RtfDocumentFormatter.Parse(@"{\rtf1\ansi{\header\pard Report \chpgn  2026\par}\pard Body\par}").PageSetup!.Header);
}
