using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Windows.System;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The find bar on its own (RichEditorFindBar): an editor and a toolbar put together by a host had the Find button's
/// place and the Ctrl+F key, and nothing to answer either.</summary>
[Collection(UiTests.Collection)]
public class FindBarControlTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static T Field<T>(object o, string name) where T : class => (T)o.GetType().GetField(name, NP)!.GetValue(o)!;

    private static RichEditor Editor(string text = "one two one")
        => new() { Document = new FlowDocument { Blocks = { new Paragraph { Inlines = { new Run { Text = text } } } } } };

    private static Visibility FindButton(RichEditorToolbar tb) => Field<Button>(tb, "_findBtn").Visibility;

    private static Visibility ReplaceRow(RichEditorFindBar bar) => Field<Grid>(bar, "_replaceRow").Visibility;

    [Fact]
    public void WithABar_TheEditorsKeysAndTheToolbarsButton_OpenIt() => UiThread.Run(() =>
    {
        var ed = Editor();
        var tb = new RichEditorToolbar { Target = ed, ToolbarLevel = ToolbarLevel.Maximum };
        Assert.Equal(Visibility.Collapsed, FindButton(tb)); // control: nothing answers it
        ed.HandleKeyDown(VirtualKey.F, shift: false, ctrl: true, alt: false);

        var bar = new RichEditorFindBar { Target = ed };
        Assert.Equal(Visibility.Visible, FindButton(tb));
        Assert.False(bar.IsOpen);
        Assert.True(ed.HandleKeyDown(VirtualKey.F, shift: false, ctrl: true, alt: false));
        Assert.True(bar.IsOpen);
        Assert.Equal(Visibility.Collapsed, ReplaceRow(bar));
        Assert.True(ed.HandleKeyDown(VirtualKey.H, shift: false, ctrl: true, alt: false));
        Assert.Equal(Visibility.Visible, ReplaceRow(bar));

        Field<TextBox>(bar, "_findBox").Text = "one";
        Assert.True(bar.FindBoxKey(VirtualKey.Enter, shift: false));
        Assert.Equal((1, 2), ed.FindMatchPosition());
        Field<TextBox>(bar, "_replaceBox").Text = "1";
        Assert.True(bar.ReplaceBoxKey(VirtualKey.Enter, shift: false));
        Assert.Equal("1 two one", ed.GetPlainText());

        Assert.True(bar.FindBarKey(VirtualKey.Escape, shift: false));
        Assert.False(bar.IsOpen);
        Assert.Null(ed.FindHighlightQuery);
    });

    [Fact]
    public void AnotherTarget_ClosesTheBar_AndLetsGoOfTheFirst() => UiThread.Run(() =>
    {
        var (a, b) = (Editor(), Editor());
        var tbA = new RichEditorToolbar { Target = a, ToolbarLevel = ToolbarLevel.Maximum };
        var holder = new Border { Tag = a };
        var bar = new RichEditorFindBar();
        bar.Open(false); // without an editor there is nothing to search
        bar.Close();
        Assert.False(bar.IsOpen);

        bar.SetBinding(RichEditorFindBar.TargetProperty, new Binding { Source = holder, Path = new PropertyPath("Tag"), Mode = BindingMode.OneWay });
        Assert.Same(a, bar.Target);
        bar.Open(false);
        a.SetFindHighlight("one", false);
        Assert.True(bar.IsOpen);

        holder.Tag = b;
        Assert.Same(b, bar.Target);
        Assert.False(bar.IsOpen);
        Assert.Null(a.FindHighlightQuery);
        Assert.Equal(Visibility.Collapsed, FindButton(tbA));
        a.HandleKeyDown(VirtualKey.F, shift: false, ctrl: true, alt: false);
        Assert.False(bar.IsOpen);
        int Listeners(RichEditor ed, string name) => (typeof(RichEditor).GetField(name, NP)!.GetValue(ed) as Delegate)?.GetInvocationList().Length ?? 0;
        Assert.Equal((1, 0), (Listeners(a, "StatusChanged"), Listeners(a, "_findRequested"))); // the toolbar's own
        b.HandleKeyDown(VirtualKey.F, shift: false, ctrl: true, alt: false);
        Assert.True(bar.IsOpen);
    });

    [Fact]
    public void AViewer_CanBeSearched_AndNothingInItReplaced() => UiThread.Run(() =>
    {
        var ed = Editor();
        var bar = new RichEditorFindBar { Target = ed };
        bar.Open(withReplace: true);
        Assert.Equal(Visibility.Visible, ReplaceRow(bar)); // control
        ed.IsReadOnly = true;
        Assert.Equal(Visibility.Collapsed, ReplaceRow(bar));
        bar.Close();
        bar.Open(withReplace: true);
        Assert.True(bar.IsOpen);
        Assert.Equal(Visibility.Collapsed, ReplaceRow(bar));
        Field<TextBox>(bar, "_findBox").Text = "one";
        Field<TextBox>(bar, "_replaceBox").Text = "1";
        Assert.True(bar.ReplaceBoxKey(VirtualKey.Enter, shift: false));
        Assert.Equal("one two one", ed.GetPlainText());
        Assert.False(bar.FindBarKey(VirtualKey.H, shift: false, ctrl: true));
        ed.AllowFindReplace = false;
        Assert.False(bar.IsOpen);
    });

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 100 && !done(); i++) await Task.Delay(20);
        Assert.True(done());
        await Task.Delay(40); // the event comes after what it is about
    }

    [Fact]
    public void OffTheScreen_ItAnswersNothing_AndBackOnItKnowsWhatChanged()
    {
        var (ed, bar) = UiThread.Run(() => { var editor = Editor(); return (editor, new RichEditorFindBar { Target = editor }); });
        var place = UiThread.Run(() => new Border { Child = bar });
        UiThread.Host(place);
        UiThread.RunAsync(async () =>
        {
            var tb = new RichEditorToolbar { Target = ed, ToolbarLevel = ToolbarLevel.Maximum };
            // (The button is waited for, not IsLoaded: Loaded and Unloaded can come a moment after that.)
            await Until(() => bar.IsLoaded && FindButton(tb) == Visibility.Visible); // control
            place.Child = null;
            await Until(() => FindButton(tb) == Visibility.Collapsed);
            place.Child = bar;
            await Until(() => FindButton(tb) == Visibility.Visible);
            place.Child = null;
            await Until(() => FindButton(tb) == Visibility.Collapsed);
        });
        // (An open one cannot be shown here: this process has no styles for a text box, and adding one to the window fails.)
        UiThread.Run(() =>
        {
            string was = RichEditorLocalization.Language;
            try
            {
                bar.Connect();
                bar.Open(withReplace: true);
                Assert.Equal(Visibility.Visible, ReplaceRow(bar)); // control
                bar.Disconnect();
                RichEditorLocalization.Language = was == "es" ? "en" : "es";
                ed.IsReadOnly = true;
                bar.Connect();
                Assert.Equal(RichEditorLocalization.GetString("Find"), Field<TextBox>(bar, "_findBox").PlaceholderText);
                Assert.Equal(Visibility.Collapsed, ReplaceRow(bar));
            }
            finally { RichEditorLocalization.Language = was; bar.Disconnect(); }
        });
    }

    [Fact]
    public void ItOpensWithWhatWasLastLookedFor_AndNotWhereFindIsOff() => UiThread.Run(() =>
    {
        var ed = Editor();
        var bar = new RichEditorFindBar { Target = ed };
        ed.FindNext("two", matchCase: false);
        bar.Open(withReplace: false);
        Assert.Equal("two", Field<TextBox>(bar, "_findBox").Text);
        ed.AllowFindReplace = false;
        Assert.False(bar.IsOpen);
        bar.Open(withReplace: false);
        Assert.False(bar.IsOpen);
        Assert.False(bar.IsTabStop); // its boxes and buttons are
    });

    // What the editor holds is not the bar: one never shown is never unloaded, and stayed for as long as the editor did.
    [Fact]
    public void ABarNeverShown_IsLetGoOf() => UiThread.RunAsync(async () =>
    {
        var ed = Editor();
        var bars = new List<WeakReference>();
        for (int round = 0; round < 6 && bars.TrueForAll(b => b.IsAlive); round++)
        {
            for (int i = 0; i < 6; i++) bars.Add(NeverShown(ed));
            await Task.Delay(50);
            await Task.Run(() => { GC.Collect(); GC.WaitForPendingFinalizers(); }); // (not here: a finalizer may need this thread)
        }
        Assert.Contains(bars, b => !b.IsAlive);
        GC.KeepAlive(ed);
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference NeverShown(RichEditor ed) => new(new RichEditorFindBar { Target = ed });

    // With the view's bar turned off and no other, the button opened nothing.
    [Fact]
    public void AViewWithoutItsBar_HasAFindButtonOnlyForTheHosts() => UiThread.Run(() =>
    {
        var view = new RichEditorView { Document = new FlowDocument() };
        Assert.Equal(Visibility.Visible, FindButton(view.Toolbar));
        view.ShowBuiltInFindBar = false;
        Assert.Equal(Visibility.Collapsed, FindButton(view.Toolbar));
        int asked = 0;
        view.Editor.FindRequested += (_, _) => asked++;
        Assert.Equal(Visibility.Visible, FindButton(view.Toolbar));
        view.Editor.HandleKeyDown(VirtualKey.F, shift: false, ctrl: true, alt: false);
        Assert.Equal(1, asked);
        Assert.False(view.FindBar.IsOpen);
    });
}
