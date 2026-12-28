using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Text of an RTF file that went missing or into the wrong place: a character put in with Word's Insert Symbol, and a
/// text box with a table in it that hangs from a paragraph of the body.</summary>
public class Release15LostTextTests
{
    private const string Fonts = @"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}{\f1\fcharset2 Symbol;}{\f2\fcharset2 Wingdings;}}";

    private static string Text(Paragraph p) => string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : "\uFFFC"));
    private static List<Run> Runs(string body) => ((Paragraph)RtfDocumentFormatter.Parse(Fonts + @"\pard " + body + @"\par}").Blocks[0]).Inlines.OfType<Run>().ToList();

    // Word's Insert Symbol is a field whose result has only a format: the character is in its instruction. It was lost.
    [Theory]
    [InlineData(@"a{\field{\*\fldinst SYMBOL 183 \\f ""Symbol"" \\s 10}{\fldrslt\f1\fs20}}b", "a\uF0B7b", "Symbol", 10)] // as the RTF specification has it
    [InlineData(@"a{\field{\*\fldinst {SYMBOL 74 \\f ""Wingdings"" \\s 24 \\h}}{\fldrslt {\f2\fs48\b}}}b", "a\uF04Ab", "Wingdings", 24)]
    [InlineData(@"a{\field{\*\fldinst {\b SYMBOL }{74 \\f ""Wingdings""}}{\fldrslt }}b", "a\uF04Ab", "Wingdings", 10)] // over groups of its own
    [InlineData(@"a{\field{\*\fldinst SYMBOL 0x4A}{\fldrslt\f2\fs28}}b", "a\uF04Ab", "Wingdings", 14)] // the result says the rest
    [InlineData(@"a{\field{\*\fldinst SYMBOL 8364 \\u \\f Arial}{\fldrslt {}}}b", "a\u20ACb", "Arial", 10)]
    [InlineData(@"a{\field{\*\fldinst SYMBOL 128}{\fldrslt }}b", "a\u20ACb", "Arial", 10)] // Windows-1252
    [InlineData(@"a{\field{\*\fldinst SYMBOL 74 \\f ""Wingdings""}}b", "a\uF04Ab", "Wingdings", 10)] // no result at all
    [InlineData(@"a{\field{\*\fldinst SYMBOL 74 \\f ""Wingdings"" \\s 24}{\fldrslt }}b", "a\uF04Ab", "Wingdings", 24)] // a size of its own
    [InlineData(@"a{\field{\*\fldinst SYMBOL 74 \\f ""Wingdings""}{\fldrslt {\f2 \u-4022?}}}b", "a\uF04Ab", "Wingdings", 10)] // control: a result that has it
    [InlineData(@"a{\field{\*\fldinst SYMBOL 74}{\fldrslt x{\b y}}}b", "axyb", null, 10)] // and one of its own text
    [InlineData(@"a{\v {\field{\*\fldinst SYMBOL 74}{\fldrslt }}}b", "ab", null, 10)] // hidden
    [InlineData(@"a{\field{\*\fldinst SYMBOL 99999999999 \\u}{\fldrslt }}{\field{\*\fldinst SYMBOL}{\fldrslt }}{\field{\*\fldinst SYMBOL 55357 \\u}{\fldrslt }}b", "ab", null, 10)]
    [InlineData(@"a{\*\unknown {\field{\*\fldinst SYMBOL 74}{\fldrslt }}}{\b b}", "ab", null, 10)] // in what is not read
    [InlineData(@"a{\*\unknown {\field{\*\fldinst SYMBOL 74}{\fldrslt }}}{\b}b", "ab", null, 10)]
    [InlineData(@"a{\*\annotation {\field{\*\fldinst SYMBOL 74}{\fldrslt }}}{\b b}", "ab", null, 10)]
    public void ASymbolField_IsItsCharacter(string body, string text, string? font, double size)
    {
        var all = Runs(body);
        Assert.Equal(text, string.Concat(all.Select(r => r.Text)));
        if (font == null) return;
        var symbol = all.Single(r => r.Text!.Contains(text[1]));
        Assert.Equal((font, size), (symbol.FontFamily, symbol.FontSize));
    }

    [Fact]
    public void ASymbolField_IsPartOfTheTextAroundIt()
    {
        const string symbol = @"{\field{\*\fldinst SYMBOL 74 \\f ""Wingdings"" \\s 20}{\fldrslt\f2\fs40}}";
        var linked = Runs(@"{\field{\*\fldinst HYPERLINK ""https://a.kr/""}{\fldrslt \cf0\b x" + symbol + "}}y");
        Assert.Equal("x\uF04Ay", string.Concat(linked.Select(r => r.Text)));
        Assert.Equal(("https://a.kr/", null), (linked[0].NavigateUri, linked[2].NavigateUri));
        // In a cell, and through our own RTF twice.
        var d = RtfDocumentFormatter.Parse(Fonts + @"\trowd\cellx3000\pard\intbl a" + symbol + @"b\cell\row\pard x\par}");
        for (int i = 0; i < 2; i++) d = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(d));
        var cell = (Paragraph)d.Blocks.OfType<TableBlock>().Single().Cells[0][0].Blocks[0];
        Assert.Equal("a\uF04Ab", Text(cell));
        Assert.Equal(("Wingdings", 20.0), (((Run)cell.Inlines[1]).FontFamily, ((Run)cell.Inlines[1]).FontSize));
    }

    // A header is plain text: the sign that is a letter in any font is put in it, one of a symbol font has no meaning there.
    [Theory]
    [InlineData(@"SYMBOL 169 \\f Arial", "\u00A9 2026")]
    [InlineData(@"SYMBOL 74 \\f Wingdings", " 2026")]
    public void ASymbolInAHeader_StaysThere(string instruction, string want)
    {
        var d = RtfDocumentFormatter.Parse(Fonts + @"{\header\pard {\field{\*\fldinst " + instruction + @"}{\fldrslt }} 2026\par}\pard {\b body}\par}");
        Assert.Equal((want.Trim(), "body"), (d.PageSetup?.Header?.Trim(), Text((Paragraph)d.Blocks[0])));
    }

    private const string Box = @"{\shp{\*\shpinst{\shptxt\trowd\cellx900\cellx1800\pard\intbl T\cell U\cell\row\pard box\par}}}";
    private static string Shape(IEnumerable<Block> blocks, string between = "/") => string.Join(between, blocks.Select(b => b is TableBlock t
        ? "(" + string.Join(",", t.LogicalCells().Select(c => Shape(c.cell.Blocks, "|"))) + ")" : b is Paragraph p ? Text(p) : b.GetType().Name));

    // The text in front of the box went into the first cell of the box's table, or its rows into the table before it. The
    // sentence stays whole: the box stands after it, or in front where it hangs from the paragraph's start, as in a cell.
    [Theory]
    [InlineData(@"\pard\qc a{BOX} b\par\pard c\par", "a b/(T,U)/box/c")]
    [InlineData(@"\pard {BOX}a\par\pard c\par", "(T,U)/box/a/c")]
    [InlineData(@"\pard a{BOX}\par", "a/(T,U)/box")]
    [InlineData(@"\pard a{BOX}", "a/(T,U)/box")] // the file ends there
    [InlineData(@"\pard a{BOX} b{BOX} c\par", "a b c/(T,U)/box/(T,U)/box")]
    [InlineData(@"\trowd\cellx3000\pard\intbl r\cell\row\pard{BOX}c\par", "(r)/(T,U)/box/c")]
    [InlineData(@"\trowd\cellx3000\pard\intbl r\cell\row\pard c{BOX}\par", "(r)/c/(T,U)/box")]
    [InlineData(@"\pard a{BOX}\par\trowd\cellx3000\pard\intbl r\cell\row\pard c\par", "a/(T,U)/box/(r)/c")]
    [InlineData(@"\pard a\chftn{\footnote\pard\chftn  one\par}{BOX} b\chftn{\footnote\pard\chftn  two\par}\par", "a[1] b[2]/(T,U)/box/[1] one/[2] two")]
    [InlineData(@"\pard a{\shp{\*\shpinst{\shptxt\pard box\par}}} b\par", "abox/ b")] // control: a box of text is read as it was
    [InlineData(@"\pard a{\shp{\*\shpinst{\shptxt\trowd\cellx900\pard box\par}}} b\par", "abox/ b")] // and one with a row that never came
    public void ATextBoxWithATable_StandsByItsParagraph(string body, string want)
    {
        var d = RtfDocumentFormatter.Parse(@"{\rtf1\ansi" + body.Replace("{BOX}", Box) + "}");
        Assert.Equal(want, Shape(d.Blocks));
        if (body.Contains(@"\qc")) Assert.Equal(TextAlignment.Center, ((Paragraph)d.Blocks[0]).TextAlignment);
    }

    [Fact]
    public void ATextBoxWithATable_InABoxOfText()
        => Assert.Equal("a b/in/(T,U)/box", Shape(RtfDocumentFormatter.Parse(@"{\rtf1\ansi\pard a{\shp{\*\shpinst{\shptxt\pard in" + Box + @"\par}}} b\par}").Blocks));

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a table in the last of them: every box around it has one
    public void TextBoxesInTextBoxes_AreReadInOneGo(bool table)
    {
        const int deep = 40_000;
        string rtf = @"{\rtf1\ansi" + string.Concat(Enumerable.Repeat(@"{\shp{\shptxt a", deep)) + (table ? @"\trowd\cellx900\pard\intbl T\cell\row" : "") + new string('}', 2 * deep) + @"\par}";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var d = RtfDocumentFormatter.Parse(rtf);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 20); // 0.1 now; over a minute when each box looks through all in it
        Assert.Equal(deep, Shape(d.Blocks).Count(c => c == 'a'));
    }
}
