using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
using Windows.System;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The defects the 2026-12-22 review reproduced and left for later, fixed in a second batch (the first eight are in
/// ReviewFixes20261222Tests).</summary>
[Collection(UiTests.Collection)]
public class ReviewLeftovers20261222EditTests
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
    private static Paragraph P(string t) { var p = new Paragraph(); var r = new Run { Text = t }; p.Inlines.Add(r); return p; }
    private static string T(Paragraph p) => string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : "\uFFFC"));
    private static string Shape(IEnumerable<Block> bs) => string.Join("|", bs.Select(x => x is Paragraph p ? T(p) : x.GetType().Name));
    private static FlowDocument Doc(params Block[] bs) { var d = new FlowDocument(); d.Blocks.AddRange(bs); return d; }
    private static void Sel(RichEditor ed, Paragraph a, int ao, Paragraph b, int bo)
    { Set(ed, "_selStart", new TextPointer(a, ao)); Set(ed, "_selEnd", new TextPointer(b, bo)); Set(ed, "_caret", new TextPointer(b, bo)); }
    private static void Caret(RichEditor ed, Paragraph p, int o) => Sel(ed, p, o, p, o);
    private static TextPointer CaretOf(RichEditor ed) => (TextPointer)Get(ed, "_caret")!;

    private static RichEditor? _shared;
    private static void Hosted(Action<RichEditor> body)
    {
        if (_shared == null) { var e = UiThread.Run(() => new RichEditor { Document = new FlowDocument(), PageSize = RichEditorPageSize.Continuous }); UiThread.Host(e); _shared = e; }
        UiThread.Run(() => body(_shared));
    }
    private static void Load(RichEditor ed, params Block[] bs) { ed.LoadDocument(Doc(bs)); Draw(ed); }
    private static void Draw(RichEditor ed)
    {
        Call(ed, "RelayoutToViewport");
        using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 1000, 3000, 96);
        using var ds = rt.CreateDrawingSession();
        Call(ed, "DrawDocument", ds, new Rect(0, 0, 1000, 3000));
    }
    private static double Height(RichEditor ed, Block b) => (double)Call(ed, "BlockHeight", b, 700.0)!;
    private static (double cached, double fresh) Heights(RichEditor ed, Block b)
    { double c = Height(ed, b); Call(Get(ed, "_tableRowHeights")!, "Clear"); return (c, Height(ed, b)); }
    private static byte[] Bmp(int w, int h) => ControlImageDecodeTests.SolidBmp(w, h, 200, 40, 40);
    private static ImageBlock Pic(int w, int h) { var i = new ImageBlock { Width = w, Height = h }; i.SetImageData(Bmp(8, 8), "image/bmp"); return i; }

    private static (TableBlock outer, Paragraph host, InlineTable it) CellWithInline(string pre, string post)
    {
        var tb = new TableBlock(1, 1); var host = tb.Cells[0][0].Para; host.Inlines.Clear();
        var it = new InlineTable { Table = new TableBlock(1, 1) };
        host.Inlines.Add(new Run { Text = pre }); host.Inlines.Add(it); host.Inlines.Add(new Run { Text = post });
        return (tb, host, it);
    }

    [Fact] public void CtrlA_InCellEndingWithTextAfterInlineTable() => Hosted(ed =>
    {
        var (tb, host, _) = CellWithInline("abc", "def"); Load(ed, tb); Caret(ed, host, 1);
        ed.SelectAll(); ed.DeleteSelection();
        Assert.Equal("", Shape(tb.Cells[0][0].Blocks));
    });

    [Fact] public void TypingInInlineTableInCell_GrowsOuterRow() => Hosted(ed =>
    {
        var (tb, _, it) = CellWithInline("abc", "def"); Load(ed, tb); Caret(ed, it.Table.Cells[0][0].Para, 0);
        for (int i = 0; i < 6; i++) Call(ed, "InsertParagraphBreak", false);
        var (c, f) = Heights(ed, tb);
        Assert.Equal(f, c, 0.5);
    });

    [Fact] public void HalfSizePictureInCell_ShrinksRow() => Hosted(ed =>
    {
        var tb = new TableBlock(1, 1); tb.ColumnWidths[0] = 400; var img = Pic(300, 300); tb.Cells[0][0].Blocks.Add(img);
        var top = P("top"); Load(ed, top, tb); Caret(ed, top, 0);
        Call(ed, "ScaleBlockImage", img, 0.5);
        var (c, f) = Heights(ed, tb);
        Assert.Equal(f, c, 0.5);
    });

    [Fact] public void InlineImageToBlockInCell_GrowsRow() => Hosted(ed =>
    {
        var tb = new TableBlock(1, 1); tb.ColumnWidths[0] = 400; var p = tb.Cells[0][0].Para;
        var ii = new InlineImage { Width = 200, Height = 200 }; ii.SetImageData(Bmp(8, 8), "image/bmp"); p.Inlines.Add(new Run { Text = "abc" }); p.Inlines.Add(ii);
        Load(ed, P("top"), tb); Caret(ed, p, 0);
        ed.ConvertInlineImageToBlock(p, ii);
        var (c, f) = Heights(ed, tb);
        Assert.Equal(f, c, 0.5);
    });

    [Fact] public void Down_IntoAMergedRow() => Hosted(ed =>
    {
        var tb = new TableBlock(3, 2); tb.MergeCells(1, 0, 1, 1);
        Load(ed, P("top"), tb, P("end")); Caret(ed, tb.Cells[0][1].Para, 0); Set(ed, "_desiredCaretX", 150.0);
        ed.HandleKeyDown(VirtualKey.Down, false, false, false);
        Assert.Same(tb.Cells[1][0].Para, CaretOf(ed).Paragraph);
    });

    [Fact] public void UpAfterTyping_KeepsTheTypedColumn() => Hosted(ed =>
    {
        var p = P(""); Load(ed, p); Caret(ed, p, 0); Set(ed, "_desiredCaretX", 10.0); // as a click at the line's start
        ed.InsertText(new string('a', 40)); Call(ed, "InsertParagraphBreak", false); ed.InsertText(new string('a', 40)); Draw(ed);
        ed.HandleKeyDown(VirtualKey.Up, false, false, false);
        Assert.Same(ed.Document!.Blocks[0], CaretOf(ed).Paragraph);
        Assert.InRange(CaretOf(ed).Offset, 38, 40);
    });

    [Fact] public void RemoveLink_RemovesTheWholeLink() => Hosted(ed =>
    {
        var p = P("click here now"); ((Run)p.Inlines[0]).NavigateUri = "https://x.com/"; Load(ed, p); Caret(ed, p, 7);
        ed.SetHyperlink(null);
        Assert.Equal("", string.Join("|", p.Inlines.OfType<Run>().Where(r => r.NavigateUri != null).Select(r => r.Text)));
    });

    [Fact] public void AlignSelection_FromInlineCellToHost_DoesSomething() => Hosted(ed =>
    {
        var host = P("ab"); var it = new InlineTable { Table = new TableBlock(1, 1) }; host.Inlines.Add(it); host.Inlines.Add(new Run { Text = "cd" });
        Load(ed, host); Sel(ed, it.Table.Cells[0][0].Para, 0, host, 4);
        ed.SetTextAlignment(Microsoft.UI.Xaml.TextAlignment.Center);
        Assert.Equal(Microsoft.UI.Xaml.TextAlignment.Center, host.TextAlignment);
    });

    [Fact] public void AlignSelection_AfterInlineTable_LeavesItsCells() => Hosted(ed =>
    {
        var host = P("ab"); var it = new InlineTable { Table = new TableBlock(1, 1) }; host.Inlines.Add(it); host.Inlines.Add(new Run { Text = "cd" });
        var next = P("ef"); Load(ed, host, next); Sel(ed, host, 3, next, 1);
        ed.SetTextAlignment(Microsoft.UI.Xaml.TextAlignment.Center);
        Assert.Equal(Microsoft.UI.Xaml.TextAlignment.Left, it.Table.Cells[0][0].Para.TextAlignment);
    });

    [Fact] public void FormatPainter_FromABackwardSelection() => Hosted(ed =>
    {
        var p = new Paragraph(); p.Inlines.Add(new Run { Text = "BOLD", FontWeight = new() { Weight = 700 } }); p.Inlines.Add(new Run { Text = " plain" });
        Load(ed, p); Sel(ed, p, 4, p, 0);
        ed.StartFormatPainter();
        var fmt = ((Windows.UI.Text.FontWeight w, Windows.UI.Text.FontStyle, TextDecorationFlags, double, string?, Windows.UI.Color?, Windows.UI.Color?))Get(ed, "_painterFmt")!;
        ed.CancelFormatPainter();
        Assert.Equal(700, fmt.w.Weight);
    });

    [Fact] public void DrawnTable_LandsWhereDrawn_WithAPictureSelected() => Hosted(ed =>
    {
        var img = Pic(50, 50); var last = P("last"); Load(ed, P("top"), img, P("mid"), P("mid2"), last);
        Caret(ed, last, 0); Set(ed, "_selectedBlock", img);
        ed.BeginTableDraw(2, 2);
        double y = Height(ed, last) >= 0 ? (double)Get(ed, "_measuredHeight")! : 0;
        ed.TableDrawPressAt(new Point(20, y)); Call(ed, "TableDrawPointerMoved", new Point(220, y + 80));
        ed.TableDrawReleaseAt(); Set(ed, "_selectedBlock", null);
        var blocks = ed.Document!.Blocks; int ti = blocks.FindIndex(b => b is TableBlock);
        Assert.True(ti > blocks.IndexOf(last), Shape(blocks));
    });

    [Fact] public void TabOverSelection_BeforeAUrl() => Hosted(ed =>
    {
        ed.AutoLinkOnType = true;
        var p = P(new string('a', 24) + " http://example.com/page"); Load(ed, p); Sel(ed, p, 0, p, 24);
        ed.HandleKeyDown(VirtualKey.Tab, false, false, false);
        Assert.Equal("", string.Join("|", p.Inlines.OfType<Run>().Where(r => r.NavigateUri != null).Select(r => r.Text + "->" + r.NavigateUri)));
    });

    [Fact] public void ReplaceNext_OverAPicture_KeepsThePicture() => Hosted(ed =>
    {
        var p = P("foo"); var ii = new InlineImage(); ii.SetImageData(Bmp(8, 8), "image/bmp"); p.Inlines.Add(ii); p.Inlines.Add(new Run { Text = "bar" });
        Load(ed, p); Sel(ed, p, 0, p, 7);
        ed.ReplaceNext("foobar", "x", true);
        Assert.Contains(p.Inlines, i => i is InlineImage);
    });

    [Fact] public void InsertEmptyText_IsNoEdit() => Hosted(ed =>
    { var p = P("a"); Load(ed, p); Caret(ed, p, 1); ed.InsertText(""); Assert.False(ed.CanUndo); });

    [Fact] public void ClickInTopMarginOfTheLastPage() => Hosted(ed =>
    {
        ed.ViewMode = RichEditorViewMode.Page; ed.PageSize = RichEditorPageSize.A5;
        try
        {
            Load(ed, Enumerable.Range(0, 120).Select(i => (Block)P("line " + i)).ToArray());
            var breaks = (List<double>)Call(ed, "EnsurePageBreaks")!;
            double gap = (double)(ed.GetType().GetField("PageGap", NP | BindingFlags.Static)!.GetValue(null))!;
            double paperH = (double)Call(ed, "get_PaperHeight")!;
            var res = new List<string>();
            for (int i = breaks.Count - 2; i < breaks.Count; i++)
            {
                double top = gap + i * (paperH + gap);
                var d = (Point)Call(ed, "ViewToDoc", new Point(200, top + 5))!;
                res.Add($"page {i}: break {breaks[i]:0.#}, got {d.Y:0.#}");
                if (i == breaks.Count - 1) Assert.True(d.Y >= breaks[i] - 0.01, string.Join("; ", res));
            }
        }
        finally { ed.ViewMode = RichEditorViewMode.Continuous; ed.PageSize = RichEditorPageSize.Continuous; }
    });

    private static Microsoft.UI.Xaml.Automation.Provider.ITextRangeProvider Range(RichEditor ed)
        => ((Microsoft.UI.Xaml.Automation.Provider.ITextProvider)new RichEditorAutomationPeer(ed)).DocumentRange;

    [Fact] public void UiaMove_StopsAtTheEnd() => Hosted(ed =>
    {
        Load(ed, P("ab"), P("cd")); var r = Range(ed); int n = 0;
        r.Move(Microsoft.UI.Xaml.Automation.Text.TextUnit.Line, 1);
        while (n < 1000 && r.Move(Microsoft.UI.Xaml.Automation.Text.TextUnit.Line, 1) != 0) n++;
        Assert.True(n < 5, $"Move(Line,1) reported a move {n} times on a 2-line document");
    });

    [Fact] public void UiaScrollIntoView_KeepsTheSelection() => Hosted(ed =>
    {
        var p = P("hello world"); Load(ed, p, P("x")); Sel(ed, p, 0, p, 5);
        Range(ed).ScrollIntoView(true);
        Assert.True(ed.HasSelection);
    });

    [Fact] public void UiaSelect_DropsAPictureSelection() => Hosted(ed =>
    {
        var img = Pic(50, 50); Load(ed, P("hello"), img, P("x")); Set(ed, "_selectedBlock", img);
        Range(ed).Select(); var still = Get(ed, "_selectedBlock"); Set(ed, "_selectedBlock", null);
        Assert.Null(still);
    });

    [Fact] public void UiaSetValue_KeepsSpaces_Undo_AndModified() => Hosted(ed =>
    {
        Load(ed, P("old"));
        ((Microsoft.UI.Xaml.Automation.Provider.IValueProvider)new RichEditorAutomationPeer(ed)).SetValue("a  b\tc");
        Assert.Equal("[a  b\tc] undo=True modified=True", $"[{ed.GetPlainText().TrimEnd('\n')}] undo={ed.CanUndo} modified={ed.IsModified}");
    });

    [Fact] public void SpacingBox_OnAMixedSelection() => Hosted(ed =>
    {
        var a = P("a"); a.LineSpacing = 2.0; var b = P("b"); b.LineSpacing = 1.6; Load(ed, a, b);
        var tb = new RichEditorToolbar { Target = ed }; Sel(ed, a, 0, b, 1);
        Call(tb, "ApplySpacingPercent", 160, true); tb.Target = null;
        Assert.Equal(1.6, a.LineSpacing);
    });

    [Fact] public void SpacingBox_ClickInAndOut_At90Percent() => Hosted(ed =>
    {
        var a = P("a"); a.LineSpacing = 0.9; Load(ed, a);
        var tb = new RichEditorToolbar { Target = ed }; Caret(ed, a, 0); Call(tb, "Sync");
        string shown = ((Microsoft.UI.Xaml.Controls.TextBox)Get(tb, "_spacingBox")!).Text;
        Call(tb, "ApplySpacingPercent", Call(tb, "CurrentSpacingPercent"), true); tb.Target = null;
        Assert.True(a.LineSpacing == 0.9 && !ed.CanUndo, $"box showed {shown}; spacing now {a.LineSpacing}, CanUndo={ed.CanUndo}");
    });

    [Fact] public void SpacingBox_WithAPictureHeld_GoesBack() => Hosted(ed =>
    {
        var a = P("a"); var img = Pic(50, 50); Load(ed, a, img, P("x"));
        var tb = new RichEditorToolbar { Target = ed }; Caret(ed, a, 0); Call(tb, "Sync");
        var box = (Microsoft.UI.Xaml.Controls.TextBox)Get(tb, "_spacingBox")!;
        string shown = box.Text;
        Set(ed, "_selectedBlock", img); box.Text = "250%";
        Call(tb, "ApplySpacingPercent", 250, true); tb.Target = null;
        Assert.True(double.IsNaN(a.LineSpacing));
        Assert.Equal(shown, box.Text);
    });

    [Fact] public void SpacingBox_Decimal() => Hosted(ed =>
    {
        var a = P("a"); Load(ed, a); var tb = new RichEditorToolbar { Target = ed }; Call(tb, "Sync");
        ((Microsoft.UI.Xaml.Controls.TextBox)Get(tb, "_spacingBox")!).Text = "112.5%";
        var v = (int)Call(tb, "CurrentSpacingPercent")!; tb.Target = null;
        Assert.InRange(v, 112, 113);
    });


    [Theory] [InlineData(200)] [InlineData(20000)]
    public void TallPicture_IsShown(int h)
    {
        byte[] raw = Bmp(100, h);
        Hosted(ed => { var ib = new ImageBlock { Width = 100, Height = h }; ib.SetImageData(raw, "image/bmp"); Load(ed, P("top"), ib, P("x")); });
        string state = ""; var faults = new List<string>(); void F(object? o, RichEditorFaultEventArgs e) => faults.Add(e.Exception.Message); RichEditorDiagnostics.Reset(); RichEditorDiagnostics.Fault += F;
        for (int i = 0; i < 10; i++)
        {
            Thread.Sleep(400);
            Hosted(ed => { Draw(ed); var im = Get(ed, "_images")!; var bmp = Call(im, "CachedBitmap", new object?[] { raw }); state = bmp == null ? "none" : "ok"; });
            if (state == "ok") break;
        }
        RichEditorDiagnostics.Fault -= F; Assert.True(state == "ok", state + " " + string.Join("/", faults));
    }

    // controls: these must pass, or the harness itself is wrong
    [Fact] public void Drag_WithinOneParagraph() => Hosted(ed =>
    { var a = P("abcdef"); Load(ed, a, P("z")); Sel(ed, a, 0, a, 2); Call(ed, "PerformTextDrop", new TextPointer(a, 4), false); Assert.Equal("cdabef|z", Shape(ed.Document!.Blocks)); });
    [Fact] public void TwoParagraphDrag_IntoAThird() => Hosted(ed =>
    { var a = P("abcdef"); var b = P("ghijkl"); var c = P("mnop"); Load(ed, a, b, c); Sel(ed, a, 3, b, 3); Call(ed, "PerformTextDrop", new TextPointer(c, 2), false); var s = Shape(ed.Document!.Blocks); Assert.True(s.Contains("def") && s.Contains("ghi"), s); });
    [Fact] public void RowGrows_WhenTypingInAPlainCell() => Hosted(ed =>
    { var tb = new TableBlock(1, 1); Load(ed, tb); Caret(ed, tb.Cells[0][0].Para, 0); for (int i = 0; i < 6; i++) Call(ed, "InsertParagraphBreak", false); var (c, f) = Heights(ed, tb); Assert.Equal(f, c, 0.5); });
    [Fact] public void Down_IntoAPlainRow() => Hosted(ed =>
    { var tb = new TableBlock(3, 2); Load(ed, P("top"), tb, P("end")); Caret(ed, tb.Cells[0][1].Para, 0); Set(ed, "_desiredCaretX", 150.0); ed.HandleKeyDown(VirtualKey.Down, false, false, false); Assert.Same(tb.Cells[1][1].Para, CaretOf(ed).Paragraph); });
    [Fact] public void Up_WithTheColumnSet() => Hosted(ed =>
    { var a = P(new string('a', 40)); var b = P(new string('a', 40)); Load(ed, a, b); Caret(ed, b, 40); Call(ed, "UpdateDesiredX"); ed.HandleKeyDown(VirtualKey.Up, false, false, false); Assert.InRange(CaretOf(ed).Offset, 38, 40); });
    [Fact] public void Pdf_WithUsableMargins() => UiThread.Run(() =>
    { var ed = new RichEditor { Document = Doc(P("x")), ViewMode = RichEditorViewMode.Page, PageSize = RichEditorPageSize.A5 }; using var ms = new System.IO.MemoryStream(); ed.SavePdf(ms); Assert.True(ms.Length > 0); });

    [Fact] public void TsvPaste_ReplacesTheSelection() => Hosted(ed =>
    { var p = P("keep GONE keep"); Load(ed, p); Sel(ed, p, 5, p, 9); ed.InsertTableFromTsv("a\tb\nc\td"); Assert.DoesNotContain("GONE", Shape(ed.Document!.Blocks)); });

    [Fact] public void CtrlDragCopy_OfASelectedTable() => Hosted(ed =>
    {
        var tb = new TableBlock(1, 1); var m = P("middle"); Load(ed, P("top"), tb, m); Set(ed, "_selectedBlock", tb);
        Call(ed, "DropBlock", tb, m, 3, true);
        Set(ed, "_selectedBlock", null);
        Assert.Equal("top|TableBlock|mid|TableBlock|dle", Shape(ed.Document!.Blocks));
    });

    [Fact] public void Uia_LinesWalkBothWays_AndEndOnAnEmptyLastLine() => Hosted(ed =>
    {
        Load(ed, P("ab cd"), P("ef"), P("")); var r = Range(ed); var line = Microsoft.UI.Xaml.Automation.Text.TextUnit.Line;
        r.ExpandToEnclosingUnit(line); var seen = new List<string> { r.GetText(-1) };
        while (seen.Count < 10 && r.Move(line, 1) == 1) seen.Add(r.GetText(-1));
        Assert.Equal(new[] { "ab cd\n", "ef\n", "" }, seen);
        seen.Clear(); while (seen.Count < 10 && r.Move(line, -1) == -1) seen.Add(r.GetText(-1));
        Assert.Equal(new[] { "ef\n", "ab cd\n" }, seen);
    });

    [Theory]
    [InlineData(Microsoft.UI.Xaml.Automation.Text.TextUnit.Word, "ab |cd|ef")]
    [InlineData(Microsoft.UI.Xaml.Automation.Text.TextUnit.Character, "a|b| |c|d|\n|e|f")]
    [InlineData(Microsoft.UI.Xaml.Automation.Text.TextUnit.Document, "ab cd\nef")]
    public void Uia_UnitsWalkTheWholeText_Once(Microsoft.UI.Xaml.Automation.Text.TextUnit unit, string expected) => Hosted(ed =>
    {
        Load(ed, P("ab cd"), P("ef")); var r = Range(ed); r.ExpandToEnclosingUnit(unit); var seen = new List<string> { r.GetText(-1) };
        while (seen.Count < 20 && r.Move(unit, 1) == 1) seen.Add(r.GetText(-1));
        Assert.Equal(expected, string.Join("|", seen));
    });

    [Fact] public void Link_ShowsTheHand_WhereAPlainClickOpensIt() => Hosted(ed =>
    {
        var p = P("click here now"); ((Run)p.Inlines[0]).NavigateUri = "https://x.com/"; var q = P("plain text"); Load(ed, p, q);
        object At(Paragraph x, bool bypass) { var c = ((double X, double Y, double, double, double))Call(ed, "CaretToDocPoint", new TextPointer(x, 3))!; Call(ed, "UpdateHoverCursor", new Point(c.X + 1, c.Y + 3), bypass); return Get(ed, "_cursorShape")!; }
        Assert.Equal(Microsoft.UI.Input.InputSystemCursorShape.Hand, At(p, false));
        Assert.Equal(Microsoft.UI.Input.InputSystemCursorShape.IBeam, At(p, true));
        Assert.Equal(Microsoft.UI.Input.InputSystemCursorShape.IBeam, At(q, false));
    });

    [Fact] public void EditStamp_CountsAnEdit_NotACaretMove() => Hosted(ed =>
    {
        var p = P("ab"); Load(ed, p); Caret(ed, p, 1); int s = ed.EditStamp;
        ed.HandleKeyDown(VirtualKey.Right, false, false, false); Assert.Equal(s, ed.EditStamp);
        ed.InsertText("x"); Assert.NotEqual(s, ed.EditStamp);
    });
}

[Collection(UiTests.Collection)]
public class ReviewLeftovers20261222ControlTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private static void Set(object o, string f, object? v) => o.GetType().GetField(f, NP)!.SetValue(o, v);
    private static Paragraph P(string t) => new() { Inlines = { new Run { Text = t } } };
    private static string T(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));

    // 4-byte-wide header is enough: 400x300 PNG header
    private static byte[] Png(int w, int h)
    {
        var b = new byte[33];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52 }.CopyTo(b, 0);
        b[18] = (byte)(w >> 8); b[19] = (byte)w; b[22] = (byte)(h >> 8); b[23] = (byte)h;
        return b;
    }

    [Fact]
    public void NaturalSizeImage_TreatAsCharacter_KeepsItsSize() => UiThread.Run(() =>
    {
        var ib = new ImageBlock(); ib.SetImageData(Png(200, 150), "image/png"); // no Width/Height = natural
        var doc = new FlowDocument(); doc.Blocks.Add(P("x")); doc.Blocks.Add(ib); doc.Blocks.Add(P("y"));
        var ed = new RichEditor { Document = doc };
        ed.ConvertImageBlockToInline(ib);
        var ii = ed.Document!.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines).OfType<InlineImage>().Single();
        Assert.Equal((200.0, 150.0), (ii.Width, ii.Height));
    });

    [Fact]
    public void WidthOnlyImage_Half_KeepsAspect() => UiThread.Run(() =>
    {
        var ib = new ImageBlock { Width = 100 }; ib.SetImageData(Png(400, 300), "image/png"); // drawn 100x75
        var doc = new FlowDocument(); doc.Blocks.Add(P("x")); doc.Blocks.Add(ib);
        var ed = new RichEditor { Document = doc };
        typeof(RichEditor).GetMethod("ScaleBlockImage", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(ed, new object[] { ib, 0.5 });
        Assert.Equal((50.0, 37.5), (ib.Width, ib.Height));
    });

    [Fact]
    public void Uia_ExpandLine_IsOneLine_AndIdempotent() => UiThread.Run(() =>
    {
        var ed = new RichEditor();
        ed.LoadHtml("<p>one two</p><p>three</p><p>four</p>");
        var peer = new RichEditorAutomationPeer(ed);
        var r = ((Microsoft.UI.Xaml.Automation.Provider.ITextProvider)peer).DocumentRange;
        r.ExpandToEnclosingUnit(Microsoft.UI.Xaml.Automation.Text.TextUnit.Line);
        Assert.Equal("one two\n", r.GetText(-1));
    });

    [Fact]
    public void Uia_ExpandTwice_StaysPut() => UiThread.Run(() =>
    {
        var ed = new RichEditor();
        ed.LoadHtml("<p>one two</p><p>three</p><p>four</p>");
        var peer = new RichEditorAutomationPeer(ed);
        var r = ((Microsoft.UI.Xaml.Automation.Provider.ITextProvider)peer).DocumentRange;
        r.Move(Microsoft.UI.Xaml.Automation.Text.TextUnit.Line, 1);
        string first = r.GetText(-1);
        r.ExpandToEnclosingUnit(Microsoft.UI.Xaml.Automation.Text.TextUnit.Line);
        Assert.Equal(first, r.GetText(-1));
    });

    [Fact]
    public void ImportHtml_InCp949_IsReadByItsMetaCharset() => UiThread.RunAsync(async () =>
    {
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        var ed = new RichEditor();
        var tb = new RichEditorToolbar { Target = ed };
        await tb.ImportBytesAsync(System.Text.Encoding.GetEncoding(949).GetBytes("<html><head><meta charset=\"euc-kr\"></head><body><p>한글</p></body></html>"));
        Assert.Equal("한글", string.Concat(ed.Document!.Blocks.OfType<Paragraph>().Select(T)));
    });

    private static (RichEditor, RichEditorToolbar, Paragraph) Make(string? link)
    {
        var p = new Paragraph(); p.Inlines.Add(new Run { Text = "linktext", NavigateUri = link });
        var d = new FlowDocument(); d.Blocks.Add(p); var ed = new RichEditor { Document = d };
        Set(ed, "_caret", new TextPointer(p, 3)); Set(ed, "_selStart", new TextPointer(p, 3)); Set(ed, "_selEnd", new TextPointer(p, 3));
        var tb = new RichEditorToolbar { Target = ed }; tb.GetType().GetMethod("Sync", NP)!.Invoke(tb, null);
        return (ed, tb, p);
    }
    private static ToggleButton Underline(RichEditorToolbar tb) => (ToggleButton)tb.GetType().GetFields(NP).First(f => f.Name.Contains("underline", StringComparison.OrdinalIgnoreCase)).GetValue(tb)!;
    private static ToggleButton Bold(RichEditorToolbar tb) => (ToggleButton)tb.GetType().GetFields(NP).First(f => f.Name.Contains("bold", StringComparison.OrdinalIgnoreCase)).GetValue(tb)!;
    private static void Click(ToggleButton b) => ((Microsoft.UI.Xaml.Automation.Provider.IToggleProvider)new Microsoft.UI.Xaml.Automation.Peers.ToggleButtonAutomationPeer(b)).Toggle();

    [Fact] public void UnderlineOnALink_StaysChecked() => UiThread.Run(() =>
    { var (ed, tb, _) = Make("https://x.com/"); var u = Underline(tb); Assert.True(u.IsChecked == true, "not checked to begin with"); Click(u); Assert.Equal(true, u.IsChecked); });
}

public class ReviewLeftovers20261222HtmlTests
{
    private static Paragraph P(string t) => new() { Inlines = { new Run { Text = t } } };
    private static string T(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));
    private static string Shape(FlowDocument d) => string.Join("|", d.Blocks.Select(x => x is Paragraph p ? T(p) : x.GetType().Name));
    private static FlowDocument Doc(params Block[] bs) { var d = new FlowDocument(); d.Blocks.AddRange(bs); return d; }
    private static FlowDocument Trip(FlowDocument d) => HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(d));
    private static string Png(int w, int h)
    {
        var b = new byte[33];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52 }.CopyTo(b, 0);
        b[18] = (byte)(w >> 8); b[19] = (byte)w; b[22] = (byte)(h >> 8); b[23] = (byte)h;
        return "data:image/png;base64," + System.Convert.ToBase64String(b);
    }

    [Fact] public void EditorBlankLine_SurvivesHtml() => Assert.Equal("a||b", Shape(Trip(Doc(P("a"), P(""), P("b")))));

    [Fact] public void BlankListItem_SurvivesHtml()
    {
        var d = Doc(P("a"), P(""), P("b"));
        foreach (var p in d.Blocks.Cast<Paragraph>()) p.ListType = ListKind.Ordered;
        Assert.Equal("a||b", Shape(Trip(d)));
    }

    [Fact] public void WidthOnlyImg_KeepsAspect()
    {
        var ib = HtmlDocumentFormatter.ParseHtml($"<img width=\"300\" src=\"{Png(3000, 2000)}\">").Blocks.OfType<ImageBlock>().Single();
        Assert.Equal(200, Controls.RichEditor.BlockImageDims(ib).h);
    }

    [Fact] public void CaptionText_IsKept()
        => Assert.Contains("Title", HtmlDocumentFormatter.ToHtml(HtmlDocumentFormatter.ParseHtml("<table><caption>Title</caption><tr><td>x</td></tr></table>")));

    [Fact] public void TwoParagraphsInOneListItem_AreNotJoined()
        => Assert.DoesNotContain("firstsecond", Shape(HtmlDocumentFormatter.ParseHtml("<ul><li><p>first</p><p>second</p></li></ul>")));

    [Fact] public void ColSpan_WidensTheRightColumns()
    {
        var tb = HtmlDocumentFormatter.ParseHtml("<table><col width=200><col width=64 span=2><col width=150><tr><td>a<td>b<td>c<td>d</tr></table>").Blocks.OfType<TableBlock>().Single();
        Assert.Equal("200,64,64,150", string.Join(",", tb.ColumnWidths));
    }

    [Fact] public void MsoBidiFontSize_IsNotTheFontSize()
    {
        var r = HtmlDocumentFormatter.ParseHtml("<p><span style='mso-bidi-font-size:16.0pt'>x</span></p>").Blocks.OfType<Paragraph>().First().Inlines.OfType<Run>().First();
        Assert.Equal(10, r.FontSize);
    }

    [Fact] public void CellStyle_BoldIsInherited()
    {
        var tb = HtmlDocumentFormatter.ParseHtml("<table><tr><td style=\"font-weight:bold\">x</td></tr></table>").Blocks.OfType<TableBlock>().Single();
        Assert.True(tb.Cells[0][0].Para.Inlines.OfType<Run>().First().FontWeight.Weight >= 600);
    }

    [Fact] public void DtDd_AreNotJoined()
        => Assert.DoesNotContain("TermDef", Shape(HtmlDocumentFormatter.ParseHtml("<dl><dt>Term</dt><dd>Def</dd></dl>")));

    [Fact] public void DivBr_IsOneBlankLine()
        => Assert.Equal("a||b", Shape(HtmlDocumentFormatter.ParseHtml("<div>a</div><div><br></div><div>b</div>")));

    [Fact] public void TrailingBr_AddsNoLine()
        => Assert.Equal("text", Shape(HtmlDocumentFormatter.ParseHtml("<p>text<br></p>")));

    // Twice: what a cycle adds or drops shows on the second.
    [Theory]
    [InlineData("text\n")] [InlineData("a\nb\n")] [InlineData("a\n\n")] [InlineData("\n")] [InlineData("\n\n")]
    public void ASoftBreakAtTheEnd_IsKept_TwoCycles(string text)
    {
        var tb = new TableBlock(1, 1); tb.Cells[0][0].Blocks.Clear(); tb.Cells[0][0].Blocks.Add(P(text));
        var li = P(text); li.ListType = ListKind.Bullet;
        var d = Trip(Trip(Doc(P(text), li, tb, P("end"))));
        Assert.Equal(text + "|" + text + "|TableBlock|end", Shape(d));
        Assert.Equal(text, string.Concat(d.Blocks.OfType<TableBlock>().Single().Cells[0][0].Blocks.OfType<Paragraph>().Select(T)));
    }

    [Fact] public void ListItemWithTwoParagraphs_IsOneItemOnTwoLines()
    {
        var d = HtmlDocumentFormatter.ParseHtml("<ol><li><p>first</p> <p>second</p></li><li>third</li></ol>");
        Assert.Equal("first\nsecond|third", Shape(d));
        Assert.Equal("first\nsecond|third", Shape(Trip(Trip(d))));
    }

    [Fact] public void Caption_GoesAbove_OrBelowWhenItSaysSo()
    {
        Assert.Equal("Title|TableBlock", Shape(HtmlDocumentFormatter.ParseHtml("<p>x</p><table><caption>Title</caption><tr><td>x</td></tr></table><p>y</p>")).Replace("x|", "").Replace("|y", ""));
        Assert.Equal("TableBlock|Title", Shape(HtmlDocumentFormatter.ParseHtml("<p>x</p><table><caption style='caption-side:bottom'>Title</caption><tr><td>x</td></tr></table><p>y</p>")).Replace("x|", "").Replace("|y", ""));
    }

    [Fact] public void Center_IsCentred()
        => Assert.Equal(Microsoft.UI.Xaml.TextAlignment.Center, HtmlDocumentFormatter.ParseHtml("<center>x</center>").Blocks.OfType<Paragraph>().First(p => T(p) == "x").TextAlignment);

    [Fact] public void ColgroupSpan_SetsEachWidth()
    {
        var tb = HtmlDocumentFormatter.ParseHtml("<table><colgroup span=2 width=90></colgroup><colgroup width=150></colgroup><tr><td>a<td>b<td>c</tr></table>").Blocks.OfType<TableBlock>().Single();
        Assert.Equal("90,90,150", string.Join(",", tb.ColumnWidths));
    }
}

public class ReviewLeftovers20261222RtfTests
{
    private static Paragraph P(string t) => new() { Inlines = { new Run { Text = t } } };
    private static string T(Paragraph p) => string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : "\uFFFC"));
    private static string Shape(System.Collections.Generic.IEnumerable<Block> bs) => string.Join("|", bs.Select(x => x is Paragraph p ? T(p) : x.GetType().Name));
    private static FlowDocument Doc(params Block[] bs) { var d = new FlowDocument(); d.Blocks.AddRange(bs); return d; }
    private static FlowDocument Trip(FlowDocument d) => Read(RtfDocumentFormatter.Write(d));
    private static FlowDocument Read(string s) { Assert.True(RtfDocumentFormatter.TryParse(s, out var d, out var e), e?.ToString()); return d!; }
    private static TableBlock Cell(params Block[] bs) { var t = new TableBlock(1, 1); t.Cells[0][0].Blocks.Clear(); t.Cells[0][0].Blocks.AddRange(bs); return t; }

    // The paragraph after a table (nested, or inline in the paragraph itself), in a cell at either depth.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void LastParagraphOfACell_KeepsItsFormat_AfterATable_TwoCycles(bool inline, bool deeper)
    {
        var tail = P("tail");
        tail.TextAlignment = TextAlignment.Center;
        tail.Indent = 40;
        tail.LineSpacing = 2;
        if (inline) tail.Inlines.Insert(0, new InlineTable { Table = Cell(P("in")) });
        var tb = inline ? Cell(tail) : Cell(P("head"), Cell(P("in")), tail);
        var d = Doc(P("x"), deeper ? Cell(P("outer"), tb) : tb, P("y"));
        for (int i = 0; i < 2; i++)
        {
            d = Trip(d);
            var cell = d.Blocks.OfType<TableBlock>().Single().Cells[0][0];
            if (deeper) cell = cell.Blocks.OfType<TableBlock>().Single().Cells[0][0];
            var last = Assert.IsType<Paragraph>(cell.Blocks[^1]);
            Assert.Equal(("tail", TextAlignment.Center, 40.0, 2.0), (T(last), last.TextAlignment, last.Indent, last.LineSpacing));
            Assert.Single(cell.Blocks.OfType<TableBlock>());
        }
    }

    [Fact] public void PardEach() => Assert.Equal("one|two", Shape(Read(@"{\rtf1\ansi\pard\qc one\par\pard two\par}").Blocks));
    [Fact] public void AlignmentCarriesAcrossPar() => Assert.Equal(TextAlignment.Center, ((Paragraph)Read(@"{\rtf1\ansi\pard\qc one\par two\par}").Blocks[1]).TextAlignment);
    [Fact] public void Listtext_IsNotBodyText() => Assert.Equal("item", Shape(Read(@"{\rtf1\ansi\pard{\listtext\'b7\tab}item\par}").Blocks));
    [Fact] public void BackslashNewline_IsAParagraph() => Assert.Equal("one|two", Shape(Read("{\\rtf1\\ansi one\\\ntwo\\par}").Blocks));
    [Fact] public void TwoNestedTablesInACell()
    {
        var a = new TableBlock(1, 1); a.Cells[0][0].Para.Inlines.Add(new Run { Text = "A" }); var b = new TableBlock(1, 1); b.Cells[0][0].Para.Inlines.Add(new Run { Text = "B" });
        var t = Trip(Doc(P("x"), Cell(P("p1"), a, P("p2"), b, P("p3")))).Blocks.OfType<TableBlock>().Single();
        Assert.Equal("p1|TableBlock|p2|TableBlock|p3", Shape(t.Cells[0][0].Blocks));
    }
    [Fact] public void NestedTable_KeepsCellShading()
    {
        var a = new TableBlock(1, 1); a.Cells[0][0].Para.Inlines.Add(new Run { Text = "A" }); a.Cells[0][0].Background = Windows.UI.Color.FromArgb(255, 255, 0, 0);
        var t = Trip(Doc(P("x"), Cell(P("p1"), a, P("p2")))).Blocks.OfType<TableBlock>().Single();
        Assert.NotNull(t.Cells[0][0].Blocks.OfType<TableBlock>().Single().Cells[0][0].Background);
    }
    [Theory] [InlineData(true)] [InlineData(false)] public void BlankParagraphInACell(bool withRun)
    {
        var t = Trip(Doc(P("x"), Cell(P("a"), withRun ? P("") : new Paragraph(), P("b")))).Blocks.OfType<TableBlock>().Single();
        Assert.Equal("a||b", Shape(t.Cells[0][0].Blocks));
    }
    [Fact] public void TwoAdjacentInlineTables()
    {
        var p = P("x"); foreach (var s in "AB") { var it = new InlineTable { Table = new TableBlock(1, 1) }; it.Table.Cells[0][0].Para.Inlines.Add(new Run { Text = s.ToString() }); p.Inlines.Add(it); }
        Assert.Equal(2, Trip(Doc(p)).Blocks.OfType<Paragraph>().SelectMany(q => q.Inlines).OfType<InlineTable>().Count());
    }
    [Fact] public void InlineTableLine_KeepsAlignment()
    {
        var p = new Paragraph { TextAlignment = TextAlignment.Center }; p.Inlines.Add(new InlineTable { Table = new TableBlock(1, 1) });
        Assert.Equal(TextAlignment.Center, Trip(Doc(p)).Blocks.OfType<Paragraph>().First(q => q.Inlines.OfType<InlineTable>().Any()).TextAlignment);
    }
    [Fact] public void CentredHeader_DoesNotCentreTheBody() => Assert.Equal(TextAlignment.Left, ((Paragraph)Read(@"{\rtf1\ansi{\header \qc Title\par}body\par}").Blocks[0]).TextAlignment);
    [Fact] public void InternalLink() => Assert.DoesNotContain(Read(@"{\rtf1\ansi{\field{\*\fldinst HYPERLINK \\l ""bm""}{\fldrslt x}}\par}").Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines).OfType<Run>(), r => r.NavigateUri == "\\l");

    [Fact] public void Pard_EndsWhatAParagraphPassedOn()
    {
        var b = Read(@"{\rtf1\ansi\pard\qc\li600 one\par two\par\pard three\par}").Blocks.Cast<Paragraph>().ToList();
        Assert.Equal((TextAlignment.Center, 40.0), (b[1].TextAlignment, b[1].Indent));
        Assert.Equal((TextAlignment.Left, 0.0), (b[2].TextAlignment, b[2].Indent));
    }

    [Theory]
    [InlineData(@"\'b7", 0, ListKind.Bullet, ListMarkerStyle.Default)]
    [InlineData("o", 1, ListKind.Bullet, ListMarkerStyle.Circle)]
    [InlineData("1.", 0, ListKind.Ordered, ListMarkerStyle.Default)]
    [InlineData("2)", 0, ListKind.Ordered, ListMarkerStyle.DecimalParen)]
    [InlineData("a.", 1, ListKind.Ordered, ListMarkerStyle.LowerAlpha)]
    [InlineData("iv.", 2, ListKind.Ordered, ListMarkerStyle.LowerRoman)]
    public void WordList_ComesInAsAList(string marker, int level, ListKind kind, ListMarkerStyle style)
    {
        var p = (Paragraph)Read($@"{{\rtf1\ansi{{\listtext\pard\plain {marker}\tab}}\pard\ls1\ilvl{level}\fi-360\li{720 * (level + 1)} item\par\pard after\par}}").Blocks[0];
        Assert.Equal(("item", kind, level, style, 0.0), (T(p), p.ListType, p.ListLevel, p.ListMarker, p.Indent));
    }

    // WordPad states the list once and repeats only the marker text; Word's compatible lists state both every time.
    [Theory]
    [InlineData(@"\pard{\pntext\f1\'B7\tab}{\*\pn\pnlvlblt\pnf1\pnindent0{\pntxtb\'B7}}\fi-360\li720 one\par{\pntext\f1\'B7\tab}two\par\pard after\par", "Bullet")]
    [InlineData(@"{\pntext\pard 1.\tab}\pard\fi-440\li720{\*\pn\pnlvlbody\ilvl0\ls2{\pntxta .}}\ls2 one\par{\pntext\pard 2.\tab}\pard\fi-440\li720{\*\pn\pnlvlbody\ilvl0\ls2{\pntxta .}}\ls2 two\par\pard after\par", "Ordered")]
    public void OlderList_HangsInTheListsOwnGutter(string body, string kind)
    {
        var b = Read(@"{\rtf1\ansi" + body + "}").Blocks.Cast<Paragraph>().ToList();
        Assert.Equal($"one:{kind}:0|two:{kind}:0|after:None:0", string.Join("|", b.Select(p => $"{T(p)}:{p.ListType}:{p.Indent}")));
    }

    // What Hangul 2022 puts on the clipboard for a list: no marker text, only \lsN and the list tables.
    private const string HangulLists = @"{\*\listtable{\list\listhybrid{\listlevel\levelnfc23\levelnfcn23\levelstartat1{\leveltext\leveltemplateid10000\'01{\uc0\u108 ?};}{\levelnumbers;}\hich\af4 }\listid1}"
        + @"{\list{\listlevel\levelnfc0\levelnfcn0{\leveltext\leveltemplateid10001\'02\'00.;}{\levelnumbers\'01;}}{\listlevel\levelnfc24\levelnfcn24{\leveltext\'02\'01.;}{\levelnumbers\'01;}}"
        + @"{\listlevel\levelnfc0{\leveltext\'02\'02);}{\levelnumbers\'01;}}{\listlevel\levelnfc4{\leveltext\'02\'03.;}}{\listlevel\levelnfc0{\leveltext\'00;}{\levelnumbers;}}\listid2}{\*\listpicture}}"
        + @"{\*\listoverridetable {\listoverride\listoverridecount0\listid1\ls1}{\listoverride\listoverridecount0\listid2\ls2}}";

    [Theory]
    [InlineData(@"\ls1\ilvl0\fi-240\li240", "item:Bullet:Default:0:0")]
    [InlineData(@"\ls1\ilvl2\fi-240\li2400", "item:Bullet:Default:2:16")] // one level defined, used deeper
    [InlineData(@"\ls2\ilvl0\li240", "item:Ordered:Default:0:0")]
    [InlineData(@"\ls2\ilvl1\li240", "item:Ordered:Default:1:0")]
    [InlineData(@"\ls2\ilvl2\li240", "item:Ordered:DecimalParen:2:0")]
    [InlineData(@"\ls2\ilvl3\li240", "item:Ordered:LowerAlpha:3:0")]
    [InlineData(@"\ls2\ilvl4\li240", "item:None:Default:0:16")]             // a level that shows nothing
    [InlineData(@"\ls9\ilvl0\li240", "item:None:Default:0:16")]             // no such list
    [InlineData(@"\li240", "item:None:Default:0:16")]
    public void ListTables_SayWhatAListIs_WhenNoMarkerTextDoes(string props, string expected)
    {
        var b = Read(@"{\rtf1\ansi" + HangulLists + @"\pard before\par\pard" + props + @" item\par\pard after\par}").Blocks.Cast<Paragraph>().ToList();
        Assert.Equal("before|" + expected + "|after", $"{T(b[0])}|{T(b[1])}:{b[1].ListType}:{b[1].ListMarker}:{b[1].ListLevel}:{b[1].Indent}|{T(b[2])}");
        Assert.Equal((ListKind.None, ListKind.None, 3), (b[0].ListType, b[2].ListType, b.Count));
    }

    [Fact] public void MarkerText_WinsOverTheListTables()
    {
        var p = (Paragraph)Read(@"{\rtf1\ansi" + HangulLists + @"{\listtext a)\tab}\pard\ls1\ilvl0\li720 item\par}").Blocks[0];
        Assert.Equal(("item", ListKind.Ordered, ListMarkerStyle.LowerAlpha, 0.0), (T(p), p.ListType, p.ListMarker, p.Indent));
    }

    [Fact] public void ListTable_HoldsWithoutPard_AndSurvivesTwoCycles()
    {
        var d = Read(@"{\rtf1\ansi" + HangulLists + @"\pard\ls2\ilvl0\li720 one\par two\par\pard after\par}");
        for (int cycle = 0; cycle < 3; cycle++, d = Trip(d))
            Assert.Equal("one:Ordered:0|two:Ordered:0|after:None:0", string.Join("|", d.Blocks.Cast<Paragraph>().Select(p => $"{T(p)}:{p.ListType}:{p.Indent}")));
    }

    [Fact] public void WordList_DoesNotRunOnIntoTheNextParagraph()
    {
        var b = Read(@"{\rtf1\ansi{\listtext 1.\tab}\pard\ls1\li720 one\par{\listtext 2.\tab}\pard\ls1\li720 two\par\pard after\par}").Blocks.Cast<Paragraph>().ToList();
        Assert.Equal("Ordered,Ordered,None", string.Join(",", b.Select(p => p.ListType)));
        Assert.Equal("one|two|after", Shape(b));
    }

    [Theory]
    [InlineData(@"HYPERLINK ""https://x.com/a"" \\l ""bm""", "https://x.com/a#bm")]
    [InlineData(@"HYPERLINK \\o ""a tip"" ""https://x.com/a""", "https://x.com/a")]
    [InlineData(@"HYPERLINK ""https://x.com/a""", "https://x.com/a")]
    [InlineData(@"HYPERLINK \\l ""bm""", null)]
    public void FieldSwitches_AreNotTheAddress(string inst, string? url)
        => Assert.Equal(url, Read(@"{\rtf1\ansi{\field{\*\fldinst " + inst + @"}{\fldrslt x}}\par}").Blocks.OfType<Paragraph>().First().Inlines.OfType<Run>().First().NavigateUri);

    [Fact] public void NestedTable_KeepsItsWidthsAndMerges_TwoCycles()
    {
        var a = new TableBlock(2, 2); a.ColumnWidths[0] = 60; a.ColumnWidths[1] = 140; a.MergeCells(0, 0, 0, 1); a.Cells[1][1].Para.Inlines.Add(new Run { Text = "A" });
        var t = Trip(Trip(Doc(P("x"), Cell(P("p1"), a, P("p2"))))).Blocks.OfType<TableBlock>().Single().Cells[0][0].Blocks.OfType<TableBlock>().Single();
        Assert.Equal("60,140", string.Join(",", t.ColumnWidths.Select(w => System.Math.Round(w))));
        Assert.Equal((2, "A"), (t.SpanOf(0, 0).cs, T(t.Cells[1][1].Para)));
    }

    [Fact] public void PictureInACell_DoesNotTakeTheAlignmentBefore()
    {
        var c = P("centred"); c.TextAlignment = TextAlignment.Center;
        var t = Trip(Trip(Doc(P("x"), Cell(c, new DividerBlock(), P("left"))))).Blocks.OfType<TableBlock>().Single();
        Assert.Equal("Center,Left", string.Join(",", t.Cells[0][0].Blocks.OfType<Paragraph>().Where(p => T(p).Length > 1).Select(p => p.TextAlignment)));
    }

    // A paragraph's format now runs on until \pard, so everything the writer puts after a list or a centred line has to end it.
    [Fact] public void OwnListsAndAlignment_EndWhereTheyShould_TwoCycles()
    {
        static string One(Block b) => b switch
        {
            Paragraph p => $"{string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : "*"))}:{p.TextAlignment}:{p.ListType}{p.ListLevel}",
            TableBlock t => "(" + string.Join(" ", t.Cells[0][0].Blocks.Select(One)) + ")",
            _ => b.GetType().Name,
        };
        Paragraph Item() { var p = P("li"); p.ListType = ListKind.Bullet; p.ListLevel = 1; return p; }
        Paragraph Centred() { var p = P("cc"); p.TextAlignment = TextAlignment.Center; return p; }
        var img = new ImageBlock { Width = 20, Height = 20 };
        img.SetImageData(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="), "image/png");
        var d = Doc(Item(), P("plain"), Cell(Centred(), img, P("after"), Item(), P("z")), P("end"));
        const string expected = "li:Left:Bullet1|plain:Left:None0|(cc:Center:None0 *:Left:None0 after:Left:None0 li:Left:Bullet1 z:Left:None0)|end:Left:None0";
        for (int cycle = 0; cycle < 2; cycle++) { d = Trip(d); Assert.Equal(expected, string.Join("|", d.Blocks.Select(One))); }
    }
}
