using System.Linq;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>RTF put on the clipboard by .NET (WinForms DataObject) ends in a NUL after the root group's closing
/// brace. The parser read it as text, and a paste gained a trailing paragraph holding one invisible U+0000.
/// Found upstream in a live GUI check (2026-12-19); the parser here is the same code.</summary>
[Collection(UiTests.Collection)]
public class RtfTrailingNulTests
{
    private static string Text(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));

    [Fact]
    public void ANulAfterTheRootGroup_ParsesAsTheGroupAlone()
    {
        var doc = RtfDocumentFormatter.Parse("{\\rtf1\\ansi tab1\\tab x  y\\par}\0");

        var p = Assert.IsType<Paragraph>(Assert.Single(doc.Blocks));
        Assert.Equal("tab1\tx  y", Text(p));
    }

    [Fact]
    public void TryParse_IgnoresAnythingAfterTheRootGroup()
    {
        Assert.True(RtfDocumentFormatter.TryParse("{\\rtf1\\ansi hello\\par}\r\n\0trailing", out var doc, out _));

        var p = Assert.IsType<Paragraph>(Assert.Single(doc.Blocks));
        Assert.Equal("hello", Text(p));
    }
}
