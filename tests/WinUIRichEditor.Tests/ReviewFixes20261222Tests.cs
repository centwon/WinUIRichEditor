using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

// The eight defects of the 2026-12-22 full review that lose content, throw, or hit everyday use. Each test was red
// before its fix.
public class ReviewFixes20261222FormatTests
{
    private static Paragraph P(string t) => new() { Inlines = { new Run { Text = t } } };
    private static string T(Paragraph p) => string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : "\uFFFC"));
    private static string Shape(IEnumerable<Block> bs) => string.Join("|", bs.Select(x => x is Paragraph p ? T(p) : x.GetType().Name));
    private static FlowDocument Doc(params Block[] bs) { var d = new FlowDocument(); d.Blocks.AddRange(bs); return d; }
    private static FlowDocument Trip(FlowDocument d) => HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(d));

    // ---- 3. A blank line made in the editor holds an empty run ----

    [Fact]
    public void Html_KeepsBlankLines_TwoCycles()
    {
        var once = Trip(Doc(P("a"), P(""), P(""), P("b")));
        Assert.Equal("a|||b", Shape(once.Blocks));
        Assert.Equal("a|||b", Shape(Trip(once).Blocks));
    }

    [Fact]
    public void Html_KeepsABlankListItem()
    {
        var d = Doc(P("a"), P(""), P("b"));
        foreach (var p in d.Blocks.Cast<Paragraph>()) p.ListType = ListKind.Ordered;
        var back = Trip(Trip(d));
        Assert.Equal("a||b", Shape(back.Blocks));
        Assert.All(back.Blocks.Cast<Paragraph>(), p => Assert.Equal(ListKind.Ordered, p.ListType));
    }

    [Fact]
    public void Html_KeepsBlankLinesInACell()
    {
        var tb = new TableBlock(1, 2);
        void Fill(int c, params Block[] bs) { tb.Cells[0][c].Blocks.Clear(); foreach (var b in bs) tb.Cells[0][c].Blocks.Add(b); }
        Fill(0, P("a"), P(""), P("b"));
        Fill(1, P(""), new TableBlock(1, 1)); // one paragraph only, so it goes out bare unless it is blank
        var back = Trip(Trip(Doc(P("x"), tb, P("y")))).Blocks.OfType<TableBlock>().Single();
        Assert.Equal("a||b", Shape(back.Cells[0][0].Blocks));
        Assert.Equal("|TableBlock", Shape(back.Cells[0][1].Blocks));
    }

    [Fact]
    public void Html_ABlankLineIsWrittenTheSame_WithAndWithoutAnEmptyRun()
        => Assert.Equal(HtmlDocumentFormatter.ToHtml(Doc(new Paragraph())), HtmlDocumentFormatter.ToHtml(Doc(P(""))));

    // ---- 8. The import bounds are per table; the document had none ----

    private static long Cells(FlowDocument d) => d.Blocks.OfType<TableBlock>().Sum(t => (long)t.Rows * t.Columns);

    [Fact]
    public void Json_ManyPaddedTables_ShareOneBudget()
    {
        string one = "{\"Type\":\"Table\",\"Columns\":1000,\"Cells\":[" + string.Join(",", Enumerable.Repeat("[]", 250)) + "]}";
        var d = DocumentSerializer.DeserializeDocument("{\"Blocks\":[" + string.Join(",", Enumerable.Repeat(one, 20)) + "]}");
        Assert.Equal(20, d.Blocks.OfType<TableBlock>().Count());
        Assert.InRange(Cells(d), 1, TableBlock.MaxImportCells + 20 * 250);
    }

    [Fact]
    public void Html_ManyPaddedTables_ShareOneBudget()
    {
        string one = "<table><tr><td colspan=1000>a</td></tr>" + string.Concat(Enumerable.Repeat("<tr><td>b</td></tr>", 249)) + "</table>";
        var d = HtmlDocumentFormatter.ParseHtml(string.Concat(Enumerable.Repeat(one, 5)));
        Assert.InRange(Cells(d), 1, TableBlock.MaxImportCells + 2 * 5 * 250);
    }

    [Fact]
    public void Rtf_ManyPaddedTables_ShareOneBudget()
    {
        string one = "\\trowd" + string.Concat(Enumerable.Range(1, 1000).Select(i => "\\cellx" + i * 300)) + "\\intbl a\\cell\\row"
                   + string.Concat(Enumerable.Repeat("\\trowd\\cellx300\\intbl b\\cell\\row", 249)) + "\\pard x\\par";
        Assert.True(RtfDocumentFormatter.TryParse("{\\rtf1 " + string.Concat(Enumerable.Repeat(one, 5)) + "}", out var d, out _));
        Assert.Equal(5, d!.Blocks.OfType<TableBlock>().Count());
        Assert.InRange(Cells(d), 1, TableBlock.MaxImportCells + 2 * 5 * 250);
    }

    // The budget is for padding: cells the file really holds are never cut, however many there are.
    [Fact]
    public void Budget_NeverCutsRealCells()
    {
        var b = new ImportCellBudget();
        for (int i = 0; i < 100; i++) Assert.Equal(50, b.Columns(1000, 50, 50_000)); // 5 million real cells
        for (int i = 0; i < 20; i++) Assert.Equal(50, b.Columns(1000, 50, 25_000));  // half of each covered by merges
        b = new ImportCellBudget();
        Assert.Equal(1000, b.Columns(250, 1000, 0)); // a single table keeps the bounds it had
        Assert.Equal(1, b.Columns(250, 1000, 0));    // the allowance is gone
        Assert.Equal(4, b.Columns(250, 4, 1000));    // a full table after that is still whole
    }
}

[Collection(UiTests.Collection)]
public class ReviewFixes20261222Tests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private static object? Call(object o, string name, params object?[] args)
    {
        var m = o.GetType().GetMethods(NP).First(x => x.Name == name && x.GetParameters().Length == args.Length);
        try { return m.Invoke(o, args); }
        catch (TargetInvocationException t) when (t.InnerException != null) { ExceptionDispatchInfo.Capture(t.InnerException).Throw(); throw; }
    }
    private static object? Get(object o, string f) => o.GetType().GetField(f, NP)!.GetValue(o);
    private static void Set(object o, string f, object? v) => o.GetType().GetField(f, NP)!.SetValue(o, v);
    private static Paragraph P(string t) => new() { Inlines = { new Run { Text = t } } };
    private static string T(Paragraph p) => string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : "\uFFFC"));
    private static string Shape(IEnumerable<Block> bs) => string.Join("|", bs.Select(x => x is Paragraph p ? T(p) : x.GetType().Name));
    private static FlowDocument Doc(params Block[] bs) { var d = new FlowDocument(); d.Blocks.AddRange(bs); return d; }
    private static RichEditor Editor(params Block[] bs) => new() { Document = Doc(bs) };
    private static void Select(RichEditor ed, Paragraph a, int ao, Paragraph b, int bo)
    {
        Set(ed, "_selStart", new TextPointer(a, ao));
        Set(ed, "_selEnd", new TextPointer(b, bo));
        Set(ed, "_caret", new TextPointer(b, bo));
    }
    private static TableBlock OneCell(params Block[] bs)
    {
        var tb = new TableBlock(1, 1);
        tb.Cells[0][0].Blocks.Clear();
        foreach (var b in bs) tb.Cells[0][0].Blocks.Add(b);
        return tb;
    }
    private static void Draw(RichEditor ed)
    {
        Call(ed, "RelayoutToViewport");
        using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 1000, 2000, 96);
        using var ds = rt.CreateDrawingSession();
        Call(ed, "DrawDocument", ds, new Rect(0, 0, 1000, 2000));
    }

    private sealed class NoCapture : RichEditor.IPointerCapture { public void Capture() { } public void Release() { } }

    // ---- 1. A selection dropped further on in its own last paragraph ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // made right to left
    public void TextDrop_LaterInTheSelectionsLastParagraph_Moves(bool backward) => UiThread.Run(() =>
    {
        var a = P("abcdef"); var b = P("ghijkl");
        var ed = Editor(a, b);
        if (backward) Select(ed, b, 3, a, 3); else Select(ed, a, 3, b, 3);
        Call(ed, "PerformTextDrop", new TextPointer(b, 5), false);
        Assert.Equal("abcjkdef|ghil", Shape(ed.Document!.Blocks));
        Assert.DoesNotContain(ed.Document.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines).OfType<Run>(), r => r.NavigateUri != null);
        ed.Undo();
        Assert.Equal("abcdef|ghijkl", Shape(ed.Document!.Blocks));
    });

    [Fact]
    public void TextDrop_LaterInTheSelectionsLastParagraph_InACell_Moves() => UiThread.Run(() =>
    {
        var a = P("abcdef"); var b = P("ghijkl"); var tb = OneCell(a, b);
        var ed = Editor(P("x"), tb, P("y"));
        Select(ed, a, 3, b, 3);
        Call(ed, "PerformTextDrop", new TextPointer(b, 5), false);
        Assert.Equal("abcjkdef|ghil", Shape(tb.Cells[0][0].Blocks));
    });

    // The row the text was dragged out of closes up: only the caret's own table was measured again.
    [Fact]
    public void TextDrop_OutOfACell_ShrinksItsRow() => UiThread.Run(() =>
    {
        var a = P("one"); var b = P("two"); var c = P("three"); var tb = OneCell(a, b, c); var end = P("end");
        var ed = Editor(P("x"), tb, end);
        Draw(ed);
        double before = (double)Call(ed, "BlockHeight", tb, 700.0)!;
        Select(ed, a, 0, c, 5);
        Call(ed, "PerformTextDrop", new TextPointer(end, 3), false);
        Assert.Equal("", Shape(tb.Cells[0][0].Blocks));
        double after = (double)Call(ed, "BlockHeight", tb, 700.0)!;
        Assert.True(after < before - 10, $"{before} -> {after}");
    });

    // ---- 2. A range within one cell joins its paragraphs, as at the top level ----

    [Fact]
    public void Delete_AcrossParagraphsOfOneCell_JoinsThem() => UiThread.Run(() =>
    {
        var a = P("AB"); var b = P("CD"); var tb = OneCell(a, new DividerBlock(), P("mid"), b, P("after"));
        var ed = Editor(P("x"), tb, P("y"));
        var r = new TextRange(new TextPointer(a, 1), new TextPointer(b, 1));
        r.Delete();
        Assert.Equal("AD|after", Shape(tb.Cells[0][0].Blocks));
        Assert.Same(a, r.End.Paragraph);
        Assert.Equal("x|TableBlock|y", Shape(ed.Document!.Blocks));
    });

    [Fact]
    public void Delete_InANestedCell_JoinsThere() => UiThread.Run(() =>
    {
        var a = P("AB"); var b = P("CD"); var inner = OneCell(a, b);
        var ed = Editor(P("x"), OneCell(P("o"), inner, P("p")), P("y"));
        Select(ed, a, 1, b, 1);
        ed.DeleteSelection();
        Assert.Equal("AD", Shape(inner.Cells[0][0].Blocks));
        ed.InsertText("-");
        Assert.Equal("A-D", Shape(inner.Cells[0][0].Blocks));
    });

    [Fact]
    public void Delete_AcrossTwoCells_StillKeepsTheGrid() => UiThread.Run(() =>
    {
        var tb = new TableBlock(1, 2); var a = P("AB"); var b = P("CD");
        tb.Cells[0][0].Blocks.Clear(); tb.Cells[0][0].Blocks.Add(a);
        tb.Cells[0][1].Blocks.Clear(); tb.Cells[0][1].Blocks.Add(b);
        var ed = Editor(P("x"), tb, P("y"));
        new TextRange(new TextPointer(a, 1), new TextPointer(b, 1)).Delete();
        Assert.Equal("A", Shape(tb.Cells[0][0].Blocks));
        Assert.Equal("D", Shape(tb.Cells[0][1].Blocks));
    });

    [Fact]
    public void SelectAllInACell_ThenTyping_LeavesOneLine() => UiThread.Run(() =>
    {
        var a = P("a"); var tb = OneCell(a, P("b"), P("c"));
        var ed = Editor(P("x"), tb, P("y"));
        Select(ed, a, 0, a, 0);
        ed.SelectAll();
        ed.InsertText("X");
        Assert.Equal("X", Shape(tb.Cells[0][0].Blocks));
    });

    // Two blank lines of one cell: no character is covered, but they join, so it is an edit with one undo step.
    [Fact]
    public void Delete_OverTwoBlankLinesOfACell_IsAnEdit() => UiThread.Run(() =>
    {
        var a = P(""); var b = P(""); var tb = OneCell(a, b);
        var ed = Editor(P("x"), tb, P("y"));
        Select(ed, a, 0, b, 0);
        ed.DeleteSelection();
        Assert.Single(tb.Cells[0][0].Blocks);
        ed.Undo();
        Assert.Equal(2, ed.Document!.Blocks.OfType<TableBlock>().Single().Cells[0][0].Blocks.Count);
        Assert.False(ed.CanUndo);
    });

    // ---- 4. The paper changed under margins it cannot hold ----

    private static RichEditor Paged(PageMargins m)
        => new() { Document = Doc(P("x")), ViewMode = RichEditorViewMode.Page, PageSize = RichEditorPageSize.A4, PageMargin = m };

    [Theory]
    [InlineData(80, 20, false)] // too wide for A5
    [InlineData(20, 110, true)] // too tall once turned
    public void PaperTooSmallForTheMargins_PutsThemBackToTheDefault(double side, double end, bool turn) => UiThread.Run(() =>
    {
        var ed = Paged(new PageMargins(side, end, side, end));
        if (turn) ed.PageOrientation = RichEditorPageOrientation.Landscape; else ed.PageSize = RichEditorPageSize.A5;
        Assert.Equal(PageSetup.DefaultMargin, ed.PageMargin);
        Assert.Equal(PageSetup.DefaultMargin, ed.Document!.PageSetup!.Margin); // what a save writes
        Draw(ed);
        using var ms = new MemoryStream();
        ed.SavePdf(ms);
        Assert.True(ms.Length > 0);
    });

    [Fact]
    public void PaperThatHoldsTheMargins_KeepsThem() => UiThread.Run(() =>
    {
        var ed = Paged(new PageMargins(60));
        ed.PageSize = RichEditorPageSize.A5; // 148 mm wide: 28 mm left
        Assert.Equal(new PageMargins(60), ed.PageMargin);
    });

    // A loaded setup applies its paper before its margins; the old margins must not touch the new ones.
    [Fact]
    public void LoadedSetup_KeepsItsOwnMargins() => UiThread.Run(() =>
    {
        var ed = Paged(new PageMargins(80));
        var d = Doc(P("y"));
        d.PageSetup = new PageSetup { PageSize = RichEditorPageSize.A5, Margin = new PageMargins(30) };
        ed.LoadJson(DocumentSerializer.Serialize(d));
        Assert.Equal(new PageMargins(30), ed.PageMargin);
    });

    // The narrowest box IsUsableMargin lets through rounds to 0 DIP; drawing and printing it must not throw.
    [Fact]
    public void MarginsThatLeaveAlmostNothing_StillDrawAndPrint() => UiThread.Run(() =>
    {
        var ed = Paged(new PageMargins(105, 20, 105, 20));
        Assert.Equal(105, ed.PageMargin.Left);
        Draw(ed);
        using var ms = new MemoryStream();
        ed.SavePdf(ms);
    });

    // ---- 5. The scroll offset counted once, both ways ----

    [Fact]
    public void ScreenMapping_CountsTheScrollOnce()
    {
        var ed = UiThread.Run(() => new RichEditor
        {
            Document = Doc(Enumerable.Range(0, 200).Select(i => (Block)P("line " + i)).ToArray()),
            Height = 300,
            VerticalAlignment = VerticalAlignment.Top,
        });
        UiThread.Host(ed);
        var at = new Point(20, 1000);
        double y0 = UiThread.Run(() =>
        {
            double y = ((Point)Call(ed, "CanvasPointToScreen", Call(ed, "DocToView", at))!).Y;
            ((ScrollViewer)Get(ed, "_scroll")!).ChangeView(null, 400, null, true);
            return y;
        });
        for (int i = 0; i < 50 && UiThread.Run(() => ((ScrollViewer)Get(ed, "_scroll")!).VerticalOffset) < 399; i++) Thread.Sleep(50);
        UiThread.Run(() =>
        {
            double off = ((ScrollViewer)Get(ed, "_scroll")!).VerticalOffset;
            Assert.True(off > 300, $"scrolled only {off}");
            var now = (Point)Call(ed, "CanvasPointToScreen", Call(ed, "DocToView", at))!;
            Assert.Equal(off, (y0 - now.Y) / ed.XamlRoot.RasterizationScale, 1.0);
            var view = (Point)Call(ed, "ScreenPointToView", now)!; // and back
            var back = (Point)Call(ed, "ViewToDoc", view)!;
            Assert.Equal(at.X, back.X, 1.0);
            Assert.Equal(at.Y, back.Y, 1.0);
        });
    }

    // ---- 6. One object is selected at a time ----

    [Fact]
    public void ClickingATableBorder_LetsGoOfASelectedInlineTable() => UiThread.Run(() =>
    {
        var it = new InlineTable { Table = new TableBlock(1, 1) };
        var host = P("ab"); host.Inlines.Add(it);
        var tb = new TableBlock(1, 1);
        var ed = Editor(host, P("x"), tb, P("y"));
        Draw(ed);
        Set(ed, "_selectedInlineTable", (host, it));
        var rect = ((Dictionary<TableBlock, Rect>)Get(ed, "_tableRects")!)[tb];
        Assert.True((bool)Call(ed, "TrySelectTableBlock", new Point(rect.Left, rect.Top + rect.Height / 2))!);
        ed.DeleteSelection();
        Assert.Contains(it, host.Inlines);
        Assert.DoesNotContain(tb, ed.Document!.Blocks);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // an inline picture
    public void ClickingAPicture_LetsGoOfASelectedInlineTable(bool inline) => UiThread.Run(() =>
    {
        byte[] bmp = ControlImageDecodeTests.SolidBmp(8, 8, 200, 40, 40);
        var it = new InlineTable { Table = new TableBlock(1, 1) };
        var host = P("ab"); host.Inlines.Add(it);
        var pic = new ImageBlock { Width = 80, Height = 80 }; pic.SetImageData(bmp, "image/bmp");
        var ii = new InlineImage { Width = 40, Height = 40 }; ii.SetImageData(bmp, "image/bmp");
        var line = P("x"); line.Inlines.Add(ii);
        var ed = Editor(host, line, pic, P("y"));
        Draw(ed);
        Set(ed, "_selectedInlineTable", (host, it));

        var rect = inline
            ? ((Dictionary<InlineImage, (Paragraph p, Rect rect)>)Get(ed, "_inlineImageRects")!)[ii].rect
            : ((IEnumerable<(ImageBlock, Rect)>)Call(ed, "BlockImageRects")!).Single().Item2;
        var pt = new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        Assert.True((bool)Call(ed, "TryBeginImageInteraction", pt, new RichEditor.PointerStep(pt, false, false, false, new NoCapture()))!);
        ed.DeleteSelection();
        Assert.Contains(it, host.Inlines);
        Assert.Equal(inline, ed.Document!.Blocks.Contains(pic));
        Assert.Equal(!inline, line.Inlines.Contains(ii));
    });

    // ---- 7. A document assigned while a load is running is the newer one ----

    [Theory]
    [InlineData("json")]
    [InlineData("flow")]
    public void AssigningADocument_BeatsAnAsyncLoadStillRunning(string kind) => UiThread.RunAsync(async () =>
    {
        var ed = Editor(P("start"));
        var older = Doc(P("older"));
        using var ms = new MemoryStream();
        DocumentPackage.Save(older, ms);
        ms.Position = 0;
        var pending = kind == "json" ? ed.LoadJsonAsync(DocumentSerializer.Serialize(older)) : ed.LoadPackageAsync(ms);
        ed.Document = Doc(P("newer"));
        await pending;
        Assert.Equal("newer", Shape(ed.Document!.Blocks));
        await ed.LoadJsonAsync(DocumentSerializer.Serialize(older)); // a load started afterwards still lands
        Assert.Equal("older", Shape(ed.Document!.Blocks));
    });
}
