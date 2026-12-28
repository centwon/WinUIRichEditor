using System;
using System.Linq;
using System.Reflection;
using System.Text;
using HtmlAgilityPack;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Reading HTML and RTF had become slower than in 1.4.1 (measured 2026-12-26 against that tag: a third more time
/// to twice as much, most of it one more collection of the garbage the reads had begun to make). The readers now leave out
/// work that cannot change what they return: the search for a hidden element where the style has no "none", the two
/// text-decoration searches where the style does not name the property, a format object for a group that opens where the
/// last one did, a call to the stream for every byte of a picture.
/// <para>Each test here is a case one of those shortcuts must not cut short — every one went red when its shortcut was
/// broken on purpose — and the last two hold the allocation down, which no other test looks at.</para></summary>
public class ReadSpeedShortcutTests
{
    private static FlowDocument Html(string html) => HtmlDocumentFormatter.ParseHtml(html);
    private static string Text(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));
    private static string Shape(FlowDocument d) => string.Join("|", BlockWalk.Paragraphs(d.Blocks).Select(Text));

    // ---- HTML: what a browser does not show ---------------------------------------------------------------------------

    [Theory]
    [InlineData("<div><div><p>a<b><i><span style=\"display:none\">x</span></i></b>b</p></div></div>", "ab")] // far down
    [InlineData("<table><tr><td>a</td><td><p>b<span hidden>x</span></p></td></tr></table>", "a|b")]           // in a later cell
    [InlineData("<p>a<span hidden>x</span>b<span style=\"display:none\">y</span>c</p>", "abc")]               // one after another
    [InlineData("<div><p>one</p></div><div><p>two<span hidden>x</span></p></div>", "one|two")]                // in a later branch
    [InlineData("<p>a<span style=\"DISPLAY:NONE\">x</span>b</p>", "ab")]
    [InlineData("<p>a<span style=\"display: None\">x</span>b</p>", "ab")]
    [InlineData("<p>a<span style=\"display:none !important\">x</span>b</p>", "ab")]
    [InlineData("<p>a<span style=\"display:&#110;one\">x</span>b</p>", "ab")]
    [InlineData("<p>a<span class=\"pre\" id=\"q\" style=\"color:red;display:none\">x</span>b</p>", "ab")]
    [InlineData("<p>a<span HIDDEN>x</span>b</p>", "ab")]
    [InlineData("<p>a<span class=\"q\" hidden=\"hidden\">x</span>b</p>", "ab")]
    // Controls: a "none" that is not the display's, and a display that is not none in the end.
    [InlineData("<p>a<span style=\"border:none\">x</span>b</p>", "axb")]
    [InlineData("<p>a<span style=\"display:none;display:inline\">x</span>b</p>", "axb")]
    [InlineData("<p>a<span class=\"none\">x</span>b</p>", "axb")]
    public void AHiddenElement_IsLeftOut_WhereverItIsAndHoweverItSaysSo(string html, string shape)
        => Assert.Equal(shape, Shape(Html(html)));

    // ---- HTML: underline and strikethrough ----------------------------------------------------------------------------

    [Theory]
    [InlineData("text-decoration:underline", true, false)]
    [InlineData("TEXT-DECORATION: UNDERLINE", true, false)]
    [InlineData("text-decoration-line:underline", true, false)]
    [InlineData("color:red; text-decoration : line-through", false, true)]
    [InlineData("color:red;text-decoration:underline line-through;font-size:12pt", true, true)]
    [InlineData("color:red", false, false)] // Control
    public void UnderlineAndStrikethrough_AreRead_HoweverTheStyleNamesThem(string css, bool underline, bool strike)
    {
        var run = (Run)((Paragraph)Html($"<p><span style=\"{css}\">x</span></p>").Blocks[0]).Inlines[0];
        Assert.Equal((underline, strike), (run.TextDecorations.HasFlag(TextDecorationFlags.Underline), run.TextDecorations.HasFlag(TextDecorationFlags.Strikethrough)));
    }

    // ---- RTF: a picture's hex -----------------------------------------------------------------------------------------

    private static byte[] Picture(int length, int seed)
    {
        var raw = new byte[length];
        new Random(seed).NextBytes(raw);
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(raw, 0);
        return raw;
    }

    private static byte[] ReadPicture(string hexAsWritten)
        => BlockWalk.PictureBytes(RtfDocumentFormatter.Parse(@"{\rtf1\ansi\pard a{\pict\pngblip\picwgoal3000\pichgoal3000 " + hexAsWritten + @"}\par}").Blocks).Single();

    // The bytes go through a buffer of 1,024.
    [Theory]
    [InlineData(8)]
    [InlineData(1023)]
    [InlineData(1024)]
    [InlineData(1025)]
    [InlineData(2048)]
    [InlineData(3001)]
    public void APicturesHex_IsItsBytes_AtAnyLength(int length)
    {
        byte[] pic = Picture(length, length);
        Assert.Equal(pic, ReadPicture(Convert.ToHexString(pic)));
        Assert.Equal(pic, ReadPicture(Convert.ToHexStringLower(pic)));
    }

    // A line may end anywhere in it, and a word or a group stand between the two digits of one byte.
    [Fact]
    public void APicturesHex_BrokenInTheMiddleOfAByte_GoesOnWhereItWas()
    {
        byte[] pic = Picture(2500, 3);
        string hex = Convert.ToHexStringLower(pic);
        var lines = new StringBuilder();
        for (int i = 0; i < hex.Length; i += 63) lines.Append(hex, i, Math.Min(63, hex.Length - i)).Append("\r\n"); // 63: every other line ends inside a byte
        Assert.Equal(pic, ReadPicture(lines.ToString()));
        Assert.Equal(pic, ReadPicture(hex[..2049] + @"\picscalex100 " + hex[2049..]));
        Assert.Equal(pic, ReadPicture(hex[..7] + @"{\*\blipuid 0011}" + hex[7..]));
    }

    // ---- RTF: the format a group gives back ----------------------------------------------------------------------------

    private const string RtfHead = @"{\rtf1\ansi{\colortbl;\red255\green0\blue0;}{\*\listtable{\list{\listlevel\levelnfc23{\leveltext\'01\u8226 ?;}}"
        + @"{\listlevel\levelnfc0{\leveltext\'02\'01.;}}\listid7}}{\*\listoverridetable{\listoverride\listid7\ls1}}";

    private static FlowDocument Body(string body) => RtfDocumentFormatter.Parse(RtfHead + body + "}");

    private static string Format(FlowDocument d, string text)
    {
        var p = BlockWalk.Paragraphs(d.Blocks).Single(x => Text(x) == text);
        return string.Join(" ", p.TextAlignment, p.Indent, p.Background, p.LineSpacing, p.LineHeight, p.MarginTop, p.MarginBottom, p.MarginRight,
            p.IsQuote, p.HeadingLevel, p.ListType, p.ListMarker, p.ListLevel);
    }

    // A group gives the paragraph's format back as it was where the group opened, and one that opens where nothing has
    // changed since the last one shares that one's record of it. "Nothing" has to be every value: with one of them left
    // out of the comparison, the group here gave "z" the format from before the word.
    [Theory]
    [InlineData(@"\pard\ri15 ", @"\qc ")]
    [InlineData(@"\pard\ri15 ", @"\qj ")]
    [InlineData(@"\pard\ri15 ", @"\li720 ")]
    [InlineData(@"\pard\li15 ", @"\ri300 ")]
    [InlineData(@"\pard\ri15 ", @"\sb240 ")]
    [InlineData(@"\pard\ri15 ", @"\sa120 ")]
    [InlineData(@"\pard\ri15 ", @"\sl360\slmult1 ")]
    [InlineData(@"\pard\ri15 ", @"\sl-300 ")]
    [InlineData(@"\pard\ri15 ", @"\outlinelevel1 ")]
    [InlineData(@"\pard\ri15 ", @"\cbpat1 ")]
    [InlineData(@"\pard\ri15 ", @"\tx1440 ")]
    [InlineData(@"\pard\ri15 ", @"{\*\arquote}")]
    [InlineData(@"\pard\ri15 ", @"{\*\pn\pnlvlblt}")]
    [InlineData(@"\pard\ri15 ", @"\ls1 ")]
    [InlineData(@"\pard\ri15\ls1 ", @"\ilvl1 ")]
    [InlineData(@"\pard\ri15\sa120\contextualspace ", @"\s3 ", @"{y\par}z\par\s0 w\par")] // a style shows where the next has another
    [InlineData(@"\pard\ri15\sa120\s3 ", @"\contextualspace ")]
    public void AGroup_GivesBackTheFormatItOpenedWith_WhicheverValueHadChanged(string before, string word, string rest = @"{y\par}z\par w\par")
    {
        FlowDocument plain = Body(before + rest), direct = Body(before + word + rest), afterAGroup = Body(before + "{}" + word + rest);
        Assert.NotEqual(DocumentSerializer.Serialize(plain), DocumentSerializer.Serialize(direct)); // the word is one this reader takes
        Assert.Equal(DocumentSerializer.Serialize(direct), DocumentSerializer.Serialize(afterAGroup));
        // A word that is a group opens one itself, so "direct" would go wrong the same way. There: as in the group, so after it.
        if (word.StartsWith('{')) Assert.Equal(Format(afterAGroup, "y"), Format(afterAGroup, "z"));
    }

    // ---- what the reads allocate --------------------------------------------------------------------------------------

    private static long Allocated(Action act)
    {
        act(); // once for whatever is only made the first time
        long before = GC.GetAllocatedBytesForCurrentThread();
        act();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    // It made an enumerator for every node and ran a search on every element: 200 bytes a node, 8 MB for this page.
    [Fact]
    public void TheHiddenPass_AllocatesNextToNothing_OnAPageThatHidesNothing()
    {
        var pass = typeof(HtmlDocumentFormatter).GetMethod("DropHidden", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(pass);
        var doc = new HtmlDocument();
        doc.LoadHtml("<html><body>" + string.Concat(Enumerable.Repeat("<p>some words</p>", 20_000)) + "</body></html>");
        Assert.InRange(Allocated(() => pass!.Invoke(null, [doc.DocumentNode])), 0, 2 * 1024 * 1024);
    }

    // Each group made a format object to find that it was the last one again: 120 bytes a group, 12 MB for this file. Word
    // puts every run of text in a group of its own.
    [Fact]
    public void AGroup_OpenedWhereTheLastOneWas_MakesNoFormatOfItsOwn()
    {
        string rtf = @"{\rtf1\ansi\pard " + string.Concat(Enumerable.Repeat("{}", 100_000)) + @"text\par}";
        Assert.InRange(Allocated(() => RtfDocumentFormatter.Parse(rtf)), 0, 1024 * 1024);
    }
}
