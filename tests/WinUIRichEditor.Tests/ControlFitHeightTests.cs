using System;
using System.Linq;
using WinUIRichEditor.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Height follows the content (2026-11-08): no
/// property — like WPF's TextBox, an editor given unbounded height (a StackPanel) is as tall as its text, and with
/// MaxHeight it grows up to that and then its own ScrollViewer scrolls. Upstream's FitHeightTests is the same check with
/// the host's scroller (Avalonia's editor does not scroll itself).</summary>
[Collection(UiTests.Collection)]
public class ControlFitHeightTests
{
    private static string Paras(int n) => string.Concat(Enumerable.Range(1, n).Select(i => $"<p>line {i}</p>"));

    // Layout passes and the SizeChanged-driven relayout they trigger; a few rounds settle it.
    private static void Settle(FrameworkElement root)
    {
        for (int i = 0; i < 6; i++)
        {
            UiThread.Run(root.UpdateLayout);
            System.Threading.Thread.Sleep(30);
        }
    }

    private static ScrollViewer InnerScroller(RichEditor ed) => (ScrollViewer)ed.Content;

    [Fact]
    public void InAStackPanel_TheEditorIsAsTallAsItsText_AndGrowsWithIt()
    {
        RichEditor ed = null!;
        StackPanel panel = null!;
        UiThread.Run(() =>
        {
            ed = new RichEditor();
            ed.LoadHtml(Paras(2));
            panel = new StackPanel { Width = 600, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
            panel.Children.Add(ed);
        });
        UiThread.Host(panel);
        Settle(panel);

        double two = UiThread.Run(() => ed.ActualHeight);
        Assert.InRange(two, 20, 200); // two lines

        UiThread.Run(() => ed.LoadHtml(Paras(10)));
        Settle(panel);
        double ten = UiThread.Run(() => ed.ActualHeight);
        Assert.True(ten - two > 100, $"10 lines {ten} vs 2 lines {two}"); // eight more lines (both controls keep 40 px under the text)
        Assert.Equal(0, UiThread.Run(() => InnerScroller(ed).ScrollableHeight), 1); // nothing to scroll: it grew instead
        UiThread.Run(() => panel.Visibility = Visibility.Collapsed);
    }

    // Found 2026-11-08: grown past a host page's viewport, the editor only scrolled its own (empty) scroller,
    // so the caret at the end of the text went off-screen; upstream's BringIntoView reached the host's.
    [Fact]
    public void GrownPastTheHostsViewport_TheHostScrollsToTheCaret()
    {
        RichEditor ed = null!;
        ScrollViewer outer = null!;
        UiThread.Run(() =>
        {
            ed = new RichEditor();
            ed.LoadHtml(Paras(40));
            var panel = new StackPanel();
            panel.Children.Add(ed);
            outer = new ScrollViewer
            {
                Content = panel, Width = 600, Height = 300,
                VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
            };
        });
        UiThread.Host(outer);
        Settle(outer);
        Assert.Equal(0, UiThread.Run(() => outer.VerticalOffset), 1);

        UiThread.Run(ed.FocusDocumentEnd);
        Settle(outer);
        double offset = UiThread.Run(() => outer.VerticalOffset);
        double height = UiThread.Run(() => ed.ActualHeight);
        Assert.True(offset > height - 300 - 100, $"host offset {offset}, editor {height}"); // scrolled to the end
        UiThread.Run(() => outer.Visibility = Visibility.Collapsed);
    }

    // The framework queues each request to the host and works them off later, at a cost that grows faster than their
    // number: 2,000 made in one go held every frame of the window back for twenty seconds (measured 2026-12-26). A host
    // typing in a loop did that, and one undoing in a loop once an undo asked as well: a test class that undoes thousands
    // of steps froze the window for the classes after it. However many edits come in one go, the host is asked once.
    [Fact]
    public void ManyEditsInOneGo_AskTheHostOnce()
    {
        RichEditor ed = null!;
        StackPanel panel = null!;
        int asked = 0;
        UiThread.Run(() =>
        {
            ed = new RichEditor();
            ed.LoadHtml(Paras(3));
            panel = new StackPanel { Width = 600, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
            panel.Children.Add(ed);
            panel.BringIntoViewRequested += (_, _) => asked++;
        });
        UiThread.Host(panel);
        Settle(panel);
        Assert.Equal(0, UiThread.Run(() => InnerScroller(ed).ScrollableHeight), 1); // precondition: the editor shows all of its text

        // The requests that reached the host by the time the window is drawing again: while the framework works a
        // queue of them off it draws nothing, and none has reached the host yet.
        int Asked()
        {
            int n = 0;
            UiThread.RunAsync(async () =>
            {
                int frames = 0;
                EventHandler<object> onFrame = (_, _) => frames++;
                Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += onFrame;
                try { for (int i = 0; i < 900 && frames < 10; i++) await System.Threading.Tasks.Task.Delay(50); }
                finally { Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= onFrame; }
                await System.Threading.Tasks.Task.Delay(300);
                n = asked;
                asked = 0;
            });
            return n;
        }

        UiThread.Run(ed.FocusDocumentEnd);
        Assert.InRange(Asked(), 1, 2); // precondition: an edit does ask the host

        UiThread.Run(() => { for (int i = 0; i < 300; i++) ed.InsertText("y"); });
        Assert.InRange(Asked(), 1, 2);

        UiThread.Run(() => { for (int i = 0; i < 150; i++) { ed.Undo(); ed.Redo(); } });
        Assert.InRange(Asked(), 1, 2);
        UiThread.Run(() => panel.Visibility = Visibility.Collapsed);
    }

    // And for the place the last of them named: the first would leave the host showing where the caret no longer is.
    [Fact]
    public void SeveralEditsInOneGo_TheHostShowsThePlaceOfTheLast()
    {
        RichEditor ed = null!;
        ScrollViewer outer = null!;
        UiThread.Run(() =>
        {
            ed = new RichEditor();
            ed.LoadHtml(Paras(40));
            var panel = new StackPanel();
            panel.Children.Add(ed);
            outer = new ScrollViewer
            {
                Content = panel, Width = 600, Height = 300,
                VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left,
            };
        });
        UiThread.Host(outer);
        Settle(outer);
        Assert.Equal(0, UiThread.Run(() => outer.VerticalOffset), 1);

        UiThread.Run(() => { ed.InsertText("a"); ed.FocusDocumentEnd(); }); // at the top, then at the end
        for (int i = 0; i < 40 && UiThread.Run(() => outer.VerticalOffset) < 100; i++) Settle(outer);
        double offset = UiThread.Run(() => outer.VerticalOffset);
        double height = UiThread.Run(() => ed.ActualHeight);
        Assert.True(offset > height - 300 - 100, $"host offset {offset}, editor {height}");
        UiThread.Run(() => outer.Visibility = Visibility.Collapsed);
    }

    [Fact]
    public void WithMaxHeight_TheEditorGrowsToTheCap_ThenScrollsItself()
    {
        RichEditor ed = null!;
        StackPanel panel = null!;
        UiThread.Run(() =>
        {
            ed = new RichEditor { MaxHeight = 200 };
            ed.LoadHtml(Paras(2));
            panel = new StackPanel { Width = 600, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
            panel.Children.Add(ed);
        });
        UiThread.Host(panel);
        Settle(panel);

        double shortH = UiThread.Run(() => ed.ActualHeight);
        Assert.True(shortH < 200, $"short text: {shortH}");

        UiThread.Run(() => ed.LoadHtml(Paras(40)));
        Settle(panel);
        Assert.Equal(200, UiThread.Run(() => ed.ActualHeight), 1);
        Assert.True(UiThread.Run(() => InnerScroller(ed).ScrollableHeight) > 100);
        UiThread.Run(() => panel.Visibility = Visibility.Collapsed);
    }
}
