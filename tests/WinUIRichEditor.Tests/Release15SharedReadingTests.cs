using System;
using System.Linq;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

// What the two editors read differently from the same file: 12,720 documents went through both (2026-12-28), and the words
// were the same in all of them. These were not: the face of code, a list's type attribute, an empty paragraph read back from
// this library's own HTML, and a link without an underline in RTF.
public class Release15SharedReadingTests
{
    private static FlowDocument Html(string html) => HtmlDocumentFormatter.ParseHtml(html);

    private static string Faces(FlowDocument d) => string.Join("|", d.Blocks.OfType<Paragraph>().Select(p =>
        string.Join(",", p.Inlines.OfType<Run>().Select(r => $"{r.Text!.Replace("\n", "\\n")}={r.FontFamily ?? "-"}"))));

    // ---- code -----------------------------------------------------------------------------------------------------------

    // The element says a fixed-width face where it stands: over what it inherits, under its own style and what is in it.
    [Theory]
    [InlineData("<p>a <code>b</code> c</p>", "a =-,b=Courier New, c=-")]
    [InlineData("<p><kbd>a</kbd></p>", "a=Courier New")]
    [InlineData("<p><samp>a</samp></p>", "a=Courier New")]
    [InlineData("<p><tt>a</tt></p>", "a=Courier New")]
    [InlineData("<pre>a\nb</pre>", "a\\nb=Courier New")]
    [InlineData("<code>a</code>", "a=Courier New")]
    [InlineData("<p><code style=\"font-family:Consolas\">a</code></p>", "a=Consolas")]
    [InlineData("<p><code><span style=\"font-family:Arial\">b</span></code></p>", "b=Arial")]
    [InlineData("<p><font face=Arial>a<code>b</code></font></p>", "a=Arial,b=Courier New")]
    [InlineData("<pre style=\"font-family:'맑은 고딕'\"><code>x</code>y</pre>", "x=Courier New,y=맑은 고딕")]
    [InlineData("<div style=\"font-family:Arial\"><pre>a</pre></div>", "a=Courier New")]
    [InlineData("<ul><li style=\"font-family:Arial\">a<pre>b</pre></li></ul>", "a\\n=Arial,b=Courier New")]
    [InlineData("<pre>a<div>b</div></pre>", "a=Courier New|b=-")]                                   // a block in it starts afresh, as in any
    [InlineData("<pre style=\"font-family:Arial\">a<div>b</div></pre>", "a=Arial|b=-")]
    [InlineData("<p style=\"white-space:pre\">a</p><p><b>b</b></p>", "a=-|b=-")]                    // Control: nothing else gets a face
    public void Code_IsInAFixedWidthFace(string html, string faces) => Assert.Equal(faces, Faces(Html(html)));

    [Fact]
    public void TheFaceOfCode_StaysThroughEveryFormat()
    {
        const string faces = "a =-,b=Courier New, c=-|x\\n  y=Courier New";
        var d = Html("<p>a <code>b</code> c</p><pre>x\n  y</pre>");
        for (int turn = 0; turn < 2; turn++)
        {
            d = Html(HtmlDocumentFormatter.ToHtml(d));
            Assert.Equal(faces, Faces(d));
            d = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(d));
            Assert.Equal(faces, Faces(d));
        }
    }

    // ---- a list's type attribute ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("<ol type=\"a\">", ListMarkerStyle.LowerAlpha)]
    [InlineData("<ol type=\"A\">", ListMarkerStyle.UpperAlpha)]
    [InlineData("<ol type=\"i\">", ListMarkerStyle.LowerRoman)]
    [InlineData("<ul type=\"circle\">", ListMarkerStyle.Circle)]
    [InlineData("<ul type=\"square\">", ListMarkerStyle.Square)]
    [InlineData("<ul type=\"disc\">", ListMarkerStyle.Default)]
    [InlineData("<ol type=\"1\">", ListMarkerStyle.Default)]
    [InlineData("<ol type=\"I\">", ListMarkerStyle.Default)] // the model has no upper roman
    [InlineData("<ol type=\"a\" style=\"list-style-type:upper-alpha\">", ListMarkerStyle.UpperAlpha)] // the style goes first
    [InlineData("<ol type=\"a\" style=\"list-style-type:decimal\">", ListMarkerStyle.Default)]
    [InlineData("<ol>", ListMarkerStyle.Default)]
    public void AListsTypeAttribute_IsItsMarker(string open, ListMarkerStyle marker)
    {
        var d = Html(open + "<li>x</li>" + (open.StartsWith("<ol", StringComparison.Ordinal) ? "</ol>" : "</ul>"));
        Assert.Equal(marker, d.Blocks.OfType<Paragraph>().Single(p => p.ListType != ListKind.None).ListMarker);
        d = Html(HtmlDocumentFormatter.ToHtml(d));
        Assert.Equal(marker, d.Blocks.OfType<Paragraph>().Single(p => p.ListType != ListKind.None).ListMarker);
    }

    // ---- an empty paragraph, back from our own HTML -----------------------------------------------------------------------

    // As the editor makes one: an empty run. With no inlines at all the same document saved to other JSON.
    [Theory]
    [InlineData("<p>a</p><p><br></p><p>b</p>")]
    [InlineData("<ul><li>a</li></ul><p><br></p><ul><li>b</li></ul>")]
    [InlineData("<table><tr><td>a<p><br></p>b</td></tr></table>")]
    public void AnEmptyParagraph_KeepsItsRun_ThroughHtml(string html)
    {
        var d = Html(html);
        string json = DocumentSerializer.Serialize(d);
        Assert.Contains("\"Inlines\":[{\"Text\":\"\"}]", json); // the premise
        for (int turn = 0; turn < 2; turn++)
        {
            d = Html(HtmlDocumentFormatter.ToHtml(d));
            Assert.Equal(json, DocumentSerializer.Serialize(d));
        }
    }

    [Fact]
    public void AnEmptyListItem_KeepsItsRun_ThroughHtml()
    {
        var d = new FlowDocument { HeadingFormatsApplied = true }; // as a read one is
        foreach (string text in new[] { "a", "", "b" })
            d.Blocks.Add(new Paragraph { ListType = ListKind.Ordered, Inlines = { new Run { Text = text } } });
        string json = DocumentSerializer.Serialize(d);
        for (int turn = 0; turn < 2; turn++)
        {
            d = Html(HtmlDocumentFormatter.ToHtml(d));
            Assert.Equal(json, DocumentSerializer.Serialize(d));
        }
    }

    // ---- a link without an underline, through RTF -------------------------------------------------------------------------

    private static string Links(FlowDocument d) => string.Join(",", d.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>())
        .Where(r => r.Text!.Trim().Length > 0)
        .Select(r => $"{r.Text!.Trim()}{(r.NavigateUri != null ? "@" : "")}{(r.TextDecorations.HasFlag(TextDecorationFlags.Underline) ? "_" : "")}{(r.TextDecorations.HasFlag(TextDecorationFlags.Strikethrough) ? "-" : "")}"));

    private static Run Link(string text, TextDecorationFlags decorations = TextDecorationFlags.None)
        => new() { Text = text, NavigateUri = "https://e.test/", TextDecorations = decorations };

    // RTF has to underline every link, for the readers that show one by its look alone. The run's own state goes along.
    [Fact]
    public void ALinksOwnUnderline_StaysThroughRtf()
    {
        var d = new FlowDocument();
        d.Blocks.Add(new Paragraph
        {
            Inlines =
            {
                Link("plain"), new Run { Text = " u ", TextDecorations = TextDecorationFlags.Underline }, Link("under", TextDecorationFlags.Underline),
                new Run { Text = " t " }, Link("struck", TextDecorationFlags.Strikethrough), new Run { Text = " v", TextDecorations = TextDecorationFlags.Underline },
            },
        });
        d.Blocks.Add(new Paragraph { Inlines = { Link("alone") } });
        const string links = "plain@,u_,under@_,t,struck@-,v_,alone@";
        Assert.Equal(links, Links(d)); // the premise
        for (int turn = 0; turn < 2; turn++)
        {
            d = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(d));
            Assert.Equal(links, Links(d));
        }
    }

    // The mark is for its own field, and only for the link's text.
    [Theory]
    [InlineData(@"{\rtf1\ansi {\field{\*\fldinst{HYPERLINK ""https://e.test/""}}{\fldrslt {\*\arnoul}{\ul a}}} {\field{\*\fldinst{HYPERLINK ""https://e.test/""}}{\fldrslt {\ul b}}}\par}", "a@,b@_")]
    [InlineData(@"{\rtf1\ansi {\field{\*\fldinst{HYPERLINK ""https://e.test/""}}{\fldrslt {\*\arnoul}{\ul a}}} {\ul b}\par}", "a@,b_")]
    [InlineData(@"{\rtf1\ansi {\field{\*\fldinst{HYPERLINK ""https://e.test/""}}{\fldrslt {\ul a}}}\par}", "a@_")] // Word's, which has no such mark
    [InlineData(@"{\rtf1\ansi {\*\arnoul}{\ul a}\par}", "a_")]
    public void TheMarkOfALinkWithoutAnUnderline_EndsWithItsField(string rtf, string links)
        => Assert.Equal(links, Links(RtfDocumentFormatter.Parse(rtf)));

    // Every link still goes out underlined: Word and Hangul go by that.
    [Fact]
    public void EveryLink_IsWrittenUnderlined()
    {
        var d = new FlowDocument();
        d.Blocks.Add(new Paragraph { Inlines = { Link("a"), new Run { Text = " " }, Link("b", TextDecorationFlags.Underline) } });
        string rtf = RtfDocumentFormatter.Write(d);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(rtf, @"\\ul(?![a-z])"));
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(rtf, @"\{\\\*\\arnoul\}"));
    }
}
