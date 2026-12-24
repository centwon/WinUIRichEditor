using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.UI.Xaml.Controls;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The behaviour changes of 1.5.0, as in upstream's Release15BehaviourTests. Each failed before its change; the ones
/// marked "Control" hold what was to stay as it was.</summary>
[Collection(UiTests.Collection)]
public class Release15BehaviourTests
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private static object? Call(object o, string name, params object?[] args)
    {
        var m = o.GetType().GetMethods(Any).First(x => x.Name == name && x.GetParameters().Length == args.Length);
        try { return m.Invoke(o, args); }
        catch (TargetInvocationException t) when (t.InnerException != null) { ExceptionDispatchInfo.Capture(t.InnerException).Throw(); throw; }
    }
    private static void Set(object o, string f, object? v) => o.GetType().GetField(f, Any)!.SetValue(o, v);
    private static T Get<T>(object o, string f) => (T)o.GetType().GetField(f, Any)!.GetValue(o)!;

    private static Paragraph P(string t) => new() { Inlines = { new Run { Text = t, FontSize = 10 } } };
    private static FlowDocument Doc(params Block[] blocks) { var d = new FlowDocument(); d.Blocks.AddRange(blocks); return d; }
    private static string Text(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));
    private static TableBlock Table(int rows, int cols)
    {
        var tb = new TableBlock(rows, cols);
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++) { tb.Cells[r][c].Blocks.Clear(); tb.Cells[r][c].Blocks.Add(P($"{r}{c}")); }
        return tb;
    }
    private static string Grid(TableBlock tb) => string.Join("|", tb.Cells.Select(row => string.Join(",", row.Select(c => Text(c.Para)))));

    // ---- deleting rows and columns from the menu ------------------------------------------------------------

    private static (RichEditor ed, TableBlock tb) Selected(int r0, int c0, int r1, int c1)
    {
        var tb = Table(4, 3);
        var ed = new RichEditor { Document = Doc(P("above"), tb, P("below")) };
        Set(ed, "_selStart", new TextPointer(tb.Cells[r0][c0].Para, 0));
        Set(ed, "_selEnd", new TextPointer(tb.Cells[r1][c1].Para, 2));
        Set(ed, "_caret", new TextPointer(tb.Cells[r1][c1].Para, 2));
        return (ed, tb);
    }

    // A flyout item's click cannot be raised from a test, so its enabled state is read and the command it runs is called.
    private static void Menu(RichEditor ed, TableBlock tb, int r, int c, string key)
    {
        var item = ((MenuFlyoutSubItem)Call(ed, "BuildTableSubmenu", tb, r, c)!).Items.OfType<MenuFlyoutItem>()
            .Single(m => m.Text == RichEditorLocalization.GetString(key));
        Assert.True(item.IsEnabled);
        var (r0, r1, c0, c1) = ((int, int, int, int))Call(ed, "DeleteRange", tb, r, c)!;
        if (key == "DeleteRow") Call(ed, "TableDeleteRows", tb, r0, r1); else Call(ed, "TableDeleteColumns", tb, c0, c1);
    }

    [Fact]
    public void DeleteRow_FromTheMenu_TakesEverySelectedRow_InOneUndoStep() => UiThread.Run(() =>
    {
        var (ed, tb) = Selected(1, 0, 2, 1);
        Menu(ed, tb, 2, 0, "DeleteRow");
        Assert.Equal("00,01,02|30,31,32", Grid(tb));
        Assert.Same(tb.Cells[1][0].Para, Get<TextPointer>(ed, "_caret").Paragraph);
        ed.Undo();
        Assert.Equal(4, ed.Document!.Blocks.OfType<TableBlock>().Single().Rows);
    });

    [Fact]
    public void DeleteColumn_FromTheMenu_TakesEverySelectedColumn() => UiThread.Run(() =>
    {
        var (ed, tb) = Selected(0, 1, 1, 2);
        Menu(ed, tb, 0, 1, "DeleteColumn");
        Assert.Equal("00|10|20|30", Grid(tb));
    });

    [Theory]
    [InlineData("DeleteRow")]
    [InlineData("DeleteColumn")]
    public void DeletingEveryRowOrColumn_FromTheMenu_TakesTheTable(string key) => UiThread.Run(() =>
    {
        var (ed, tb) = Selected(0, 0, 3, 2);
        Menu(ed, tb, 0, 0, key);
        Assert.Empty(ed.Document!.Blocks.OfType<TableBlock>());
        ed.Undo();
        Assert.Single(ed.Document!.Blocks.OfType<TableBlock>());
    });

    // Control: a cell outside the selected ones is that cell's row, and the public command keeps its one row.
    [Fact]
    public void OneRow_IsStillOneRow() => UiThread.Run(() =>
    {
        var (ed, tb) = Selected(0, 0, 1, 1);
        Menu(ed, tb, 3, 0, "DeleteRow");
        Assert.Equal("00,01,02|10,11,12|20,21,22", Grid(tb));
        var (ed2, tb2) = Selected(0, 0, 1, 1);
        ed2.DeleteRow();
        Assert.Equal(3, tb2.Rows);
    });

    // ---- a column added to a table that fills the page ------------------------------------------------------

    [Fact]
    public void AddingAColumn_ToATableAsWideAsTheText_ShrinksTheColumnsInProportion() => UiThread.Run(() =>
    {
        var tb = Table(2, 3);
        var ed = new RichEditor { Document = Doc(P("above"), tb, P("below")) };
        double room = Get<double>(ed, "_layoutWidth") - 20;
        tb.ColumnWidths[0] = room / 2; tb.ColumnWidths[1] = tb.ColumnWidths[2] = room / 4;
        Assert.True(ed.InsertTableColumn(tb, 3));
        Assert.Equal(room, tb.ColumnWidths.Sum(), 3);
        Assert.Equal(2, tb.ColumnWidths[0] / tb.ColumnWidths[1], 6);
    });

    [Fact]
    public void AddingAColumn_ToATableInACell_KeepsItInTheCell() => UiThread.Run(() =>
    {
        var outer = Table(1, 2);
        outer.ColumnWidths[0] = 210;
        var inner = Table(1, 2);
        outer.Cells[0][0].Blocks.Add(inner);
        outer.Cells[0][0].Blocks.Add(P("tail"));
        var ed = new RichEditor { Document = Doc(outer, P("below")) };
        Assert.True(ed.InsertTableColumn(inner, 1));
        Assert.Equal(200, inner.ColumnWidths.Sum(), 3);
    });

    // Control: a table with room grows by its new column, and one already wider than the text keeps the width it had.
    [Fact]
    public void AddingAColumn_WithRoom_OrPastTheEdgeAlready_KeepsTheRest() => UiThread.Run(() =>
    {
        var small = Table(1, 2);
        var wide = Table(1, 2);
        wide.ColumnWidths[0] = 900; wide.ColumnWidths[1] = 100;
        var ed = new RichEditor { Document = Doc(small, P("mid"), wide, P("below")) };
        ed.InsertTableColumn(small, 1);
        Assert.Equal(new[] { 100.0, 100, 100 }, small.ColumnWidths);
        ed.InsertTableColumn(wide, 2);
        Assert.Equal(1000, wide.ColumnWidths.Sum(), 3);
    });

    // ---- footnotes ------------------------------------------------------------------------------------------

    private static FlowDocument Rtf(string body) => RtfDocumentFormatter.Parse(@"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}}" + body + "}");
    private static string Shape(FlowDocument d) => string.Join("|", d.Blocks.Select(b => b is Paragraph p ? Text(p) : b.GetType().Name));

    [Theory]
    // Word: the mark, then the note with the mark again.
    [InlineData(@"\pard one{\super\chftn}{\footnote\pard\plain\s1 {\super\chftn} First note.} two\par\pard three\par", "one[1] two|three|[1] First note.")]
    [InlineData(@"\pard one{\super\chftn{\footnote\pard\plain {\super\chftn} First.}} two{\super\chftn{\footnote\ftnalt\pard\plain {\super\chftn} End.}}\par", "one[1] two[2]|[1] First.|[2] End.")]
    // LibreOffice marks the group as optional.
    [InlineData(@"\pard one{\super\chftn}{\*\footnote\pard\plain {\super\chftn} Note.} two\par", "one[1] two|[1] Note.")]
    // A mark of the author's own.
    [InlineData(@"\pard one{\super *}{\footnote\pard\plain * Own.} two{\super\chftn}{\footnote {\super\chftn} Next.}\par", "one* two[1]|* Own.|[1] Next.")]
    [InlineData(@"\pard one{\super\chftn}{\footnote\pard {\super\chftn} A\par\pard B\par} two\par", "one[1] two|[1] A|B")]
    // What the author deleted, with its note.
    [InlineData(@"\pard one{\deleted x{\super\chftn}{\footnote\pard {\super\chftn} Gone.}} two{\super\chftn}{\footnote {\super\chftn} Kept.}\par", "one two[1]|[1] Kept.")]
    public void AFootnote_GoesToTheEndOfTheDocument(string body, string shape) => Assert.Equal(shape, Shape(Rtf(body)));

    // The note's own \pard and \qr were taken by the paragraph it hangs from, and in a cell its \par split the cell.
    [Fact]
    public void AFootnote_LeavesItsParagraphAndItsCellAlone()
    {
        var doc = Rtf(@"\pard\qc\li300 title{\super\chftn}{\footnote\pard\plain\qr {\b\chftn} note} end\par"
            + @"\trowd\cellx3000\cellx6000\pard\intbl a{\super\chftn}{\footnote\pard\plain {\super\chftn} in\par cell} b\cell c\cell\row\pard\par");
        var title = (Paragraph)doc.Blocks[0];
        Assert.Equal((Microsoft.UI.Xaml.TextAlignment.Center, 20.0), (title.TextAlignment, title.Indent));
        var tb = doc.Blocks.OfType<TableBlock>().Single();
        Assert.Equal("a[2] b", Text(Assert.IsType<Paragraph>(Assert.Single(tb.Cells[0][0].Blocks))));
        Assert.Equal("c", Text(tb.Cells[0][1].Para));
        var tail = doc.Blocks.OfType<Paragraph>().Select(Text).ToList();
        Assert.Equal(new[] { "[1] note", "[2] in", "cell" }, tail.TakeLast(3));
        var note = doc.Blocks.OfType<Paragraph>().First(p => Text(p) == "[1] note");
        Assert.Equal(Microsoft.UI.Xaml.TextAlignment.Right, note.TextAlignment);
    }

    // A file cut off inside a note is still a damaged file, and notes in notes do not take the stack.
    [Fact]
    public void ADamagedFootnote_IsReported_AndDeepOnesAreSafe()
    {
        Assert.False(RtfDocumentFormatter.TryParse(@"{\rtf1\pard one{\footnote note", out _, out _));
        var deep = @"{\rtf1\pard one" + string.Concat(Enumerable.Repeat(@"{\footnote ", 100_000)) + "x" + new string('}', 100_000) + @"\par}";
        Assert.True(RtfDocumentFormatter.TryParse(deep, out var doc, out _));
        Assert.Equal("one|x", Shape(doc));
    }

    // ---- the paper, picked from the toolbar -----------------------------------------------------------------

    private static (RichEditor ed, RichEditorToolbar tb) WithToolbar()
    {
        var ed = new RichEditor { PageSize = RichEditorPageSize.A4, ViewMode = RichEditorViewMode.Page };
        ed.LoadHtml("<p>text</p>");
        var tb = new RichEditorToolbar { Target = ed, ToolbarLevel = ToolbarLevel.Maximum };
        Call(tb, "Sync");
        Assert.False(ed.IsModified);
        return (ed, tb);
    }

    [Fact]
    public void PickingAPaper_IsAChangeToSave() => UiThread.Run(() =>
    {
        var (ed, tb) = WithToolbar();
        int raised = 0;
        ed.IsModifiedChanged += (_, _) => raised++;
        var combo = Get<ComboBox>(tb, "_paper");
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().First(i => Equals(i.Content, "A5"));
        Assert.Equal(RichEditorPageSize.A5, ed.PageSize);
        Assert.True(ed.IsModified);
        Assert.Equal(1, raised);
    });

    // Control: the host's own setting is not the reader's change, nor is picking what is there already; a viewer changes
    // nothing it could save.
    [Fact]
    public void AHostsPaper_OrTheSameOne_IsNot() => UiThread.Run(() =>
    {
        var (ed, _) = WithToolbar();
        ed.PageSize = RichEditorPageSize.A5;
        ed.PageMargin = new PageMargins(10);
        ed.EditDocumentPageSetup(() => ed.PageSize = RichEditorPageSize.A5);
        Assert.False(ed.IsModified);
        ed.IsReadOnly = true;
        ed.EditDocumentPageSetup(() => ed.PageSize = RichEditorPageSize.A4);
        Assert.False(ed.IsModified);
    });

    // ---- a picture on another machine, spelled as a local path ----------------------------------------------

    // Uri does not call these UNC, but the path they give is \\host\share, and opening it offers the user's credentials to
    // that host. 192.0.2.0/24 is reserved for documentation: nothing answers, so a try to connect shows as time (21 s).
    [Theory]
    [InlineData("file:///%2F192.0.2.151/share/a.png")]
    [InlineData("file:///%5C192.0.2.152/share/a.png")]
    [InlineData("ms-clipboard-file:///%2F192.0.2.153/share/a.png")]
    [InlineData("file://192.0.2.154/share/a.png")]
    public void APictureOnAnotherMachine_IsNeverOpened(string src)
    {
        var (doc, took) = UiThread.Run(() =>
        {
            var clock = Stopwatch.StartNew(); // on the UI thread: starting it takes a while the first time
            return (HtmlDocumentFormatter.ParseHtml($"<p>a</p><img src=\"{src}\">", true), clock.Elapsed);
        });
        Assert.True(took < TimeSpan.FromSeconds(10), $"took {took}");
        Assert.DoesNotContain(doc.Blocks, b => b is ImageBlock { RawBytes: not null });
    }
}
