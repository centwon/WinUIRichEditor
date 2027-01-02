using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.Graphics.Canvas;
using Windows.Foundation;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>On a page the text fills the room between the page's margins. The 20 after it and the 10 before it that keep it
/// off the edges of a view without paper were taken off that room too: every line ended 30 before the right margin, and a
/// file from Word broke its lines earlier than it was written (AvaloniaRichEditor #147).</summary>
[Collection(UiTests.Collection)]
public class PageMarginDrawTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);
    private static readonly PageMargins Margins = new(30, 15, 20, 15); // mm, the sides apart to tell them from each other

    public enum Surface { PageView, Print, PrintFromContinuous }

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { ViewMode = RichEditorViewMode.Page, Width = 1000, Height = 600 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static object? Call(RichEditor ed, string name, params object?[] args)
        => T.GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(ed, args);

    // `body` gets the editor laid out with the blocks on the paper of the surface.
    private static void With(Surface surface, PageMargins margins, Block[] blocks, Action<RichEditor> body)
    {
        var ed = Shared.Value; // outside Run: hosting it waits on the UI thread
        UiThread.Run(() =>
        {
            var doc = new FlowDocument();
            doc.Blocks.Clear();
            foreach (var b in blocks) doc.Blocks.Add(b);
            ed.Document = doc;
            ed.PageSize = surface == Surface.PrintFromContinuous ? RichEditorPageSize.Continuous : RichEditorPageSize.A4;
            ed.PageMargin = margins;
            Call(ed, "RelayoutToViewport");
            body(ed);
        });
    }

    // The first and the last column with anything drawn, from the paper's left edge, over the first page's top.
    private static (int From, int To) Drawn(RichEditor ed, Surface surface)
    {
        const int H = 420;
        int paper = 0, top = 10;
        CanvasRenderTarget rt;
        if (surface == Surface.PageView)
        {
            rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 1400, H, 96);
            using (var ds = rt.CreateDrawingSession()) Call(ed, "DrawDocument", ds, new Rect(0, 0, 1400, H));
            paper = (int)(double)T.GetProperty("PageDeskX", NP)!.GetValue(ed)!;
            top += (int)RichEditor.PageGap;
        }
        else rt = ed.RenderPrintPage(0);
        using (rt)
        {
            var px = rt.GetPixelBytes();
            int w = (int)rt.SizeInPixels.Width;
            var columns = Enumerable.Range(paper + 2, (int)ed.PaperWidth - 4).Where(x => Enumerable.Range(top, H - top).Any(y => px[(y * w + x) * 4] < 225)).ToArray();
            Assert.True(columns.Length > 0, "nothing drawn");
            return (columns[0] - paper, columns[^1] + 1 - paper);
        }
    }

    // A line of text longer than the paper ran on over the right margin and off the sheet, and a footer over the page's number.
    [Fact]
    public void ALongHeaderAndFooter_EndAtTheMargin_AndBeforeThePagesNumber() => With(Surface.Print, Margins, new Block[] { new Paragraph() }, ed =>
    {
        string line = string.Join(' ', Enumerable.Range(0, 60).Select(i => $"word{i}"));
        // The columns with anything drawn in the top or the bottom margin.
        int[] Columns(bool top)
        {
            using var rt = ed.RenderPrintPage(0);
            var px = rt.GetPixelBytes();
            int w = (int)rt.SizeInPixels.Width, h = (int)rt.SizeInPixels.Height;
            var (from, to) = top ? (0, (int)ed.PagePadTop - 2) : (h - (int)ed.PagePadBottom + 2, h);
            return Enumerable.Range(0, w).Where(x => Enumerable.Range(from, to - from).Any(y => px[(y * w + x) * 4] < 225)).ToArray();
        }
        double left = ed.PagePadLeft, right = ed.PaperWidth - ed.PagePadRight;
        try
        {
            ed.ShowPageNumbers = true;
            int number = Columns(top: false)[0];
            Assert.InRange(number, right - 60, right - 5); // precondition
            ed.PageHeader = ed.PageFooter = line;
            var header = Columns(top: true);
            Assert.InRange(header[0], left - 1, left + 4);
            Assert.InRange(header[^1], right - 20, right + 1);
            var footer = Columns(top: false);
            Assert.InRange(footer[0], left - 1, left + 4);
            Assert.InRange(footer.Last(x => x < number), number - 32, number - 8);
            Assert.InRange(footer[^1], right - 5, right + 1);

            ed.ShowPageNumbers = false; // the whole room without one
            Assert.InRange(Columns(top: false)[^1], right - 20, right + 1);

            ed.PageHeader = ed.PageFooter = "short"; // Control: one that fits is not touched
            Assert.InRange(Columns(top: true)[^1], left + 15, left + 60);
        }
        finally { ed.ShowPageNumbers = false; ed.PageHeader = ed.PageFooter = null; }
    });

    private static void AssertBetweenTheMargins(RichEditor ed, (int From, int To) drawn)
    {
        Assert.InRange(drawn.From, ed.PagePadLeft - 1.5, ed.PagePadLeft + 1.5);
        Assert.InRange(drawn.To, ed.PaperWidth - ed.PagePadRight - 1.5, ed.PaperWidth - ed.PagePadRight + 1.5);
    }

    [Theory]
    [InlineData(Surface.PageView)]
    [InlineData(Surface.Print)]
    [InlineData(Surface.PrintFromContinuous)]
    public void TheLinesAndADivider_GoFromMarginToMargin(Surface surface)
    {
        // A paragraph's fill is as wide as its lines.
        foreach (bool divider in new[] { false, true })
            With(surface, Margins, [new Paragraph(), divider ? new DividerBlock() : new Paragraph { Background = Microsoft.UI.Colors.Navy, Inlines = { new Run { Text = "a" } } }, new Paragraph()],
                ed => AssertBetweenTheMargins(ed, Drawn(ed, surface)));
    }

    [Theory]
    [InlineData(Surface.PageView)]
    [InlineData(Surface.Print)]
    public void ANewTable_GoesFromMarginToMargin(Surface surface) => With(surface, Margins, [new Paragraph()], ed =>
    {
        ed.InsertTable(2, 3);
        Call(ed, "RelayoutToViewport");
        AssertBetweenTheMargins(ed, Drawn(ed, surface));
    });

    // It stands beside the text, so on paper it is in the margin; one too narrow for it has it at the paper's edge.
    [Theory]
    [InlineData(Surface.PageView, 30)]
    [InlineData(Surface.Print, 30)]
    [InlineData(Surface.PrintFromContinuous, 30)]
    [InlineData(Surface.PageView, 1)]
    [InlineData(Surface.Print, 1)]
    public void AQuotesBar_IsNotCutOff(Surface surface, double left) => With(surface, Margins with { Left = left },
        [new Paragraph(), new Paragraph { IsQuote = true }, new Paragraph()], ed =>
    {
        var (from, to) = Drawn(ed, surface);
        double at = Math.Max(0, ed.PagePadLeft - 10);
        Assert.InRange(from, at - 1.5, Math.Max(at, 2) + 1.5); // the paper's own outline is not looked at
        Assert.InRange(to, at + 3 - 1.5, at + 3 + 1.5);
    });

    // A table and a picture have the room of a line. Without paper all of them are as before.
    [Fact]
    public void ALineATableAndAPicture_AreAsWideAsTheRoomBetweenTheMargins()
    {
        foreach (var surface in new[] { Surface.PageView, Surface.PrintFromContinuous })
        {
            var p = new Paragraph { Inlines = { new Run { Text = "a" } } };
            var picture = new ImageBlock { Width = 3000, Height = 30 };
            With(surface, Margins, [p, picture], ed =>
            {
                double view = (double)T.GetField("_layoutWidth", NP)!.GetValue(ed)!, between = ed.PaperWidth - ed.PagePadLeft - ed.PagePadRight;
                bool paper = surface == Surface.PageView;
                Assert.Equal(paper ? between : view - 30, (double)Call(ed, "ParagraphWrapWidth", p)!, 3);
                Assert.Equal(paper ? between : view - 20, (double)Call(ed, "TableDrawRoom")!, 3);
                Assert.Equal(paper ? between : view - 40, (((double, double))Call(ed, "FitBlockPicture", 3000.0, 30.0, picture)!).Item1, 3);
            });
        }
    }
}
