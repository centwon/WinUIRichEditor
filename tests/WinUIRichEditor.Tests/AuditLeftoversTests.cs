using System;
using System.Linq;
using System.Reflection;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>What the upstream audit of 2026-12-18 left for a second pass: a delete over a selection that holds
/// nothing records no undo step, and the line-break control characters become the model's line break in a loaded
/// document and in a pasted grid too (Round36BackportTests covers what is typed, pasted and inserted).</summary>
[Collection(UiTests.Collection)]
public class AuditLeftoversTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    private static Paragraph P(string text)
    {
        var p = new Paragraph();
        p.Inlines.Add(new Run { Text = text });
        return p;
    }

    private static string TextOf(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));

    private static string Text(FlowDocument d) => string.Join("¶", d.Blocks.OfType<Paragraph>().Select(TextOf));

    private static (RichEditor ed, Paragraph above, TableBlock tb, Paragraph below) Make()
    {
        var above = P("above");
        var below = P("below");
        var tb = new TableBlock(2, 2);
        var doc = new FlowDocument();
        doc.Blocks.Add(above); doc.Blocks.Add(tb); doc.Blocks.Add(below);
        return (new RichEditor { Document = doc }, above, tb, below);
    }

    private static void Sel(RichEditor ed, Paragraph p1, int o1, Paragraph p2, int o2)
    {
        T.GetField("_selStart", NP)!.SetValue(ed, new TextPointer(p1, o1));
        T.GetField("_selEnd", NP)!.SetValue(ed, new TextPointer(p2, o2));
        T.GetField("_caret", NP)!.SetValue(ed, new TextPointer(p2, o2));
    }

    private static void Press(RichEditor ed, string key) => T.GetMethod(key, NP)!.Invoke(ed, null);

    // The key changed nothing (asserted), so it must have recorded nothing.
    private static void AssertSilentNoOp(RichEditor ed, string key)
    {
        ed.MarkSaved();
        string before = DocumentSerializer.Serialize(ed.Document!);
        Press(ed, key);
        Assert.Equal(before, DocumentSerializer.Serialize(ed.Document!));
        Assert.False(ed.CanUndo);
        Assert.False(ed.IsModified);
    }

    [Theory]
    [InlineData("DeleteForward")]
    [InlineData("Backspace")]
    public void OverABlockOfEmptyCells_RecordsNothing(string key) => UiThread.Run(() =>
    {
        var (ed, _, tb, _) = Make();
        Sel(ed, tb.Cells[0][0].Para, 0, tb.Cells[1][1].Para, 0);
        Assert.NotNull(T.GetMethod("CellBlockSelection", NP)!.Invoke(ed, null));
        AssertSilentNoOp(ed, key);
    });

    [Theory]
    [InlineData("DeleteForward")]
    [InlineData("Backspace")]
    public void OverABlockOfCellsWithText_StillRecordsOneStep(string key) => UiThread.Run(() =>
    {
        var (ed, _, tb, _) = Make();
        ((Run)tb.Cells[0][1].Para.Inlines[0]).Text = "x";
        Sel(ed, tb.Cells[0][0].Para, 0, tb.Cells[1][1].Para, 0);
        string before = DocumentSerializer.Serialize(ed.Document!);
        Press(ed, key);
        Assert.NotEqual(before, DocumentSerializer.Serialize(ed.Document!));
        ed.Undo();
        Assert.Equal(before, DocumentSerializer.Serialize(ed.Document!));
        Assert.False(ed.CanUndo);
    });

    // The selection Shift+Left makes from right behind a table: into its last cell, over no character.
    [Theory]
    [InlineData("DeleteForward")]
    [InlineData("Backspace")]
    public void OverASelectionAcrossATablesEdge_ThatCoversNothing_RecordsNothing(string key) => UiThread.Run(() =>
    {
        var (ed, _, tb, below) = Make();
        Sel(ed, below, 0, tb.Cells[1][1].Para, 0);
        Assert.True(ed.HasSelection);
        AssertSilentNoOp(ed, key);
    });

    [Fact]
    public void DeleteSelection_OverASelectionThatCoversNothing_RecordsNothing() => UiThread.Run(() =>
    {
        var (ed, above, tb, _) = Make();
        Sel(ed, above, 5, tb.Cells[0][0].Para, 0);
        ed.MarkSaved();
        string before = DocumentSerializer.Serialize(ed.Document!);
        ed.DeleteSelection();
        Assert.Equal(before, DocumentSerializer.Serialize(ed.Document!));
        Assert.False(ed.CanUndo);
    });

    // ---- line-break control characters in what a loader builds ---------------------------------------

    [Theory]
    [InlineData("&#8232;")]
    [InlineData("&#8233;")]
    [InlineData("&#133;")]
    public void Html_TakesTheModelsLineBreak(string entity)
        => Assert.Equal("a\nb", Text(HtmlDocumentFormatter.ParseHtml($"<p>a{entity}b</p>")));

    [Theory]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    [InlineData("\u0085")]
    [InlineData("\v")]
    [InlineData("\f")]
    [InlineData("\r\n")]
    [InlineData("\r")]
    public void Json_TakesTheModelsLineBreak(string br)
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(P("a" + br + "b"));
        Assert.Equal("a\nb", Text(DocumentSerializer.Deserialize(DocumentSerializer.Serialize(doc))));
    }

    [Theory]
    [InlineData(@"\u8232?")]
    [InlineData(@"\u8233?")]
    [InlineData(@"\u133?")]
    public void Rtf_TakesTheModelsLineBreak(string escape)
        => Assert.Equal("a\nb", Text(RtfDocumentFormatter.Parse(@"{\rtf1\ansi a" + escape + "b}")));

    [Theory]
    [InlineData("\v")]
    [InlineData("\u2028")]
    public void Tsv_ABreakInsideAField_IsALineBreakInThatCell(string br) => UiThread.Run(() =>
    {
        var doc = new FlowDocument();
        var p = P("");
        doc.Blocks.Add(p);
        var ed = new RichEditor { Document = doc };
        Sel(ed, p, 0, p, 0);
        string tsv = "a" + br + "b\tc\nd\te";
        Assert.True(RichEditor.LooksTabular(tsv));
        ed.InsertTableFromTsv(tsv);
        var tb = ed.Document!.Blocks.OfType<TableBlock>().Single();
        Assert.Equal((2, 2), (tb.Rows, tb.Columns));
        Assert.Equal("a\nb", TextOf(tb.Cells[0][0].Para));
    });
}
