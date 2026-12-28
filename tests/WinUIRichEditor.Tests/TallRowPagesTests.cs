using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading;
using Microsoft.Graphics.Canvas;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>A table row was one piece whatever its height, so what a page could not hold of a row taller than it was on no
/// page: not in the page view, not in print, not in the PDF. Such a row goes on, at a line of its cells. Every line here has a
/// color of its own, which has to turn up on one page, whole.</summary>
[Collection(UiTests.Collection)]
public class TallRowPagesTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private const int W = 760;

    public enum Surface { PageView, Print }

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { ViewMode = RichEditorViewMode.Page, PageSize = RichEditorPageSize.A5, Width = W, Height = 500 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static void With(Action<RichEditor> body)
    {
        var ed = Shared.Value; // not on the UI thread: hosting waits for it
        UiThread.Run(() =>
        {
            try { body(ed); }
            finally { Set(ed, "_hasFocus", false); ed.PageSize = RichEditorPageSize.A5; ed.Document = new FlowDocument { Blocks = { new Paragraph() } }; }
        });
    }

    private static object? Call(RichEditor ed, string name, params object?[] args) => typeof(RichEditor).GetMethod(name, NP)!.Invoke(ed, args);
    private static void Set(RichEditor ed, string field, object? value) => typeof(RichEditor).GetField(field, NP)!.SetValue(ed, value);
    private static object? Get(RichEditor ed, string field) => typeof(RichEditor).GetField(field, NP)!.GetValue(ed);
    private static List<double> Breaks(RichEditor ed) => (List<double>)Call(ed, "EnsurePageBreaks")!;
    private static (double X, double Y, double Height, double LineTop, double LineBottom) CaretBox(RichEditor ed, Paragraph p, int offset)
        => (((double X, double Y, double Height, double LineTop, double LineBottom)?)Call(ed, "CaretToDocPoint", new TextPointer(p, offset)))!.Value;
    private static void At(RichEditor ed, Paragraph p, int offset)
    {
        foreach (string f in new[] { "_selStart", "_selEnd", "_caret" }) Set(ed, f, new TextPointer(p, offset));
        Call(ed, "UpdateDesiredX");
    }

    private sealed class Colors
    {
        public readonly List<(uint Rgb, string What)> All = new();
        public readonly List<uint> Fills = new(); // under several lines: they go on over the pages with them
        private int _last;

        // Not like the lines' colors, which one of them and a fill mixed at a line's edge would look like.
        public Color Fill()
        {
            Fills.Add(251u << 16 | (uint)(7 + Fills.Count / 32) << 8 | (uint)(3 + Fills.Count % 32 * 8));
            return Of(Fills[^1]);
        }

        public ImageBlock Picture(string what, int height)
            => new() { Width = 40, Height = height, Image = CanvasBitmap.CreateFromColors(CanvasDevice.GetSharedDevice(), Enumerable.Repeat(Next(what), 40 * height).ToArray(), 40, height) };

        public Color Next(string what)
        {
            int i = ++_last;
            if (i % 111 == 0) i = ++_last; // a gray, as borders are
            uint rgb = (uint)(((i / 100 % 10) * 20 + 60) << 16 | ((i / 10 % 10) * 20 + 60) << 8 | ((i % 10) * 20 + 60));
            Assert.DoesNotContain(All, c => c.Rgb == rgb);
            All.Add((rgb, what));
            return Of(rgb);
        }

        private static Color Of(uint rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    private static uint Rgb(Color c) => (uint)(c.R << 16 | c.G << 8 | c.B);
    private static readonly string Blank = new('\u00A0', 12); // nothing but the color is drawn

    private static Paragraph P(string text) => new() { Inlines = { new Run { Text = text } } };
    private static Paragraph Line(Colors colors, string what) => new() { Inlines = { new Run { Text = Blank, FontSize = 11, Background = colors.Next(what) } } };
    private static Block[] Lines(Colors colors, string what, int n, double spacing = double.NaN)
        => Enumerable.Range(0, n).Select(i => { var p = Line(colors, $"{what} {i}"); p.LineSpacing = spacing; return (Block)p; }).ToArray();

    private static void Fill(TableCell cell, params Block[] blocks)
    {
        cell.Blocks.Clear();
        foreach (var b in blocks) cell.Blocks.Add(b);
    }

    private static void Load(RichEditor ed, params Block[] blocks)
    {
        var doc = new FlowDocument();
        doc.Blocks.Clear();
        foreach (var b in blocks) doc.Blocks.Add(b);
        ed.Document = doc;
        Call(ed, "RelayoutToViewport");
    }

    private static byte[] Draw(RichEditor ed, double top, int height)
    {
        using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), W, height, 96);
        using (var ds = rt.CreateDrawingSession())
        {
            ds.Clear(Microsoft.UI.Colors.White);
            ds.Transform = Matrix3x2.CreateTranslation(0, (float)-top);
            Call(ed, "DrawDocument", ds, new Rect(0, top, W, height));
        }
        return rt.GetPixelBytes();
    }

    private static double PageTop(RichEditor ed, int page) => RichEditor.PageGap + page * (ed.PaperHeight + RichEditor.PageGap);
    private static byte[] DrawPage(RichEditor ed, int page) => Draw(ed, Math.Floor(PageTop(ed, page)), (int)Math.Ceiling(ed.PaperHeight) + 1);

    private static void Count(Dictionary<uint, int> found, byte[] px, int w)
    {
        var row = new Dictionary<uint, int>();
        for (int y = 0; y < px.Length / 4 / w; y++)
        {
            row.Clear();
            for (int x = 0; x < w; x++)
            {
                uint c = BitConverter.ToUInt32(px, (y * w + x) * 4) & 0xFFFFFF;
                row[c] = row.GetValueOrDefault(c) + 1;
            }
            foreach (var (c, n) in row) if (n >= 12) found[c] = found.GetValueOrDefault(c) + 1;
        }
    }

    // The rows of each color, page by page.
    private static List<Dictionary<uint, int>> ColorRows(RichEditor ed, Surface surface)
    {
        var pages = new List<Dictionary<uint, int>>();
        for (int i = 0, n = Breaks(ed).Count; i < n; i++)
        {
            pages.Add(new());
            if (surface == Surface.PageView) Count(pages[^1], DrawPage(ed, i), W);
            else using (var rt = ed.RenderPrintPage(i)) Count(pages[^1], rt.GetPixelBytes(), (int)rt.SizeInPixels.Width);
        }
        return pages;
    }

    private static void EveryLineIsOnOnePageWhole(RichEditor ed, Surface surface, Colors colors, string about = "")
    {
        var pages = ColorRows(ed, surface);
        // How high each line's color is with no pages (less where the next line's covers it).
        var heights = new Dictionary<uint, int>();
        ed.ViewMode = RichEditorViewMode.Continuous;
        double total = (double)Get(ed, "_measuredHeight")!;
        for (int y = 0; y < total; y += 2000) Count(heights, Draw(ed, y, 2000), W);
        ed.ViewMode = RichEditorViewMode.Page;

        var wrong = new List<string>();
        foreach (var (rgb, what) in colors.All)
        {
            int height = heights.GetValueOrDefault(rgb);
            Assert.True(height > 8, $"{about}{what} is {height} px high — vacuous");
            var on = Enumerable.Range(0, pages.Count).Where(i => pages[i].ContainsKey(rgb)).ToArray();
            if (on.Length != 1) wrong.Add($"{what}: on pages [{string.Join(", ", on)}]");
            else if (pages[on[0]][rgb] < height - 2) wrong.Add($"{what}: {pages[on[0]][rgb]} of {height} px on page {on[0]}");
        }
        foreach (uint rgb in colors.Fills)
        {
            int drawn = pages.Sum(p => p.GetValueOrDefault(rgb)), over = pages.Count(p => p.ContainsKey(rgb)), height = heights.GetValueOrDefault(rgb);
            if (Math.Abs(drawn - height) > 4 * over) wrong.Add($"a fill of {height} px: {drawn} on {over} pages");
        }
        Assert.True(wrong.Count == 0, $"{about}{wrong.Count} of {colors.All.Count} lines ({pages.Count} pages):\n" + string.Join("\n", wrong.Take(20)));
    }

    [Theory]
    [InlineData(Surface.PageView)]
    [InlineData(Surface.Print)]
    public void OneCell(Surface surface) => With(ed =>
    {
        var colors = new Colors();
        var t = new TableBlock(1, 1);
        Fill(t.Cells[0][0], Lines(colors, "line", 100));
        Load(ed, Line(colors, "before"), t, Line(colors, "after"));
        Assert.True(Breaks(ed).Count > 3);
        EveryLineIsOnOnePageWhole(ed, surface, colors);
    });

    // The lines of the cells beside each other end at different heights: a page ends above the first that does not fit, and
    // the lines beside it that began higher are whole on it.
    [Theory]
    [InlineData(Surface.PageView)]
    [InlineData(Surface.Print)]
    public void CellsWithLinesOfDifferentHeights(Surface surface) => With(ed =>
    {
        var colors = new Colors();
        var t = new TableBlock(3, 3);
        Fill(t.Cells[0][1], Lines(colors, "short row", 2));
        Fill(t.Cells[1][0], Lines(colors, "a", 60));
        Fill(t.Cells[1][1], Lines(colors, "b", 37, 2.3));
        Fill(t.Cells[1][2], Lines(colors, "c", 41, 1.9));
        Fill(t.Cells[2][2], Lines(colors, "last row", 3));
        Load(ed, Line(colors, "before"), t, Line(colors, "after"));
        EveryLineIsOnOnePageWhole(ed, surface, colors);
    });

    // One paragraph of many lines in a cell, and paragraphs that begin in the middle of the cell's height.
    [Theory]
    [InlineData(CellVerticalAlignment.Top)]
    [InlineData(CellVerticalAlignment.Center)]
    [InlineData(CellVerticalAlignment.Bottom)]
    public void LinesOfOneParagraph_AndAlignedCells(CellVerticalAlignment align) => With(ed =>
    {
        var colors = new Colors();
        var t = new TableBlock(1, 2);
        var p = new Paragraph { Background = colors.Fill(), IsQuote = true };
        for (int i = 0; i < 70; i++)
            p.Inlines.Add(new Run { Text = Blank + (i < 69 ? "\n" : ""), FontSize = 11, Background = colors.Next($"line {i}") });
        Fill(t.Cells[0][0], p);
        Fill(t.Cells[0][1], Lines(colors, "beside", 33));
        t.Cells[0][1].VerticalAlignment = align;
        Load(ed, t);
        EveryLineIsOnOnePageWhole(ed, Surface.Print, colors);
    });

    [Theory]
    [InlineData(Surface.PageView)]
    [InlineData(Surface.Print)]
    public void ATableInACell(Surface surface) => With(ed =>
    {
        var colors = new Colors();
        var inner = new TableBlock(3, 2);
        Fill(inner.Cells[0][0], Lines(colors, "inner first", 3));
        Fill(inner.Cells[1][0], Lines(colors, "inner tall", 50));
        Fill(inner.Cells[1][1], Lines(colors, "inner beside", 29, 2.3));
        Fill(inner.Cells[2][1], Lines(colors, "inner last", 3));
        var t = new TableBlock(1, 2);
        t.ColumnWidths[0] = 220;
        Fill(t.Cells[0][0], new Block[] { Line(colors, "over"), inner, Line(colors, "under") });
        Fill(t.Cells[0][1], Lines(colors, "outer beside", 45));
        Load(ed, t, Line(colors, "after"));
        EveryLineIsOnOnePageWhole(ed, surface, colors);
    });

    // A cell merged down over rows that each fit a page, and higher than a page itself.
    [Theory]
    [InlineData(Surface.PageView)]
    [InlineData(Surface.Print)]
    public void AMergedCell(Surface surface) => With(ed =>
    {
        var colors = new Colors();
        var t = new TableBlock(6, 2);
        t.MergeCells(0, 0, 4, 0);
        Fill(t.Cells[0][0], Lines(colors, "merged", 80));
        for (int r = 0; r < 6; r++) Fill(t.Cells[r][1], Lines(colors, $"row {r}", 11));
        Load(ed, Line(colors, "before"), t, Line(colors, "after"));
        EveryLineIsOnOnePageWhole(ed, surface, colors);
    });

    private static void ALineGoesOnFarBelow(RichEditor ed)
    {
        var pages = (RichEditor.PageList)Breaks(ed);
        var past = Enumerable.Range(0, pages.Count - 1).Select(i => pages.EndOf(i) - pages[i + 1]).ToArray();
        Assert.True(past.Max() > 40, "how far lines go on below the next page's start: " + string.Join(", ", past));
    }

    // A table that stands in a line is on the page of that line, whole, though the page may end beside it above its foot.
    [Theory]
    [InlineData(Surface.PageView)]
    [InlineData(Surface.Print)]
    public void ATableInALineOfTheCell(Surface surface) => With(ed =>
    {
        var colors = new Colors();
        var t = new TableBlock(1, 2);
        t.ColumnWidths[0] = 220;
        Fill(t.Cells[0][0], Enumerable.Range(0, 14).Select(i =>
        {
            var small = new TableBlock(3, 1);
            for (int r = 0; r < 3; r++) Fill(small.Cells[r][0], Line(colors, $"table {i} row {r}"));
            return (Block)new Paragraph { Inlines = { new InlineTable { Table = small } } };
        }).ToArray());
        Fill(t.Cells[0][1], Lines(colors, "beside", 20, 5));
        Load(ed, t);
        ALineGoesOnFarBelow(ed);
        EveryLineIsOnOnePageWhole(ed, surface, colors);
    });

    // Text spaced under 120 % reaches past its line boxes: whole at the ends of a page too, and nothing of it on the other.
    [Theory]
    [InlineData(Surface.PageView)]
    [InlineData(Surface.Print)]
    public void TightText_IsWholeAtThePagesEnds(Surface surface) => With(ed =>
    {
        foreach (bool one in new[] { true, false })
        {
            Paragraph Tight(string s) => new() { LineSpacing = 0.6, Inlines = { new Run { Text = s, FontSize = 30, Foreground = Color.FromArgb(255, 200, 0, 0) } } };
            int[] Red(int page) // rows with red text, from the content's top
            {
                byte[] px; int w, top;
                if (surface == Surface.PageView) { px = DrawPage(ed, page); w = W; top = (int)(PageTop(ed, page) + ed.PagePadTop - Math.Floor(PageTop(ed, page))); }
                else using (var rt = ed.RenderPrintPage(page)) { px = rt.GetPixelBytes(); w = (int)rt.SizeInPixels.Width; top = (int)ed.PagePadTop; }
                return Enumerable.Range(0, px.Length / 4 / w).Where(y => Enumerable.Range(0, w).Any(x => px[(y * w + x) * 4 + 2] > 150 && px[(y * w + x) * 4 + 1] < 110)).Select(y => y - top).ToArray();
            }
            void Table(int lines)
            {
                var t = new TableBlock(1, 1);
                Fill(t.Cells[0][0], one ? new Block[] { Tight(string.Join("\n", Enumerable.Repeat("Hgj", lines))) } : Enumerable.Range(0, lines).Select(_ => (Block)Tight("Hgj")).ToArray());
                Load(ed, t);
            }
            const double line = 40 * 0.6;
            Table(1);
            double first = CaretBox(ed, (Paragraph)((TableBlock)ed.Document!.Blocks.First(b => b is TableBlock)).Cells[0][0].Blocks[0], 0).LineTop;
            var alone = Red(0).Select(y => y - first).ToArray(); // from the top of its line
            Assert.True(alone.Length > 25, "nothing was drawn");
            Table(70);
            var breaks = Breaks(ed);
            Assert.True(breaks.Count > 2);
            double last = breaks[1] - line;
            Assert.InRange(Red(0)[^1], last + alone[^1] - 1.5, last + alone[^1] + 1.5);
            var next = Red(1);
            Assert.InRange(next[0], alone[0] - 1.5, alone[0] + 1.5);
            Assert.InRange(next[^1], breaks[2] - breaks[1] - line + alone[^1] - 1.5, breaks[2] - breaks[1] - line + alone[^1] + 1.5);
        }
    });

    // The lines drawn along the page from x to x: where each is from the top of the page's content, and how much of a line one
    // pixel thick in the borders' gray it is (it may lie over two rows of pixels).
    private static (double Y, double Ink)[] Rules(CanvasRenderTarget page, double contentTop, double fromX, double toX, Color gray)
    {
        var px = page.GetPixelBytes();
        int w = (int)page.SizeInPixels.Width, h = (int)page.SizeInPixels.Height;
        var rules = new List<(double Y, double Ink)>();
        double ink = 0, at = 0;
        for (int y = 0; y < h; y++)
        {
            int lightest = Enumerable.Range((int)fromX, (int)(toX - fromX)).Max(x => (int)px[(y * w + x) * 4]);
            double here = (255 - lightest) / (255.0 - gray.B);
            ink += here;
            at += here * (y + 0.5 - contentTop);
            if (here < 0.02 && ink > 0) { if (ink > 0.1) rules.Add((at / ink, ink)); (ink, at) = (0, 0); }
        }
        return rules.ToArray();
    }

    private static readonly Color Border = (Color)typeof(RichEditor).GetField("GrayBorderColor", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    // The part of a row on a page is closed, by whole lines: one right at a page's edge lost half of itself to the clip.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCellIsClosedAtThePagesEnds(bool nested) => With(ed =>
    {
        var tall = new TableBlock(1, 1);
        Fill(tall.Cells[0][0], Enumerable.Range(0, 100).Select(i => (Block)P(".")).ToArray());
        var t = tall;
        if (nested) { t = new TableBlock(1, 1); t.ColumnWidths[0] = 220; Fill(t.Cells[0][0], tall); }
        Load(ed, t);
        var breaks = Breaks(ed);
        Assert.True(breaks.Count > 2, "one row over three pages or more");
        double x = ed.PagePadLeft + (nested ? 5 : 0);
        for (int i = 0; i < breaks.Count; i++)
        {
            using var page = ed.RenderPrintPage(i);
            var rules = Rules(page, ed.PagePadTop, x + 20, x + 80, Border);
            Assert.All(rules, r => Assert.InRange(r.Ink, 0.65, 2.1)); // the margin is no whole number of pixels, and cuts a little of it
            if (i > 0) Assert.InRange(rules[0].Y, -0.1, 1.1);
            if (i < breaks.Count - 1) Assert.InRange(rules[^1].Y, breaks[i + 1] - breaks[i] - 1.1, breaks[i + 1] - breaks[i] + 0.1);
            Assert.Equal(nested && (i == 0 || i == breaks.Count - 1) ? 3 : 2, rules.Length);
        }
    });

    // Rows that move whole meet the page's edges too.
    [Fact]
    public void TheEdgeOfARowThatMovedIsAWholeLine_OnBothPages() => With(ed =>
    {
        var t = new TableBlock(4, 1);
        t.RowHeights.Clear();
        for (int r = 0; r < 4; r++) t.RowHeights.Add(300);
        Load(ed, t); // an empty line goes before it
        Assert.Equal(2, Breaks(ed).Count);
        for (int i = 0; i < 2; i++)
        {
            using var page = ed.RenderPrintPage(i);
            var rules = Rules(page, 0, ed.PagePadLeft + 20, ed.PagePadLeft + 80, Border);
            Assert.Equal(3, rules.Length);
            Assert.All(rules, r => Assert.InRange(r.Ink, 0.65, 2.1));
        }
        using var second = ed.RenderPrintPage(1);
        Assert.InRange(Rules(second, ed.PagePadTop, ed.PagePadLeft + 20, ed.PagePadLeft + 80, Border)[0].Y, -0.1, 1.1); // it begins the page
    });

    // The first page goes on beside a row that moved to the second, in a merged cell with a picture.
    private static TableBlock ARowThatMoved(RichEditor ed, Colors colors, params Block[] inTheRow)
    {
        double page = ed.PaperContentHeight;
        var t = new TableBlock(2, 2);
        t.MergeCells(0, 0, 1, 0);
        Fill(t.Cells[0][0], colors.Picture("up to it", (int)page - 190), colors.Picture("beside the row's top", 110));
        Fill(t.Cells[1][1], inTheRow);
        t.RowHeights.Clear();
        t.RowHeights.Add(page - 130);
        t.RowHeights.Add(200);
        Load(ed, P("top"), t);
        return t;
    }

    [Theory]
    [InlineData(Surface.PageView)]
    [InlineData(Surface.Print)]
    public void APictureBesideARowThatMoved(Surface surface) => With(ed =>
    {
        var colors = new Colors();
        ARowThatMoved(ed, colors, Lines(colors, "moved", 3));
        Assert.Equal(2, Breaks(ed).Count);
        EveryLineIsOnOnePageWhole(ed, surface, colors);
    });

    // Any table: rows of any height, merged or not, tables in cells.
    private static Colors RandomDocument(RichEditor ed, int seed)
    {
        var rnd = new Random(seed);
        var colors = new Colors();
        Paragraph Text(string what)
        {
            var p = Line(colors, what);
            p.LineSpacing = new[] { 1.6, 1.9, 2.3 }[rnd.Next(3)];
            if (rnd.Next(6) == 0) p.MarginTop = rnd.Next(30);
            for (int i = rnd.Next(4); i > 0; i--)
            {
                ((Run)p.Inlines[^1]).Text += "\n";
                p.Inlines.Add(new Run { Text = Blank, FontSize = 11, Background = colors.Next(what + "+") });
            }
            if (rnd.Next(3) == 0) p.Background = colors.Fill();
            return p;
        }
        TableBlock Table(int depth, string name, int budget)
        {
            var t = new TableBlock(rnd.Next(1, 5), rnd.Next(1, depth == 0 ? 4 : 3));
            for (int c = 0; c < t.Columns; c++) t.ColumnWidths[c] = c > 0 || depth == 2 ? 90 : depth == 1 ? 195 : 300; // room for the tables in it
            if (rnd.Next(2) == 0 && t.Rows > 1) { int r = rnd.Next(t.Rows - 1); t.MergeCells(r, 0, rnd.Next(r + 1, t.Rows), 0); }
            for (int r = 0; r < t.Rows; r++)
                for (int c = 0; c < t.Columns; c++)
                {
                    if (t.IsCovered(r, c)) continue;
                    var blocks = new List<Block>();
                    for (int n = rnd.Next(3) == 0 ? rnd.Next(budget) : rnd.Next(1, 4); n >= 0; n--)
                        blocks.Add(depth < 2 && c == 0 && rnd.Next(12) == 0 ? Table(depth + 1, $"{name}{r},{c}/", budget / 3)
                            : rnd.Next(12) switch { 0 => new DividerBlock(), 1 => colors.Picture("a picture", rnd.Next(20, 250)), _ => Text($"{name}{r},{c}#{blocks.Count}") });
                    Fill(t.Cells[r][c], blocks.ToArray());
                    t.Cells[r][c].VerticalAlignment = (CellVerticalAlignment)rnd.Next(3);
                }
            return t;
        }
        Load(ed, Text("before"), Table(0, "", 24), Text("after"));
        return colors;
    }

    [Theory]
    [InlineData(1, Surface.Print)]
    [InlineData(2, Surface.Print)]
    [InlineData(3, Surface.PageView)]
    public void RandomTables(int part, Surface surface) => With(ed =>
    {
        int over = 0;
        for (int seed = part * 1000; seed < part * 1000 + 30; seed++)
        {
            var colors = RandomDocument(ed, seed);
            if (Breaks(ed).Count > 2) over++;
            EveryLineIsOnOnePageWhole(ed, surface, colors, $"seed {seed}: ");
        }
        Assert.True(over > 5, $"{over} documents over two pages");
    });

    private static IEnumerable<Paragraph> ParagraphsIn(IEnumerable<Block> blocks) => blocks.SelectMany(b =>
        b is TableBlock t ? t.LogicalCells().SelectMany(c => ParagraphsIn(c.cell.Blocks))
        : b is Paragraph p ? p.Inlines.OfType<InlineTable>().SelectMany(i => ParagraphsIn(new[] { i.Table })).Prepend(p) : Array.Empty<Paragraph>());

    // A click on a line is in it, and its caret stands on it, on every page of the row: where it is drawn, where the view
    // scrolls to for it, and where an input method opens its window.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ClicksAndTheCaret_AreWhereTheLineIs(int part) => With(ed =>
    {
        int looked = 0;
        for (int seed = part * 1000; seed < part * 1000 + 12; seed++) { RandomDocument(ed, seed); looked += ClicksAndTheCaret(ed, seed); }
        Assert.True(looked > 50, $"{looked} lines at a page's end");
    });

    // A click on the margin below a page that ends inside the cells is on the last line there, in the cell above the pointer.
    [Fact]
    public void AClickBelowThePage_IsOnTheLastLineOfTheCellThere() => With(ed =>
    {
        var colors = new Colors();
        var t = new TableBlock(1, 3);
        t.ColumnWidths[0] = t.ColumnWidths[1] = t.ColumnWidths[2] = 130;
        Fill(t.Cells[0][0], Lines(colors, "a", 60));
        Fill(t.Cells[0][1], Lines(colors, "b", 37, 2.3));
        Fill(t.Cells[0][2], Enumerable.Range(0, 60).Select(i => (Block)new Paragraph { Inlines = { new Run { Text = "c" + i, FontSize = 14, Background = colors.Next("c" + i) } } }).ToArray());
        Load(ed, t);
        var breaks = Breaks(ed);
        Assert.True(breaks.Count > 2);
        double left = (double)typeof(RichEditor).GetProperty("PageDeskX", NP)!.GetValue(ed)! + ed.PagePadLeft;
        int below = 0;
        for (int page = 0; page + 1 < breaks.Count; page++)
            for (int c = 0; c < 3; c++)
            {
                var last = t.Cells[0][c].Blocks.Cast<Paragraph>().Last(p => CaretBox(ed, p, 0).LineTop < breaks[page + 1] - 0.5);
                if (CaretBox(ed, last, 0).LineBottom > breaks[page + 1] + 1) below++;
                foreach (double y in new[] { ed.PaperHeight - ed.PagePadBottom + 8, ed.PaperHeight - 3 })
                {
                    var hit = (TextPointer)Call(ed, "GetPositionFromPoint", Call(ed, "ViewToDoc", new Point(left + c * 130 + 20, PageTop(ed, page) + y)))!;
                    Assert.True(ReferenceEquals(last, hit.Paragraph), $"page {page}, cell {c}: {t.Cells[0][c].Blocks.IndexOf(last)}, not {t.Cells[0][c].Blocks.IndexOf(hit.Paragraph!)}");
                }
            }
        Assert.True(below > 0, "no line goes on below the next page's start");
    });

    // Nor does it take hold of the edge of a row, whether the last line there is a table's, or has text beside a table, whose
    // foot is then higher than the line's; and whether or not the line goes on below the next page's start.
    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 11)]
    [InlineData(true, 24)]
    [InlineData(false, 0)]
    [InlineData(false, 11)]
    [InlineData(false, 24)]
    [InlineData(true, 11, true)]
    [InlineData(false, 0, true)]
    [InlineData(false, 11, true)]
    [InlineData(false, 24, true)]
    public void AClickBelowThePage_IsInTheTableInTheLastLine(bool inATallRow, double textBeside, bool aTableInItsLastRow = false) => With(ed =>
    {
        var tables = new List<TableBlock>();
        var lines = Enumerable.Range(0, 24).Select(i =>
        {
            var small = new TableBlock(3, 1);
            small.ColumnWidths[0] = 120;
            for (int r = 0; r < 3; r++) Fill(small.Cells[r][0], P($"table {i} row {r}"));
            tables.Add(small);
            if (aTableInItsLastRow)
            {
                var inner = new TableBlock(2, 1);
                inner.ColumnWidths[0] = 90;
                for (int r = 0; r < 2; r++) Fill(inner.Cells[r][0], P($"in {i}.{r}"));
                Fill(small.Cells[2][0], new Paragraph { Inlines = { new InlineTable { Table = inner } } });
                tables[^1] = inner;
            }
            var p = new Paragraph { Inlines = { new InlineTable { Table = small } } };
            if (textBeside > 0) p.Inlines.Add(new Run { Text = "gy", FontSize = textBeside });
            return (Block)p;
        }).ToArray();
        if (inATallRow)
        {
            var t = new TableBlock(1, 2);
            t.ColumnWidths[0] = 220;
            Fill(t.Cells[0][0], lines);
            // The picture that does not fit begins beside the last line that does, a little below its top.
            var above = new ImageBlock { Width = 50, Height = 100 };
            var between = P("beside");
            Fill(t.Cells[0][1], P("beside"), above, between, new ImageBlock { Width = 50, Height = 400 }, P("beside"));
            Load(ed, t);
            double next = lines.Select(p => CaretBox(ed, (Paragraph)p, 0)).Last(b => b.LineBottom <= ed.PaperContentHeight).LineTop + 20;
            above.Height += next - CaretBox(ed, between, 0).LineBottom;
            Load(ed, t);
            Assert.Equal(next, Breaks(ed)[1], 2);
        }
        else Load(ed, lines);
        var pages = (RichEditor.PageList)Breaks(ed);
        Draw(ed, 0, (int)PageTop(ed, pages.Count)); // the edges are where they were drawn
        double x = (double)typeof(RichEditor).GetProperty("PageDeskX", NP)!.GetValue(ed)! + ed.PagePadLeft + 60;
        for (int page = 0; page + 1 < pages.Count; page++)
        {
            int i = Array.FindLastIndex(lines, p => CaretBox(ed, (Paragraph)p, 0).LineTop < pages[page + 1] - 0.5);
            var last = (Paragraph)tables[i].Cells[tables[i].Rows - 1][0].Blocks[0];
            foreach (double y in new[] { ed.PaperHeight - ed.PagePadBottom + 8, ed.PaperHeight - 3 })
            {
                var at = (Point)Call(ed, "ViewToDoc", new Point(x, PageTop(ed, page) + y))!;
                Assert.False((bool)Call(ed, "OverRowBoundary", at)!, $"page {page}: a press under it at {at.Y} takes hold of a row's edge");
                Assert.False(ed.BeginResizeDragAt(at));
                var hit = (TextPointer)Call(ed, "GetPositionFromPoint", at)!;
                Assert.True(ReferenceEquals(last, hit.Paragraph), $"page {page}: not in the last row of table {i}, but in '{string.Join("", hit.Paragraph!.Inlines.OfType<Run>().Select(r => r.Text))}'");
            }
            // The edge itself is there to take hold of, below the next page's start too.
            var edge = (Point)Call(ed, "DocToViewOn", page, new Point(RichEditor.DocContentLeft + 60, CaretBox(ed, last, 0).LineBottom + 3))!;
            Assert.True((bool)Call(ed, "OverRowBoundary", Call(ed, "ViewToDoc", edge))!, $"page {page}: no edge where it is drawn");
        }
    });

    // A table in a line that is taller than a page goes on over the pages of the lines beside it, or is cut where its page
    // ends: a click under a page is on the row that page ends with.
    [Theory]
    [InlineData(80)]
    [InlineData(1)]
    public void AClickBelowThePage_InALineTallerThanAPage(int linesBeside) => With(ed =>
    {
        var tall = new TableBlock(60, 1);
        tall.ColumnWidths[0] = 120;
        for (int r = 0; r < 60; r++) Fill(tall.Cells[r][0], P("row " + r));
        var t = new TableBlock(1, 2);
        t.ColumnWidths[0] = t.ColumnWidths[1] = 180;
        Fill(t.Cells[0][0], new Paragraph { Inlines = { new InlineTable { Table = tall } } });
        Fill(t.Cells[0][1], Lines(new Colors(), "beside", linesBeside));
        Load(ed, t);
        var pages = (RichEditor.PageList)Breaks(ed);
        Draw(ed, 0, (int)PageTop(ed, pages.Count));
        double x = (double)typeof(RichEditor).GetProperty("PageDeskX", NP)!.GetValue(ed)! + ed.PagePadLeft + 60;
        int within = 0;
        for (int page = 0; page + 1 < pages.Count; page++)
        {
            if (pages[page + 1] < CaretBox(ed, (Paragraph)tall.Cells[1][0].Blocks[0], 0).LineTop) continue; // above the line
            within++;
            var at = (Point)Call(ed, "ViewToDoc", new Point(x, PageTop(ed, page) + ed.PaperHeight - 3))!;
            var hit = (TextPointer)Call(ed, "GetPositionFromPoint", at)!;
            var (_, _, _, top, bottom) = CaretBox(ed, hit.Paragraph!, 0);
            Assert.True(ReferenceEquals(tall, (hit.Paragraph!.Parent as TableCell)?.Parent), $"page {page}: not in the table");
            double end = Math.Min(pages.EndOf(page), pages[page] + ed.PaperContentHeight);
            Assert.True(top < end && bottom > end - 40, $"page {page} ends at {end}, the row is at {top}..{bottom}");
            Assert.False((bool)Call(ed, "OverRowBoundary", at)!);
        }
        Assert.True(within >= (linesBeside > 1 ? 2 : 1));
    });

    // Nor on the last page, which has no next page's start to end at: the click was on a row below the paper, and a drag made
    // it taller.
    [Theory]
    [InlineData(80, false)]
    [InlineData(60, true)]
    [InlineData(24, true)] // a few rows more than the page holds
    public void AClickBelowTheLastPage_IsOnARowThatIsShown(int rows, bool textAbove) => With(ed =>
    {
        var tall = new TableBlock(rows, 1);
        tall.ColumnWidths[0] = 120;
        for (int r = 0; r < rows; r++) Fill(tall.Cells[r][0], P("row " + r));
        var line = new Paragraph { Inlines = { new InlineTable { Table = tall } } };
        Load(ed, textAbove ? new Block[] { P("above"), line } : new Block[] { line });
        var pages = Breaks(ed);
        int page = pages.Count - 1;
        Assert.Equal(textAbove ? 1 : 0, page);
        double end = pages[page] + ed.PaperContentHeight, x = (double)typeof(RichEditor).GetProperty("PageDeskX", NP)!.GetValue(ed)! + ed.PagePadLeft + 60;
        Assert.True(CaretBox(ed, line, 1).LineBottom > end + 50, "the table fits: vacuous");
        Draw(ed, 0, (int)PageTop(ed, page + 1));
        for (double y = ed.PaperHeight - ed.PagePadBottom + 0.5; y < ed.PaperHeight + RichEditor.PageGap; y += 1.5)
        {
            var at = (Point)Call(ed, "ViewToDoc", new Point(x, PageTop(ed, page) + y))!;
            Assert.False((bool)Call(ed, "OverRowBoundary", at)!, $"a press {y} down the page, at {at.Y}, takes hold of a row's edge");
            var row = CaretBox(ed, ((TextPointer)Call(ed, "GetPositionFromPoint", at)!).Paragraph!, 0);
            Assert.True(row.LineTop < end && row.LineBottom > end - 40, $"{y} down the page, which ends at {end}: a row at {row.LineTop}..{row.LineBottom}");
        }
    });

    // The margin above a page's text is that page's, not the end of the page before.
    [Fact]
    public void AClickAboveThePage_IsInItsFirstLine() => With(ed =>
    {
        var lines = Enumerable.Range(0, 80).Select(n => P("line " + n)).ToArray();
        Load(ed, lines);
        var pages = Breaks(ed);
        Assert.True(pages.Count >= 3, "two pages do not tell the last one from the others: vacuous");
        double x = (double)typeof(RichEditor).GetProperty("PageDeskX", NP)!.GetValue(ed)! + ed.PagePadLeft + 5;
        for (int page = 1; page < pages.Count; page++)
        {
            var first = lines.First(p => CaretBox(ed, p, 0).LineTop > pages[page] - 1);
            for (double y = 1; y < ed.PagePadTop; y += 5)
                Assert.Same(first, ((TextPointer)Call(ed, "GetPositionFromPoint", Call(ed, "ViewToDoc", new Point(x, PageTop(ed, page) + y)))!).Paragraph);
        }
    });

    // Where nothing is cut the last page has no end: a table drawn there is as tall as the pointer went, into the margin too.
    [Theory]
    [InlineData("the only one")]
    [InlineData("the second")]
    [InlineData("full")]
    public void ATableIsDrawn_IntoTheMarginOfTheLastPage(string lastPage) => With(ed =>
    {
        Paragraph first = P("first"), last = P("last");
        if (lastPage == "full") first.MarginBottom = ed.PaperContentHeight - 50; // the last line ends a few px above the margin
        if (lastPage == "the second") first.MarginBottom = ed.PaperContentHeight;
        Load(ed, first, last);
        int page = Breaks(ed).Count - 1;
        Assert.Equal(lastPage == "the second" ? 1 : 0, page);
        if (lastPage == "full") Assert.InRange(CaretBox(ed, last, 0).LineBottom, ed.PaperContentHeight - 20, ed.PaperContentHeight);
        double x = (double)typeof(RichEditor).GetProperty("PageDeskX", NP)!.GetValue(ed)! + ed.PagePadLeft, top = PageTop(ed, page) + ed.PagePadTop;
        double from = CaretBox(ed, last, 0).LineTop + 5 - Breaks(ed)[page], to = ed.PaperContentHeight + 30;
        ed.BeginTableDraw(2, 2);
        Assert.True(ed.TableDrawPressAt((Point)Call(ed, "ViewToDoc", new Point(x + 5, top + from))!));
        Call(ed, "TableDrawPointerMoved", Call(ed, "ViewToDoc", new Point(x + 205, top + to)));
        Assert.True(ed.TableDrawReleaseAt());
        Assert.Equal(to - from, ed.Document!.Blocks.OfType<TableBlock>().Single().RowHeights.Sum(), 1);
    });

    // Nor is there an almost empty page where a row beside a merged cell was kept whole for its edge: the page that began with
    // that row ended a few pixels on, where the tall line of the merged cell had no room either.
    [Theory]
    [InlineData(3.5, 1)]
    [InlineData(6.5, 1)]
    [InlineData(12, 1)]
    [InlineData(3.5, 20)]
    [InlineData(6.5, 20)]
    [InlineData(3.5, 30)] // fits a page, but not under the row above
    [InlineData(3.5, 60)]
    [InlineData(3.5, 20, 20)] // the page ends in that row, not below it
    public void ATallLineOfAMergedCell_IsOnThePageOfTheRowBesideIt(double above, int linesBeside, int linesBefore = 1) => With(ed =>
    {
        var first = new Paragraph { Inlines = { new Run { Text = "first", FontSize = 24 } } };
        Load(ed, first);
        double line = CaretBox(ed, first, 0) is var box ? box.LineBottom - box.LineTop : 0;
        var t = new TableBlock(3, 2);
        t.ColumnWidths[0] = t.ColumnWidths[1] = 180;
        t.MergeCells(0, 0, 2, 0);
        var picture = new Paragraph { Inlines = { new InlineImage { Width = 100, Height = 900 } } };
        Fill(t.Cells[0][0], first, picture);
        Fill(t.Cells[1][1], Lines(new Colors(), "beside", linesBeside));
        t.RowHeights.Clear(); t.RowHeights.AddRange(new[] { 5 + line - above, 0, 0 }); // the edge of the second row, this much above the tall line
        Load(ed, Enumerable.Range(0, linesBefore).Select(i => (Block)P("above " + i)).Append(t).Append(P("below")).ToArray());
        var pages = Breaks(ed);
        string all = string.Join(", ", pages);
        Assert.Contains(pages, y => Math.Abs(y - CaretBox(ed, picture, 0).LineTop) < 0.01); // the tall line begins a page
        for (int i = 0; i + 1 < pages.Count; i++) Assert.True(pages[i + 1] - pages[i] > 15, $"page {i} holds nothing: {all}");
    });

    // But a row beside a merged cell that lacks the room for the padding below its text only does not hang over the page's end:
    // it goes to the next page as any row, also when that page holds nothing else.
    [Fact]
    public void ARowBesideAMergedCell_DoesNotHangOverThePagesEnd() => With(ed =>
    {
        var above = P("above");
        var t = new TableBlock(3, 2);
        t.ColumnWidths[0] = t.ColumnWidths[1] = 180;
        t.MergeCells(0, 0, 2, 0);
        Fill(t.Cells[0][0], P("over all"));
        var beside = P("beside");
        Fill(t.Cells[1][1], beside);
        t.RowHeights.Clear(); t.RowHeights.AddRange(new[] { 0, 0, ed.PaperContentHeight - 10 }); // the last row takes a page
        Load(ed, above, t, P("below"));
        above.MarginBottom = ed.PaperContentHeight - CaretBox(ed, beside, 0).LineBottom - 2;
        Load(ed, above, t, P("below"));
        var line = CaretBox(ed, beside, 0);
        Assert.InRange(ed.PaperContentHeight - line.LineBottom, 0, 4); // the padding is 5
        var pages = Breaks(ed);
        Assert.Equal(line.LineTop - 5, pages[1], 0.01);
        for (int i = 0; i + 1 < pages.Count; i++) Assert.True(pages[i + 1] - pages[i] <= ed.PaperContentHeight + 0.01, string.Join(", ", pages));
    });

    // A page that begins with a row whose first line takes all of it holds that line. It held the padding above the line only:
    // an almost empty page before the picture.
    [Theory]
    [InlineData("fitted", "alone")]
    [InlineData("fitted", "row above")]
    [InlineData("larger", "alone")]
    [InlineData("larger", "row above")]
    [InlineData("larger", "at the foot")]
    [InlineData("larger", "in a table under a line")]
    [InlineData("larger", "in a table beside a line")]
    [InlineData("larger", "over two rows")]
    [InlineData("table", "alone")]
    [InlineData("table", "in a table under a line")]
    public void ALineThatTakesAPage_IsOnThePageOfItsRow(string what, string where) => With(ed =>
    {
        bool deep = where.StartsWith("in a table");
        Inline big = new InlineImage { Width = 100, Height = what == "larger" ? 900 : ed.PaperContentHeight - 10 };
        if (what == "table")
        {
            var tall = new TableBlock(60, 1);
            for (int r = 0; r < 60; r++) Fill(tall.Cells[r][0], P("row " + r));
            big = new InlineTable { Table = tall };
        }
        var line = new Paragraph { Inlines = { big } };
        if (what == "fitted") line.Inlines.Add(new Run { Text = "gy", FontSize = 24 }); // its foot is below the picture's
        var above = P("above");
        var t = new TableBlock(where is "row above" or "over two rows" ? 2 : 1, 2);
        t.ColumnWidths[0] = t.ColumnWidths[1] = 180;
        foreach (var cell in t.Cells.SelectMany(r => r)) Fill(cell, P("beside"));
        if (where == "over two rows")
        {
            t.MergeCells(0, 0, 1, 0);
            Fill(t.Cells[1][1], Lines(new Colors(), "beside", 20));
        }
        if (deep)
        {
            var inner = new TableBlock(1, 1);
            Fill(inner.Cells[0][0], line);
            Fill(t.Cells[0][0], where.EndsWith("under a line") ? new Block[] { P("above it"), inner } : new Block[] { inner });
        }
        else Fill(t.Cells[where == "row above" ? 1 : 0][0], line);
        var start = where == "at the foot" ? Enumerable.Range(0, 30).Select(i => (Block)P("line " + i)).Append(above) : new Block[] { above };
        Load(ed, start.Append(t).Append(P("below")).ToArray());
        if (where == "at the foot") // the table begins where the first page ends, or a little above or below that
        {
            above.MarginBottom = ed.PaperContentHeight - CaretBox(ed, above, 0).LineBottom - 2;
            Load(ed, start.Append(t).Append(P("below")).ToArray());
        }
        var pages = (RichEditor.PageList)Breaks(ed);
        string all = string.Join(", ", pages);
        Assert.All(Enumerable.Range(0, pages.Count - 1), i => Assert.True(pages[i + 1] - pages[i] > 15, $"page {i} holds nothing: {all}"));
        double top = CaretBox(ed, line, 0).LineTop;
        Assert.True(pages.Any(p => p > top - 6 && p <= top), $"the page of the line, at {top}, begins far above it: {all}");

        // The page before ends with what is above the line, and a click under it is there, on no edge.
        Draw(ed, 0, (int)PageTop(ed, Math.Min(pages.Count, 4)));
        var at = (Point)Call(ed, "ViewToDoc", new Point((double)typeof(RichEditor).GetProperty("PageDeskX", NP)!.GetValue(ed)! + ed.PagePadLeft + 60, PageTop(ed, 0) + ed.PaperHeight - 5))!;
        Assert.False((bool)Call(ed, "OverRowBoundary", at)!);
        Assert.False((bool)typeof(RichEditor).GetMethod("OnTableSelectBorder", NP)!.Invoke(ed, new object?[] { at, null })!, $"a click under the page takes the table, at {at.Y}: {all}");
    });

    // Lines of two cells may begin within a hair of each other. What does so above the next page's start is drawn on that
    // page, and is not on the one it all but ends.
    [Theory]
    [InlineData(false, 0.05)]
    [InlineData(false, 0.3)]
    [InlineData(false, 0.45)]
    [InlineData(true, 0.05)]
    [InlineData(true, 0.3)]
    [InlineData(true, 0.45)]
    public void WhatBeginsAHairAboveTheNextPage_IsOnThatPage(bool aPicture, double above) => With(ed =>
    {
        var colors = new Colors();
        Paragraph first = Line(colors, "first"), last = Line(colors, "last of the page"), high = Line(colors, "high");
        high.LineSpacing = 2.5;
        ImageBlock over = new() { Width = 100, Height = 300 }, beside = new() { Width = 100, Height = 300 };
        var low = new List<Block> { first, over, last };
        if (aPicture) low.Add(new ImageBlock { Width = 100, Height = 20 });
        else
        {
            ((Run)last.Inlines[0]).Text += "\n";
            last.Inlines.Add(Line(colors, "first of the next").Inlines[0]);
        }
        var t = new TableBlock(1, 2);
        t.ColumnWidths[0] = t.ColumnWidths[1] = 180;
        Fill(t.Cells[0][0], low.Concat(Lines(colors, "low", 60)).ToArray());
        Fill(t.Cells[0][1], new Block[] { Line(colors, "first beside"), beside, high }.Concat(Lines(colors, "high", 30, 2.5)).ToArray());
        Load(ed, t);
        double Top(Paragraph p) => CaretBox(ed, p, 0).LineTop;
        double Tall(Paragraph p) => CaretBox(ed, p, 0).LineBottom - Top(p);
        double start = ed.PaperContentHeight - (Tall(first) + Tall(high)) / 2; // the low one has room there, the high one has not
        beside.Height += start - Top(high);
        over.Height += start - above - Tall(first) - Top(last);
        Load(ed, t);
        var pages = (RichEditor.PageList)Breaks(ed);
        Assert.Equal(start, pages[1], 3);
        Assert.Equal(start - above, CaretBox(ed, last, 0).LineBottom, 3);

        Assert.True(pages.EndOf(0) <= start + 0.001, $"the page ends {pages.EndOf(0) - start} below where the next one starts");
        if (!aPicture) ClicksAndTheCaret(ed, 0);
        double left = (double)typeof(RichEditor).GetProperty("PageDeskX", NP)!.GetValue(ed)! + ed.PagePadLeft;
        foreach (double under in new[] { 0.0, 4, 30 })
        {
            var hit = (TextPointer)Call(ed, "GetPositionFromPoint", Call(ed, "ViewToDoc", new Point(left + 40, PageTop(ed, 0) + ed.PagePadTop + start + under)))!;
            Assert.True(ReferenceEquals(last, hit.Paragraph) && hit.Offset <= Blank.Length, $"a click {under} under the page is on what the next one starts with");
        }
    });

    // The caret stands at the foot of a line as tall as what is in it: on the page the line is on, though that may be past
    // where the next one begins.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheCaretInATallLine_IsWhereTheLineIs(bool tables) => With(ed =>
    {
        var colors = new Colors();
        var t = new TableBlock(1, 2);
        t.ColumnWidths[0] = t.ColumnWidths[1] = 200;
        foreach (var (c, height) in tables ? new[] { (0, 120), (1, 165) } : new[] { (0, 96), (1, 86) })
            Fill(t.Cells[0][c], Enumerable.Range(0, 30).Select(i =>
            {
                var p = Line(colors, $"{c} {i}");
                if (tables)
                {
                    var small = new TableBlock(3, 1);
                    for (int r = 0; r < 3; r++) Fill(small.Cells[r][0], Line(colors, $"{c} {i} row {r}"));
                    small.RowHeights.Clear();
                    for (int r = 0; r < 3; r++) small.RowHeights.Add(height / 3);
                    p.Inlines.Clear();
                    p.Inlines.Add(new InlineTable { Table = small });
                }
                else p.Inlines.Insert(0, new InlineImage { Width = 10, Height = height });
                return (Block)p;
            }).ToArray());
        Load(ed, t);
        ALineGoesOnFarBelow(ed);
        Assert.True(ClicksAndTheCaret(ed, 0) > 8);
        // The view goes there, and the window of the input method.
        int elsewhere = 0;
        foreach (var p in t.Cells[0].SelectMany(c => c.Blocks).OfType<Paragraph>())
        {
            var cp = CaretBox(ed, p, 1);
            var shown = (Point)Call(ed, "CaretToView", new TextPointer(p, 1), cp)!;
            if (Math.Abs(shown.Y - ((Point)Call(ed, "DocToView", new Point(cp.X, cp.Y))!).Y) < 1) continue;
            elsewhere++;
            At(ed, p, 1);
            Call(ed, "BringIntoView", new TextPointer(p, 1));
            var scroll = (Microsoft.UI.Xaml.Controls.ScrollViewer)Get(ed, "_scroll")!;
            double view = (((double? H, double? V))Call(ed, "ViewTarget")!).V ?? scroll.VerticalOffset;
            Assert.InRange(shown.Y, view, view + scroll.ViewportHeight - cp.Height);
            // The view is on its way there, and moves between two reads even within one turn: the same place before and after.
            Point there; Rect window;
            do
            {
                there = (Point)Call(ed, "CanvasPointToScreen", shown)!;
                window = (Rect)Call(ed, "CaretScreenRect")!;
            }
            while (there != (Point)Call(ed, "CanvasPointToScreen", shown)!);
            Assert.Equal((there.X, there.Y), (window.X, window.Y));
        }
        Assert.InRange(elsewhere, 1, 30);
    });

    private static int ClicksAndTheCaret(RichEditor ed, int seed)
    {
        Set(ed, "_hasFocus", false);
        var boxes = new Dictionary<uint, (int Page, int Left, int Top, int Right, int Bottom)>(); // in the view
        int n = Breaks(ed).Count;
        var plain = new List<byte[]>();
        for (int i = 0; i < n; i++)
        {
            var px = DrawPage(ed, i);
            plain.Add(px);
            int top = (int)Math.Floor(PageTop(ed, i));
            for (int o = 0; o < px.Length; o += 4)
            {
                uint c = BitConverter.ToUInt32(px, o) & 0xFFFFFF;
                int x = o / 4 % W, y = top + o / 4 / W;
                boxes[c] = boxes.TryGetValue(c, out var b) ? (b.Page, Math.Min(b.Left, x), b.Top, Math.Max(b.Right, x), y) : (i, x, y, x, y);
            }
        }
        var ends = Enumerable.Range(0, n - 1).Select(i => PageTop(ed, i) + ed.PagePadTop + Breaks(ed)[i + 1] - Breaks(ed)[i]).ToArray();
        var rnd = new Random(seed);
        int carets = 0;
        foreach (var p in ParagraphsIn(ed.Document!.Blocks))
        {
            int offset = 0;
            foreach (var run in p.Inlines)
            {
                if (run is not Run { Background: { } color } r) { offset++; continue; }
                var box = boxes[Rgb(color)];
                // High and low in it: a page may end between the two.
                foreach (int y in new[] { box.Top + 2, (box.Top + box.Bottom) / 2, box.Bottom - 2 })
                {
                    var hit = (TextPointer?)Call(ed, "GetPositionFromPoint", Call(ed, "ViewToDoc", new Point(box.Left + 20, y)));
                    Assert.True(hit is { } && ReferenceEquals(hit.Paragraph, p) && hit.Offset >= offset && hit.Offset <= offset + 12,
                        $"seed {seed}: a click at {y} in {box} went elsewhere (offset {hit?.Offset}, not {offset}..)");
                }
                if (ends.Any(y => y > box.Top - 100 && y < box.Bottom + 30) || rnd.Next(20) == 0) // every line at a page's end
                {
                    carets++;
                    At(ed, p, offset + 3);
                    Set(ed, "_hasFocus", true); Set(ed, "_caretOn", false); Set(ed, "_caretDrawnAt", null);
                    for (int i = 0; i < n; i++) Assert.True(plain[i].AsSpan().SequenceEqual(DrawPage(ed, i)), $"seed {seed}: page {i} drawn otherwise with the caret in it");
                    Set(ed, "_hasFocus", false);
                    var bar = Assert.IsType<Rect>(Get(ed, "_caretDrawnAt"));
                    double drawn = bar.Top + Math.Floor(PageTop(ed, box.Page)); // each page was drawn from its own top
                    var cp = CaretBox(ed, p, offset + 3);
                    var shown = (Point)Call(ed, "CaretToView", new TextPointer(p, offset + 3), cp)!;
                    Assert.True(shown.Y + cp.Height / 2 > box.Top && shown.Y + cp.Height / 2 < box.Bottom && shown.X > box.Left && shown.X < box.Right,
                        $"seed {seed}: the caret at {shown} is not in {box}");
                    Assert.Equal(shown.Y, drawn, 1.0);
                }
                offset += r.Text!.Length;
            }
        }
        return carets;
    }

    // Where a screen reader is told a line is: on its page, though its foot is where the next page starts or past it.
    [Fact]
    public void ALineForAScreenReader_IsAsHighAsItIs() => With(ed =>
    {
        var t = new TableBlock(1, 2);
        Fill(t.Cells[0][0], Enumerable.Range(0, 60).Select(i => (Block)P("line " + i)).ToArray());
        Fill(t.Cells[0][1], Enumerable.Range(0, 60).Select(i => (Block)new Paragraph { LineSpacing = 2.3, Inlines = { new Run { Text = "beside " + i } } }).ToArray());
        Load(ed, P("top"), t, P(string.Join("\n", Enumerable.Range(0, 60).Select(i => "after " + i))));
        Assert.True(Breaks(ed).Count > 3);
        var text = ed.AutomationGetText();
        var high = new Dictionary<string, List<double>>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"(line|beside|after) \d+"))
        {
            var r = ed.AutomationBoundingRects(m.Index, m.Index + m.Length);
            Assert.Equal(4, r.Length);
            string kind = m.Groups[1].Value;
            if (!high.TryGetValue(kind, out var all)) high[kind] = all = new();
            all.Add(r[3]);
        }
        Assert.Equal(3, high.Count);
        foreach (var all in high.Values) { Assert.Equal(60, all.Count); Assert.InRange(all.Max() - all.Min(), 0, 1); }
    });

    // ↓ and ↑, line by line through the whole row, and PageDown to its end.
    [Fact]
    public void TheKeysGoThroughTheRow() => With(ed =>
    {
        var t = new TableBlock(1, 2);
        Fill(t.Cells[0][0], Enumerable.Range(0, 120).Select(i => (Block)P("line " + i)).ToArray());
        Fill(t.Cells[0][1], P("beside"));
        Load(ed, P("top"), t, P("end"));
        Assert.True(Breaks(ed).Count > 3);
        string Here() => string.Concat(((TextPointer)Get(ed, "_caret")!).Paragraph!.Inlines.OfType<Run>().Select(r => r.Text));
        At(ed, (Paragraph)ed.Document!.Blocks[0], 0);
        var seen = new List<string>();
        for (int i = 0; i < 121; i++) { Assert.True(ed.HandleKeyDown(VirtualKey.Down, false, false, false)); seen.Add(Here()); }
        Assert.Equal(Enumerable.Range(0, 120).Select(i => "line " + i).Append("end"), seen);
        seen.Clear();
        for (int i = 0; i < 121; i++) { Assert.True(ed.HandleKeyDown(VirtualKey.Up, false, false, false)); seen.Add(Here()); }
        Assert.Equal(Enumerable.Range(0, 120).Select(i => "line " + i).Reverse().Append("top"), seen);
        for (int i = 0; i < 60 && Here() != "end"; i++) Assert.True(ed.HandleKeyDown(VirtualKey.PageDown, false, false, false));
        Assert.Equal("end", Here());
    });

    // The pages of a tall row are full: each ends at the last line that has room.
    [Fact]
    public void ATallRow_LeavesNoRoomForALine() => With(ed =>
    {
        var t = new TableBlock(1, 2);
        Fill(t.Cells[0][0], Enumerable.Range(0, 200).Select(i => (Block)P("line " + i)).ToArray());
        Fill(t.Cells[0][1], P("beside"));
        Load(ed, P("top"), t);
        var breaks = Breaks(ed);
        var line = CaretBox(ed, (Paragraph)t.Cells[0][0].Blocks[0], 0);
        Assert.InRange(breaks.Count, 4, 20);
        for (int i = 1; i < breaks.Count; i++)
            Assert.InRange(breaks[i] - breaks[i - 1], ed.PaperContentHeight - (line.LineBottom - line.LineTop), ed.PaperContentHeight + 0.02);
    });

    // Where not even its first line has room, the row starts on the next page: no empty strip of it is left behind.
    [Fact]
    public void ATallRow_BeginsWithALine() => With(ed =>
    {
        var above = new ImageBlock { Width = 40, Height = 100 };
        var t = new TableBlock(1, 1);
        Fill(t.Cells[0][0], Enumerable.Range(0, 60).Select(i => (Block)P("line " + i)).ToArray());
        var first = (Paragraph)t.Cells[0][0].Blocks[0];
        Load(ed, P("top"), above, P(""), t);
        double room = Breaks(ed)[0] + ed.PaperContentHeight - (CaretBox(ed, first, 0).LineTop - 5);
        int moved = 0, begun = 0;
        for (double left = 0; left < 40; left += 1.5)
        {
            above.Height = 100 + room - left;
            ed.NotifyDocumentChanged();
            Call(ed, "RelayoutToViewport");
            var line = CaretBox(ed, first, 0);
            double at = Breaks(ed)[1];
            if (Math.Abs(at - (line.LineTop - 5)) < 0.01) moved++;
            else { begun++; Assert.True(at >= line.LineBottom - 0.01, $"{left} left: the page ends {at - line.LineTop} from the top of the first line"); }
        }
        Assert.True(moved > 5 && begun > 5, $"{moved}, {begun}");
    });

    // Rows that fit a page go on moving to the next one whole, so documents without a taller one have the pages they had.
    [Fact]
    public void ARowThatFitsAPage_StaysWhole() => With(ed =>
    {
        ed.PageSize = RichEditorPageSize.A4;
        var t = new TableBlock(3, 1);
        for (int r = 0; r < 3; r++) Fill(t.Cells[r][0], Enumerable.Range(0, 25).Select(i => (Block)P("line " + i)).ToArray());
        Load(ed, P("top"), t);
        var breaks = Breaks(ed);
        Assert.Equal(3, breaks.Count);
        for (int r = 1; r < 3; r++) Assert.Equal(CaretBox(ed, (Paragraph)t.Cells[r][0].Blocks[0], 0).LineTop - 5, breaks[r], 0.01);
        Assert.True(breaks[2] - breaks[1] < ed.PaperContentHeight - 60, "lines of the next row would have had room");
    });

    // Beside a merged cell too: only the merged cell's lines go over the pages.
    [Fact]
    public void ARowThatFitsAPage_StaysWholeBesideAMergedCell() => With(ed =>
    {
        var t = new TableBlock(9, 2);
        t.MergeCells(0, 0, 8, 0);
        Fill(t.Cells[0][0], Enumerable.Range(0, 60).Select(i => (Block)P("merged " + i)).ToArray());
        for (int r = 0; r < 9; r++) Fill(t.Cells[r][1], Enumerable.Range(0, 11).Select(i => (Block)P($"row {r} line {i}")).ToArray());
        Load(ed, P("top"), t);
        var tops = Enumerable.Range(0, 9).Select(r => CaretBox(ed, (Paragraph)t.Cells[r][1].Blocks[0], 0).LineTop - 5).ToArray();
        Assert.InRange(Breaks(ed).Count, 3, 9);
        foreach (double at in Breaks(ed).Skip(1)) Assert.Contains(tops, top => Math.Abs(top - at) < 0.01);
    });

    // A picture taller than the page has one of its own, cut; what stands under it in the cell goes on.
    [Theory]
    [InlineData("block")]
    [InlineData("line")]
    [InlineData("line of many")]
    public void WhatIsUnderAPictureTallerThanThePage_IsOnTheNext(string picture) => With(ed =>
    {
        var colors = new Colors();
        var t = new TableBlock(1, 1);
        var inline = new InlineImage { Width = 40, Height = 5000 };
        Block tall = picture == "block" ? new ImageBlock { Width = 40, Height = 5000 }
            : picture == "line" ? new Paragraph { Inlines = { inline } }
            : new Paragraph { Inlines = { new Run { Text = "a\n" }, inline, new Run { Text = "\nb" } } };
        Fill(t.Cells[0][0], new Block[] { Line(colors, "over"), tall }.Concat(Lines(colors, "under", 40)).ToArray());
        Load(ed, t);
        Assert.InRange(Breaks(ed).Count, 3, 5);
        EveryLineIsOnOnePageWhole(ed, Surface.Print, colors);
    });

    // Sizes a file may state, and many pages: no row takes them one by one.
    [Fact]
    public void ManyPages_AndSizesWithoutEnd_AreMadeInTime() => With(ed =>
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (double height in new[] { 1e300, double.PositiveInfinity })
        {
            var t = new TableBlock(2, 1);
            Fill(t.Cells[0][0], P("over"), new ImageBlock { Width = 40, Height = height }, P("under"));
            t.RowHeights.Clear();
            t.RowHeights.Add(20); t.RowHeights.Add(height);
            Load(ed, t, P("after"));
            Assert.InRange(Breaks(ed).Count, 1, 6);
        }
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"{clock.Elapsed}");

        var many = new TableBlock(1, 2);
        Fill(many.Cells[0][0], P(string.Join("\n", Enumerable.Range(0, 20_000))));
        Fill(many.Cells[0][1], Enumerable.Range(0, 5_000).Select(i => (Block)P("line " + i)).ToArray());
        Load(ed, many);
        Assert.True(Breaks(ed).Count > 500);
        Call(ed, "ComputePageBreaks", ed.PaperContentWidth, ed.PaperContentHeight); // the lines are measured
        clock.Restart();
        Call(ed, "ComputePageBreaks", ed.PaperContentWidth, ed.PaperContentHeight);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"{clock.Elapsed}");
    });
}
