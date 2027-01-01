using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The first layout of an editor runs before the width of its view is known, with the canvas as wide as an A4
/// page's text. That asked a narrow editor's scroller for scroll bars it never used again, and they were more than half of
/// what the editor held. They come when there is something to scroll; everything about the layout stays as it was.</summary>
[Collection(UiTests.Collection)]
public class FirstLayoutScrollBarTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static T Field<T>(RichEditor ed, string f) => (T)typeof(RichEditor).GetField(f, NP)!.GetValue(ed)!;

    private static FlowDocument Lines(int n)
    {
        var d = new FlowDocument();
        for (int i = 0; i < n; i++) d.Blocks.Add(new Paragraph { Inlines = { new Run { Text = $"{i} field trip notice" } } });
        return d;
    }

    // The scroll bars the scroller has built: one that was never shown has nothing in it.
    private static int Bars(DependencyObject at)
    {
        int n = VisualTreeHelper.GetChildrenCount(at);
        if (at is ScrollBar) return n > 0 ? 1 : 0;
        return Enumerable.Range(0, n).Sum(i => Bars(VisualTreeHelper.GetChild(at, i)));
    }

    // Loaded, laid out, and the relayout its first size asks for done.
    private static async Task Rest(FrameworkElement at)
    {
        for (int i = 0; i < 6; i++) { at.UpdateLayout(); await Task.Delay(30); }
    }

    private static RichEditor Small(int lines) => new() { Document = Lines(lines), Width = 98, Height = 150 };

    private static void Hosted(Func<(RichEditor Editor, FrameworkElement Root)> make, Func<RichEditor, FrameworkElement, Task> body)
    {
        var (ed, root) = UiThread.Run(make);
        if (UiThread.Run(() => root.Visibility == Visibility.Visible)) UiThread.Host(root);
        else UiThread.Host(UiThread.Run(() => { var g = new Grid(); g.Children.Add(root); return g; }));
        UiThread.RunAsync(async () =>
        {
            try { await Rest(root); await body(ed, root); }
            finally { root.Visibility = Visibility.Collapsed; }
        });
    }

    [Fact]
    public void AnEditorThatShowsAllOfItsText_BuildsNoScrollBar() => Hosted(() => { var e = Small(1); return (e, e); }, async (ed, _) =>
    {
        Assert.Equal(98, Field<Microsoft.Graphics.Canvas.UI.Xaml.CanvasVirtualControl>(ed, "_canvas").Width, 1); // laid out for its view
        Assert.Equal(0, Bars(ed));

        ed.Document = Lines(40); // Control: and one that has more builds the bar it needs, and scrolls
        await Rest(ed);
        Assert.Equal(1, Bars(ed));
        ed.FocusDocumentEnd();
        for (int i = 0; i < 40 && Field<ScrollViewer>(ed, "_scroll").VerticalOffset < 100; i++) await Task.Delay(50);
        Assert.True(Field<ScrollViewer>(ed, "_scroll").VerticalOffset > 100);
    });

    [Fact]
    public void AnEditorAsTallAsItsText_BuildsNone() => Hosted(() =>
    {
        var e = new RichEditor { Document = Lines(4) };
        var panel = new StackPanel { Width = 98, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Children = { e } };
        return (e, panel);
    }, (ed, _) =>
    {
        Assert.True(ed.ActualHeight > 120, $"{ed.ActualHeight}"); // Control: the lines wrapped after the first layout, and it grew for them
        Assert.Equal(0, Bars(ed));
        return Task.CompletedTask;
    });

    [Fact]
    public void AReadOnlyEditor_BuildsNone() => Hosted(() => { var e = Small(1); e.IsReadOnly = true; return (e, e); }, (ed, _) =>
    {
        Assert.Equal(0, Bars(ed));
        return Task.CompletedTask;
    });

    // Written in while it was not shown: its size does not change when it is, so nothing but the edit itself lays it out.
    [Fact]
    public void HiddenAndShownAgain_TheViewIsAsItWouldBe() => Hosted(() => { var e = Small(1); return (e, e); }, async (ed, _) =>
    {
        var canvas = Field<Microsoft.Graphics.Canvas.UI.Xaml.CanvasVirtualControl>(ed, "_canvas");
        double before = canvas.ActualHeight;
        ed.Visibility = Visibility.Collapsed;
        await Rest(ed);
        ed.InsertText("hidden ones ");
        await Rest(ed);
        ed.Visibility = Visibility.Visible;
        await Rest(ed);
        Assert.Equal(98, canvas.ActualWidth, 1);
        Assert.True(canvas.ActualHeight > before);
        Assert.Equal(0, Bars(ed));
    });

    [Fact]
    public void HiddenFromTheStart_ThenShown() => Hosted(() => { var e = Small(40); e.Visibility = Visibility.Collapsed; return (e, e); }, async (ed, _) =>
    {
        ed.Visibility = Visibility.Visible;
        await Rest(ed);
        Assert.Equal(98, Field<Microsoft.Graphics.Canvas.UI.Xaml.CanvasVirtualControl>(ed, "_canvas").ActualWidth, 1);
        Assert.Equal(1, Bars(ed)); // the one its forty lines need
        Assert.True(Field<ScrollViewer>(ed, "_scroll").ScrollableHeight > 100);
    });

    // A parent that leaves the width to the editor gets the width of an A4 page's text, which is what the canvas stands at
    // in the first layout. A canvas of no size then would have saved the bars too, and lost this.
    [Theory]
    [InlineData(0)]
    [InlineData(300)]
    public void WhereItsParentLeavesItTheWidth_ItIsAsWideAsAPagesText(double minWidth) => Hosted(() =>
    {
        var e = new RichEditor { Document = Lines(1), MinWidth = minWidth };
        return (e, new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, Children = { e } });
    }, (ed, _) =>
    {
        Assert.Equal(RichEditor.A4ContentWidth, ed.ActualWidth, 1);
        return Task.CompletedTask;
    });

    // Page view in a view narrower than the paper needs both, from the start.
    [Fact]
    public void APageWiderThanTheView_ScrollsBothWays() => Hosted(() =>
    {
        var e = Small(40);
        e.PageSize = RichEditorPageSize.A4;
        e.ViewMode = RichEditorViewMode.Page;
        return (e, e);
    }, (ed, _) =>
    {
        var scroll = Field<ScrollViewer>(ed, "_scroll");
        Assert.True(scroll.ScrollableWidth > 600 && scroll.ScrollableHeight > 600, $"{scroll.ScrollableWidth} {scroll.ScrollableHeight}");
        Assert.Equal(2, Bars(ed));
        Assert.Equal((Visibility.Visible, Visibility.Visible), (scroll.ComputedHorizontalScrollBarVisibility, scroll.ComputedVerticalScrollBarVisibility));
        return Task.CompletedTask;
    });

    // A caret put at the end as the editor loads, before its first size is answered: the view goes there.
    [Fact]
    public void AScrollAskedForAsItLoads_IsNotLost() => Hosted(() => { var e = Small(40); e.Loaded += (_, _) => e.FocusDocumentEnd(); return (e, e); }, async (ed, _) =>
    {
        var scroll = Field<ScrollViewer>(ed, "_scroll");
        for (int i = 0; i < 40 && scroll.VerticalOffset < 100; i++) await Task.Delay(50);
        Assert.True(scroll.VerticalOffset > 100, $"{scroll.VerticalOffset}");
    });
}
