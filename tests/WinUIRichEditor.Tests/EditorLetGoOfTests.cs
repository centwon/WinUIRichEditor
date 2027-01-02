using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using WinUIRichEditor.Controls;
using Xunit;

namespace WinUIRichEditor.Tests;

// An editor nobody uses any more is collected, and one in use is not (RichEditor.Listening.cs). One handler that holds the
// editor, on the canvas, the panel around it, the text input context or the trim timer, and every editor of a batch stayed:
// the collector leaves some of a batch as it is, so what is asked is that not every one does.
[Collection(UiTests.Collection)]
public class EditorLetGoOfTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static T Field<T>(object o, string f) => (T)o.GetType().GetField(f, NP)!.GetValue(o)!;
    private static object? Call(object o, string name, params object?[] args)
        => o.GetType().GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(o, args);

    private static readonly Lazy<Grid> Place = new(() =>
    {
        var grid = UiThread.Run(() => new Grid { Width = 300, Height = 200 });
        UiThread.Host(grid);
        return grid;
    });

    // (not on the UI thread: a finalizer may need it)
    private static Task Collect() => Task.Run(() => { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); });

    private static async Task<bool> OneIsLetGoOf(Func<Task<WeakReference>> useOne)
    {
        var editors = new List<WeakReference>();
        for (int round = 0; round < 6 && editors.TrueForAll(e => e.IsAlive); round++)
        {
            for (int i = 0; i < 4; i++) editors.Add(await useOne());
            for (int i = 0; i < 4 && editors.TrueForAll(e => e.IsAlive); i++) { await Task.Delay(60); await Collect(); }
        }
        return !editors.TrueForAll(e => e.IsAlive);
    }

    private static async Task WaitFor(Func<bool> done, string what)
    {
        for (int i = 0; i < 400 && !done(); i++) // ten seconds
        {
            if (UiThread.HostPresenter is { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized } p) p.Restore(activateWindow: false);
            await Task.Delay(25);
        }
        Assert.True(done(), what);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference NeverShown() => new(new RichEditor());

    [Fact]
    public void AnEditorNeverShown_IsLetGoOf() => UiThread.RunAsync(async () =>
        Assert.True(await OneIsLetGoOf(() => Task.FromResult(NeverShown()))));

    // Each kind of use leaves something behind: the focus the blink timer and the text input context, a menu its flyout,
    // a release of pictures the trim timer, a screen reader the automation peer.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> ShownAndUsed(Grid place)
    {
        var ed = new RichEditor();
        place.Children.Add(ed);
        await WaitFor(() => ed.IsLoaded && ed.DrawPasses > 0, "the editor was not drawn");
        ed.LoadHtml("<p>some text <b>in bold</b></p><table><tr><td>a</td></tr></table><ul><li>x</li></ul>");
        ed.Focus(FocusState.Programmatic);
        ed.SelectAll(); ed.ToggleBold(); ed.InsertText("typed"); ed.Undo();
        ed.ViewMode = RichEditorViewMode.Page;
        var menu = (MenuFlyout)Call(ed, "BuildContextMenuAt", new Windows.Foundation.Point(20, 20))!;
        Call(ed, "ShowContextFlyout", menu, new FlyoutShowOptions { Position = new(20, 20) });
        Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(ed);
        await Task.Delay(30);
        Call(ed, "TrimDevice");
        place.Children.Remove(ed);
        await WaitFor(() => !ed.IsLoaded, "the editor did not leave the window");
        return new(ed);
    }

    [Fact]
    public void AnEditorShownAndUsed_ThenTakenAway_IsLetGoOf()
    {
        var place = Place.Value;
        UiThread.RunAsync(async () => Assert.True(await OneIsLetGoOf(() => ShownAndUsed(place))));
    }

    // The window does not exist, so there is no dialog; the document that would have been printed was made and hooked up.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> Printed()
    {
        var ed = new RichEditor();
        Assert.False(await RichEditorPrintHelper.ShowPrintUIAsync(ed, 1));
        return new(ed);
    }

    [Fact]
    public void AnEditorThatWasPrinted_IsLetGoOf() => UiThread.RunAsync(async () => Assert.True(await OneIsLetGoOf(Printed)));

    // ---- the other side: nothing but the window, or a parent out of it, holds the editor, and that is enough ----

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference PutIn(Panel place)
    {
        var ed = new RichEditor();
        place.Children.Add(ed);
        return new(ed);
    }

    [Fact]
    public void AnEditorInTheWindow_GoesOnHearing_WithNobodyElseHoldingIt()
    {
        var place = Place.Value;
        UiThread.RunAsync(async () =>
        {
            var seen = PutIn(place);
            try
            {
                await WaitFor(() => ((RichEditor)seen.Target!).DrawPasses > 0, "the editor was not drawn");
                for (int i = 0; i < 6; i++) { await Task.Delay(60); await Collect(); }
                await Hears(seen);
            }
            finally { place.Children.Clear(); }
        });
    }

    [Fact]
    public void AnEditorInAPanelOutOfTheWindow_ComesBackAndHears()
    {
        var place = Place.Value;
        UiThread.RunAsync(async () =>
        {
            var tab = new Grid();
            var seen = PutIn(tab);
            try
            {
                for (int cycle = 0; cycle < 2; cycle++)
                {
                    place.Children.Add(tab);
                    await WaitFor(() => tab.IsLoaded, "the panel was not loaded");
                    await Hears(seen);
                    place.Children.Remove(tab);
                    await WaitFor(() => !tab.IsLoaded, "the panel did not leave the window");
                    for (int i = 0; i < 4; i++) { await Task.Delay(60); await Collect(); }
                }
                Assert.NotNull(seen.Target);
            }
            finally { place.Children.Clear(); }
            GC.KeepAlive(tab);
        });
    }

    // Drawing and the focus: the two a test can bring about through the real events.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task Hears(WeakReference seen)
    {
        var ed = Assert.IsType<RichEditor>(seen.Target);
        int drawn = ed.DrawPasses;
        Call(ed, "InvalidateCanvas");
        await WaitFor(() => ed.DrawPasses > drawn, "the canvas is not heard any more");
        Assert.True(ed.Focus(FocusState.Programmatic));
        await WaitFor(() => Field<bool>(ed, "_hasFocus"), "the focus is not heard");
    }

    // The trim comes two seconds after the pictures are released. An editor nobody holds by then used to have been kept by
    // its timer's handler; now the timer keeps it until the trim is done, and no longer.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> ReleasedItsPictures(Grid place)
    {
        var ed = new RichEditor();
        place.Children.Add(ed);
        await WaitFor(() => ed.DrawPasses > 0, "the editor was not drawn");
        Call(ed, "ScheduleDeviceTrim");
        place.Children.Remove(ed);
        return new(ed);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Trimmed(WeakReference editor) => editor.Target is RichEditor { DeviceTrims: > 0 };

    [Fact]
    public void AnEditorLetGoOf_StillHasItsDeviceTrimmed()
    {
        var place = Place.Value;
        UiThread.RunAsync(async () =>
        {
            var editor = await ReleasedItsPictures(place);
            for (int i = 0; i < 8; i++) { await Task.Delay(100); await Collect(); }
            await WaitFor(() => Trimmed(editor), "the device was not trimmed"); // (no collecting here: it may go right after)
        });
    }
}
