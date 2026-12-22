using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Microsoft.Graphics.Canvas;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Line spacing under 100 %: the baseline sat at 80 % of the LINE BOX, so as the box shrank the glyphs rose
/// out of its top — and at the top of the document, of a page and of a table cell there is nothing above to rise
/// into: a 30 pt first line lost 8 of its 36 rows at 80 %, half of itself at 50 % (seen live, 2026-12-22).</summary>
[Collection(UiTests.Collection)]
public class TightLineSpacingRenderTests
{
    private const int W = 400, H = 300;
    private const double Px = 40; // 30 pt

    private static Paragraph P(double ratio, double lineHeight = double.NaN) => new()
    {
        LineSpacing = ratio, LineHeight = lineHeight, Inlines = { new Run { Text = "한글값", FontSize = 30 } },
    };

    private static RichEditor Editor(params Paragraph[] paragraphs)
    {
        var doc = new FlowDocument();
        foreach (var p in paragraphs) doc.Blocks.Add(p);
        return new RichEditor { Document = doc, PageSize = RichEditorPageSize.Continuous };
    }

    // The inked rows of the continuous view, 0 = the top of the document. Drawn 100 px down, so rows above it show.
    private static int[] ScreenRows(RichEditor ed, double regionTop = 0)
    {
        using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), W, H, 96);
        using (var ds = rt.CreateDrawingSession())
        {
            ds.Clear(Microsoft.UI.Colors.White);
            ds.Transform = Matrix3x2.CreateTranslation(0, 100);
            typeof(RichEditor).GetMethod("DrawDocument", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(ed, [ds, new Windows.Foundation.Rect(0, regionTop, W, H - 100 - regionTop)]);
        }
        return InkRows(rt).Select(y => y - 100).ToArray();
    }

    private static int[] InkRows(CanvasRenderTarget rt)
    {
        var px = rt.GetPixelColors();
        int w = (int)rt.SizeInPixels.Width, h = (int)rt.SizeInPixels.Height;
        return Enumerable.Range(0, h).Where(y => Enumerable.Range(0, w).Any(x => px[y * w + x].R < 128)).ToArray();
    }

    // At 100 % the ink starts 2 px above the box; a tighter line must not start higher, on screen or on paper.
    [Theory]
    [InlineData(0.9)]
    [InlineData(0.8)]
    [InlineData(0.5)]
    public void TheFirstLine_StartsWhereItDoesAt100Percent(double ratio)
    {
        var (full, tight, fullPrint, tightPrint) = UiThread.Run(() =>
        {
            RichEditor one = Editor(P(1.0)), ed = Editor(P(ratio));
            using var a = one.RenderPrintPage(0, 96);
            using var b = ed.RenderPrintPage(0, 96);
            return (ScreenRows(one), ScreenRows(ed), InkRows(a).Length, InkRows(b).Length);
        });
        Assert.True(full.Length > 30, "nothing was drawn"); // precondition
        Assert.Equal(full, tight);
        Assert.Equal(fullPrint, tightPrint);
    }

    // The same for a fixed height in pixels ("exactly"), which an HTML line-height or an RTF \sl states.
    [Fact]
    public void AFixedHeightSmallerThanTheText_IsNoDifferent()
    {
        var (full, tight) = UiThread.Run(() => (ScreenRows(Editor(P(1.0))), ScreenRows(Editor(P(double.NaN, 24)))));
        Assert.Equal(full, tight);
    }

    // Only the baseline moves: the lines and paragraphs stay as far apart as the spacing says, and nothing moves at
    // 100 % or more.
    [Theory]
    [InlineData(0.8, -2)]
    [InlineData(1.0, -2)]
    [InlineData(1.6, 17)]
    public void TheDistanceBetweenLines_IsTheSpacing(double ratio, int firstInk)
    {
        var (one, two, wrapped) = UiThread.Run(() =>
        {
            var soft = P(ratio);
            ((Run)soft.Inlines[0]).Text = "한글값\n한글값";
            return (ScreenRows(Editor(P(ratio))), ScreenRows(Editor(P(ratio), P(ratio))), ScreenRows(Editor(soft)));
        });
        Assert.InRange(one[0], firstInk - 1, firstInk + 1);
        Assert.InRange(two[^1] - one[^1], Px * ratio - 1, Px * ratio + 1);
        Assert.InRange(wrapped[^1] - one[^1], Px * ratio - 1, Px * ratio + 1);
    }

    // The glyphs now reach below their box, into the next strip a scroll brings in. That strip starts past the
    // paragraph's box, so the walk skipped the paragraph and left the bottom of its text out.
    [Fact]
    public void AStripBelowTheBox_StillDrawsTheTextThatReachesIntoIt()
    {
        var (whole, strip) = UiThread.Run(() =>
        {
            var ed = Editor(P(0.5), P(0.5), P(1.6));
            return (ScreenRows(ed), ScreenRows(ed, regionTop: 46)); // the second box ends at 40, its ink at 53
        });
        Assert.Equal(whole.Where(y => y >= 46), strip.Where(y => y >= 46));
    }
}
