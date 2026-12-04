using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Graphics.Canvas;
using Windows.Foundation;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>An empty list item's marker must sit where the same item's marker sits once a character is typed — on the
/// baseline the typed text takes (upstream #105 and its 1.4.0 audit: a 24 pt empty item, at the top level and in a table
/// cell). Drawn off screen and compared by the marker's ink rows.</summary>
[Collection(UiTests.Collection)]
public class ListMarkerEmptyItemRenderTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor());
        UiThread.Host(ed);
        return ed;
    }, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);

    private static Paragraph Item(ListKind kind, string text)
        => new() { ListType = kind, Inlines = { new Run { Text = text, FontSize = 24 } } };

    private static FlowDocument Doc(ListKind kind, string text, bool inCell)
    {
        var doc = new FlowDocument();
        if (!inCell) { doc.Blocks.Add(Item(kind, text)); return doc; }
        var tb = new TableBlock(1, 1);
        tb.Cells[0][0].Blocks.Clear();
        tb.Cells[0][0].Blocks.Add(Item(kind, text));
        doc.Blocks.Add(new Paragraph());
        doc.Blocks.Add(tb);
        doc.Blocks.Add(new Paragraph());
        return doc;
    }

    // Dark pixels only: a table's grey border and the antialiased edges stay out.
    private static bool Ink(byte[] px, int w, int x, int y)
    {
        int o = (y * w + x) * 4;
        return px[o] < 90 && px[o + 1] < 90 && px[o + 2] < 90;
    }

    // The top and bottom ink rows of the leftmost glyph (the marker): the first inked column run, left to right.
    private static (int top, int bottom) MarkerRows(FlowDocument doc)
    {
        var ed = Shared.Value;
        (int, int) result = default;
        UiThread.Run(() =>
        {
            ed.Document = doc;
            T.GetMethod("RelayoutToViewport", NP)!.Invoke(ed, null);
            const int W = 700, H = 400;
            using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), W, H, 96);
            using (var ds = rt.CreateDrawingSession())
            {
                ds.Clear(Microsoft.UI.Colors.White);
                T.GetMethod("DrawDocument", NP)!.Invoke(ed, new object[] { ds, new Rect(0, 0, W, H) });
            }
            var px = rt.GetPixelBytes();
            // Long inked runs are table borders: leave out every column and row that has one.
            bool Line(int x, int y)
            {
                int run = 0;
                for (int i = Math.Max(0, x - 31); i <= Math.Min(W - 1, x + 31); i++) { run = Ink(px, W, i, y) ? run + 1 : 0; if (run > 30) return true; }
                run = 0;
                for (int j = Math.Max(0, y - 31); j <= Math.Min(H - 1, y + 31); j++) { run = Ink(px, W, x, j) ? run + 1 : 0; if (run > 30) return true; }
                return false;
            }
            var cols = Enumerable.Range(0, W).Where(x => Enumerable.Range(0, H).Any(y => Ink(px, W, x, y) && !Line(x, y))).ToList();
            Assert.NotEmpty(cols); // drew something
            int x0 = cols[0], x1 = x0;
            while (cols.Contains(x1 + 1)) x1++;
            var rows = Enumerable.Range(0, H).Where(y => Enumerable.Range(x0, x1 - x0 + 1).Any(x => Ink(px, W, x, y) && !Line(x, y))).ToList();
            result = (rows.Min(), rows.Max());
        });
        return result;
    }

    [Theory]
    [InlineData(ListKind.Bullet, false)]
    [InlineData(ListKind.Ordered, false)]
    [InlineData(ListKind.Bullet, true)]
    [InlineData(ListKind.Ordered, true)]
    public void AnEmptyItemsMarker_SitsWhereItWillOnceTextIsTyped(ListKind kind, bool inCell)
    {
        var empty = MarkerRows(Doc(kind, "", inCell));
        var typed = MarkerRows(Doc(kind, "W", inCell));
        Assert.True(Math.Abs(empty.top - typed.top) <= 1 && Math.Abs(empty.bottom - typed.bottom) <= 1,
            $"empty item's marker rows {empty.top}..{empty.bottom}, typed item's {typed.top}..{typed.bottom}");
    }
}
