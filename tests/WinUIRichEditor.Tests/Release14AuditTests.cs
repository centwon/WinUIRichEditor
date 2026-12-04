using System;
using System.Linq;
using System.Reflection;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Audit before 1.4.0 (2026-12-05): an outside review of both 1.x controls, its claims reproduced first. The
/// same three cases as the upstream control's <c>Release14AuditTests</c> where the code is shared.</summary>
[Collection(UiTests.Collection)]
public class Release14AuditTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    private static string Text(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));

    // A selection from inside a cell to past the table is replaced, as one from before the table is. Deleting it left
    // the caret in the cell, and the paste then filled that cell whole — the cell's unselected text went with it.
    [Fact]
    public void TsvOverASelectionFromACellToPastTheTable_KeepsTheCellsUnselectedText() => UiThread.Run(() =>
    {
        var tb = new TableBlock(1, 2);
        ((Run)tb.Cells[0][0].Para.Inlines[0]).Text = "x00";
        ((Run)tb.Cells[0][1].Para.Inlines[0]).Text = "x01";
        var after = new Paragraph { Inlines = { new Run { Text = "after" } } };
        var ed = new RichEditor { Document = new FlowDocument { Blocks = { new Paragraph(), tb, after } } };
        T.GetField("_selStart", NP)!.SetValue(ed, new TextPointer(tb.Cells[0][1].Para, 1));
        T.GetField("_selEnd", NP)!.SetValue(ed, new TextPointer(after, 5));
        T.GetField("_caret", NP)!.SetValue(ed, new TextPointer(after, 5));

        T.GetMethod("InsertTableFromTsv", NP)!.Invoke(ed, new object[] { "a\tb\n" });

        Assert.StartsWith("x", Text(tb.Cells[0][1].Para));
        Assert.Equal("x00", Text(tb.Cells[0][0].Para));
        Assert.DoesNotContain(ed.Document!.Blocks.OfType<Paragraph>(), p => Text(p).Contains("after"));
        // The grid went in as a new table at the selection's start — inside the cell, where the selection began.
        var nested = Assert.Single(tb.Cells[0][1].Blocks.OfType<TableBlock>());
        Assert.Equal("a", Text(nested.Cells[0][0].Para));
    });

    // A cell of a paragraph and a picture joins the first line and its picture comes along; the next cell's text was
    // pulled up onto that line too — ahead of the picture.
    [Fact]
    public void MergingACellWithAPicture_KeepsTheReadingOrder() => UiThread.Run(() =>
    {
        var tb = new TableBlock(1, 3);
        ((Run)tb.Cells[0][0].Para.Inlines[0]).Text = "A";
        ((Run)tb.Cells[0][1].Para.Inlines[0]).Text = "B";
        var pic = new ImageBlock { Width = 10, Height = 10 };
        tb.Cells[0][1].Blocks.Add(pic);
        ((Run)tb.Cells[0][2].Para.Inlines[0]).Text = "C";

        tb.MergeCells(0, 0, 0, 2);

        // A and B on one line (a cell of text and a picture still joins), the picture, then C after it.
        var blocks = tb.Cells[0][0].Blocks;
        Assert.Equal(3, blocks.Count);
        Assert.Equal("A B", Text(Assert.IsType<Paragraph>(blocks[0])));
        Assert.Same(pic, blocks[1]);
        Assert.Equal("C", Text(Assert.IsType<Paragraph>(blocks[2])));
    });

    // A DocumentChanged handler reads IsDocumentEmpty for the new document, as the upstream control's does. It was
    // updated after the event, so the handler saw the old document's value.
    [Fact]
    public void ADocumentChangedHandler_ReadsTheNewDocumentsEmptiness() => UiThread.Run(() =>
    {
        var ed = new RichEditor { Document = new FlowDocument { Blocks = { new Paragraph { Inlines = { new Run { Text = "text" } } } } } };
        Assert.False(ed.IsDocumentEmpty); // precondition
        bool? seen = null;
        ed.DocumentChanged += (_, _) => seen = ed.IsDocumentEmpty;

        ed.Document = new FlowDocument();

        Assert.True(seen);
    });
}
