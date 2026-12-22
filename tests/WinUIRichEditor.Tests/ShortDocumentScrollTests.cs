using System;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Upstream PR #129: its view made the editor as tall as the viewport with the editor's own 12 + 12 px margin
/// on top, so a document shorter than the window still scrolled by 24 px, and one opened after scrolling down came up
/// with its first line cut off. Here the continuous canvas is as tall as the content (not the viewport), so the path is
/// not there; this pins it, the way upstream's test does it.</summary>
[Collection(UiTests.Collection)]
public class ShortDocumentScrollTests
{
    private static FlowDocument Lines(int n)
    {
        var doc = new FlowDocument();
        for (int i = 0; i < n; i++) doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = $"line {i}" } } });
        return doc;
    }

    [Fact]
    public void AShortDocument_DoesNotScroll_EvenAfterALongOneWasScrolledDown()
    {
        var ed = UiThread.Run(() => new RichEditor
        {
            Document = Lines(120), PageSize = RichEditorPageSize.Continuous, Width = 700, Height = 400,
        });
        UiThread.Host(ed);
        var scroll = UiThread.Run(() => (ScrollViewer)typeof(RichEditor)
            .GetField("_scroll", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(ed)!);

        UiThread.RunAsync(async () =>
        {
            await Settle(ed);
            scroll.ChangeView(null, 100_000, null, disableAnimation: true);
            await Settle(ed);
            Assert.True(scroll.VerticalOffset > 400, $"setup: scrolled down, got {scroll.VerticalOffset}");

            ed.Document = Lines(2);
            await Settle(ed);
            Assert.Equal(0, scroll.ScrollableHeight, 3);
            Assert.Equal(0, scroll.VerticalOffset, 3);
        });
    }

    // The caret starts at the top of a document just opened, and the view stayed where the previous one had been scrolled
    // to: the file came up in its middle. Undo swaps the document too, and must not move the view to the top.
    [Fact]
    public void ADocumentJustOpened_IsShownFromItsTop_AndUndoIsNot()
    {
        var ed = UiThread.Run(() => new RichEditor
        {
            Document = Lines(120), PageSize = RichEditorPageSize.Continuous, Width = 700, Height = 400,
        });
        UiThread.Host(ed);
        var scroll = UiThread.Run(() => (ScrollViewer)typeof(RichEditor)
            .GetField("_scroll", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(ed)!);

        UiThread.RunAsync(async () =>
        {
            foreach (var open in new Action[] { () => ed.Document = Lines(110), () => ed.LoadHtml(string.Concat(System.Linq.Enumerable.Repeat("<p>x</p>", 100))) })
            {
                await Settle(ed);
                scroll.ChangeView(null, 900, null, disableAnimation: true);
                await Settle(ed);
                Assert.True(scroll.VerticalOffset > 400, $"setup: scrolled down, got {scroll.VerticalOffset}");
                open();
                await Settle(ed);
                Assert.Equal(0, scroll.VerticalOffset, 3);
            }

            ed.FocusDocumentEnd();
            ed.InsertText("typed");
            await Settle(ed);
            await Task.Delay(400); // the caret's own scroll is animated
            Assert.True(scroll.VerticalOffset > 400, $"setup: at the end, got {scroll.VerticalOffset}");
            ed.Undo();
            await Settle(ed);
            await Task.Delay(400);
            Assert.True(scroll.VerticalOffset > 400, $"undo went to the top: {scroll.VerticalOffset}");
        });
    }

    private static async Task Settle(RichEditor ed)
    {
        for (int i = 0; i < 5; i++)
        {
            ed.UpdateLayout();
            await Task.Delay(30);
        }
    }
}
