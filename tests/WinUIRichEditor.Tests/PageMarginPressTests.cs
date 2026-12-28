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
}
