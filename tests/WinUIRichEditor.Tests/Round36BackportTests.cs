using System;
using System.Linq;
using System.Reflection;
using Windows.System;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The upstream audit of 2026-12-18 (undo symmetry, text units, host re-entrancy), checked here:
/// a command that changes nothing records no undo step, the line-break control characters become the model's
/// line break, and a document assigned by the host takes the caret and the selection with it.</summary>
[Collection(UiTests.Collection)]
public class Round36BackportTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    private static Paragraph P(string text)
    {
        var p = new Paragraph();
        p.Inlines.Add(new Run { Text = text });
        return p;
    }

    private static RichEditor NewEditor(params string[] paragraphs)
    {
        var doc = new FlowDocument();
        foreach (var t in paragraphs) doc.Blocks.Add(P(t));
        return new RichEditor { Document = doc };
    }

    private static void Select(RichEditor ed, Paragraph p, int from, int to)
    {
        T.GetField("_selStart", NP)!.SetValue(ed, new TextPointer(p, from));
        T.GetField("_selEnd", NP)!.SetValue(ed, new TextPointer(p, to));
        T.GetField("_caret", NP)!.SetValue(ed, new TextPointer(p, to));
    }

    private static TextPointer Field(RichEditor ed, string name) => (TextPointer)T.GetField(name, NP)!.GetValue(ed)!;

    private static string TextOf(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));

    private static Paragraph First(RichEditor ed) => ed.Document!.Blocks.OfType<Paragraph>().First();

    private static void Run(string command, RichEditor ed)
    {
        switch (command)
        {
            case "highlight-none": ed.SetHighlight(null); break;
            case "foreground-auto": ed.SetForeground(null); break;
            case "clear-formatting": ed.ClearFormatting(); break;
            case "remove-link": ed.SetHyperlink(null); break;
            case "tag-none": ed.SetRunTag(null); break;
            default: throw new ArgumentException(command);
        }
    }

    // ---- a command that changes nothing records nothing --------------------------------------------

    [Theory]
    [InlineData("highlight-none")]
    [InlineData("foreground-auto")]
    [InlineData("clear-formatting")]
    [InlineData("remove-link")]
    [InlineData("tag-none")]
    public void OnASelectionItDoesNotChange_RecordsNothing(string command) => UiThread.Run(() =>
    {
        var ed = NewEditor("plain words");
        Select(ed, First(ed), 0, 5);
        Run(command, ed);
        Assert.False(ed.CanUndo);
        Assert.Single(First(ed).Inlines); // and the run was not split for nothing
    });

    [Theory]
    [InlineData("highlight-none")]
    [InlineData("clear-formatting")]
    public void OnTheCaretWordItDoesNotChange_RecordsNothing(string command) => UiThread.Run(() =>
    {
        var ed = NewEditor("plain words");
        Select(ed, First(ed), 2, 2);
        Run(command, ed);
        Assert.False(ed.CanUndo);
    });

    [Fact]
    public void OnACellBlockItDoesNotChange_RecordsNothing() => UiThread.Run(() =>
    {
        var tb = new TableBlock(1, 2);
        foreach (var (r, c, cell) in tb.LogicalCells()) ((Run)cell.Para.Inlines[0]).Text = $"{r}{c}";
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph());
        doc.Blocks.Add(tb);
        doc.Blocks.Add(new Paragraph());
        var ed = new RichEditor { Document = doc };
        Select(ed, tb.Cells[0][0].Para, 1, 1);
        Assert.True((bool)T.GetMethod("TryCellBlockKey", NP)!.Invoke(ed, new object[] { VirtualKey.F5, false, false, false })!);
        ed.SetHighlight(null);
        Assert.False(ed.CanUndo);
    });

    // The same commands still record when there is something to change.
    [Fact]
    public void ACommandThatChanges_StillRecordsOneStep() => UiThread.Run(() =>
    {
        var ed = NewEditor("plain words");
        Select(ed, First(ed), 0, 5);
        ed.SetHighlight(Windows.UI.Color.FromArgb(255, 255, 255, 0));
        Assert.True(ed.CanUndo);
        Select(ed, First(ed), 0, 5);
        ed.SetHighlight(null);
        ed.Undo();
        Assert.NotNull(First(ed).Inlines.OfType<Run>().First().Background);
    });

    [Fact]
    public void TheHeadingLevelAParagraphAlreadyHas_RecordsNothing() => UiThread.Run(() =>
    {
        var ed = NewEditor("title");
        Select(ed, First(ed), 0, 0);
        ed.SetHeading(2);
        ed.SetHeading(2);
        ed.Undo(); // one step: the paragraph is body text again
        Assert.Equal(0, First(ed).HeadingLevel);
        Assert.False(ed.CanUndo);
    });

    // Re-applying the level is how a heading's look comes back: that is an edit.
    [Fact]
    public void TheSameHeadingLevel_OverRunsThatLeftItsLook_IsAnEdit() => UiThread.Run(() =>
    {
        var ed = NewEditor("title");
        Select(ed, First(ed), 0, 0);
        ed.SetHeading(2);
        Select(ed, First(ed), 0, 5);
        ed.SetFontSize(9);
        Select(ed, First(ed), 0, 0);
        ed.SetHeading(2);
        Assert.NotEqual(9, First(ed).Inlines.OfType<Run>().First().FontSize);
        ed.Undo();
        Assert.Equal(9, First(ed).Inlines.OfType<Run>().First().FontSize);
    });

    // ---- line-break control characters --------------------------------------------------------------

    [Theory]
    [InlineData("\v")]
    [InlineData("\f")]
    [InlineData("\u0085")]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    [InlineData("\r\n")]
    public void InsertedText_TakesTheModelsLineBreak(string br) => UiThread.Run(() =>
    {
        var ed = NewEditor("");
        Select(ed, First(ed), 0, 0);
        ed.InsertText("a" + br + "b");
        Assert.Equal("a\nb", TextOf(First(ed)));
    });

    [Theory]
    [InlineData("\v")]
    [InlineData("\u2028")]
    public void PastedPlainText_BreaksParagraphsAtThem(string br) => UiThread.Run(() =>
    {
        var ed = NewEditor("");
        Select(ed, First(ed), 0, 0);
        T.GetMethod("InsertPlainTextBlock", NP)!.Invoke(ed, new object[] { "a" + br + "b" });
        Assert.Equal(new[] { "a", "b" }, ed.Document!.Blocks.OfType<Paragraph>().Select(TextOf).ToArray());
    });

    [Theory]
    [InlineData("\v")]
    [InlineData("\u2028")]
    public void ReplaceAll_PutsTheModelsLineBreak(string br) => UiThread.Run(() =>
    {
        var ed = NewEditor("x-y");
        Select(ed, First(ed), 0, 0);
        Assert.Equal(1, ed.ReplaceAll("-", br, true));
        Assert.Equal("x\ny", TextOf(First(ed)));
    });

    // ---- a document assigned by the host ------------------------------------------------------------

    [Fact]
    public void AssigningADocument_MovesTheCaretAndTheSelectionIntoIt() => UiThread.Run(() =>
    {
        var ed = NewEditor("old text");
        var old = First(ed);
        Select(ed, old, 0, 3);
        var next = new FlowDocument();
        next.Blocks.Add(P("new"));
        ed.Document = next;
        foreach (var f in new[] { "_caret", "_selStart", "_selEnd" })
            Assert.NotSame(old, Field(ed, f).Paragraph);
        ed.InsertText("!");
        Assert.Contains("!", TextOf(First(ed)));
        Assert.Equal("old text", TextOf(old));
    });
}
