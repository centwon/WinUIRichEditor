using Microsoft.UI;
using Microsoft.UI.Text;
using Windows.UI;
using Windows.UI.Text;
using System;
using System.Linq;
using System.Text;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Round 37 (2026-12-23), the minor ones: what the HTML and RTF readers lost, an undo's DocumentChanged, a host
/// model's line breaks, the margin menu. Each failed before its fix; the ones marked "Control" hold what is around it.</summary>
public class Round37SmallFormatTests
{
    static Round37SmallFormatTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static string Shape(FlowDocument d) => string.Join("|", d.Blocks.Select(b => b is Paragraph p ? string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text)) : b.GetType().Name));
    private static Run HtmlRun(string html) => ((Paragraph)HtmlDocumentFormatter.ParseHtml(html).Blocks[0]).Inlines.OfType<Run>().First(r => r.Text!.Contains('x'));
    private static FlowDocument Rtf(string body, string head = @"\ansi\ansicpg1252\deff0{\fonttbl{\f0 Arial;}}{\colortbl;\red255\green0\blue0;\red0\green0\blue255;}")
        => RtfDocumentFormatter.Parse(@"{\rtf1" + head + body + "}");
    private static Run RtfRun(string body) => ((Paragraph)Rtf(body).Blocks[0]).Inlines.OfType<Run>().First(r => r.Text!.Contains('x'));
    private static Color? Of(Color? b) => b;

    // ---- HTML ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Important_IsNoPartOfAValue()
    {
        var r = HtmlRun("<p><span style=\"color:#ff0000 !important;font-weight:700!important;background:#00ff00 ! important;font-family:Arial !important;font-size:20pt !important\">x</span></p>");
        Assert.Equal((Colors.Red, FontWeights.Bold, Colors.Lime, "Arial", 20.0), (Of(r.Foreground), r.FontWeight, Of(r.Background), r.FontFamily, r.FontSize));
    }

    [Theory]
    [InlineData("inherit"), InlineData("Initial"), InlineData("unset")]
    public void AFontThatIsTheOneAround_IsNoFontsName(string value)
        => Assert.Equal("Arial", HtmlRun($"<p style=\"font-family:Arial\"><span style=\"font-family:{value}\">x</span></p>").FontFamily);

    // A mail's preheader, a page's closed menu, a chart's labels.
    [Fact]
    public void WhatAPageDoesNotShow_IsLeftOut()
    {
        Assert.Equal("ac|TableBlock|z", Shape(HtmlDocumentFormatter.ParseHtml(
            "<div style=\"color:red; display: none\"><p>pre</p></div><p>a<span hidden>b</span>c</p>" +
            "<table><tr style='display:none'><td>gone</td></tr><tr><td>cell</td></tr></table>" +
            "<svg><text>label</text></svg><select><option>one</option></select><p>z</p>")));
        var t = HtmlDocumentFormatter.ParseHtml("<table><tr style='display:none'><td>gone</td></tr><tr><td>cell</td></tr></table>").Blocks.OfType<TableBlock>().Single();
        Assert.Equal((1, "cell"), (t.Rows, t.Cells[0][0].Para.Text()));
        // Control: other values of display, and the word elsewhere.
        Assert.Equal("shown|too", Shape(HtmlDocumentFormatter.ParseHtml("<p style='display:block'>shown</p><p style='font-family:\"display:none\"'>too</p>")));
    }

    [Fact]
    public void OlderElements_AreRead()
    {
        var f = HtmlRun("<p><font color=\"red\" size=\"5\" face=\"'Times New Roman', serif\">x</font></p>");
        Assert.Equal((Colors.Red, 18.0, "Times New Roman"), (Of(f.Foreground), f.FontSize, f.FontFamily));
        Assert.Equal(13.5, HtmlRun("<p><font size=\"+1\">x</font></p>").FontSize);
        Assert.Equal(36, HtmlRun("<p><font size=\"99999999\">x</font></p>").FontSize);
        Assert.Equal(12, HtmlRun("<p><font size=\"5\" style=\"font-size:12pt\">x</font></p>").FontSize); // the style wins
        Assert.Equal(Colors.Yellow, Of(HtmlRun("<p><mark>x</mark></p>").Background));
        Assert.True(HtmlRun("<p><ins>x</ins></p>").Decorated(TextDecorationFlags.Underline));
        Assert.Equal(FontStyle.Italic, HtmlRun("<p><span style=\"font-style:oblique\">x</span></p>").FontStyle);
        Assert.Equal(FontStyle.Normal, HtmlRun("<p><i><span style=\"font-style: normal\">x</span></i></p>").FontStyle);
        // With a block in it, for its own text (what the block holds starts anew, as in <b>).
        Assert.Equal(Colors.Red, Of(HtmlRun("<font color=\"red\">x<p>y</p></font>").Foreground));
        // Control: a link is blue whatever the page says, as before.
        Assert.Equal(Colors.Blue, Of(HtmlRun("<p><a href=\"https://a.b\"><font color=\"red\">x</font></a></p>").Foreground));
    }

    [Theory]
    [InlineData("1.0in", 96), InlineData("2.54cm", 96), InlineData("25.4mm", 96), InlineData("3pc", 48), InlineData("30pt", 40), InlineData(".5in", 48)]
    [InlineData("3em", 40), InlineData("40px", 40), InlineData("40", 40), InlineData("50%", 0)]
    public void AnIndent_IsReadInItsUnit(string css, double px)
        => Assert.Equal(px, ((Paragraph)HtmlDocumentFormatter.ParseHtml($"<p style=\"margin-left:{css}\">x</p>").Blocks[0]).Indent, 3);

    [Fact]
    public void APicturesWidth_MaySayPx()
    {
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAFElEQVR4nGP8z8Dwn4GBgYGJAQoAHxcCAk+Uzr4AAAAASUVORK5CYII=";
        var img = HtmlDocumentFormatter.ParseHtml($"<img width=\"200px\" src=\"data:image/png;base64,{png}\">").Blocks.OfType<ImageBlock>().Single();
        Assert.Equal((200.0, 200.0), (img.Width, img.Height));
    }

    // ---- RTF ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("ulw"), InlineData("uldb"), InlineData("uld"), InlineData("uldash"), InlineData("ulth"), InlineData("ulwave"), InlineData("ululdbwave")]
    public void EveryUnderline_IsAnUnderline(string word)
    {
        Assert.True(RtfRun($@"\pard a{{\{word} x}}\par").Decorated(TextDecorationFlags.Underline));
        Assert.False(RtfRun($@"\pard\{word} a\{word}0 x\par").Decorated(TextDecorationFlags.Underline));
        Assert.False(RtfRun($@"\pard\{word} a\ulnone x\par").Decorated(TextDecorationFlags.Underline));
    }

    [Fact]
    public void ADoubleStrike_IsAStrike()
        => Assert.True(RtfRun(@"\pard\striked1 x\par").Decorated(TextDecorationFlags.Strikethrough));

    [Fact]
    public void ShadedText_KeepsItsShade_AndAHighlightGoesOverIt()
    {
        Assert.Equal(Colors.Red, Of(RtfRun(@"\pard{\chshdng0\chcbpat1 x}\par").Background));
        Assert.Equal(Colors.Blue, Of(RtfRun(@"\pard{\highlight2\chcbpat1 x}\par").Background));
        Assert.Null(RtfRun(@"\pard\chcbpat1 a\plain x\par").Background);
        Assert.Null(RtfRun(@"\pard{\chcbpat0 x}\par").Background); // "auto"
    }

    [Theory]
    [InlineData(@"\pard one\page two\par", "one|two")]
    [InlineData(@"\pard one\par\pard\page\par\pard two\par", "one||two")] // Word's own: a paragraph of its own
    [InlineData(@"\pard one\par\page\pard two\par", "one|two")]
    [InlineData(@"\pard one\~two\par", "one two")] // \~ is a plain space here (decided: the HTML reader does the same)
    public void APageBreakAndAFixedSpace_KeepWordsApart(string body, string shape) => Assert.Equal(shape, Shape(Rtf(body)));

    // Text that names no font is in the default one: its name was lost and, where only it said so, its Korean.
    [Fact]
    public void TheDefaultFont_IsTheTextsFont()
    {
        var d = Rtf(@"\pard \'c7\'d1\'b1\'db\par", @"\ansi\ansicpg1252\deff0{\fonttbl{\f0\fcharset129 Gulim;}}");
        var r = ((Paragraph)d.Blocks[0]).Inlines.OfType<Run>().Single();
        Assert.Equal(("한글", "Gulim"), (r.Text, r.FontFamily));
        // Control: a Western default font does not take the document's own code page away.
        Assert.Equal("한글", Shape(Rtf(@"\pard \'c7\'d1\'b1\'db\par", @"\ansi\ansicpg949\deff0{\fonttbl{\f0\fcharset0 Arial;}}")));
    }

    [Theory]
    [InlineData(@"\ansi\deff0{\fonttbl{\f0\fnil\fcharset77 Helvetica;}}", @"\f0 configuraci\'97n")]
    [InlineData(@"\ansi\deff0{\fonttbl{\f0\fnil\cpg10000 Helvetica;}}", @"\f0 configuraci\'97n")]
    [InlineData(@"\mac{\fonttbl{\f0 Helvetica;}}", @"configuraci\'97n")]
    public void MacText_KeepsItsAccents(string head, string text) => Assert.Equal("configuración", Shape(Rtf(@"\pard " + text + @"\par", head)));

    [Fact]
    public void AHeadersTabs_KeepItsPartsApart()
        => Assert.Equal("Left Center Right", Rtf(@"{\header\pard Left\tab Center\line Right\par}\pard body\par").PageSetup!.Header);

}

internal static class RunLook
{
    public static string Text(this Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));
    public static bool Decorated(this Run r, TextDecorationFlags at) => r.TextDecorations.HasFlag(at);
}
