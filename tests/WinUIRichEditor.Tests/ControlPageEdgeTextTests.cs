using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.Graphics.Canvas;
using Windows.Foundation;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Text spaced under 120 % reaches past its line box, and a page's clip ends exactly at the box of its last
/// line: that line lost its bottom (at 50 %, 13 of a 30 pt line's 36 rows), the lost part showed at the top of the next
/// page when the paragraph went on there, and the first line of a page lost what rises above it (2026-12-22; the
/// Avalonia control's twin is its PR #135).</summary>
[Collection(UiTests.Collection)]
public class ControlPageEdgeTextTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private const int Above = 12; // rows looked at above a page's content box

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { ViewMode = RichEditorViewMode.Page, PageSize = RichEditorPageSize.A4 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static object? Call(RichEditor ed, string name, params object?[] args)
        => typeof(RichEditor).GetMethod(name, NP)!.Invoke(ed, args);

    private static void Load(RichEditor ed, double ratio, int lines, bool oneParagraph, string text, bool marked)
    {
        Paragraph P(string t)
        {
            var run = new Run { Text = t, FontSize = 30 };
            if (marked)
            {
                run.Foreground = Windows.UI.Color.FromArgb(255, 200, 0, 0);
                run.TextDecorations = TextDecorationFlags.Underline | TextDecorationFlags.Strikethrough;
            }
            return new Paragraph { LineSpacing = ratio, Inlines = { run } };
        }
        var doc = new FlowDocument();
        if (oneParagraph) doc.Blocks.Add(P(string.Join("\n", Enumerable.Repeat(text, lines))));
        else for (int i = 0; i < lines; i++) doc.Blocks.Add(P(text));
        ed.LoadJson(DocumentSerializer.Serialize(doc));
        Call(ed, "RelayoutToViewport");
    }

    // The inked rows of a page, 0 = the top of its content box, from `Above` rows above it to `depth` below.
    private static int[] InkRows(RichEditor ed, bool print, int page, int depth)
    {
        CanvasRenderTarget rt;
        int left, top;
        if (print)
        {
            rt = ed.RenderPrintPage(page);
            (left, top) = ((int)Math.Round(ed.PagePadLeft), (int)Math.Round(ed.PagePadTop));
        }
        else
        {
            left = (int)Math.Round((double)typeof(RichEditor).GetProperty("PageDeskX", NP)!.GetValue(ed)! + ed.PagePadLeft);
            top = (int)Math.Round(RichEditor.PageGap + page * (ed.PaperHeight + RichEditor.PageGap) + ed.PagePadTop);
            rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 1400, top + depth, 96);
            using var ds = rt.CreateDrawingSession();
            Call(ed, "DrawDocument", ds, new Rect(0, 0, 1400, top + depth));
        }
        using (rt)
        {
            var px = rt.GetPixelBytes();
            int w = (int)rt.SizeInPixels.Width, h = Math.Min((int)rt.SizeInPixels.Height, top + depth);
            // Any colour, an emoji's too: darker than light grey in some channel.
            bool Ink(int x, int y) { int o = (y * w + x) * 4; return Math.Min(px[o], Math.Min(px[o + 1], px[o + 2])) < 128; }
            return Enumerable.Range(top - Above, h - top + Above)
                .Where(y => Enumerable.Range(left + 4, 160).Any(x => Ink(x, y))).Select(y => y - top).ToArray();
        }
    }

    [Theory]
    [InlineData(false, 0.8, true, "Hgj", false)]
    [InlineData(false, 0.8, false, "Hgj", false)]
    [InlineData(false, 0.5, true, "Hgj", false)]
    [InlineData(true, 0.8, true, "Hgj", false)]
    [InlineData(true, 0.8, false, "Hgj", false)]
    [InlineData(true, 0.5, true, "한글값", false)]
    [InlineData(true, 0.5, false, "한글값", false)]
    [InlineData(true, 1.0, true, "ÂHgj", false)]
    [InlineData(true, 0.6, true, "Hgj", true)]         // a colour, an underline and a strikethrough of its own
    [InlineData(true, 0.6, true, "g\U0001F600", false)] // a colour font does not take the text colour
    [InlineData(true, 1.6, true, "Hgj", false)]        // as before: the text stays inside its box
    public void EachPage_ShowsItsOwnLines_Whole(bool print, double ratio, bool oneParagraph, string text, bool marked)
    {
        var ed = Shared.Value; // outside Run: hosting waits on the UI thread
        UiThread.Run(() =>
        {
            double lineH = 40 * ratio;
            Load(ed, ratio, 1, oneParagraph, text, marked);
            var alone = InkRows(ed, print, 0, 100); // one line, with room below it
            Assert.True(alone.Length > 25, "nothing was drawn");

            Load(ed, ratio, 120, oneParagraph, text, marked);
            var breaks = (List<double>)Call(ed, "EnsurePageBreaks")!;
            Assert.True(breaks.Count > 1, "one page only");
            double lastTop = breaks[1] - lineH;

            var first = InkRows(ed, print, 0, (int)(lastTop + alone[^1] + 25));
            Assert.InRange(first[^1], lastTop + alone[^1] - 1.5, lastTop + alone[^1] + 1.5); // whole, and nothing of the next line
            var second = InkRows(ed, print, 1, 60);
            Assert.InRange(second[0], alone[0] - 1.5, alone[0] + 1.5); // its own first line, and nothing of the last one
        });
    }

    // A last page that is full has no break after it: its content box cut it.
    [Fact]
    public void TheLastLineOfAFullLastPage_IsWhole()
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            const double lineH = 20; // 50 %
            Load(ed, 0.5, 1, false, "Hgj", false);
            var alone = InkRows(ed, true, 0, 100);
            int lines = (int)(ed.PaperContentHeight / lineH);
            Load(ed, 0.5, lines, false, "Hgj", false);
            Assert.Single((List<double>)Call(ed, "EnsurePageBreaks")!);
            var rows = InkRows(ed, true, 0, (int)(lines * lineH) + 40);
            Assert.InRange(rows[^1], (lines - 1) * lineH + alone[^1] - 1.5, (lines - 1) * lineH + alone[^1] + 1.5);
        });
    }
}
