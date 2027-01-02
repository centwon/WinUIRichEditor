using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The place being read stays on screen across a zoom and a change of width (RichEditor.ReadingPlace.cs). The view
/// kept its offset, a number of pixels: zooming in the middle of a long document showed other pages.</summary>
[Collection(UiTests.Collection)]
public class ReadingPlaceTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    private static object? Call(RichEditor ed, string name, params object?[] args)
        => T.GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(ed, args);

    private static FlowDocument Lines(int n, int words = 40)
    {
        var doc = new FlowDocument();
        for (int i = 0; i < n; i++)
            doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = $"[{i}] " + string.Join(' ', Enumerable.Range(0, words).Select(w => $"w{w}")) } } });
        return doc;
    }

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { Width = 1000, Height = 600 });
        UiThread.Host(ed);
        return ed;
    });

    private static ScrollViewer Scroll(RichEditor ed) => (ScrollViewer)T.GetField("_scroll", NP)!.GetValue(ed)!;

    private static async Task Settle(RichEditor ed)
    {
        for (int i = 0; i < 3; i++) { await Task.Delay(15); ed.UpdateLayout(); }
    }

    // The editor afresh with `body`'s document of 300 paragraphs, the caret at the start of one and the focus as asked.
    private static void Reading(RichEditorViewMode mode, int caret, Func<RichEditor, Task> body, bool focus = false)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            ed.Width = 1000;
            ed.Height = 600;
            ed.SetZoom(1);
            ed.PageSize = mode == RichEditorViewMode.Page ? RichEditorPageSize.A4 : RichEditorPageSize.Continuous;
            ed.ViewMode = mode;
            ed.Document = Lines(300);
            await Settle(ed);
            foreach (var f in new[] { "_caret", "_selStart", "_selEnd" }) T.GetField(f, NP)!.SetValue(ed, new TextPointer((Paragraph)ed.Document!.Blocks[caret], 0));
            T.GetField("_hasFocus", NP)!.SetValue(ed, focus);
            try { await body(ed); }
            finally { T.GetField("_hasFocus", NP)!.SetValue(ed, false); }
        });
    }

    // The paragraph at the top of the window.
    private static int Top(RichEditor ed)
    {
        var doc = (Point)Call(ed, "ViewToDoc", new Point(200 * ed.Zoom, Scroll(ed).VerticalOffset + 1))!;
        return ed.Document!.Blocks.IndexOf(((TextPointer)Call(ed, "GetPositionFromPoint", doc)!).Paragraph!);
    }

    // (Cast as it is: the fields of a tuple are not to be found by name under AOT.)
    private static (double X, double Y, double Height, double LineTop, double LineBottom) CaretAt(RichEditor ed, object caret)
        => ((double, double, double, double, double))Call(ed, "CaretToDocPoint", caret)!;

    private static async Task ScrollTo(RichEditor ed, int paragraph)
    {
        double y = ((Point)Call(ed, "DocToView", new Point(0, CaretAt(ed, new TextPointer((Paragraph)ed.Document!.Blocks[paragraph], 0)).LineTop))!).Y;
        Scroll(ed).ChangeView(null, y + 4, null, disableAnimation: true);
        await Settle(ed);
        Assert.Equal(y + 4, Scroll(ed).VerticalOffset, 0);
        Assert.Equal(paragraph, Top(ed)); // precondition
    }

    [Theory]
    [InlineData(RichEditorViewMode.Page, 2.0)]
    [InlineData(RichEditorViewMode.Page, 0.6)]
    [InlineData(RichEditorViewMode.Continuous, 2.0)]
    [InlineData(RichEditorViewMode.Continuous, 0.6)]
    public void Zooming_KeepsThePlaceBeingRead(RichEditorViewMode mode, double zoom) => Reading(mode, 0, async ed =>
    {
        await ScrollTo(ed, 200);
        double was = Scroll(ed).VerticalOffset;
        ed.SetZoom(zoom);
        await Settle(ed);
        Assert.Equal(200, Top(ed));
        Assert.True(Math.Abs(Scroll(ed).VerticalOffset - was) > 500, "precondition: the same offset is another place");
        ed.SetZoom(1);
        await Settle(ed);
        Assert.Equal(200, Top(ed));
    });

    // In steps, as Ctrl+wheel does, several in one turn: the place is not read anew at each.
    [Fact]
    public void ZoomingInSteps_ComesBackToTheSamePlace() => Reading(RichEditorViewMode.Continuous, 0, async ed =>
    {
        // In the middle of a long paragraph: where its lines begin is another place at each width.
        ed.Document = Lines(30, words: 1500);
        await Settle(ed);
        await ScrollTo(ed, 20);
        Scroll(ed).ChangeView(null, Scroll(ed).VerticalOffset + 205, null, disableAnimation: true);
        await Settle(ed);
        double was = Scroll(ed).VerticalOffset;
        for (int i = 1; i <= 15; i++) { ed.SetZoom(1 + i * 0.1); if (i % 3 == 0) await Settle(ed); }
        Assert.Equal(20, Top(ed));
        for (int i = 14; i >= 0; i--) { ed.SetZoom(1 + i * 0.1); if (i % 4 == 0) await Settle(ed); }
        await Settle(ed);
        Assert.Equal(was, Scroll(ed).VerticalOffset, 1.5);
    });

    [Theory]
    [InlineData(RichEditorViewMode.Page)]
    [InlineData(RichEditorViewMode.Continuous)]
    public void AnotherWidth_KeepsThePlaceBeingRead(RichEditorViewMode mode) => Reading(mode, 0, async ed =>
    {
        await ScrollTo(ed, 200);
        foreach (double width in new[] { 600.0, 450, 300, 700, 1000 })
        {
            ed.Width = width;
            await Settle(ed);
            Assert.Equal(width, ed.ActualWidth, 0); // precondition
            Assert.Equal(200, Top(ed));
        }
    });

    // The caret's line, when it is on screen, is what is being read: it stays where it was.
    [Theory]
    [InlineData(RichEditorViewMode.Page)]
    [InlineData(RichEditorViewMode.Continuous)]
    public void Zooming_KeepsTheCaretsLineInPlace(RichEditorViewMode mode) => Reading(mode, 200, async ed =>
    {
        await ScrollTo(ed, 198);
        double OnScreen()
        {
            var caret = T.GetField("_caret", NP)!.GetValue(ed);
            return ((Point)Call(ed, "CaretToView", caret, CaretAt(ed, caret!))!).Y - Scroll(ed).VerticalOffset;
        }
        double before = OnScreen();
        Assert.InRange(before, 20, 500); // precondition
        ed.SetZoom(1.7);
        await Settle(ed);
        double after = OnScreen();
        Assert.True(Math.Abs(after - before) < 3, $"{before} -> {after}");
    }, focus: true);

    // Control: at the top there is nothing above to lose, and a file that is opened starts at its top.
    [Theory]
    [InlineData(RichEditorViewMode.Page)]
    [InlineData(RichEditorViewMode.Continuous)]
    public void ZoomingAtTheTop_StaysThere_AndAnOpenedFileStartsAtItsTop(RichEditorViewMode mode) => Reading(mode, 0, async ed =>
    {
        ed.SetZoom(2);
        await Settle(ed);
        Assert.Equal(0, Scroll(ed).VerticalOffset, 0);

        await ScrollTo(ed, 100);
        ed.SetZoom(1);
        ed.Document = Lines(300);
        await Settle(ed);
        Assert.Equal(0, Scroll(ed).VerticalOffset, 0);
    }, focus: true);

    // On another paper, which fit-to-width zooms to: with the caret of the document before still taken for this one's.
    [Fact]
    public void AFileOnAnotherPaper_StartsAtItsTop() => Reading(RichEditorViewMode.Page, 2, async ed =>
    {
        ed.FitToWidth();
        await Settle(ed);
        await ScrollTo(ed, 100);
        double zoom = ed.Zoom;
        var next = Lines(300);
        next.PageSetup = new PageSetup { PageSize = RichEditorPageSize.A5 };
        ed.Document = next;
        await Settle(ed);
        Assert.True(ed.Zoom > zoom, $"{zoom} -> {ed.Zoom}"); // precondition
        Assert.Equal(0, Scroll(ed).VerticalOffset, 0);
    });

    // Opened by a host's SizeChanged, while the place in the document before is still to be gone to, and by one that asks for
    // another paper.
    [Theory]
    [InlineData(RichEditorViewMode.Continuous, false)]
    [InlineData(RichEditorViewMode.Continuous, true)] // after the editor has seen to its own new width
    [InlineData(RichEditorViewMode.Page, false)]
    [InlineData(RichEditorViewMode.Page, true)]
    public void AFileOpenedWhileTheWindowChanges_StartsAtItsTop(RichEditorViewMode mode, bool after) => Reading(mode, 0, async ed =>
    {
        ed.FitToWidth();
        await Settle(ed);
        await ScrollTo(ed, 200);
        bool opened = false;
        void Open(object s, Microsoft.UI.Xaml.SizeChangedEventArgs e)
        {
            if (opened) return;
            opened = true;
            var next = Lines(300);
            if (mode == RichEditorViewMode.Page) next.PageSetup = new PageSetup { PageSize = RichEditorPageSize.A5 };
            ed.Document = next;
        }
        Microsoft.UI.Xaml.FrameworkElement changes = after ? Scroll(ed) : ed;
        changes.SizeChanged += Open;
        try
        {
            ed.Width = 500;
            await Settle(ed);
            Assert.True(opened);
            Assert.Equal(0, Scroll(ed).VerticalOffset, 0);
        }
        finally { changes.SizeChanged -= Open; }
    });

    // A caret sent somewhere in the turn of the zoom is what is to be seen.
    [Fact]
    public void ACaretSentSomewhereAfterTheZoom_IsShown() => Reading(RichEditorViewMode.Continuous, 0, async ed =>
    {
        await ScrollTo(ed, 200);
        ed.SetZoom(1.5);
        ed.FocusDocumentEnd();
        await Settle(ed);
        await Task.Delay(700); // the caret's own scroll is animated
        var caret = T.GetField("_caret", NP)!.GetValue(ed);
        var at = CaretAt(ed, caret!);
        double y = ((Point)Call(ed, "CaretToView", caret, at)!).Y, height = at.Height * ed.Zoom;
        Assert.InRange(y, Scroll(ed).VerticalOffset, Scroll(ed).VerticalOffset + 600 - height);
        Assert.Equal(299, ed.Document!.Blocks.IndexOf(((TextPointer)caret!).Paragraph!)); // precondition
    });
}
