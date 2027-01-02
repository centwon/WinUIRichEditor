using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Input;
using Windows.Foundation;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The margins of a page and the gap between two: a press there puts the caret in the nearest line, and that line's
/// place was where everything else was looked for too. A drag on a margin made a row higher or a column wider, moved the
/// selected text or the picture or table the page began with, and a click opened the link beside it (2026-12-28).</summary>
[Collection(UiTests.Collection)]
public class PageMarginPressTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
    private static readonly Type T = typeof(RichEditor);

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { ViewMode = RichEditorViewMode.Page, PageSize = RichEditorPageSize.A5 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static void With(Action<RichEditor> body)
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            try { body(ed); }
            finally { ed.IsReadOnly = false; ed.LaunchOverride = null; Call(ed, "EndPointerDrags"); }
        });
    }

    private static object? Call(RichEditor ed, string name, params object?[] args) => T.GetMethod(name, NP)!.Invoke(ed, args);
    private static object? Field(RichEditor ed, string name) => T.GetField(name, NP)!.GetValue(ed);

    private sealed class FakeCapture(RichEditor ed) : RichEditor.IPointerCapture
    {
        private bool _held;
        public void Capture() => _held = true;
        public void Release() { if (_held) { _held = false; ed.PointerCaptureLostCore(); } }
    }

    private static Paragraph P(string text, string? link = null) => new() { Inlines = { new Run { Text = text, NavigateUri = link } } };
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
    private static ImageBlock Picture(double height) { var i = new ImageBlock { Width = 100, Height = height }; i.SetImageData(Png, "image/png"); return i; }
    private static InlineImage InlinePicture(double height) { var i = new InlineImage { Width = 100, Height = height }; i.SetImageData(Png, "image/png"); return i; }
    private static Paragraph Line(Inline inline) => new() { Inlines = { inline } };

    private static TableBlock Rows(int rows, double height = 0)
    {
        var t = new TableBlock(rows, 1);
        t.ColumnWidths[0] = 120;
        if (height > 0) { t.RowHeights.Clear(); t.RowHeights.Add(height); }
        for (int r = 0; r < rows; r++) { t.Cells[r][0].Blocks.Clear(); t.Cells[r][0].Blocks.Add(P("row " + r)); }
        return t;
    }

    private static TableBlock Cell(params Block[] blocks)
    {
        var t = Rows(1);
        t.ColumnWidths[0] = 200;
        t.Cells[0][0].Blocks.Clear();
        foreach (var b in blocks) t.Cells[0][0].Blocks.Add(b);
        return t;
    }

    private static List<double> Load(RichEditor ed, params Block[] blocks)
    {
        var doc = new FlowDocument();
        doc.Blocks.Clear();
        foreach (var b in blocks) doc.Blocks.Add(b);
        ed.Document = doc;
        Call(ed, "RelayoutToViewport");
        return (List<double>)Call(ed, "EnsurePageBreaks")!;
    }

    // What is drawn is what can be taken hold of: the first two pages.
    private static void Draw(RichEditor ed)
    {
        int w = (int)Math.Ceiling(ed.PaperWidth) + 40, h = (int)(2 * (ed.PaperHeight + RichEditor.PageGap) + RichEditor.PageGap);
        using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), w, h, 96);
        using var ds = rt.CreateDrawingSession();
        Call(ed, "DrawDocument", ds, new Rect(0, 0, w, h));
    }

    // The document, by everything a drag could have changed in it.
    private static string Shape(IEnumerable<Block> blocks) => string.Join(";", blocks.Select(b => b switch
    {
        TableBlock t => $"T{string.Join(",", t.ColumnWidths)}/{string.Join(",", t.RowHeights)}[{string.Join("|", t.Cells.SelectMany(r => r).Select(c => Shape(c.Blocks)))}]",
        ImageBlock i => $"I{i.Width}x{i.Height}",
        Paragraph p => string.Concat(p.Inlines.Select(x => x switch { Run r => r.Text, InlineImage i => $"i{i.Width}x{i.Height}", InlineTable t => Shape(new[] { t.Table! }), _ => "?" })),
        _ => "?",
    }));

    private static string Held(RichEditor ed)
    {
        var g = Field(ed, "_gesture")!;
        foreach (var name in new[] { "ResizingColumnTable", "ResizingRowTable", "ResizingImage", "ResizingInline", "DraggedObject" })
            if (g.GetType().GetProperty(name, NP)!.GetValue(g) != null) return name;
        if ((bool)g.GetType().GetProperty("IsTextDrag", NP)!.GetValue(g)!) return "IsTextDrag";
        foreach (var name in new[] { "_selectedBlock", "_selectedInline", "_selectedInlineTable", "_pressLink" })
            if (Field(ed, name) != null) return name;
        return "";
    }

    private static Block[] Document(RichEditor ed, string what) => what switch
    {
        "column" or "row" => [Rows(60)],
        "table" => [Picture(500), P("between"), Rows(1, 300), P("after")], // it moves to the second page whole
        "picture" => [Picture(500), P("between"), Picture(300), P("after")],
        "picture in a line" => [Picture(500), P("between"), Line(InlinePicture(300)), P("after")],
        "table in a line" => [Picture(500), P("between"), Line(new InlineTable { Table = Rows(1, 300) }), P("after")],
        "picture in a cell" => [Cell(P("top"), Picture(500), P("between"), Picture(300)), P("after")], // the row goes on with it
        "table in a cell" => [Cell(P("top"), Picture(500), P("between"), Rows(1, 300)), P("after")],
        "link" => [.. Enumerable.Range(0, 80).Select(_ => P("a link of some length", "https://example.com/"))],
        _ => [.. Enumerable.Range(0, 80).Select(i => P("a line of some length " + i))],
    };

    // The view point at x, y of a page's content (y may be on its margins).
    private static Point At(RichEditor ed, int page, double x, double y) => new(
        (double)T.GetProperty("PageDeskX", NP)!.GetValue(ed)! + ed.PagePadLeft + x,
        RichEditor.PageGap + page * (ed.PaperHeight + RichEditor.PageGap) + ed.PagePadTop + y);

    [Theory]
    [InlineData("column")]
    [InlineData("row")]
    [InlineData("table")]
    [InlineData("table", true)]
    [InlineData("table in a line")]
    [InlineData("table in a cell")]
    [InlineData("picture")]
    [InlineData("picture", true)]
    [InlineData("picture in a line")]
    [InlineData("picture in a cell")]
    [InlineData("link")]
    [InlineData("link", true)]
    [InlineData("selected text")]
    public void AMargin_IsNotWhatStandsBesideIt(string what, bool readOnly = false) => With(ed =>
    {
        int opened = 0;
        ed.LaunchOverride = _ => { opened++; return Task.CompletedTask; };
        var pages = Load(ed, Document(ed, what));
        Assert.True(pages.Count > 1, "one page: vacuous");
        ed.IsReadOnly = readOnly;
        string shape = Shape(ed.Document!.Blocks);
        double x = what == "column" ? 120 : what.EndsWith("a cell") ? 50 : 40, foot = pages[1] - pages[0];
        var cap = new FakeCapture(ed);
        RichEditor.PointerStep Step(Point p) => new(p, false, false, false, cap);

        // A press as a new one, on what is drawn.
        void Ready()
        {
            Call(ed, "ClearObjectSelection");
            Draw(ed);
            T.GetField("_lastPressTime", NP)!.SetValue(ed, DateTime.MinValue);
            if (what != "selected text") { Call(ed, "CollapseSelectionToCaret"); return; }
            var lines = ed.Document!.Blocks.OfType<Paragraph>().ToList();
            T.GetField("_selStart", NP)!.SetValue(ed, new TextPointer(lines[8], 0));
            T.GetField("_selEnd", NP)!.SetValue(ed, new TextPointer(lines[70], 5));
        }

        double bottom = ed.PaperContentHeight;
        var margins = new List<(int page, double y)>
        {
            (0, bottom + 2), (0, bottom + 12), (0, bottom + ed.PagePadBottom - 2), (0, bottom + ed.PagePadBottom + 5),
            (1, -ed.PagePadTop - 5), (1, -ed.PagePadTop + 2), (1, -12), (1, -6),
        };
        if (what.StartsWith("picture") || what is "link" or "selected text") margins.Add((1, -2)); // where an edge of a table is still taken
        if (foot < bottom - 30) margins.Add((0, foot + 15)); // the room under a page that ends early
        foreach (var (page, y) in margins)
        {
            string where = $"{what}: {y} down the content of page {page}";
            var at = At(ed, page, x, y);
            Ready();
            ed.PointerMovedCore(Step(at));
            Assert.True(InputSystemCursorShape.IBeam.Equals(Field(ed, "_cursorShape")), $"{where}, the cursor is {Field(ed, "_cursorShape")}");
            Assert.True(ed.GetHyperlinkAt(((Microsoft.UI.Xaml.UIElement)Field(ed, "_canvas")!).TransformToVisual(ed).TransformPoint(at)) == null, where);

            Call(ed, "BuildContextMenuAt", at);
            if (!(readOnly && what == "table")) // a viewer's menu copies the table the caret is in, and shows it selected
                Assert.True(Held(ed) == "", $"{where}, a right-click takes {Held(ed)}");

            Ready();
            ed.PointerPressedCore(Step(at));
            Assert.True(Held(ed) == "", $"{where}, a press takes {Held(ed)}");
            var tp = (TextPointer)Field(ed, "_caret")!;
            if (what is "link" or "selected text")
            {
                double line = (((double X, double Y, double Height, double LineTop, double LineBottom)?)Call(ed, "CaretToDocPoint", tp))!.Value.LineTop;
                bool above = page == 0 || y < -ed.PagePadTop; // the gap is the page's above it
                Assert.True(above ? line < pages[1] && line > pages[1] - 40 : Math.Abs(line - pages[1]) < 1, $"{where}, the caret is at {line}");
            }
            ed.PointerReleasedCore(Step(at)); // a click
            Ready();
            ed.PointerPressedCore(Step(at) with { Ctrl = true }); // and one with Ctrl
            ed.PointerReleasedCore(Step(at) with { Ctrl = true });
            Ready();
            ed.PointerPressedCore(Step(at));
            for (int i = 1; i <= 4; i++) ed.PointerMovedCore(Step(new Point(at.X + 6 * i, at.Y - 40 * i))); // and a drag
            ed.PointerReleasedCore(Step(new Point(at.X + 24, at.Y - 160)));
            Assert.True(shape == Shape(ed.Document!.Blocks), $"{where}, a drag changed the document");
            Assert.True(opened == 0, $"{where}, the link was opened");
        }

        // Control: on the page they are there, an edge at its very top to its whole width.
        foreach (double y in what is "row" || what.StartsWith("table") ? new[] { 1.0, -3 } : [9])
        {
            var on = At(ed, 1, x, y);
            Ready();
            ed.PointerMovedCore(Step(on));
            var cursor = what switch
            {
                "column" => InputSystemCursorShape.SizeWestEast,
                "row" => InputSystemCursorShape.SizeNorthSouth,
                "table" or "table in a line" or "table in a cell" => InputSystemCursorShape.SizeAll,
                "link" => InputSystemCursorShape.Hand,
                _ => InputSystemCursorShape.IBeam,
            };
            Assert.Equal(cursor, Field(ed, "_cursorShape"));
            ed.PointerPressedCore(Step(on));
            Assert.True(Held(ed) != "", $"{what}: nothing {y} down the second page: vacuous");
            Call(ed, "EndPointerDrags");
            T.GetField("_pressLink", NP)!.SetValue(ed, null);
            if (what != "link") continue;
            Ready();
            ed.PointerPressedCore(Step(on) with { Ctrl = true });
            Assert.Equal(1, opened);
        }
    });

    // The picture a page ends with stands over the margin too, and the handle at its foot reaches over the edge: that far,
    // not down the whole margin.
    [Theory]
    [InlineData("alone")]
    [InlineData("in a line")]
    [InlineData("in a cell")]
    public void TheHandleOfAPictureThatEndsThePage_ReachesItsWidthOverTheMargin(string where) => With(ed =>
    {
        var below = Enumerable.Range(0, 9).Select(_ => (Block)new Paragraph { Inlines = { new Run { Text = "below", FontSize = 60 } } }).ToArray();
        var pages = Load(ed, where switch
        {
            "in a line" => [Line(InlinePicture(640)), .. below],
            "in a cell" => [Cell([Picture(600), .. below]), P("after")],
            _ => [Picture(640), .. below],
        });
        double foot = pages[1] - pages[0];
        var cap = new FakeCapture(ed);
        RichEditor.PointerStep Step(double y) => new(At(ed, 0, where == "in a cell" ? 55 : 50, y), false, false, false, cap);
        Draw(ed);
        T.GetField("_lastPressTime", NP)!.SetValue(ed, DateTime.MinValue);
        ed.PointerPressedCore(Step(300));
        ed.PointerReleasedCore(Step(300));
        Assert.True(Field(ed, "_selectedBlock") is ImageBlock || Field(ed, "_selectedInline") != null, "the picture is not selected: vacuous");
        Draw(ed);
        foreach (var (y, grip) in new[] { (foot - 4, true), (foot + 5, true), (foot + 12, false), (ed.PaperContentHeight + 20, false), (ed.PaperContentHeight + ed.PagePadBottom + 4, false) })
        {
            ed.PointerMovedCore(Step(y));
            Assert.True((grip ? InputSystemCursorShape.SizeNorthSouth : InputSystemCursorShape.IBeam).Equals(Field(ed, "_cursorShape")), $"{y - foot} under the page's end the cursor is {Field(ed, "_cursorShape")}");
        }
        T.GetField("_lastPressTime", NP)!.SetValue(ed, DateTime.MinValue);
        ed.PointerPressedCore(Step(foot + 5));
        Assert.StartsWith("Resizing", Held(ed));
        ed.PointerReleasedCore(Step(foot + 5));
        T.GetField("_lastPressTime", NP)!.SetValue(ed, DateTime.MinValue);
        ed.PointerPressedCore(Step(ed.PaperContentHeight + 20));
        Assert.Equal("", Held(ed));
        ed.PointerReleasedCore(Step(ed.PaperContentHeight + 20));
    });

    private static (double Top, double Bottom) LineOf(RichEditor ed, TextPointer at)
    {
        var box = (((double X, double Y, double Height, double LineTop, double LineBottom)?)Call(ed, "CaretToDocPoint", at))!.Value;
        return (box.LineTop, box.LineBottom);
    }

    private static TextPointer Press(RichEditor ed, int page, double x, double y)
    {
        T.GetField("_lastPressTime", NP)!.SetValue(ed, DateTime.MinValue);
        var step = new RichEditor.PointerStep(At(ed, page, x, y), false, false, false, new FakeCapture(ed));
        ed.PointerPressedCore(step);
        ed.PointerReleasedCore(step);
        return (TextPointer)Field(ed, "_caret")!;
    }

    // The margin under a page, and the room its last line leaves there, are that page's however wide the gap to the next
    // paragraph is: from the lower half of it the caret went to the page after (2026-12-31).
    [Theory]
    [InlineData(8, 0)]
    [InlineData(14, 0)]
    [InlineData(30, 0)]
    [InlineData(90, 0)]
    [InlineData(0, 30)]
    public void UnderAPageThatEndsInAGap_IsItsLastLine(double above, double below) => With(ed =>
    {
        var lines = Enumerable.Range(0, 80).Select(i => { var p = P("line " + i); (p.MarginTop, p.MarginBottom) = (above, below); return p; }).ToArray();
        var pages = Load(ed, lines);
        Assert.True(pages.Count > 2, "two pages: vacuous");
        for (int page = 0; page + 1 < pages.Count; page++)
        {
            var last = lines.Last(p => LineOf(ed, new TextPointer(p, 0)).Top < pages[page + 1] - 0.5);
            for (double y = LineOf(ed, new TextPointer(last, 0)).Bottom - pages[page] + 1; y < ed.PaperContentHeight + ed.PagePadBottom + RichEditor.PageGap - 1; y += 4)
            {
                var hit = Press(ed, page, 20, y);
                Assert.True(ReferenceEquals(last, hit.Paragraph), $"page {page}, which ends at {pages[page + 1] - pages[page]}: {y} down it is '{((Run)hit.Paragraph!.Inlines[0]).Text}'");
            }
        }
    });

    // Whatever stands between its last line and the next page. `under`: how far below the end of the paper's content the next
    // line would begin.
    [Theory]
    [InlineData("a gap", -3)]
    [InlineData("a gap", 12)]
    [InlineData("a table", -3)]
    [InlineData("a table", 12)]
    [InlineData("a picture", -3)]
    [InlineData("a rule", -3)]
    [InlineData("a picture in a cell", -3)]
    [InlineData("a rule in a cell", -3)]
    public void UnderAPage_IsItsLastLine(string what, double under) => With(ed =>
    {
        bool cell = what.EndsWith("in a cell"), table = what == "a table";
        Paragraph last = P(string.Join(" ", Enumerable.Repeat("several words", table ? 1 : 12))), next = P("next");
        var filler = Picture(50);
        Block between = what.StartsWith("a rule") ? new DividerBlock() : Picture(200);
        var end = Cell(last);
        if (what is "a gap" or "a table") next.MarginTop = 40;
        Block[] Blocks() => what switch
        {
            "a gap" => [P("top"), filler, last, next, P("after")],
            "a table" => [P("top"), filler, P("above"), end, next, P("after")],
            _ => [P("top"), filler, last, between, next, P("after")],
        };
        var tall = cell ? Cell([.. Blocks(), .. Enumerable.Range(0, 60).Select(i => P("more " + i))]) : null;
        List<double> Again() => tall != null ? Load(ed, tall, P("under the table")) : Load(ed, Blocks());
        Again();
        filler.Height += ed.PaperContentHeight + under - LineOf(ed, new TextPointer(next, 0)).Top;
        var pages = Again();
        Assert.Equal(ed.PaperContentHeight + under, pages[1], 1);
        var line = LineOf(ed, new TextPointer(last, last.Inlines.OfType<Run>().Sum(r => r.Text!.Length)));
        Assert.True(table || LineOf(ed, new TextPointer(last, 0)).Top < line.Top - 5, "one line: vacuous");
        Draw(ed);
        double x = between is ImageBlock && what.StartsWith("a picture") ? 150 : 40; // beside it: a press on it selects it
        for (double y = line.Bottom + (table ? 12 : 1); y < ed.PaperContentHeight + ed.PagePadBottom + RichEditor.PageGap - 1; y += 4)
        {
            var hit = Press(ed, 0, x, y);
            Assert.True(ReferenceEquals(last, hit.Paragraph), $"{y} down the page, which ends at {pages[1]}, is '{((Run)hit.Paragraph!.Inlines[0]).Text}'");
            Assert.True(Math.Abs(LineOf(ed, hit).Top - line.Top) < 1, $"{y} down the page is the line at {LineOf(ed, hit).Top}, not {line.Top}");
        }
        Assert.Same(next, Press(ed, 1, x, 5).Paragraph);
    });

    // Under a table it is in the nearest column that has a line on the page: the one above the pointer may have ended pages
    // before. A press on the page is in the cell it is on all the same.
    [Theory]
    [InlineData(20, 1)]
    [InlineData(150, 1)]
    [InlineData(250, 2)]
    [InlineData(330, 2)]
    public void UnderATableThatEndsThePage_IsInTheNearestColumnWithALineThere(double x, int column) => With(ed =>
    {
        var t = new TableBlock(1, 3);
        for (int c = 0; c < 3; c++)
        {
            t.ColumnWidths[c] = 100;
            t.Cells[0][c].Blocks.Clear();
            for (int i = 0; i < (c == 0 ? 1 : 70); i++) t.Cells[0][c].Blocks.Add(P($"{c}.{i}"));
        }
        var next = P("next");
        var pages = Load(ed, t, next);
        int page = pages.Count - 1;
        Assert.True(page > 0, "the table fits a page: vacuous");
        next.MarginTop = ed.PaperContentHeight - 3 - (LineOf(ed, new TextPointer(next, 0)).Top - pages[page]);
        pages = Load(ed, t, next);
        Assert.Equal(ed.PaperContentHeight - 3, pages[page + 1] - pages[page], 1);
        Draw(ed);
        var last = (Paragraph)t.Cells[0][column].Blocks[^1];
        for (double y = LineOf(ed, new TextPointer(last, 0)).Bottom - pages[page] + 12; y < ed.PaperContentHeight + ed.PagePadBottom; y += 4)
        {
            var hit = Press(ed, page, x, y);
            Assert.True(ReferenceEquals(last, hit.Paragraph), $"{y} down page {page}, {x} across, is '{((Run)hit.Paragraph!.Inlines[0]).Text}'");
        }
        Assert.Same(t.Cells[0][0].Blocks[0], Press(ed, page, 20, 20).Paragraph);
    });

    // The gap under a table that does not end its page is the paragraph's under it, as it was.
    [Fact]
    public void UnderATableOnThePage_IsTheParagraphBelow() => With(ed =>
    {
        var next = P("next");
        next.MarginTop = 40;
        var pages = Load(ed, [P("top"), Cell(P("in it")), next, .. Enumerable.Range(0, 60).Select(i => P("more " + i))]);
        Assert.True(pages.Count > 1, "one page: vacuous");
        Assert.Same(next, Press(ed, 0, 20, LineOf(ed, new TextPointer(next, 0)).Top - 8).Paragraph);
    });

    // A point holds floats, and a page far down begins at a number that is none: rounded down, it is in the gap above that page,
    // which is the page before's.
    [Fact]
    public void AboveAPageFarDown_IsItsFirstLine() => With(ed =>
    {
        var lines = Enumerable.Range(0, 1500).Select(i => { var p = P("line " + i); p.MarginTop = 30; return p; }).ToArray();
        var pages = Load(ed, lines);
        int down = 0, i = 0;
        for (int page = 1; page < pages.Count; page++)
        {
            while (LineOf(ed, new TextPointer(lines[i], 0)).Top < pages[page] - 0.5) i++;
            if ((float)pages[page] < pages[page] - 0.001) down++;
            Assert.Same(lines[i], Press(ed, page, 20, -10).Paragraph);
            // Where a table is drawn from is kept in the text's width.
            ed.BeginTableDraw(2, 2);
            Assert.True(ed.TableDrawPressAt((Point)Call(ed, "ViewToDoc", At(ed, page, -40, -10))!), "nothing to draw: vacuous");
            Call(ed, "CancelTableDraw");
            Assert.Same(lines[i], ((TextPointer)Field(ed, "_caret")!).Paragraph);
        }
        Assert.True(down > 0, "no page begins at a number a float rounds down far enough: vacuous");
    });

    // The margin over a page is that page's, whatever it begins with. Over a picture or a rule the last line of the page before
    // was nearer, and where a paragraph or a row ends right where the page begins, it was taken for the one there (2026-12-31).
    [Theory]
    [InlineData("a line")]
    [InlineData("a line in a cell")]
    [InlineData("a row")]
    [InlineData("a row in a cell")]
    [InlineData("a picture")]
    [InlineData("a picture in a cell")]
    [InlineData("a rule")]
    [InlineData("a rule in a cell")]
    public void AboveAPage_IsItsFirstLine(string what) => With(ed =>
    {
        bool cell = what.EndsWith("in a cell"), row = what.StartsWith("a row");
        string words = string.Join(" ", Enumerable.Repeat("several words", 12));
        Paragraph before = P(words), first = P(words);
        before.MarginBottom = first.MarginTop = 0;
        var filler = Picture(50);
        Block[] head = what.StartsWith("a picture") ? [Picture(120)] : what.StartsWith("a rule") ? [new DividerBlock()] : [];
        var rows = Rows(2);
        rows.ColumnWidths[0] = 200;
        (rows.Cells[0][0].Blocks[0], rows.Cells[1][0].Blocks[0]) = (before, first);
        Block[] middle = row ? [rows] : [before, .. head, first];
        Block[] all = [P("top"), filler, .. middle, .. Enumerable.Range(0, cell ? 60 : 3).Select(i => P("more " + i))];
        if (cell) all = [Cell(all), P("under the table")];
        TextPointer End(Paragraph p) => new(p, words.Length);
        double x = what.StartsWith("a picture") ? 150 : 40; // beside it: a press on it selects it
        // A point holds floats: whether a page's very top is rounded to the page before is by where it is.
        foreach (double room in new[] { 3, 3.1, 3.2, 3.3 })
        {
            Load(ed, all);
            filler.Height += ed.PaperContentHeight - room - (row ? 5 : 0) - LineOf(ed, End(before)).Bottom;
            var pages = Load(ed, all);
            var line = LineOf(ed, new TextPointer(first, 0));
            Assert.True(LineOf(ed, End(before)).Bottom < pages[1] + 0.5 && line.Top > pages[1] - 0.5 && line.Bottom < pages[1] + 170, $"the page begins at {pages[1]}, the line at {line.Top}: vacuous");
            Assert.True(LineOf(ed, End(first)).Top > line.Top + 5, "one line: vacuous");
            Draw(ed);
            for (double y = -ed.PagePadTop + 1; y < line.Top - pages[1] + 2; y += 4)
            {
                var hit = Press(ed, 1, x, y);
                Assert.True(ReferenceEquals(first, hit.Paragraph), $"{y} down the page is on the page before: {ReferenceEquals(before, hit.Paragraph)}");
                Assert.True(Math.Abs(LineOf(ed, hit).Top - line.Top) < 1, $"{y} down the page is the line at {LineOf(ed, hit).Top}, not {line.Top}");
            }
            Assert.Same(before, Press(ed, 0, x, ed.PaperContentHeight + 5).Paragraph);
        }
    });

    // What goes on in one cell past where the next page starts in the cell beside it: that place is at the foot of the one page
    // and at the top of the other.
    [Theory]
    [InlineData("a line")]
    [InlineData("a picture")]
    public void BesideWhereThePageEndsInACell_EachMarginIsItsOwnPages(string what) => With(ed =>
    {
        Paragraph last = P("last"), first = P("first"), next = P("next");
        Block[] past = what == "a picture" ? [last, Picture(50), first] : [last, Picture(100), first];
        ImageBlock left = Picture(50), right = Picture(50);
        var t = new TableBlock(1, 2);
        (t.ColumnWidths[0], t.ColumnWidths[1]) = (150, 200);
        t.Cells[0][0].Blocks.Clear();
        foreach (var b in new Block[] { P("left"), left, next }.Concat(Enumerable.Range(0, 60).Select(i => P("more " + i)))) t.Cells[0][0].Blocks.Add(b);
        t.Cells[0][1].Blocks.Clear();
        foreach (var b in new Block[] { P("right"), right }.Concat(past).Append(P("under it"))) t.Cells[0][1].Blocks.Add(b);
        double Top(Paragraph p) => LineOf(ed, new TextPointer(p, 0)).Top;
        Load(ed, t, P("after"));
        double start = ed.PaperContentHeight - 18; // `next` has no room under it, and what goes past it ends above the paper's margin
        left.Height += start - Top(next);
        right.Height += start - (what == "a picture" ? 60 : 10) - Top(last);
        var pages = Load(ed, t, P("after"));
        Assert.Equal(start, pages[1], 1);
        double over = ((double)pages.GetType().GetMethod("FootAt")!.Invoke(pages, [0, 200.0])!) - pages[1];
        Assert.True(over > 7 && over < 18 && Top(last) < pages[1] && Top(first) > pages[1] + over - 0.5, $"{over} past the page's end: vacuous");
        Draw(ed);
        foreach (double y in new[] { ed.PaperContentHeight + 1, ed.PaperContentHeight + 20, ed.PaperContentHeight + ed.PagePadBottom })
        {
            Assert.Same(last, Press(ed, 0, 320, y).Paragraph);
            Assert.NotSame(next, Press(ed, 0, 40, y).Paragraph);
        }
        foreach (double y in new[] { -ed.PagePadTop + 1, -20, -1, 2, over - 1, over + 4 })
        {
            Assert.Same(first, Press(ed, 1, 320, y).Paragraph);
            Assert.Same(next, Press(ed, 1, 40, y).Paragraph);
        }
    });

    // A row that goes on over the pages: in the first column what `what` says, in the second the lines the pages begin with.
    private static TableBlock TallRow(string what)
    {
        Block Item(int i) => what switch
        {
            "a picture" => Picture(130),
            "a picture in a line" => Line(InlinePicture(130)),
            "a table in a line" => Line(new InlineTable { Table = Rows(1, 120) }),
            _ => new Paragraph { Inlines = { new Run { Text = "aa " + i, FontSize = 60, NavigateUri = what == "a link" ? "https://example.com/" + i : null } } },
        };
        var t = new TableBlock(1, 2);
        t.ColumnWidths[0] = t.ColumnWidths[1] = 160;
        t.Cells[0][0].Blocks.Clear();
        t.Cells[0][1].Blocks.Clear();
        for (int i = 0; i < 30; i++) t.Cells[0][0].Blocks.Add(Item(i));
        for (int i = 0; i < 40; i++) t.Cells[0][1].Blocks.Add(new Paragraph { Inlines = { new Run { Text = "b " + i, FontSize = 82 } } });
        return t;
    }

    private static void DrawPages(RichEditor ed, int page)
    {
        int w = (int)Math.Ceiling(ed.PaperWidth) + 40, top = (int)((page - 1) * (ed.PaperHeight + RichEditor.PageGap)), h = (int)(2 * (ed.PaperHeight + RichEditor.PageGap)) + 20;
        using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), w, h, 96);
        using var ds = rt.CreateDrawingSession();
        ds.Transform = System.Numerics.Matrix3x2.CreateTranslation(0, -top);
        Call(ed, "DrawDocument", ds, new Rect(0, top, w, h));
    }

    // The top of a cell is empty where what stands there is on the page before, past the start of this one: it was taken hold
    // of there, unseen (2027-01-02).
    [Theory]
    [InlineData("a picture")]
    [InlineData("a picture", true)]
    [InlineData("a picture in a line")]
    [InlineData("a table in a line")]
    [InlineData("a table in a line", true)]
    [InlineData("a link")]
    [InlineData("a link", true)]
    [InlineData("selected text")]
    public void TheEmptyTopOfACell_IsNotWhatIsOnThePageBefore(string what, bool readOnly = false) => With(ed =>
    {
        int opened = 0;
        ed.LaunchOverride = _ => { opened++; return Task.CompletedTask; };
        var t = TallRow(what);
        var end = P("the end of the cell");
        t.Cells[0][0].Blocks.Add(end);
        Load(ed, t, P("after"));
        var pages = (RichEditor.PageList)Call(ed, "EnsurePageBreaks")!;
        ed.IsReadOnly = readOnly;
        string shape = Shape(ed.Document!.Blocks);
        var lines = t.Cells[0][0].Blocks.OfType<Paragraph>().ToList();
        var cap = new FakeCapture(ed);
        RichEditor.PointerStep Step(Point p) => new(p, false, false, false, cap);
        int seen = 0;
        for (int page = 1; page < pages.Count; page++)
        {
            double empty = pages.FootAt(page - 1, 40) - pages[page], x = what == "a table in a line" ? 7 : 40; // its left edge takes it
            // Where the cell ends on the page before, it has no line on this one to go to. By the font, which page that is.
            if (LineOf(ed, new TextPointer(end, 0)).Top < pages[page] + empty + 1) break;
            if (empty < 20) continue;
            void Ready()
            {
                Call(ed, "ClearObjectSelection");
                DrawPages(ed, page);
                T.GetField("_lastPressTime", NP)!.SetValue(ed, DateTime.MinValue);
                if (what != "selected text") { Call(ed, "CollapseSelectionToCaret"); return; }
                T.GetField("_selStart", NP)!.SetValue(ed, new TextPointer(lines[0], 0));
                T.GetField("_selEnd", NP)!.SetValue(ed, new TextPointer(lines[^1], 2));
            }
            foreach (double y in new[] { -3, 1, empty / 2, empty - 6, empty - 1 })
            {
                seen++;
                string where = $"{what}: {y} down page {page}, whose cell is empty for {empty}";
                var at = At(ed, page, x, y);
                Ready();
                ed.PointerMovedCore(Step(at));
                Assert.True(InputSystemCursorShape.IBeam.Equals(Field(ed, "_cursorShape")), $"{where}, the cursor is {Field(ed, "_cursorShape")}");
                Assert.True(ed.GetHyperlinkAt(((Microsoft.UI.Xaml.UIElement)Field(ed, "_canvas")!).TransformToVisual(ed).TransformPoint(at)) == null, where);
                Call(ed, "BuildContextMenuAt", at);
                // A viewer's menu copies the table the caret is in: one that is on this page.
                bool its = readOnly && (ReferenceEquals(t, Field(ed, "_selectedBlock"))
                    || Field(ed, "_selectedInlineTable") is (Paragraph host, InlineTable) && LineOf(ed, new TextPointer(host, 0)).Top >= pages[page] + empty - 1);
                Assert.True(its || Held(ed) == "", $"{where}, a right-click takes {Held(ed)}");

                Ready();
                ed.PointerPressedCore(Step(at));
                Assert.True(Held(ed) == "", $"{where}, a press takes {Held(ed)}");
                if (what is "a link" or "selected text")
                    Assert.Equal(pages[page] + empty, LineOf(ed, (TextPointer)Field(ed, "_caret")!).Top, 0); // the first line there
                for (int i = 1; i <= 4; i++) ed.PointerMovedCore(Step(new Point(at.X + 6 * i, at.Y + 20 * i)));
                ed.PointerReleasedCore(Step(new Point(at.X + 24, at.Y + 80)));
                Assert.True(shape == Shape(ed.Document!.Blocks), $"{where}, a drag changed the document");
                Ready();
                ed.PointerPressedCore(Step(at) with { Ctrl = true });
                ed.PointerReleasedCore(Step(at) with { Ctrl = true });
                Assert.True(opened == 0, $"{where}, the link was opened");
            }

            // Control: what the page shows under it is there.
            Ready();
            ed.PointerPressedCore(Step(At(ed, page, x, empty + 30)));
            Assert.True(Held(ed) != "", $"{what}: nothing under the empty top of page {page}: vacuous");
            Call(ed, "EndPointerDrags");
            T.GetField("_pressLink", NP)!.SetValue(ed, null);
        }
        Assert.True(seen >= 10, $"{seen} places: vacuous");
    });

    // The edges of the table and of its columns are drawn down through the empty top, and are there.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheEmptyTopOfACell_HasTheEdgesOfTheTableDrawnThere(bool nested) => With(ed =>
    {
        var t = TallRow("a picture");
        if (nested) { t.ColumnWidths[0] = t.ColumnWidths[1] = 150; var outer = Cell(t); outer.ColumnWidths[0] = 340; Load(ed, outer, P("after")); }
        else Load(ed, t, P("after"));
        var pages = (RichEditor.PageList)Call(ed, "EnsurePageBreaks")!;
        int page = Enumerable.Range(1, pages.Count - 1).First(p => pages.FootAt(p - 1, 40) - pages[p] >= 40);
        double empty = pages.FootAt(page - 1, 40) - pages[page], left = nested ? 5 : 0, width = t.ColumnWidths[0];
        var cap = new FakeCapture(ed);
        RichEditor.PointerStep Step(Point p) => new(p, false, false, false, cap);
        foreach (double y in new[] { 1, empty / 2, empty - 1 })
        {
            DrawPages(ed, page);
            Call(ed, "ClearObjectSelection");
            T.GetField("_lastPressTime", NP)!.SetValue(ed, DateTime.MinValue);
            ed.PointerMovedCore(Step(At(ed, page, left + t.ColumnWidths[0] - 1, y)));
            Assert.Equal(InputSystemCursorShape.SizeWestEast, Field(ed, "_cursorShape"));
            ed.PointerMovedCore(Step(At(ed, page, left + 1, y)));
            Assert.Equal(InputSystemCursorShape.SizeAll, Field(ed, "_cursorShape"));
            ed.PointerPressedCore(Step(At(ed, page, left + 1, y)));
            Assert.Same(t, Field(ed, "_selectedBlock"));
            Call(ed, "EndPointerDrags");
        }
        var from = At(ed, page, left + t.ColumnWidths[0] - 1, empty / 2);
        Call(ed, "ClearObjectSelection");
        DrawPages(ed, page);
        ed.PointerPressedCore(Step(from));
        Assert.Equal("ResizingColumnTable", Held(ed));
        foreach (double by in new[] { -4.0, -20 }) ed.PointerMovedCore(Step(new Point(from.X + by, from.Y)));
        ed.PointerReleasedCore(Step(new Point(from.X - 20, from.Y)));
        Assert.True(t.ColumnWidths[0] < width - 10, $"{width} to {t.ColumnWidths[0]}");
    });

    // What is taller than a page is on the next page too, from its top: it is there. A table in a line goes on with its next
    // row, and a press is on the row that is there.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WhatIsTallerThanAPage_IsAtTheTopOfTheNextPages(bool picture) => With(ed =>
    {
        int seen = 0;
        foreach (double size in new[] { 40.0, 60, 90 })
        {
            var tall = Rows(90);
            var t = new TableBlock(1, 2);
            t.ColumnWidths[0] = t.ColumnWidths[1] = 180;
            t.Cells[0][0].Blocks.Clear();
            t.Cells[0][1].Blocks.Clear();
            t.Cells[0][0].Blocks.Add(picture ? Picture(2200) : Line(new InlineTable { Table = tall }));
            for (int i = 0; i < 60; i++) t.Cells[0][1].Blocks.Add(new Paragraph { Inlines = { new Run { Text = "b " + i, FontSize = size } } });
            Load(ed, t, P("after"));
            var pages = (RichEditor.PageList)Call(ed, "EnsurePageBreaks")!;
            for (int page = 1; page < pages.Count; page++)
            {
                double goesOn = pages.FootAt(page - 1, 40) - pages[page];
                if (goesOn < (picture ? 60 : 0)) continue;
                Call(ed, "ClearObjectSelection");
                DrawPages(ed, page);
                if (picture)
                    foreach (double y in new[] { 1, goesOn / 2, goesOn - 2 })
                    {
                        if (y > ed.PaperContentHeight - 2) continue;
                        seen++;
                        Press(ed, page, 40, y);
                        Assert.True(Field(ed, "_selectedBlock") is ImageBlock, $"{size}: {y} down page {page}, where it goes on for {goesOn}");
                    }
                else
                    foreach (var row in tall.Cells.Select(r => (Paragraph)r[0].Blocks[0]))
                    {
                        var (top, bottom) = LineOf(ed, new TextPointer(row, 0));
                        double y = (top + bottom) / 2 - pages[page];
                        if (top < pages[page] - 1 || y > ed.PaperContentHeight - 2 || page + 1 < pages.Count && top >= pages[page + 1] - 1) continue;
                        seen++;
                        Assert.True(ReferenceEquals(row, Press(ed, page, 40, y).Paragraph), $"{size}: {y} down page {page}, where it goes on for {goesOn}: not on {((Run)row.Inlines[0]).Text}");
                    }
            }
        }
        Assert.True(seen >= 9, $"{seen} places: vacuous");
    });

    // The page a point was on is that of the document it was on: a drag looks for its last point again.
    [Fact]
    public void APointFromBeforeTheDocumentChanged_IsLookedForInThisOne() => With(ed =>
    {
        var pages = Load(ed, [.. Enumerable.Range(0, 200).Select(i => P("line " + i))]);
        Assert.True(pages.Count > 4, "few pages: vacuous");
        var at = Call(ed, "ViewToDoc", At(ed, 4, 20, 100));
        var only = P("the only line");
        Assert.Single(Load(ed, only));
        Assert.Same(only, ((TextPointer)Call(ed, "GetPositionFromPoint", at)!).Paragraph);
    });

    // A page with no line on it has none to go to: the nearest one, as beside a picture anywhere.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnderAPageThatIsAllPicture_IsTheNearestLine(bool cell) => With(ed =>
    {
        Paragraph before = P("before"), after = P("after");
        var blocks = new Block[] { before, Picture(ed.PaperContentHeight - 20), after };
        var pages = cell ? Load(ed, Cell([.. blocks, P("more")]), P("under")) : Load(ed, blocks);
        Assert.Equal(3, pages.Count);
        Draw(ed);
        foreach (double y in new[] { ed.PaperContentHeight + 2, ed.PaperContentHeight + ed.PagePadBottom })
            Assert.Same(after, Press(ed, 1, 150, y).Paragraph);
        foreach (double y in new[] { -ed.PagePadTop + 1, -2, 5 })
            Assert.Same(before, Press(ed, 1, 150, y).Paragraph);
    });

    // The keys go on to the next page through the same gap.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Down_GoesFromTheLastLineOfAPageToTheNext(bool table) => With(ed =>
    {
        Paragraph last = P("last"), next = P("next");
        next.MarginTop = 40;
        var filler = Picture(50);
        Block[] blocks = [P("top"), filler, P("above"), table ? Cell(last) : last, next, P("after")];
        Load(ed, blocks);
        filler.Height += ed.PaperContentHeight - 3 - LineOf(ed, new TextPointer(next, 0)).Top;
        var pages = Load(ed, blocks);
        Assert.Equal(ed.PaperContentHeight - 3, pages[1], 1);
        Draw(ed);
        Assert.Same(last, Press(ed, 0, 20, ed.PaperContentHeight + 20).Paragraph);
        Call(ed, "MoveCaretVertical", true, false);
        Assert.Same(next, ((TextPointer)Field(ed, "_caret")!).Paragraph);
    });
}
