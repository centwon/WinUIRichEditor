using System.Linq;
using System.Reflection;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

// Several pasted paragraphs, one rule for both controls (2026-11-08): the first pasted paragraph joins the text before the
// caret and the last joins the text after it; a side that is empty takes the format of the pasted paragraph joining it; runs
// of equal format rejoin and nothing empty is left behind; the caret ends after the pasted content. The same HTML pasted at the
// same place had saved as different JSON in the two controls — a list pasted onto an empty line lost its bullets here.
public class PasteSpliceRuleTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;

    private static RichEditor Editor(params Paragraph[] paragraphs)
    {
        var doc = new FlowDocument();
        doc.Blocks.Clear();
        foreach (var p in paragraphs) doc.Blocks.Add(p);
        return new RichEditor { Document = doc };
    }

    private static void PlaceCaret(RichEditor ed, Paragraph p, int offset)
    {
        foreach (var name in new[] { "_caret", "_selStart", "_selEnd" })
            typeof(RichEditor).GetField(name, NP)!.SetValue(ed, new TextPointer(p, offset));
    }

    private static TextPointer Caret(RichEditor ed) => (TextPointer)typeof(RichEditor).GetField("_caret", NP)!.GetValue(ed)!;

    private static Paragraph[] Paras(RichEditor ed) => ed.Document!.Blocks.OfType<Paragraph>().ToArray();

    private static string Text(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));

    [Fact]
    public void TwoParagraphs_InTheMiddleOfALine_JoinBothSides() => UiThread.Run(() =>
    {
        var p = new Paragraph { Inlines = { new Run { Text = "Hello World" } } };
        var ed = Editor(p);
        PlaceCaret(ed, p, 6);
        ed.InsertHtml("<p>A1</p><p>B2</p>");

        var ps = Paras(ed);
        Assert.Equal(new[] { "Hello A1", "B2World" }, ps.Select(Text));
        Assert.All(ps, q => Assert.Single(q.Inlines)); // equal-format runs rejoined
        Assert.Same(ps[1], Caret(ed).Paragraph);
        Assert.Equal(2, Caret(ed).Offset);
    });

    [Fact]
    public void AList_PastedOntoAnEmptyLine_StaysAList() => UiThread.Run(() =>
    {
        var p = new Paragraph { Inlines = { new Run { Text = "" } } };
        var ed = Editor(p);
        PlaceCaret(ed, p, 0);
        ed.InsertHtml("<ul><li>a</li><li>b</li></ul>");

        var ps = Paras(ed);
        Assert.Equal(new[] { "a", "b" }, ps.Select(Text));
        Assert.All(ps, q => Assert.Equal(ListKind.Bullet, q.ListType));
    });

    [Fact]
    public void AHeading_PastedOntoAnEmptyLine_StaysAHeading() => UiThread.Run(() =>
    {
        var p = new Paragraph { Inlines = { new Run { Text = "" } } };
        var ed = Editor(p);
        PlaceCaret(ed, p, 0);
        ed.InsertHtml("<h1>T</h1><p>x</p>");

        var ps = Paras(ed);
        Assert.Equal(new[] { "T", "x" }, ps.Select(Text));
        Assert.Equal(1, ps[0].HeadingLevel);
        Assert.Equal(0, ps[1].HeadingLevel);
    });

    [Fact]
    public void TwoParagraphs_AtALinesEnd_LeaveNoEmptyRunOrParagraph() => UiThread.Run(() =>
    {
        var p = new Paragraph { Inlines = { new Run { Text = "Hello" } } };
        var ed = Editor(p);
        PlaceCaret(ed, p, 5);
        ed.InsertHtml("<p>A1</p><p>B2</p>");

        var ps = Paras(ed);
        Assert.Equal(new[] { "HelloA1", "B2" }, ps.Select(Text));
        Assert.All(ps, q => Assert.Single(q.Inlines));
        Assert.Same(ps[1], Caret(ed).Paragraph);
        Assert.Equal(2, Caret(ed).Offset);
    });

    // ---- a selection is replaced, as every paste replaces it (AvaloniaRichEditor's InsertHtml the same) ----

    private static void Select(RichEditor ed, Paragraph from, int start, Paragraph to, int end)
    {
        PlaceCaret(ed, to, end);
        typeof(RichEditor).GetField("_selStart", NP)!.SetValue(ed, new TextPointer(from, start));
    }

    [Theory]
    [InlineData("X", 1, 0, 3, "aXd|efgh")]                       // in a line
    [InlineData("X", 1, 1, 2, "aXgh")]                           // across lines
    [InlineData("<p>X</p><p>Y</p>", 1, 1, 2, "aX|Ygh")]
    [InlineData("<p>X</p><p>Y</p>", 0, 1, 4, "X|Y")]             // everything
    [InlineData("<p><br></p>", 1, 0, 3, "ad|efgh")]              // an empty line in place of text
    public void InsertHtml_ReplacesTheSelection_AsOneUndoStep(string html, int start, int endLine, int end, string expected) => UiThread.Run(() =>
    {
        var lines = new[] { new Paragraph { Inlines = { new Run { Text = "abcd" } } }, new Paragraph { Inlines = { new Run { Text = "efgh" } } } };
        var ed = Editor(lines);
        Select(ed, lines[0], start, lines[endLine], end);
        string before = ed.ToJson();

        ed.InsertHtml(html);

        Assert.Equal(expected, string.Join("|", Paras(ed).Select(Text)));
        Assert.False(ed.HasSelection);
        string after = ed.ToJson();
        ed.Undo();
        Assert.Equal(before, ed.ToJson());
        Assert.False(ed.CanUndo);
        ed.Redo();
        Assert.Equal(after, ed.ToJson());
    });

    [Fact]
    public void InsertHtml_OverABlockOfCells_EmptiesThem_AndGoesInTheFirst() => UiThread.Run(() =>
    {
        var tb = new TableBlock(2, 2);
        var cells = tb.LogicalCells().Select(x => x.cell).ToArray();
        for (int i = 0; i < 4; i++) ((Paragraph)cells[i].Blocks[0]).Inlines.Add(new Run { Text = "abcd"[i].ToString() });
        var doc = new FlowDocument();
        doc.Blocks.Clear();
        doc.Blocks.Add(tb);
        var ed = new RichEditor { Document = doc };
        Select(ed, (Paragraph)cells[0].Blocks[0], 0, (Paragraph)cells[1].Blocks[0], 1); // the first row

        ed.InsertHtml("X");

        Assert.Equal(new[] { "X", "", "c", "d" }, tb.LogicalCells().Select(x => string.Concat(x.cell.Blocks.OfType<Paragraph>().Select(Text))));
    });

    // Nothing to put in and nothing to delete (Shift+Left from behind a table reaches into its last cell): no undo step.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnEmptyLine_OverASelectionThatHoldsNothing_IsNotAnEdit(bool html) => UiThread.Run(() =>
    {
        var tb = new TableBlock(1, 1);
        var doc = new FlowDocument();
        doc.Blocks.Clear();
        doc.Blocks.Add(tb);
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "after" } } });
        var ed = new RichEditor { Document = doc };
        ed.MarkSaved();
        Select(ed, (Paragraph)tb.Cells[0][0].Blocks[0], 0, (Paragraph)doc.Blocks[^1], 0);
        Assert.True(ed.HasSelection);
        string before = ed.ToJson();

        if (html) ed.InsertHtml("<p><br></p>");
        else ed.InsertJson(WinUIRichEditor.Formatters.DocumentSerializer.Serialize(new FlowDocument { Blocks = { new Paragraph() } }));

        Assert.Equal((before, false, false), (ed.ToJson(), ed.CanUndo, ed.IsModified));
    });
}
