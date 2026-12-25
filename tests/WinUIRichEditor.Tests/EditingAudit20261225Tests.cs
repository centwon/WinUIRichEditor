using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.System;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The file-by-file audit of 2026-12-25, editing half: keys, pointer, selection, menus and tables. Every test here
/// failed on the code before it, except the ones marked "Control".</summary>
[Collection(UiTests.Collection)]
public class EditingAudit20261225Tests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    private sealed class FakeCapture(RichEditor editor) : RichEditor.IPointerCapture
    {
        private bool _held;
        public void Capture() => _held = true;
        public void Release() { if (!_held) return; _held = false; editor.PointerCaptureLostCore(); }
    }

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { PageSize = RichEditorPageSize.Continuous, Width = 800, Height = 600 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static void Hosted(FlowDocument doc, Action<RichEditor> body)
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            ed.IsReadOnly = false;
            ed.Document = doc;
            ed.UpdateLayout();
            Set(ed, "_lastPressTime", DateTime.MinValue);
            Set(ed, "_clickCount", 0);
            Draw(ed);
            try { body(ed); }
            finally { Call(ed, "EndPointerDrags"); ed.CancelFormatPainter(); ed.ClearFindHighlight(); ed.IsReadOnly = false; }
        });
    }

    private static object? Call(RichEditor ed, string name, params object?[] args)
    {
        try { return T.GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(ed, args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }

    private static void Draw(RichEditor ed)
    {
        Call(ed, "RelayoutToViewport");
        Paint(ed);
    }

    private static void Paint(RichEditor ed)
    {
        using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 800, 2000, 96);
        using var ds = rt.CreateDrawingSession();
        Call(ed, "DrawDocument", ds, new Rect(0, 0, 800, 2000));
    }

    private static object? Field(RichEditor ed, string f) => T.GetField(f, NP)!.GetValue(ed);
    private static void Set(RichEditor ed, string f, object? v) => T.GetField(f, NP)!.SetValue(ed, v);
    private static TextPointer Caret(RichEditor ed) => (TextPointer)Field(ed, "_caret")!;
    private static void Select(RichEditor ed, Paragraph a, int ao, Paragraph b, int bo, double x = 10)
    {
        Set(ed, "_selStart", new TextPointer(a, ao));
        Set(ed, "_selEnd", new TextPointer(b, bo));
        Set(ed, "_caret", new TextPointer(b, bo));
        Set(ed, "_desiredCaretX", x);
        Set(ed, "_coalesceKey", null);
    }
    private static void At(RichEditor ed, Paragraph p, int o, double x = 10) => Select(ed, p, o, p, o, x);
    private static bool Press(RichEditor ed, VirtualKey k, bool shift = false, bool ctrl = false, bool alt = false) => ed.HandleKeyDown(k, shift, ctrl, alt);

    private static string Text(Paragraph p) => string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : "#"));
    private static string Shape(RichEditor ed) => string.Join("|", ed.Document!.Blocks.Select(b => b is Paragraph p ? Text(p) : b.GetType().Name));
    private static Paragraph P(string text, double size = 10) => new() { Inlines = { new Run { Text = text, FontSize = size } } };
    private static FlowDocument Doc(params Block[] blocks) { var d = new FlowDocument(); foreach (var b in blocks) d.Blocks.Add(b); return d; }
    private static TableBlock Table(int rows, int cols)
    {
        var t = new TableBlock(rows, cols);
        for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) ((Run)t.Cells[r][c].Para.Inlines[0]).Text = $"c{r}{c}";
        return t;
    }
    private static void Fill(TableCell cell, params Block[] blocks) { cell.Blocks.Clear(); foreach (var b in blocks) cell.Blocks.Add(b); }

    private static Point PointOf(RichEditor ed, Paragraph p, int offset)
    {
        object boxed = Call(ed, "CaretToDocPoint", new TextPointer(p, offset))!;
        return new Point((double)boxed.GetType().GetField("Item1")!.GetValue(boxed)!, (double)boxed.GetType().GetField("Item2")!.GetValue(boxed)!);
    }
    private static RichEditor.PointerStep Step(Point at, FakeCapture cap, bool right = false) => new(at, right, false, false, cap);
    private static TextPointer Hit(RichEditor ed, double x, double y) => (TextPointer)Call(ed, "GetPositionFromPoint", new Point(x, y))!;
    private static double Height(RichEditor ed, TableBlock tb)
    {
        object tl = Call(ed, "LayoutTable", tb, 10.0, 0.0)!;
        return (double)tl.GetType().GetField("TotalHeight")!.GetValue(tl)!;
    }
    private static Rect[] ColumnBands(RichEditor ed, TableBlock tb, int col)
        => ((IList)((IDictionary)Field(ed, "_columnBoundaries")!)[tb]!).Cast<object>().Select(o => o.GetType().GetFields())
           .Zip(((IList)((IDictionary)Field(ed, "_columnBoundaries")!)[tb]!).Cast<object>(), (f, o) => (col: (int)f[0].GetValue(o)!, rect: (Rect)f[^1].GetValue(o)!))
           .Where(x => x.col == col).Select(x => x.rect).ToArray();

    // ---- the caret ------------------------------------------------------------------------------------------

    // The step up or down was 14 px past the line, whatever stood there: a line of small text was stepped over.
    [Fact]
    public void UpAndDown_StopAtALineOfSmallText()
    {
        Paragraph a = P("above"), small = new() { LineSpacing = 0.8, MarginBottom = 0, Inlines = { new Run { Text = "small", FontSize = 5 } } }, b = P("below");
        a.MarginBottom = 0;
        Hosted(Doc(a, small, b), ed =>
        {
            At(ed, a, 1); Press(ed, VirtualKey.Down); Assert.Same(small, Caret(ed).Paragraph);
            At(ed, b, 1); Press(ed, VirtualKey.Up); Assert.Same(small, Caret(ed).Paragraph);
        });
    }

    // Down into a cell whose first line wraps between two characters: past its end the caret belongs to that line.
    [Fact]
    public void DownIntoACell_PastAWrappedLine_StaysOnThatLine()
    {
        var t = new TableBlock(1, 1);
        var p = P(new string('가', 300));
        Fill(t.Cells[0][0], p);
        var above = P("above");
        Hosted(Doc(above, t, P("")), ed =>
        {
            At(ed, above, 1, x: 5000);
            Press(ed, VirtualKey.Down);
            Assert.Same(p, Caret(ed).Paragraph);
            Assert.InRange(Caret(ed).Offset, 1, 299);
            Assert.True(Caret(ed).AtLineEnd);
        });
    }

    // End on an empty line made with Shift+Enter: the caret drew at the end of the line above.
    [Fact]
    public void End_OnABlankSoftLine_StaysThere()
    {
        var p = P("a\n\nb");
        Hosted(Doc(p), ed =>
        {
            At(ed, p, 2);
            double y = PointOf(ed, p, 2).Y;
            Press(ed, VirtualKey.End);
            Assert.Equal(2, Caret(ed).Offset);
            object drawn = Call(ed, "CaretToDocPoint", Caret(ed))!;
            Assert.Equal(y, (double)drawn.GetType().GetField("Item2")!.GetValue(drawn)!, 1);
        });
    }

    // The nearest line to a point a page down was the caret's own, over and over, with a picture taller than the window next.
    [Fact]
    public void PageDownAndUp_GoPastATallPicture()
    {
        Paragraph above = P("above"), below = P("below");
        Hosted(Doc(above, new ImageBlock { Width = 100, Height = 4000 }, below), ed =>
        {
            At(ed, above, 1);
            for (int i = 0; i < 9 && Caret(ed).Paragraph == above; i++) Press(ed, VirtualKey.PageDown);
            Assert.Same(below, Caret(ed).Paragraph);
            for (int i = 0; i < 9 && Caret(ed).Paragraph == below; i++) Press(ed, VirtualKey.PageUp);
            Assert.Same(above, Caret(ed).Paragraph);
        });
    }

    // ---- a click in a cell ------------------------------------------------------------------------------------

    [Fact]
    public void AClickInACell_BesideItsText_GoesToTheNearestLine()
    {
        var t = new TableBlock(1, 2);
        Paragraph first = P("first"), last = P("last one");
        Fill(t.Cells[0][0], first, P("middle"), last);
        var alone = P("alone");
        Fill(t.Cells[0][1], alone);
        Hosted(Doc(P("x"), t, P("y")), ed =>
        {
            double x = PointOf(ed, first, 0).X;
            var top = PointOf(ed, first, 0);
            var at = Hit(ed, x + 1, ((Rect)((IDictionary)Field(ed, "_tableRects")!)[t]!).Y + 1); // the padding above the text
            Assert.Same(first, at.Paragraph);
            Assert.Equal(0, at.Offset);
            var beside = PointOf(ed, alone, 0);
            var below = Hit(ed, beside.X + 1, PointOf(ed, last, 0).Y + 4); // under the one line of the other cell
            Assert.Same(alone, below.Paragraph);
            Assert.Equal(0, below.Offset);
        });
    }

    // ---- typing, deleting, Enter --------------------------------------------------------------------------------

    [Fact]
    public void TypingOverASelection_IsOneUndoStep()
    {
        var p = P("hello world");
        Hosted(Doc(p), ed =>
        {
            Select(ed, p, 6, p, 11);
            ed.HandleCharacter('a'); ed.HandleCharacter('b');
            Assert.Equal("hello ab", Shape(ed));
            ed.Undo();
            Assert.Equal("hello world", Shape(ed));
        });
    }

    // Control: what was typed before the selection was made is a step of its own.
    [Fact]
    public void TypingOverASelection_LeavesTheTypingBeforeItAlone()
    {
        var p = P("");
        Hosted(Doc(p), ed =>
        {
            At(ed, p, 0);
            ed.HandleCharacter('a'); ed.HandleCharacter('b');
            Set(ed, "_selStart", new TextPointer(p, 1));
            ed.HandleCharacter('c');
            Assert.Equal("ac", Shape(ed));
            ed.Undo();
            Assert.Equal("ab", Shape(ed));
            ed.Undo();
            Assert.Equal("", Shape(ed));
        });
    }

    [Fact]
    public void Typing_AfterSteppingOutOfAPicture_IsItsOwnUndoStep()
    {
        var p = P("");
        Hosted(Doc(p, new ImageBlock { Width = 20, Height = 20 }, P("z")), ed =>
        {
            At(ed, p, 0);
            ed.HandleCharacter('a');
            Press(ed, VirtualKey.Right); // the picture is selected
            Press(ed, VirtualKey.Left);  // and left again
            Assert.Same(p, Caret(ed).Paragraph);
            ed.HandleCharacter('b');
            ed.Undo();
            Assert.Equal("a|ImageBlock|z", Shape(ed));
        });
    }

    // An empty list item ends the list, as in Word, HWP and upstream. Enter only ever added another one.
    [Theory]
    [InlineData(false), InlineData(true)]
    public void Enter_OnAnEmptyListItem_LeavesTheList(bool inCell)
    {
        Paragraph one = P("one"), empty = P("");
        one.ListType = empty.ListType = ListKind.Bullet;
        FlowDocument doc;
        if (inCell) { var t = new TableBlock(1, 1); Fill(t.Cells[0][0], one, empty); doc = Doc(P(""), t, P("")); }
        else doc = Doc(one, empty);
        Hosted(doc, ed =>
        {
            At(ed, empty, 0);
            Press(ed, VirtualKey.Enter);
            Assert.Equal(ListKind.None, Caret(ed).Paragraph!.ListType);
            Assert.Same(empty, Caret(ed).Paragraph);
            Assert.Equal(ListKind.Bullet, one.ListType);
            Press(ed, VirtualKey.Enter); // now a plain line: a new one
            Assert.NotSame(empty, Caret(ed).Paragraph);
        });
    }

    [Theory]
    [InlineData(VirtualKey.Back, false), InlineData(VirtualKey.Delete, false)]
    [InlineData(VirtualKey.Back, true), InlineData(VirtualKey.Delete, true)]
    public void BackspaceAndDelete_RemoveADivider(VirtualKey key, bool inCell)
    {
        Paragraph a = P("a"), b = P("b");
        var line = new DividerBlock();
        var t = new TableBlock(1, 1);
        if (inCell) Fill(t.Cells[0][0], a, line, b);
        Hosted(inCell ? Doc(P(""), t, P("")) : Doc(a, line, b), ed =>
        {
            if (key == VirtualKey.Back) At(ed, b, 0); else At(ed, a, 1);
            Press(ed, key);
            var blocks = inCell ? t.Cells[0][0].Blocks : (IList<Block>)ed.Document!.Blocks;
            Assert.Equal(new Block[] { a, b }, blocks);
            Assert.Same(key == VirtualKey.Back ? b : a, Caret(ed).Paragraph);
            ed.Undo();
            if (!inCell) Assert.Equal("a|DividerBlock|b", Shape(ed));
        });
    }

    // The blank line above a heading goes and the heading stays one: it was read into the blank line and became body text.
    [Theory]
    [InlineData(VirtualKey.Back), InlineData(VirtualKey.Delete)]
    public void RemovingTheBlankLineAbove_KeepsWhatFollows(VirtualKey key)
    {
        Paragraph blank = P(""), head = P("Title");
        head.HeadingLevel = 1; head.TextAlignment = Microsoft.UI.Xaml.TextAlignment.Center;
        Hosted(Doc(P("x"), blank, head), ed =>
        {
            if (key == VirtualKey.Back) At(ed, head, 0); else At(ed, blank, 0);
            Press(ed, key);
            Assert.Equal("x|Title", Shape(ed));
            var kept = (Paragraph)ed.Document!.Blocks[1];
            Assert.Equal(1, kept.HeadingLevel);
            Assert.Equal(Microsoft.UI.Xaml.TextAlignment.Center, kept.TextAlignment);
            Assert.Same(kept, Caret(ed).Paragraph);
            Assert.Equal(0, Caret(ed).Offset);
        });
    }

    // Control: two lines of text join into the first one's format.
    [Fact]
    public void JoiningTwoLinesOfText_KeepsTheFirstOnesFormat()
    {
        Paragraph a = P("a"), b = P("b");
        a.TextAlignment = Microsoft.UI.Xaml.TextAlignment.Right;
        Hosted(Doc(a, b), ed =>
        {
            At(ed, b, 0); Press(ed, VirtualKey.Back);
            Assert.Equal("ab", Shape(ed));
            Assert.Equal(Microsoft.UI.Xaml.TextAlignment.Right, ((Paragraph)ed.Document!.Blocks[0]).TextAlignment);
        });
    }

    // A shortcut a viewer cannot run is the host's to use.
    [Fact]
    public void InAViewer_AnEditingShortcut_IsNotUsedUp()
        => Hosted(Doc(P("abc")), ed =>
        {
            ed.IsReadOnly = true;
            Assert.False(Press(ed, VirtualKey.B, ctrl: true));
            Assert.False(Press(ed, VirtualKey.K, ctrl: true));
            Assert.True(Press(ed, VirtualKey.A, ctrl: true));
        });

    [Theory]
    [InlineData('\u007f'), InlineData('\u0081')]
    public void AControlCharacter_IsNotTyped(char ch)
        => Hosted(Doc(P("a")), ed =>
        {
            At(ed, (Paragraph)ed.Document!.Blocks[0], 1);
            Assert.False(ed.HandleCharacter(ch));
            Assert.Equal("a", Shape(ed));
        });

    // A dead key answers with a negative count: AltGr+2 on a Hungarian keyboard is a caron waiting for its letter, and it ran
    // the Heading 2 shortcut.
    [Fact]
    public void ADeadKey_IsTyping()
    {
        Assert.Equal("ˇ", AltGrKeys.Produced(-1, "ˇ"));
        Assert.Equal("²", AltGrKeys.Produced(1, "²"));
        Assert.Null(AltGrKeys.Produced(0, "\0"));
        Assert.True(AltGrKeys.IsTyping(true, true, () => AltGrKeys.Produced(-1, "ˇ")));
    }

    // ---- the pointer --------------------------------------------------------------------------------------------

    [Fact]
    public void Escape_CancelsATextDrag()
    {
        var p = P("one two three");
        Hosted(Doc(p, P("four")), ed =>
        {
            Select(ed, p, 4, p, 7);
            var cap = new FakeCapture(ed);
            var from = PointOf(ed, p, 5); from.Y += 4;
            var to = PointOf(ed, (Paragraph)ed.Document!.Blocks[1], 2); to.Y += 4;
            ed.PointerPressedCore(Step(from, cap));
            ed.PointerMovedCore(Step(to, cap));
            Assert.True(Press(ed, VirtualKey.Escape));
            ed.PointerMovedCore(Step(to, cap));
            ed.PointerReleasedCore(Step(to, cap));
            Assert.Equal("one two three|four", Shape(ed));
            Assert.False(ed.CanUndo);
        });
    }

    [Fact]
    public void Escape_CancelsAnObjectDrag_AndKeepsTheObjectSelected()
    {
        var t = Table(2, 2);
        Hosted(Doc(P("above"), t, P("mid"), P("low")), ed =>
        {
            var rect = (Rect)((IDictionary)Field(ed, "_tableRects")!)[t]!;
            var cap = new FakeCapture(ed);
            var to = PointOf(ed, (Paragraph)ed.Document!.Blocks[3], 3); to.Y += 4;
            ed.PointerPressedCore(Step(new Point(rect.X, rect.Y + rect.Height / 4), cap));
            Assert.Same(t, Field(ed, "_selectedBlock"));
            ed.PointerMovedCore(Step(to, cap));
            Assert.True(Press(ed, VirtualKey.Escape));
            ed.PointerReleasedCore(Step(to, cap));
            Assert.Equal("above|TableBlock|mid|low", Shape(ed));
            Assert.Same(t, Field(ed, "_selectedBlock"));
        });
    }

    [Theory]
    [InlineData(PointerUpdateKind.LeftButtonPressed, false)]
    [InlineData(PointerUpdateKind.LeftButtonReleased, false)]
    [InlineData(PointerUpdateKind.Other, false)] // touch and pen
    [InlineData(PointerUpdateKind.RightButtonPressed, true)]
    [InlineData(PointerUpdateKind.RightButtonReleased, true)]
    [InlineData(PointerUpdateKind.MiddleButtonPressed, true)]
    [InlineData(PointerUpdateKind.XButton1Pressed, true)]
    [InlineData(PointerUpdateKind.XButton2Released, true)]
    public void OnlyTheLeftButton_Acts(PointerUpdateKind kind, bool other) => Assert.Equal(other, RichEditor.IsOtherButton(kind));

    // The right button's release came through the same path, and painted the selection on the way to its menu.
    [Fact]
    public void ARightClick_DoesNotUseUpTheFormatPainter()
    {
        var p = P("bold plain");
        ((Run)p.Inlines[0]).Text = "bold";
        ((Run)p.Inlines[0]).FontWeight = FontWeights.Bold;
        p.Inlines.Add(new Run { Text = " plain", FontSize = 10 });
        Hosted(Doc(p), ed =>
        {
            At(ed, p, 2);
            ed.StartFormatPainter();
            Select(ed, p, 5, p, 10);
            var cap = new FakeCapture(ed);
            var at = PointOf(ed, p, 7); at.Y += 4;
            ed.PointerPressedCore(Step(at, cap, right: true));
            ed.PointerReleasedCore(Step(at, cap, right: true));
            Assert.True(ed.IsFormatPainterActive);
            Assert.False(ed.CanUndo);
        });
    }

    // The band to drag a column edge ran on through a merged cell's text, where there is no edge.
    [Fact]
    public void AColumnEdge_HasNoGrabBand_InsideAMergedCell()
    {
        var t = Table(3, 3);
        t.MergeCells(0, 0, 0, 1);
        Hosted(Doc(P(""), t, P("")), ed =>
        {
            var bands = ColumnBands(ed, t, 0);
            var grid = (Rect)((IDictionary)Field(ed, "_tableRects")!)[t]!;
            double rowH = grid.Height / 3, x = bands[0].X + bands[0].Width / 2;
            Assert.DoesNotContain(bands, b => b.Contains(new Point(x, grid.Y + rowH / 2)));
            Assert.Contains(bands, b => b.Contains(new Point(x, grid.Y + rowH * 1.5)));
            Assert.Contains(bands, b => b.Contains(new Point(x, grid.Y + rowH * 2.5)));
        });
    }

    // A press on an edge that slips sideways along it, and comes back, resizes nothing: no undo step, not "modified".
    [Theory]
    [InlineData("column"), InlineData("row"), InlineData("picture")]
    public void AResizeThatChangesNothing_IsNoEdit(string what)
    {
        var t = Table(2, 2);
        var img = new ImageBlock { Width = 100, Height = 80 };
        Hosted(Doc(P("a"), t, P("b"), img, P("c")), ed =>
        {
            var grid = (Rect)((IDictionary)Field(ed, "_tableRects")!)[t]!;
            var band = ColumnBands(ed, t, 0)[0];
            Point at = new(band.X + band.Width / 2, grid.Y + 6), move = new(at.X, at.Y + 5);
            if (what == "row") { at = new(grid.X + 30, grid.Y + grid.Height / 2); move = new(at.X + 7, at.Y); }
            if (what == "picture")
            {
                Set(ed, "_selectedBlock", img);
                Draw(ed);
                var rect = ((IEnumerable)Call(ed, "BlockImageHandleRects", img)!).Cast<Rect>().First();
                at = new(rect.Right, rect.Y + rect.Height / 2); move = new(at.X, at.Y + 5);
            }
            string before = WinUIRichEditor.Formatters.DocumentSerializer.Serialize(ed.Document!);
            var cap = new FakeCapture(ed);
            ed.PointerPressedCore(Step(at, cap));
            Assert.False(((PointerGesture)Field(ed, "_gesture")!).IsNone);
            ed.PointerMovedCore(Step(move, cap));
            ed.PointerReleasedCore(Step(move, cap));
            Assert.False(ed.CanUndo);
            Assert.Equal(before, WinUIRichEditor.Formatters.DocumentSerializer.Serialize(ed.Document!));
        });
    }

    // ---- tables -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("block picture"), InlineData("inline picture"), InlineData("selection")]
    public void ARow_ShrinksWhenItsContentLeaves(string what)
    {
        var t = Table(1, 2);
        Paragraph above = P("above"), below = P("below");
        var img = new ImageBlock { Width = 50, Height = 200 };
        var inl = new InlineImage { Width = 50, Height = 200 };
        if (what == "block picture") Fill(t.Cells[0][0], P("a"), img, P("b"));
        else if (what == "inline picture") t.Cells[0][0].Para.Inlines.Add(inl);
        else Fill(t.Cells[0][0], P(new string('가', 200)));
        Hosted(Doc(above, t, below), ed =>
        {
            double tall = Height(ed, t);
            if (what == "selection") { Select(ed, above, 2, t.Cells[0][0].Para, 199); ed.DeleteSelection(); }
            else Assert.True(ed.DropObject(what == "block picture" ? img : inl, new TextPointer(below, 5), false));
            Assert.True(Height(ed, t) < tall - 80, $"{tall} -> {Height(ed, t)}");
        });
    }

    [Fact]
    public void AnInlineTable_KeepsToTheNestingLimit()
    {
        var outer = new TableBlock(1, 1);
        var deepest = outer;
        for (int i = 1; i < 32; i++) { var n = new TableBlock(1, 1); Fill(deepest.Cells[0][0], P(""), n, P("")); deepest = n; }
        Hosted(Doc(P(""), outer, P("")), ed =>
        {
            At(ed, deepest.Cells[0][0].Para, 0);
            ed.InsertInlineTable(1, 1);
            Assert.DoesNotContain(deepest.Cells[0][0].Para.Inlines, i => i is InlineTable);
            Assert.False(ed.CanUndo);
        });
    }

    // Deleting a table from its menu sent the caret to the document's first line, unseen.
    [Fact]
    public void DeletingATable_LeavesTheCaretWhereItStood()
    {
        var t = Table(2, 2);
        var after = P("after");
        Hosted(Doc(P("first"), P("second"), t, after), ed =>
        {
            At(ed, t.Cells[0][0].Para, 0);
            Call(ed, "DeleteTable", t);
            Assert.Equal("first|second|after", Shape(ed));
            Assert.Same(after, Caret(ed).Paragraph);
        });
    }

    [Fact]
    public void DeletingAPictureInACell_LeavesTheCaretThere()
    {
        var t = new TableBlock(1, 1);
        var img = new ImageBlock { Width = 20, Height = 20 };
        var after = P("d");
        Fill(t.Cells[0][0], P("a"), P("b"), P("c"), img, after);
        Hosted(Doc(P(""), t, P("")), ed =>
        {
            Set(ed, "_selectedBlock", img);
            Press(ed, VirtualKey.Delete);
            Assert.Same(after, Caret(ed).Paragraph);
        });
    }

    // Control: with no text after it in the cell. Upstream the caret went to the document's first line, and the typing with it.
    [Fact]
    public void DeletingAPictureThatEndsACell_LeavesTheCaretInTheCell()
    {
        var t = new TableBlock(1, 1);
        var img = new ImageBlock { Width = 20, Height = 20 };
        Fill(t.Cells[0][0], P("a"), P("b"), img);
        Hosted(Doc(P("top"), t, P("")), ed =>
        {
            Set(ed, "_selectedBlock", img);
            Press(ed, VirtualKey.Delete);
            Assert.DoesNotContain(img, t.Cells[0][0].Blocks);
            Assert.Same(t.Cells[0][0], Caret(ed).Paragraph!.Parent);
        });
    }

    // Each repaint recorded a nested table's rectangle once more, until the next relayout.
    [Fact]
    public void Repainting_KeepsOneRectangleForANestedTable()
    {
        var t = new TableBlock(1, 1);
        Fill(t.Cells[0][0], P("a"), Table(1, 1), P("b"));
        Hosted(Doc(P(""), t, P("")), ed =>
        {
            int once = ((ICollection)Field(ed, "_cellTableRects")!).Count;
            for (int i = 0; i < 5; i++) Paint(ed);
            Assert.Equal(once, ((ICollection)Field(ed, "_cellTableRects")!).Count);
        });
    }

    // Emptying cells that are empty already: an undo step that undid nothing.
    [Fact]
    public void TheMenusDelete_OnEmptyCells_IsNoEdit()
    {
        var t = new TableBlock(2, 2);
        Hosted(Doc(P(""), t, P("")), ed =>
        {
            Select(ed, t.Cells[0][0].Para, 0, t.Cells[1][1].Para, 0);
            Call(ed, "DeleteCellBlockContent");
            Assert.False(ed.CanUndo);
        });
    }

    // ---- lists, menus, find, the toolbar's report -------------------------------------------------------------------

    [Fact]
    public void AListMadeOfSoftLines_KeepsTheFormatOfABlankOne()
    {
        var p = P("one\n\nthree", 20);
        Hosted(Doc(P("x"), p, P("y")), ed =>
        {
            Select(ed, p, 0, p, 10);
            ed.ToggleBullet();
            Assert.Equal("x|one||three|y", Shape(ed));
            Assert.Equal(20, ((Run)((Paragraph)ed.Document!.Blocks[2]).Inlines[0]).FontSize);
        });
    }

    [Fact]
    public void TheMarginMenu_IsForEverySelectedParagraph()
    {
        Paragraph a = P("a"), b = P("b");
        Hosted(Doc(a, b, P("c")), ed =>
        {
            Select(ed, a, 0, b, 1);
            var at = PointOf(ed, a, 0); at.Y += 4;
            ed.ShowFormattingMenu = true;
            var menu = ed.BuildContextMenuAt(at);
            ed.ShowFormattingMenu = false;
            var side = Subs(menu.Items).First(s => s.Text == RichEditorLocalization.GetString("MarginLeft"));
            var item = side.Items.OfType<RadioMenuFlyoutItem>().Last();
            ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.MenuFlyoutItemAutomationPeer(item)).Invoke();
            Assert.True(a.Indent > 0);
            Assert.Equal(a.Indent, b.Indent);
        });
    }

    private static IEnumerable<MenuFlyoutSubItem> Subs(IList<MenuFlyoutItemBase> items)
        => items.OfType<MenuFlyoutSubItem>().SelectMany(s => new[] { s }.Concat(Subs(s.Items)));

    // A right-click away from the selection is about where it was made: Paste overwrote the word selected elsewhere.
    [Fact]
    public void ARightClick_OffTheSelection_MovesTheCaretThere()
    {
        Paragraph a = P("one two"), b = P("three");
        Hosted(Doc(a, b), ed =>
        {
            Select(ed, a, 0, a, 3);
            var at = PointOf(ed, b, 2); at.Y += 4;
            ed.BuildContextMenuAt(at);
            Assert.False(ed.HasSelection);
            Assert.Same(b, Caret(ed).Paragraph);
        });
    }

    // Control: on the selection, the menu is the selection's.
    [Fact]
    public void ARightClick_OnTheSelection_KeepsIt()
    {
        var a = P("one two");
        Hosted(Doc(a), ed =>
        {
            Select(ed, a, 7, a, 0);
            var at = PointOf(ed, a, 2); at.Y += 4;
            ed.BuildContextMenuAt(at);
            Assert.True(ed.HasSelection);
        });
    }

    [Theory]
    [InlineData(false, 9), InlineData(true, 0)]
    public void Find_GoesOnFromAMatchSelectedRightToLeft(bool backwards, int expected)
    {
        var p = P("ab cd ab ab".Replace("cd", "x")); // "ab x ab ab": at 0, 5, 8
        Hosted(Doc(p), ed =>
        {
            Select(ed, p, 7, p, 5);
            Assert.True(backwards ? ed.FindPrev("ab", true) : ed.FindNext("ab", true));
            Assert.Equal(expected == 9 ? 8 : 0, ((TextPointer)Field(ed, "_selStart")!).Offset);
        });
    }

    [Fact]
    public void F3_WithoutTheFindBar_LeavesNoHighlight()
        => Hosted(Doc(P("ab x ab")), ed =>
        {
            At(ed, (Paragraph)ed.Document!.Blocks[0], 0);
            Assert.True(ed.FindNext("ab", true));
            ed.ClearFindHighlight();
            Assert.True(ed.FindAgain(false));
            Assert.Null(T.GetProperty("FindHighlightQuery", NP | BindingFlags.Public)!.GetValue(ed));
        });

    [Theory]
    [InlineData(5, 9), InlineData(9, 5)]
    public void TheToolbar_ShowsTheFormatOfWhatIsSelected(int from, int to)
    {
        var p = new Paragraph { Inlines = { new Run { Text = "plain" }, new Run { Text = "BOLD", FontWeight = FontWeights.Bold } } };
        Hosted(Doc(p), ed =>
        {
            Select(ed, p, from, p, to);
            Assert.True(ed.GetCaretFormat().Bold);
        });
    }

    // ---- found reading the changes of this audit over -------------------------------------------------------------

    // A composition is written again with every key, and the armed format goes on it each time: a step from the run's own
    // size grew it each time ("larger" once, then one Hangul syllable, was 12 pt).
    [Theory]
    [InlineData(1, 10.5), InlineData(2, 11)]
    public void ASizeStepBeforeAComposition_IsTakenOnce(int presses, double size)
    {
        var p = P("");
        Hosted(Doc(p), ed =>
        {
            At(ed, p, 0);
            for (int i = 0; i < presses; i++) ed.IncreaseFontSize();
            Set(ed, "_composing", true);
            try
            {
                foreach (var (len, text) in new[] { (0, "ㅎ"), (1, "하"), (1, "한") })
                {
                    if (len > 0) Call(ed, "DeleteLocalText", p, 0, len);
                    Call(ed, "TryInsertTextCore", p, text, 0);
                    Call(ed, "ApplyPendingStyles", p, 0, 1, false);
                    Set(ed, "_caret", new TextPointer(p, 1));
                    Assert.Equal(size, p.Inlines.OfType<Run>().Single(r => r.Text == text).FontSize);
                    Assert.Equal(size, ed.GetCaretFormat().FontSize);
                }
            }
            finally { Set(ed, "_composing", false); Set(ed, "_pendingCaretStyles", null); }
        });
    }

    // A size a file states can be anything: a page at a time, 1e8 took 80,000 steps for one key and 1e300 never ended.
    [Theory]
    [InlineData(1e8, false), InlineData(1e8, true), InlineData(1e300, false), InlineData(1e300, true)]
    public void PageDown_PastAnyHeight_Ends(double height, bool margin)
    {
        Paragraph above = P("above"), below = P("below");
        if (margin) below.MarginTop = height;
        Hosted(margin ? Doc(above, below) : Doc(above, new ImageBlock { Width = 100, Height = height }, below), ed =>
        {
            At(ed, above, 1);
            var time = System.Diagnostics.Stopwatch.StartNew();
            Press(ed, VirtualKey.PageDown);
            Assert.Same(below, Caret(ed).Paragraph);
            Assert.InRange(time.ElapsedMilliseconds, 0, 500);
        });
    }

    // A cell draws the blocks in view, and a table in it that is not had no place on record: Down went past it.
    [Fact]
    public void UpAndDown_EnterANestedTable_ThatIsNotDrawn()
    {
        var outer = new TableBlock(1, 1);
        outer.ColumnWidths[0] = 400;
        var nested = Table(2, 2);
        Paragraph last = P("last above"), after = P("after");
        Fill(outer.Cells[0][0], Enumerable.Range(0, 200).Select(i => (Block)P("line " + i)).Append(last).Append(nested).Append(after).ToArray());
        Hosted(Doc(P(""), outer, P("")), ed =>
        {
            void Place(Paragraph p, int o) { Call(ed, "RelayoutToViewport"); Paint(ed); At(ed, p, o, PointOf(ed, p, o).X); Assert.False(((IDictionary)Field(ed, "_tableOrigins")!).Contains(nested)); }
            Place(last, 2); Press(ed, VirtualKey.Down); Assert.Same(nested.Cells[0][0].Para, Caret(ed).Paragraph);
            Place(after, 2); Press(ed, VirtualKey.Up); Assert.Same(nested.Cells[1][0].Para, Caret(ed).Paragraph);
            Place(nested.Cells[0][1].Para, 2); Press(ed, VirtualKey.Down); Assert.Same(nested.Cells[1][1].Para, Caret(ed).Paragraph);
            Assert.Equal(2, Caret(ed).Offset);
        });
    }

    // Esc took the drag back, and letting go of the button then painted the selection with the armed format.
    [Fact]
    public void AfterEscape_TheReleaseDoesNotPaint()
    {
        var p = new Paragraph { Inlines = { new Run { Text = "bold", FontWeight = FontWeights.Bold }, new Run { Text = " one two three", FontSize = 10 } } };
        Hosted(Doc(p), ed =>
        {
            At(ed, p, 2);
            ed.StartFormatPainter();
            Select(ed, p, 9, p, 12);
            var cap = new FakeCapture(ed);
            var at = PointOf(ed, p, 10); at.Y += 4;
            ed.PointerPressedCore(Step(at, cap));
            Assert.True(Press(ed, VirtualKey.Escape));
            ed.PointerReleasedCore(Step(at, cap));
            Assert.False(ed.CanUndo);
            Assert.True(ed.IsFormatPainterActive);
        });
    }

    // A blank line takes the format of a selection it is in, but it has no text a link could be on: the link dialog showed
    // the address there, and could not take it off.
    [Fact]
    public void ALinkOverABlankLine_IsNotOnTheBlankLine()
    {
        Paragraph a = P("one"), blank = P(""), b = P("two");
        Hosted(Doc(a, blank, b), ed =>
        {
            Select(ed, a, 0, b, 3);
            ed.SetHyperlink("https://example.org/");
            Assert.All(new[] { a, b }, p => Assert.Equal("https://example.org/", ((Run)p.Inlines[0]).NavigateUri));
            Assert.Null(((Run)blank.Inlines[0]).NavigateUri);
            ed.SelectAll(); ed.ToggleBold();
            Assert.Equal(FontWeights.Bold.Weight, ((Run)blank.Inlines[0]).FontWeight.Weight);
            Set(ed, "_undo", Activator.CreateInstance(Field(ed, "_undo")!.GetType()));
            Select(ed, a, 3, b, 0); // nothing but the blank line
            ed.SetHyperlink("https://example.org/b");
            Assert.False(ed.CanUndo);
        });
    }

    // Home and Shift+Down selects a line and reaches the next: a blank one there changed its height with the line above it.
    [Fact]
    public void AFormat_LeavesTheBlankLineItsSelectionOnlyReaches()
    {
        Paragraph a = P("one"), blank = P(""), b = P("two"), end = P("");
        Hosted(Doc(a, blank, b, end), ed =>
        {
            double Size(Paragraph p) => ((Run)p.Inlines[0]).FontSize;
            Select(ed, a, 0, blank, 0);
            ed.SetFontSize(36);
            Assert.Equal((36, 10), (Size(a), Size(blank)));
            ed.SelectAll(); // Control: the document's last line is selected with it
            ed.SetFontSize(20);
            Assert.All(new[] { a, blank, b, end }, p => Assert.Equal(20, Size(p)));
        });
    }

    // A picture in a line of a fixed height rises out of it, and a repaint of the strip it rises into left it out.
    [Theory]
    [InlineData(80), InlineData(300)]
    public void APictureRisingOutOfItsLine_IsDrawnInEveryStrip(int height)
    {
        var t = new TableBlock(2, 1);
        Fill(t.Cells[0][0], Enumerable.Range(0, 30).Select(i => (Block)P("")).ToArray());
        Fill(t.Cells[1][0], new Paragraph { LineHeight = 20, Inlines = { new InlineImage { Width = 60, Height = height } } });
        Hosted(Doc(P(""), t, P("")), ed =>
        {
            byte[] Strip(double top, double h, double y, int rows)
            {
                using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 200, (float)h, 96);
                using (var ds = rt.CreateDrawingSession())
                {
                    ds.Transform = System.Numerics.Matrix3x2.CreateTranslation(0, (float)-top);
                    Call(ed, "DrawDocument", ds, new Rect(0, top, 200, h));
                }
                return rt.GetPixelBytes(20, (int)(y - top), 40, rows); // inside the picture: Direct2D smooths a cut outline another way
            }
            double line = Math.Floor(PointOf(ed, t.Cells[1][0].Para, 0).Y), at = line - height * 0.7;
            at = Math.Floor(at);
            byte[] whole = Strip(0, line + 60, at, 12);
            Assert.Contains(whole, b => b is > 0 and < 255); // the picture is there
            Assert.Equal(whole, Strip(at, 12, at, 12));
        });
    }

    // The widths of a web table are those of the page it came from; a browser narrows it to its window. Pasted, it ran past
    // the edge of the text, where nothing scrolls to it.
    [Fact]
    public void APastedWebTable_FitsTheText()
    {
        const string web = "<p>before</p><table><tr><td width=900>a</td><td width=300>b</td></tr></table><p>after</p>";
        static double[] Widths(TableBlock tb) => tb.ColumnWidths.ToArray();
        var line = P("");
        Hosted(Doc(line), ed =>
        {
            Set(ed, "_caret", new TextPointer(line, 0));
            ed.InsertHtml(web);
            var w = Widths(ed.Document!.Blocks.OfType<TableBlock>().Single());
            Assert.InRange(w.Sum(), 600, 780);
            Assert.Equal(3, w[0] / w[1], 3);
        });
        var t = new TableBlock(1, 1);
        t.ColumnWidths[0] = 300;
        Hosted(Doc(t), ed =>
        {
            Set(ed, "_caret", new TextPointer(t.Cells[0][0].Para, 0));
            ed.InsertHtml(web);
            Assert.InRange(Widths(t.Cells[0][0].Blocks.OfType<TableBlock>().Single()).Sum(), 250, 290);
        });
        line = P("");
        Hosted(Doc(line), ed =>
        {
            Set(ed, "_caret", new TextPointer(line, 0));
            ed.InsertHtml(web.Replace("900", "200")); // Control
            Assert.Equal([200, 300], Widths(ed.Document!.Blocks.OfType<TableBlock>().Single()));
            ed.LoadHtml(web); // Control: a file keeps what it says
            Assert.Equal([900, 300], Widths(ed.Document!.Blocks.OfType<TableBlock>().Single()));
        });
    }

    // A table of Word's hangs out of the text a little on both sides (\trleft-108), and a page ended at the margin: its right
    // border was not on the screen, in the PDF or on paper.
    [Fact]
    public void ATableWiderThanTheText_KeepsItsRightEdge()
    {
        var t = new TableBlock(1, 1);
        t.RowHeights.Add(60);
        Hosted(Doc(P("a"), t, P("b")), ed =>
        {
            var (mode, size) = (ed.ViewMode, ed.PageSize);
            ed.ViewMode = RichEditorViewMode.Page; ed.PageSize = RichEditorPageSize.A4;
            try
            {
                t.ColumnWidths[0] = ed.PaperContentWidth + 20;
                ed.NotifyDocumentChanged();
                ed.UpdateLayout();
                Draw(ed);
                int Edge(CanvasRenderTarget rt, double paperLeft) // how far down a dark line runs in the right margin
                {
                    var px = rt.GetPixelColors();
                    int w = (int)rt.SizeInPixels.Width, h = Math.Min(400, (int)rt.SizeInPixels.Height);
                    int from = (int)(paperLeft + ed.PagePadLeft + ed.PaperContentWidth) + 4;
                    return Enumerable.Range(from, 40).Max(x => Enumerable.Range(0, h).Count(y => px[y * w + x].R < 170));
                }
                using (var page = ed.RenderPrintPage(0, 96)) Assert.InRange(Edge(page, 0), 55, 75);
                using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 1200, 500, 96);
                using (var ds = rt.CreateDrawingSession()) { ds.Clear(Microsoft.UI.Colors.White); Call(ed, "DrawDocument", ds, new Rect(0, 0, 1200, 500)); }
                Assert.InRange(Edge(rt, (double)T.GetProperty("PageDeskX", NP)!.GetValue(ed)!), 55, 75);
            }
            finally { ed.ViewMode = mode; ed.PageSize = size; }
        });
    }
}
