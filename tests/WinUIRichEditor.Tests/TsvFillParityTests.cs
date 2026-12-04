using System;
using System.Linq;
using System.Reflection;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Filling a table's cells from pasted TSV, by the rules the upstream control has and KanuDoc measured and
/// chose (its A14 cases S04/S06, S07, S11; 2026-12-03): a cell block is where the grid starts, not a bound; a merged
/// cell takes one value; a filled cell keeps its format (not its link). This control filled only inside the block,
/// gave a merge a value per column it spans, and dropped every format.</summary>
[Collection(UiTests.Collection)]
public class TsvFillParityTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    private static void Select(RichEditor ed, Paragraph s, int so, Paragraph e, int eo)
    {
        T.GetField("_selStart", NP)!.SetValue(ed, new TextPointer(s, so));
        T.GetField("_selEnd", NP)!.SetValue(ed, new TextPointer(e, eo));
        T.GetField("_caret", NP)!.SetValue(ed, new TextPointer(e, eo));
    }

    private static void PasteTsv(RichEditor ed, string text) => T.GetMethod("InsertTableFromTsv", NP)!.Invoke(ed, new object[] { text });

    private static string Text(TableCell c) => string.Concat(c.Para.Inlines.OfType<Run>().Select(r => r.Text));

    private static TableBlock Grid(int rows, int cols)
    {
        var tb = new TableBlock(rows, cols);
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
                ((Run)tb.Cells[r][c].Para.Inlines[0]).Text = $"x{r}{c}";
        return tb;
    }

    // S04: a block of two cells in the second row, a 3x3 grid pasted: it fills from the block's first cell, past the
    // block, adding a row.
    [Fact]
    public void ACellBlock_IsWhereTheGridStarts_AndRowsAreAdded() => UiThread.Run(() =>
    {
        var tb = Grid(2, 3);
        var ed = new RichEditor { Document = new FlowDocument { Blocks = { new Paragraph(), tb, new Paragraph() } } };
        Select(ed, tb.Cells[1][0].Para, 0, tb.Cells[1][1].Para, 0);

        PasteTsv(ed, "a\tb\tc\nd\te\tf\ng\th\ti");

        Assert.Equal(4, tb.Rows);
        Assert.Equal("x00", Text(tb.Cells[0][0]));
        Assert.Equal(new[] { "a", "b", "c" }, new[] { Text(tb.Cells[1][0]), Text(tb.Cells[1][1]), Text(tb.Cells[1][2]) });
        Assert.Equal("i", Text(tb.Cells[3][2]));
    });

    // S07: a merge across the first two columns takes one value; the next value goes to the next column.
    [Fact]
    public void AMergedCell_TakesOneValue() => UiThread.Run(() =>
    {
        var tb = Grid(1, 3);
        tb.MergeCells(0, 0, 0, 1);
        var ed = new RichEditor { Document = new FlowDocument { Blocks = { new Paragraph(), tb, new Paragraph() } } };
        Select(ed, tb.Cells[0][0].Para, 0, tb.Cells[0][0].Para, 0);

        PasteTsv(ed, "a\tb\tc");

        Assert.Equal("a", Text(tb.Cells[0][0]));
        Assert.Equal("b", Text(tb.Cells[0][2]));
    });

    // S11: the filled cell keeps its paragraph format and its first character format; its link is not kept.
    [Fact]
    public void AFilledCell_KeepsItsFormat_ButNotItsLink() => UiThread.Run(() =>
    {
        var tb = new TableBlock(1, 2);
        var p0 = tb.Cells[0][0].Para;
        p0.TextAlignment = TextAlignment.Center;
        p0.ListType = ListKind.Bullet;
        var r0 = (Run)p0.Inlines[0];
        r0.Text = "old";
        r0.FontWeight = FontWeights.Bold;
        r0.FontSize = 20;
        ((Run)tb.Cells[0][1].Para.Inlines[0]).NavigateUri = "https://example.com/";
        ((Run)tb.Cells[0][1].Para.Inlines[0]).Text = "link";
        var ed = new RichEditor { Document = new FlowDocument { Blocks = { new Paragraph(), tb, new Paragraph() } } };
        Select(ed, p0, 0, p0, 0);

        PasteTsv(ed, "a\tb");

        var filled = tb.Cells[0][0].Para;
        Assert.Equal(TextAlignment.Center, filled.TextAlignment);
        Assert.Equal(ListKind.Bullet, filled.ListType);
        var run = Assert.Single(filled.Inlines.OfType<Run>());
        Assert.Equal("a", run.Text);
        Assert.Equal(FontWeights.Bold.Weight, run.FontWeight.Weight);
        Assert.Equal(20, run.FontSize);
        Assert.Null(((Run)tb.Cells[0][1].Para.Inlines[0]).NavigateUri);
        Assert.Equal("b", Text(tb.Cells[0][1]));
    });

    // S14 stays: a selection from before the table into a cell is replaced, and the grid goes in as a new table.
    [Fact]
    public void ASelectionFromBeforeTheTable_IsReplacedByANewTable() => UiThread.Run(() =>
    {
        var before = new Paragraph { Inlines = { new Run { Text = "before" } } };
        var tb = Grid(1, 2);
        var ed = new RichEditor { Document = new FlowDocument { Blocks = { before, tb, new Paragraph() } } };
        Select(ed, before, 2, tb.Cells[0][0].Para, 1);

        PasteTsv(ed, "A\tB\nC\tD");

        Assert.Equal("be", string.Concat(before.Inlines.OfType<Run>().Select(r => r.Text)));
        Assert.Equal("00", Text(tb.Cells[0][0]));
        Assert.Equal(2, ed.Document!.Blocks.OfType<TableBlock>().Count());
    });
}
