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

    // Any table: rows of any height, merged or not, tables in cells. And with some of them each in a line of text.
    private static Colors RandomDocument(RichEditor ed, int seed, bool inLines = false)
    {
        Random rnd = new(seed), line = new(seed);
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
                        blocks.Add(depth < 2 && c == 0 && rnd.Next(12) == 0 ? In(Table(depth + 1, $"{name}{r},{c}/", budget / 3), 2)
                            : rnd.Next(12) switch { 0 => new DividerBlock(), 1 => colors.Picture("a picture", rnd.Next(20, 250)), _ => Text($"{name}{r},{c}#{blocks.Count}") });
                    Fill(t.Cells[r][c], blocks.ToArray());
                    t.Cells[r][c].VerticalAlignment = (CellVerticalAlignment)rnd.Next(3);
                }
            return t;
        }
        Block In(TableBlock t, int oneIn)
        {
            if (!inLines || line.Next(oneIn) > 0) return t;
            var p = new Paragraph { Inlines = { new InlineTable { Table = t } } };
            if (line.Next(3) == 0) p.Inlines.Insert(0, new Run { Text = "a" });
            if (line.Next(3) != 0) return p;
            p.Inlines.Add(new Run { Text = "b\n", FontSize = 11 }); // not in the next one's colour: a line is known by it
            p.Inlines.Add(new Run { Text = Blank, FontSize = 11, Background = colors.Next("under a table") });
            return p;
        }
        Load(ed, Text("before"), In(Table(0, "", 24), 1), Text("after"));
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

    // A table taller than a page in a line of text: what its page did not hold was on none (until 1.5).
    [Theory]
    [InlineData(1, Surface.Print)]
    [InlineData(2, Surface.PageView)]
    public void RandomTablesInLines(int part, Surface surface) => With(ed =>
    {
        int over = 0;
        for (int seed = part * 1000; seed < part * 1000 + 30; seed++)
        {
            var colors = RandomDocument(ed, seed, inLines: true);
            if (Breaks(ed).Count > 2) over++;
            EveryLineIsOnOnePageWhole(ed, surface, colors, $"seed {seed}: ");
        }
        Assert.True(over > 5, $"{over} documents over two pages");
    });

    // Text beside such a table stands at its foot, where the table ends: there it is drawn, once, and there are its caret and
    // its clicks.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TextBesideATallTable_IsAtItsFoot(bool inACell) => With(ed =>
    {
        var tall = new TableBlock(60, 1);
        tall.ColumnWidths[0] = 120;
        for (int r = 0; r < 60; r++) Fill(tall.Cells[r][0], P("row " + r));
        var red = Windows.UI.Color.FromArgb(255, 255, 0, 0);
        var line = new Paragraph { Inlines = { new InlineTable { Table = tall }, new Run { Text = "MMMM", FontSize = 20, Foreground = red } } };
        if (!inACell) Load(ed, P("before"), line, P("after"));
        else
        {
            var around = new TableBlock(1, 1);
            around.ColumnWidths[0] = 400;
            Fill(around.Cells[0][0], line);
            Load(ed, P("before"), around, P("after"));
        }
        int n = Breaks(ed).Count;
        Assert.True(n > 2);
        Set(ed, "_hasFocus", false);
        var drawn = new List<(int Page, int X, int Y)>();
        for (int i = 0; i < n; i++)
        {
            var px = DrawPage(ed, i);
            for (int o = 0; o < px.Length; o += 4)
                if (px[o + 2] > 200 && px[o] < 60 && px[o + 1] < 60) drawn.Add((i, o / 4 % W, (int)Math.Floor(PageTop(ed, i)) + o / 4 / W));
        }
        Assert.Equal(n - 1, Assert.Single(drawn.Select(d => d.Page).Distinct()));
        int left = drawn.Min(d => d.X), right = drawn.Max(d => d.X), top = drawn.Min(d => d.Y), bottom = drawn.Max(d => d.Y);
        Assert.InRange(bottom - top, 10, 24); // whole

        var hit = (TextPointer)Call(ed, "GetPositionFromPoint", Call(ed, "ViewToDoc", new Point((left + right) / 2.0, (top + bottom) / 2.0)))!;
        Assert.Same(line, hit.Paragraph);
        Assert.Equal(3, hit.Offset);
        At(ed, line, 3);
        var caret = CaretBox(ed, line, 3);
        var shown = (Point)Call(ed, "CaretToView", new TextPointer(line, 3), caret)!;
        Assert.InRange(shown.X, left, right);
        Assert.True(shown.Y <= top && shown.Y + caret.Height >= bottom && caret.Height < 60, $"the caret is at {shown.Y:0}, {caret.Height:0} high, the letters from {top} to {bottom}");
        Set(ed, "_hasFocus", true); Set(ed, "_caretOn", true); Set(ed, "_caretDrawnAt", null);
        DrawPage(ed, n - 2); // the table is on it, the caret is not
        Assert.Null(Get(ed, "_caretDrawnAt"));
        DrawPage(ed, n - 1);
        Assert.Equal(shown.Y, Assert.IsType<Rect>(Get(ed, "_caretDrawnAt")).Top + Math.Floor(PageTop(ed, n - 1)), 1.0);
        Set(ed, "_hasFocus", false);
    });

    [Theory]
    [InlineData(Surface.PageView, false)]
    [InlineData(Surface.Print, false)]
    [InlineData(Surface.PageView, true)]
    public void ATableInALine_GoesOnOverThePages(Surface surface, bool inACell) => With(ed =>
    {
        var colors = new Colors();
        var tall = new TableBlock(12, 2);
        for (int r = 0; r < 12; r++)
        {
            Fill(tall.Cells[r][0], colors.Picture($"picture {r}", 130));
            Fill(tall.Cells[r][1], Lines(colors, $"row {r}", 3));
        }
        var line = new Paragraph { Inlines = { new Run { Text = "a" }, new InlineTable { Table = tall }, new Run { Text = "b" } } };
        Block block = line;
        if (inACell)
        {
            var t = new TableBlock(1, 2);
            t.ColumnWidths[0] = 300;
            Fill(t.Cells[0][0], line);
            Fill(t.Cells[0][1], Lines(colors, "beside", 40));
            block = t;
        }
        Load(ed, P("before"), block, P("after"));
        Assert.True(Breaks(ed).Count >= 4, $"{Breaks(ed).Count} pages");
        EveryLineIsOnOnePageWhole(ed, surface, colors);
    });

    private static IEnumerable<Paragraph> ParagraphsIn(IEnumerable<Block> blocks) => blocks.SelectMany(b =>
        b is TableBlock t ? t.LogicalCells().SelectMany(c => ParagraphsIn(c.cell.Blocks))
        : b is Paragraph p ? p.Inlines.OfType<InlineTable>().SelectMany(i => ParagraphsIn(new[] { i.Table })).Prepend(p) : Array.Empty<Paragraph>());

    // A click on a line is in it, and its caret stands on it, on every page of the row: where it is drawn, where the view
    // scrolls to for it, and where an input method opens its window.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3, true)]
    public void ClicksAndTheCaret_AreWhereTheLineIs(int part, bool inLines = false) => With(ed =>
    {
        int looked = 0;
        for (int seed = part * 1000; seed < part * 1000 + 12; seed++) { RandomDocument(ed, seed, inLines); looked += ClicksAndTheCaret(ed, seed); }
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

    // A table in a line that is taller than a page goes on over the pages: a click under a page is on the row that page ends with.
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

    // On every page, the last one too: a click was on a row below the paper, and a drag made it taller.
    [Theory]
    [InlineData(80, false)]
    [InlineData(60, true)]
    [InlineData(24, true)] // a few rows more than the page holds
    public void AClickBelowAPage_IsOnARowThatIsShownThere(int rows, bool textAbove) => With(ed =>
    {
        var tall = new TableBlock(rows, 1);
        tall.ColumnWidths[0] = 120;
        for (int r = 0; r < rows; r++) Fill(tall.Cells[r][0], P("row " + r));
        var line = new Paragraph { Inlines = { new InlineTable { Table = tall } } };
        Load(ed, textAbove ? new Block[] { P("above"), line } : new Block[] { line });
        var pages = (RichEditor.PageList)Breaks(ed);
        double x = (double)typeof(RichEditor).GetProperty("PageDeskX", NP)!.GetValue(ed)! + ed.PagePadLeft + 60, last = CaretBox(ed, (Paragraph)tall.Cells[^1][0].Blocks[0], 0).LineBottom;
        Assert.True(pages.Count >= (textAbove ? 3 : 2));
        Draw(ed, 0, (int)PageTop(ed, pages.Count));
        for (int page = textAbove ? 1 : 0; page < pages.Count; page++)
        {
            double end = Math.Min(pages.EndOf(page), last);
            for (double y = ed.PaperHeight - ed.PagePadBottom + 0.5; y < ed.PaperHeight + RichEditor.PageGap; y += 1.5)
            {
                var at = (Point)Call(ed, "ViewToDoc", new Point(x, PageTop(ed, page) + y))!;
                Assert.False((bool)Call(ed, "OverRowBoundary", at)!, $"a press {y} down page {page}, at {at.Y}, takes hold of a row's edge");
                var hit = ((TextPointer)Call(ed, "GetPositionFromPoint", at)!).Paragraph!;
                if (page == pages.Count - 1 && ReferenceEquals(hit, line)) continue; // under the table, in its line
                var row = CaretBox(ed, hit, 0);
                Assert.True(row.LineTop < end && row.LineBottom > end - 40, $"{y} down page {page}, which ends at {end}: a row at {row.LineTop}..{row.LineBottom}");
            }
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
                if (run is not Run { Background: { } color } r || r.Text!.Length < 12) { offset += run is Run few ? few.Text!.Length : 1; continue; }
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
            // The view may still be on its way to where the test before sent it: the same place before and after.
            double[] r;
            Point there;
            do
            {
                there = (Point)Call(ed, "CanvasPointToScreen", default(Point))!;
                r = ed.AutomationBoundingRects(m.Index, m.Index + m.Length);
            }
            while (there != (Point)Call(ed, "CanvasPointToScreen", default(Point))!);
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

    // ---- beside a table ----

    private static string Words(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));
    private static Block[] Many(string name, int n, double size = 14)
        => Enumerable.Range(0, n).Select(i => (Block)new Paragraph { Inlines = { new Run { Text = $"{name} {i}", FontSize = size } } }).ToArray();
    private static TableBlock Table(int rows, params double[] widths)
    {
        var t = new TableBlock(rows, widths.Length);
        for (int c = 0; c < widths.Length; c++) t.ColumnWidths[c] = widths[c];
        return t;
    }

    private static bool Within(object? e, TableBlock t)
    {
        while (e != null)
        {
            if (ReferenceEquals(e, t)) return true;
            e = e switch { Block b => b.Parent, TableCell c => c.Parent, Inline i => i.Parent, _ => null };
        }
        return false;
    }

    // The view point at x of the document, y down the content of a page.
    private static Point OnPage(RichEditor ed, int page, double x, double y)
        => (Point)Call(ed, "DocToViewOn", page, new Point(x, (page == 0 ? 0 : Breaks(ed)[page]) + y))!;

    private static TextPointer Press(RichEditor ed, int page, double x, double y)
        => (TextPointer)Call(ed, "GetPositionFromPoint", Call(ed, "ViewToDoc", OnPage(ed, page, x, y)))!;

    private const string Wraps = "text that takes more lines than one, and the last of them short";

    // A row of many pages, with a row over it and one under it, from `edge` to `end`; and what it stands in. The lines are higher
    // in one of its cells than in the other, and the second block of both is a gap, to move the lines under it.
    private static (TableBlock t, TableBlock outer, double edge, double end) TallTable(string what, bool higherLeft = false)
    {
        var (a, b) = higherLeft ? (Many("a", 110, 19), Many("b", 150)) : (Many("a", 150), Many("b", 110, 19));
        const double indent = 40;
        double edge = RichEditor.DocContentLeft + indent;
        ImageBlock Gap() => new() { Width = 40, Height = 20 };
        TableBlock t;
        if (what == "merged cells")
        {
            t = Table(8, 110, 60, 110);
            t.MergeCells(0, 0, 6, 0);
            t.MergeCells(0, 1, 0, 2);
            t.MergeCells(2, 2, 7, 2);
            Fill(t.Cells[0][0], [P(Wraps), Gap(), .. a]);
            Fill(t.Cells[0][1], P("across"));
            Fill(t.Cells[1][2], P("right"));
            Fill(t.Cells[2][2], [b[0], Gap(), .. b[1..], P(Wraps)]);
            for (int r = 1; r < 8; r++) Fill(t.Cells[r][1], Many("m", 3));
            Fill(t.Cells[7][0], P("last"));
            t.Indent = indent;
            return (t, t, edge, edge + 280);
        }
        t = Table(3, 110, 110);
        for (int c = 0; c < 2; c++) { Fill(t.Cells[0][c], P($"over {c}")); Fill(t.Cells[2][c], P($"under {c}")); }
        Fill(t.Cells[1][0], [P(Wraps), Gap(), .. a]);
        Fill(t.Cells[1][1], [P(Wraps), Gap(), .. b]);
        if (what == "alone") { t.Indent = indent; return (t, t, edge, edge + 220); }
        var outer = what == "in a cell" ? Table(1, 320) : Table(1, 280, 90);
        if (outer.Columns > 1) Fill(outer.Cells[0][1], Many("c", 120, 17));
        Fill(outer.Cells[0][0], P("before"), t, P("after"));
        outer.Indent = indent;
        return (t, outer, edge + 5, edge + 225);
    }

    // A press beside a table is on the line there, in the nearest column: at its beginning from the left, at its end from the
    // right. It was on the text outside the table nearest in height, pages from there in a row taller than a page. So is one
    // beside a table in a cell, in the cell's room; and one on the margin under a page that ends inside the cells, or over it.
    [Theory]
    [InlineData("alone", true)]
    [InlineData("alone", false)]
    [InlineData("in a cell", true)]
    [InlineData("in a cell", false)]
    [InlineData("in the first of two cells", true)]
    [InlineData("merged cells", true)]
    [InlineData("merged cells", false)]
    public void APressBesideATable_IsOnTheLineThere(string what, bool paged) => With(ed =>
    {
        bool inFirst = what == "in the first of two cells";
        try
        {
            foreach (bool higherLeft in new[] { false, true })
            {
                var (t, outer, edge, end) = TallTable(what, higherLeft);
                Load(ed, P("top"), outer, P("end"));
                var (left, right) = what == "merged cells" ? (t.Cells[0][0], t.Cells[2][2]) : (t.Cells[1][0], t.Cells[1][1]);
                // A press on the margin counts as one 6 px above where the page ends. A line that begins less than that above the
                // next page, and goes on below it, tells whether the page's end is known beside the table too: the first page
                // ends where one of the higher lines has no room, and one of the lower has, 3 px above it.
                var (low, high) = higherLeft ? (right, left) : (left, right);
                double Top(Paragraph p) => CaretBox(ed, p, 0).LineTop;
                double Tall(TableCell cell) => CaretBox(ed, (Paragraph)cell.Blocks[2], 0) is var line ? line.LineBottom - line.LineTop : 0;
                double next = ed.PaperContentHeight - (Tall(low) + Tall(high)) / 2;
                foreach (var (cell, place) in new[] { (high, next), (low, next - 3) })
                    ((ImageBlock)cell.Blocks[1]).Height += place - cell.Blocks.OfType<Paragraph>().Select(Top).Last(top => top <= place);
                Load(ed, P("top"), outer, P("end"));
                var breaks = (RichEditor.PageList)Breaks(ed);
                Assert.True(breaks.Count > 2, "vacuous: the row is no higher than a page");
                Assert.Equal(next, breaks[1], 2);
                Assert.Contains(low.Blocks.OfType<Paragraph>().Select(Top), top => Math.Abs(top - (next - 3)) < 0.01);
                if (!paged) { ed.ViewMode = RichEditorViewMode.Continuous; Call(ed, "RelayoutToViewport"); }
                double[] lefts = [-40, 3, edge - (what is "alone" or "merged cells" ? 6 : 2)];
                double[] rights = inFirst ? [end + 5, end + 45] : [end + 5, end + 60, 345, 480];
                int pages = paged ? breaks.Count : 1, seen = 0, ends = 0;
                if (paged) Draw(ed, 0, (int)PageTop(ed, pages)); // the edges are where they were drawn
                for (int page = 0; page < pages; page++)
                {
                    string about = $"{(higherLeft ? "higher lines on the left, " : "")}page {page}";
                    double height = paged ? ed.PaperContentHeight + ed.PagePadBottom - 3 : (double)Get(ed, "_measuredHeight")!;
                    for (double y = paged ? -20 : 0; y < height; y += 5)
                    {
                        var (first, last) = (Press(ed, page, edge + 6, y), Press(ed, page, end - 8, y));
                        if (!Within(first.Paragraph, t) || !Within(last.Paragraph, t)) continue; // the text over the table, and under it
                        seen++;
                        foreach (double x in lefts)
                        {
                            var hit = Press(ed, page, x, y);
                            Assert.True(ReferenceEquals(first.Paragraph, hit.Paragraph) && hit.Offset == first.Offset && !hit.AtLineEnd,
                                $"{about}, {y} down it: {x} is not at the start of the line at {edge + 6}, but at {hit.Offset} in \"{Words(hit.Paragraph!)}\", not {first.Offset} in \"{Words(first.Paragraph!)}\"");
                        }
                        foreach (double x in rights)
                        {
                            var hit = Press(ed, page, x, y);
                            // The line's end; its last letter and the space it broke at may stand under the other point.
                            Assert.True(ReferenceEquals(last.Paragraph, hit.Paragraph) && hit.Offset - last.Offset is 0 or 1 or 2 && (hit.AtLineEnd || hit.Offset == Words(hit.Paragraph!).Length),
                                $"{about}, {y} down it: {x} is not at the end of the line at {end - 8}, but at {hit.Offset} in \"{Words(hit.Paragraph!)}\", not {last.Offset} in \"{Words(last.Paragraph!)}\"");
                        }
                    }
                    // Under the page each cell has the last line of its own.
                    if (page + 1 == pages) continue;
                    foreach (var (cell, x) in new[] { (left, edge + 6), (right, end - 8), (outer.Cells[0][^1], end + 75), (outer.Cells[0][^1], end + 170) }.Take(inFirst ? 4 : 2))
                    {
                        var lines = cell.Blocks.OfType<Paragraph>().ToList();
                        if (Top(lines[0]) > breaks[page + 1] - 1 || Top(lines[^1]) < breaks[page + 1]) continue;
                        var under = lines.Last(p => Top(p) < breaks[page + 1] - 0.5);
                        var hit = Press(ed, page, x, height).Paragraph;
                        Assert.True(ReferenceEquals(under, hit), $"under {about}, at {x}: \"{Words(hit!)}\", not \"{Words(under)}\"");
                        ends++;
                    }
                }
                Assert.True(seen > 500, $"vacuous: {seen}");
                if (paged) Assert.True(ends > 6, $"vacuous: {ends} cells go on over a page's end");
                ed.ViewMode = RichEditorViewMode.Page;
            }
        }
        finally { ed.ViewMode = RichEditorViewMode.Page; }
    });

    // In the room over a table and under it a press is on the text there, whether over a column or beside them.
    [Fact]
    public void APressOverOrUnderATable_IsInTheTextThere() => With(ed =>
    {
        var t = Table(1, 120, 120);
        (t.MarginTop, t.MarginBottom) = (40, 40);
        Fill(t.Cells[0][0], Many("line", 60));
        Fill(t.Cells[0][1], Many("other", 60));
        Paragraph top = P("top"), end = P("end");
        Load(ed, top, t, end);
        int last = Breaks(ed).Count - 1;
        Assert.True(last > 1);
        double over = CaretBox(ed, (Paragraph)t.Cells[0][0].Blocks[0], 0).LineTop - 5;
        double under = CaretBox(ed, (Paragraph)t.Cells[0][0].Blocks[^1], 0).LineBottom + 5 - Breaks(ed)[last];
        foreach (double x in new[] { -30.0, 5, 30, 150, 260, 400 })
            for (double off = 1; off < 39; off += 3)
            {
                Assert.True(ReferenceEquals(top, Press(ed, 0, x, over - off).Paragraph), $"{off} over the table, at {x}");
                Assert.True(ReferenceEquals(end, Press(ed, last, x, under + off).Paragraph), $"{off} under the table, at {x}");
            }
    });

    private sealed class FakeCapture(RichEditor ed) : RichEditor.IPointerCapture
    {
        private bool _held;
        public void Capture() => _held = true;
        public void Release() { if (_held) { _held = false; ed.PointerCaptureLostCore(); } }
    }

    // The link on the line a press beside the table goes to is not under the pointer: no hand, no link menu, and a click does
    // not open it.
    [Theory]
    [InlineData("alone", false)]
    [InlineData("alone", true)]
    [InlineData("in a cell", false)]
    public void ALinkInATable_IsNotUnderAPointerBesideIt(string what, bool readOnly) => With(ed =>
    {
        var (t, outer, edge, end) = TallTable(what);
        foreach (var run in ParagraphsIn(new Block[] { t }).SelectMany(p => p.Inlines).OfType<Run>()) run.NavigateUri = "https://example.com/";
        Load(ed, P("top"), outer, P("end"));
        int opened = 0;
        ed.LaunchOverride = _ => { opened++; return System.Threading.Tasks.Task.CompletedTask; };
        var cap = new FakeCapture(ed);
        var canvas = (Microsoft.UI.Xaml.UIElement)Get(ed, "_canvas")!;
        try
        {
            ed.IsReadOnly = readOnly;
            Draw(ed, 0, (int)PageTop(ed, 3));
            void Click(Point at, bool ctrl)
            {
                Set(ed, "_lastPressTime", DateTime.MinValue);
                var step = new RichEditor.PointerStep(at, false, ctrl, false, cap);
                ed.PointerMovedCore(step);
                ed.PointerPressedCore(step);
                ed.PointerReleasedCore(step);
            }
            bool Hand() => Microsoft.UI.Input.InputSystemCursorShape.Hand.Equals(Get(ed, "_cursorShape"));
            int seen = 0;
            foreach (double x in new[] { -30, edge - 8, end + 8, end + 60, 420 })
                for (int page = 0; page < 3; page++)
                    for (double y = page == 0 ? 60 : 3; y < ed.PaperContentHeight; y += 45)
                    {
                        var at = OnPage(ed, page, x, y);
                        foreach (bool ctrl in new[] { false, true })
                        {
                            Click(at, ctrl);
                            Assert.False(Hand(), $"a hand at {x}, {y} down page {page}");
                            Assert.True(opened == 0, $"a click at {x}, {y} down page {page} opened the link");
                        }
                        if (Within(((TextPointer)Get(ed, "_caret")!).Paragraph, t)) seen++;
                        Assert.Null(ed.GetHyperlinkAt(canvas.TransformToVisual(ed).TransformPoint(at)));
                        Assert.Null(Call(ed, "LinkHitAtPoint", Call(ed, "HitPoint", at)));
                    }
            Assert.True(seen > 100, $"vacuous: {seen} presses are in the table");
            Click(OnPage(ed, 1, edge + 12, 30), false);
            Assert.True(Hand() && opened == 1, "the link itself does not open: vacuous");
        }
        finally { ed.IsReadOnly = false; ed.LaunchOverride = null; Call(ed, "EndPointerDrags"); Call(ed, "ClearObjectSelection"); }
    });

    // One that stands in a line of text is a character of it: beside it is the line.
    [Fact]
    public void APressBesideATableInALine_IsInTheLine() => With(ed =>
    {
        var t = Table(3, 100);
        var line = new Paragraph { Inlines = { new InlineTable { Table = t } } };
        Load(ed, P("top"), line, P("end"));
        double y = CaretBox(ed, (Paragraph)t.Cells[1][0].Blocks[0], 0).LineTop + 5;
        Assert.True(Within(Press(ed, 0, 40, y).Paragraph, t), "vacuous: it is not there");
        foreach (var (x, offset) in new[] { (-30.0, 0), (3, 0), (130, 1), (400, 1) })
            Assert.Equal((line, offset), (Press(ed, 0, x, y).Paragraph, Press(ed, 0, x, y).Offset));
    });

    // What else goes to where the pointer is goes in the cell beside it too: the menu's caret, a table drawn, dragged text, and
    // the end of a selection. A viewer's menu is for the table, as in it.
    [Fact]
    public void WhatIsDroppedBesideATable_GoesInTheCellThere() => With(ed =>
    {
        foreach (string what in new[] { "menu", "a viewer's menu", "draw", "text", "selection" })
            foreach (bool right in new[] { false, true })
            {
                var (t, outer, edge, end) = TallTable("alone");
                var top = P("dragged");
                Load(ed, top, outer, P("end"));
                double x = right ? end + 30 : edge - 30;
                var at = OnPage(ed, 1, x, 200);
                var there = Press(ed, 1, right ? end - 8 : edge + 6, 200).Paragraph!;
                Assert.True(Within(there, t));
                var cell = (TableCell)there.Parent!;
                string words = Words(there);
                if (what == "menu")
                {
                    ed.BuildContextMenuAt(at);
                    Assert.Same(there, ((TextPointer)Get(ed, "_caret")!).Paragraph);
                }
                else if (what == "a viewer's menu")
                {
                    ed.IsReadOnly = true;
                    try { ed.BuildContextMenuAt(at); }
                    finally { ed.IsReadOnly = false; }
                    Assert.Same(t, Get(ed, "_selectedBlock"));
                    Call(ed, "ClearObjectSelection");
                }
                else if (what == "draw")
                {
                    ed.BeginTableDraw(1, 1);
                    Assert.True(ed.TableDrawPressAt((Point)Call(ed, "ViewToDoc", at)!));
                    Assert.True(ed.TableDrawReleaseAt());
                    Assert.Single(cell.Blocks.OfType<TableBlock>());
                }
                else if (what == "selection")
                {
                    var cap = new FakeCapture(ed);
                    Set(ed, "_lastPressTime", DateTime.MinValue);
                    ed.PointerPressedCore(new(OnPage(ed, 1, CaretBox(ed, there, 1).X, 200), false, false, false, cap));
                    ed.PointerMovedCore(new(at, false, false, false, cap));
                    ed.PointerReleasedCore(new(at, false, false, false, cap));
                    var (from, to) = ((TextPointer)Get(ed, "_selStart")!, (TextPointer)Get(ed, "_selEnd")!);
                    Assert.Equal((there, 1, there, right ? words.Length : 0), (from.Paragraph, from.Offset, to.Paragraph, to.Offset));
                }
                else
                {
                    var cap = new FakeCapture(ed);
                    Set(ed, "_lastPressTime", DateTime.MinValue);
                    var from = OnPage(ed, 0, CaretBox(ed, top, 3).X, CaretBox(ed, top, 0).LineTop + 5);
                    Set(ed, "_selStart", new TextPointer(top, 0));
                    Set(ed, "_selEnd", new TextPointer(top, 7));
                    ed.PointerPressedCore(new(from, false, false, false, cap));
                    ed.PointerMovedCore(new(at, false, false, false, cap));
                    ed.PointerReleasedCore(new(at, false, false, false, cap));
                    Assert.Contains(cell.Blocks.OfType<Paragraph>(), p => Words(p) == (right ? words + "dragged" : "dragged" + words));
                }
            }
    });

    // ↓ into a table is on the first line of the cell under the caret, ↑ on the last of the one above it; beside the table, of
    // the nearest column, at the near end of the line.
    [Theory]
    [InlineData("lines")]
    [InlineData("one paragraph")]
    [InlineData("a merged cell")]
    [InlineData("beside a taller cell")]
    [InlineData("beside the table")]
    public void TheKeysEnterATable_OnTheNearLine(string what) => With(ed =>
    {
        var t = Table(what == "a merged cell" ? 40 : 1, 100, 100);
        Fill(t.Cells[0][0], Many("line", 100));
        Fill(t.Cells[0][1], Many("other", 90));
        // The caret's place, from where the text begins; and the lines it goes to.
        (double x, string first, string last)[] columns = [(40, "line 0", "line 99"), (140, "other 0", "other 89")];
        switch (what)
        {
            case "one paragraph":
                Fill(t.Cells[0][0], P(string.Join(" ", Enumerable.Range(1000, 400))));
                columns = [(40, "", ""), columns[1]];
                break;
            case "a merged cell":
                for (int r = 0; r < 40; r++) Fill(t.Cells[r][1], P("row " + r));
                t.MergeCells(0, 0, 39, 0);
                columns[1] = (140, "row 0", "row 39");
                break;
            case "beside a taller cell":
                Fill(t.Cells[0][1], Many("other", 3));
                t.Cells[0][1].VerticalAlignment = CellVerticalAlignment.Center;
                columns[1] = (140, "other 0", "other 2");
                break;
            case "beside the table":
                t.Indent = 100;
                columns = [(40, "line 0", "line 99"), (310, "other 0", "other 89")];
                break;
        }
        Paragraph top = P(new string('x', 55)), end = P(new string('x', 55));
        Load(ed, top, t, end);
        Assert.True(Breaks(ed).Count > 3, "vacuous: the row is no higher than a page");
        foreach (var (x, first, last) in columns)
        {
            TextPointer Enter(Paragraph from, VirtualKey key)
            {
                At(ed, from, Enumerable.Range(0, 55).First(i => CaretBox(ed, from, i).X >= RichEditor.DocContentLeft + x));
                Assert.True(ed.HandleKeyDown(key, false, false, false));
                return (TextPointer)Get(ed, "_caret")!;
            }
            var (down, up) = (Enter(top, VirtualKey.Down), Enter(end, VirtualKey.Up));
            if (first == "") // four numbers or fewer to a line
            {
                Assert.True(ReferenceEquals(t.Cells[0][0].Blocks[0], down.Paragraph) && down.Offset is > 0 and < 20, $"↓ {down.Offset}");
                Assert.True(ReferenceEquals(down.Paragraph, up.Paragraph) && up.Offset > 5 * 400 - 21, $"↑ {up.Offset}");
                continue;
            }
            Assert.Equal((first, last), (Words(down.Paragraph!), Words(up.Paragraph!)));
            if (what != "beside the table") continue;
            Assert.Equal((x < 100 ? 0 : first.Length, x < 100 ? 0 : last.Length), (down.Offset, up.Offset));
        }
    });

    // PageDown and PageUp too, with the caret's column beside the table: a view on, in the nearest column. They went to the text
    // over the table or under it, whichever was nearer.
    [Theory]
    [InlineData(40)]
    [InlineData(310)]
    public void ThePageKeys_GoThroughTheTableBesideTheCaret(double x) => With(ed =>
    {
        var t = Table(1, 100, 100);
        t.Indent = 100;
        Fill(t.Cells[0][0], Many("line", 100));
        Fill(t.Cells[0][1], Many("line", 100));
        Paragraph top = P(new string('x', 55)), end = P(new string('x', 55));
        Load(ed, top, t, end);
        double step = (double)Call(ed, "PageStep")!, tall = CaretBox(ed, end, 0).LineTop;
        Assert.True(tall > 4 * step, "vacuous");
        foreach (var (from, key, to) in new[] { (top, VirtualKey.PageDown, end), (end, VirtualKey.PageUp, top) })
        {
            At(ed, from, Enumerable.Range(0, 55).First(i => CaretBox(ed, from, i).X >= RichEditor.DocContentLeft + x));
            double y = CaretBox(ed, from, 0).Y;
            int keys = 0;
            for (; !ReferenceEquals(((TextPointer)Get(ed, "_caret")!).Paragraph, to) && keys < 40; keys++)
            {
                Assert.True(ed.HandleKeyDown(key, false, false, false));
                var caret = (TextPointer)Get(ed, "_caret")!;
                double next = CaretBox(ed, caret.Paragraph!, caret.Offset).Y;
                if (Within(caret.Paragraph, t)) Assert.InRange(Math.Abs(next - y), step - 30, step + 30);
                y = next;
            }
            Assert.InRange(keys, (int)(tall / step) - 1, (int)(tall / step) + 2);
        }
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
        Call(ed, "ComputePageBreaks", ed.PaperLayoutWidth, ed.PaperContentHeight); // the lines are measured
        clock.Restart();
        Call(ed, "ComputePageBreaks", ed.PaperLayoutWidth, ed.PaperContentHeight);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"{clock.Elapsed}");
    });
}
