using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Print with a switch of its own (ShowPrintAction): a host that keeps its files itself could not have the one
/// button without the other two. Ctrl+P, and F6, which leaves an editor that takes Tab for itself.</summary>
[Collection(UiTests.Collection)]
public class PrintActionTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static T? Field<T>(object o, string name) where T : class => o.GetType().GetField(name, NP)!.GetValue(o) as T;

    private static FlowDocument Doc(string text = "text") => new() { Blocks = { new Paragraph { Inlines = { new Run { Text = text } } } } };

    private static bool PrintShows(RichEditorToolbar tb) => Field<Button>(tb, "_printBtn") is { Visibility: Visibility.Visible };

    private static bool CtrlP(RichEditor ed) => ed.HandleKeyDown(VirtualKey.P, shift: false, ctrl: true, alt: false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a viewer's toolbar
    public void Print_HasASwitchOfItsOwn(bool viewer) => UiThread.Run(() =>
    {
        var ed = new RichEditor { Document = Doc(), IsReadOnly = viewer };
        var tb = new RichEditorToolbar { Target = ed, ToolbarLevel = ToolbarLevel.Maximum };
        int asked = 0;
        tb.PrintRequested += (_, _) => asked++;
        Assert.True(PrintShows(tb)); // control

        tb.ShowFileActions = false;
        Assert.True(PrintShows(tb));
        Assert.Null(Field<Button>(tb, "_exportBtn"));
        Assert.True(CtrlP(ed));
        Assert.Equal(1, asked);

        (tb.ShowFileActions, tb.ShowPrintAction) = (true, false);
        Assert.False(PrintShows(tb));
        Assert.NotNull(Field<Button>(tb, "_exportBtn"));
        Assert.False(CtrlP(ed)); // the host's key
        Assert.Equal(1, asked);
    });

    // No line stands at the end of the strip with nothing behind it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheLineBeforePrint_ComesAndGoesWithIt(bool viewer) => UiThread.Run(() =>
    {
        var ed = new RichEditor { Document = Doc(), IsReadOnly = viewer };
        ed.FindRequested += (_, _) => { }; // so that the Find button, with a line of its own before it, is there
        var tb = new RichEditorToolbar { Target = ed, ToolbarLevel = ToolbarLevel.Maximum, ShowFileActions = false };
        UIElement Last(int before = 0) => ((Panel)((Border)tb.Content).Child).Children.Where(c => c.Visibility == Visibility.Visible).SkipLast(before).Last();
        Assert.IsNotType<Border>(Last());
        EventHandler print = (_, _) => { };
        tb.PrintRequested += print;
        Assert.Same(Field<Button>(tb, "_printBtn"), Last());
        Assert.IsType<Border>(Last(before: 1));
        tb.PrintRequested -= print;
        Assert.IsNotType<Border>(Last());
        tb.ShowPageControls = false;
        Assert.IsNotType<Border>(Last());
    });

    // Whatever is switched off, a line stands between two things that show: none at an end, no two side by side.
    [Fact]
    public void NoLineStandsAlone() => UiThread.Run(() =>
    {
        for (int on = 0; on < 512; on += 11) // one in eleven of the combinations: a toolbar takes a tenth of a second
        {
            bool Is(int bit) => (on >> bit & 1) != 0;
            var ed = new RichEditor { Document = Doc(), IsReadOnly = Is(0), AllowTables = Is(1), AllowImages = Is(1) };
            if (Is(2)) ed.FindRequested += (_, _) => { };
            var tb = new RichEditorToolbar { Target = ed, ToolbarLevel = Is(3) ? ToolbarLevel.Maximum : Is(4) ? ToolbarLevel.Normal : ToolbarLevel.Minimal,
                ShowPageControls = Is(5), ShowFileActions = Is(6) };
            if (Is(7)) { tb.LeadingItems.Add(new TextBlock { Text = "L" }); tb.TrailingItems.Add(new TextBlock { Text = "T" }); }
            if (Is(8)) tb.PrintRequested += (_, _) => { };
            string shown = string.Concat(((Panel)((Border)tb.Content).Child).Children.Where(c => c.Visibility == Visibility.Visible).Select(c => c is Border { Width: 1 } ? '|' : '#'));
            Assert.False(shown.StartsWith('|') || shown.EndsWith('|') || shown.Contains("||"), $"{on}: {shown}");
        }
    });

    // Without a handler the window is enough, as it is for the file pickers; a handler comes before it.
    [Fact]
    public void WithAWindow_ItPrintsByItself_UnlessTheHostDoes() => UiThread.Run(() =>
    {
        var view = new RichEditorView { Document = Doc() };
        var tb = view.Toolbar;
        nint window = 0;
        RichEditor? printed = null;
        tb._printDialog = (editor, hwnd) => { (printed, window) = (editor, hwnd); return Task.FromResult(true); };
        Assert.False(tb.Print());
        Assert.False(CtrlP(view.Editor));
        Assert.Null(printed);

        view.WindowHandle = 42;
        tb.ToolbarLevel = ToolbarLevel.Maximum;
        Assert.True(PrintShows(tb));
        Assert.True(CtrlP(view.Editor));
        Assert.Same(view.Editor, printed);
        Assert.Equal(42, window);
        Assert.Null(tb._failed);

        printed = null;
        int asked = 0;
        EventHandler own = (_, _) => asked++;
        view.PrintRequested += own;
        Assert.True(CtrlP(view.Editor));
        Assert.Equal(1, asked);
        Assert.Null(printed);
        view.PrintRequested -= own;
        view.ShowPrintAction = false;
        Assert.False(tb.ShowPrintAction);
        Assert.False(PrintShows(tb));
        Assert.False(CtrlP(view.Editor));
        Assert.Null(printed);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADialogThatCannotBeShown_SaysSo(bool thrown) => UiThread.Run(() =>
    {
        var tb = new RichEditorToolbar { Target = new RichEditor { Document = Doc() }, WindowHandle = 42 };
        tb._printDialog = (_, _) => thrown ? throw new InvalidOperationException("no printer") : Task.FromResult(false);
        Assert.True(tb.Print());
        Assert.Equal(RichEditorLocalization.GetString("PrintFailed"), ((TextBlock)tb._failed!.Content).Text);
    });

    // Two toolbars on one editor: one print.
    [Fact]
    public void OneToolbarAnswers() => UiThread.Run(() =>
    {
        var ed = new RichEditor { Document = Doc() };
        int asked = 0;
        var toolbars = new[] { new RichEditorToolbar { Target = ed }, new RichEditorToolbar { Target = ed }, new RichEditorToolbar { Target = ed } };
        foreach (var tb in toolbars[1..]) tb.PrintRequested += (_, _) => asked++;
        Assert.True(CtrlP(ed));
        Assert.Equal(1, asked);
        foreach (var tb in toolbars) tb.Target = null;
        Assert.False(CtrlP(ed));
    });

    // What is held selected is still so afterwards: the document has nothing to do with these keys.
    [Fact]
    public void AKeyOfTheWindows_LeavesAHeldPictureSelected() => UiThread.Run(() =>
    {
        var picture = new ImageBlock { Width = 20, Height = 20 };
        var doc = Doc();
        doc.Blocks.Add(picture);
        doc.Blocks.Add(new Paragraph());
        var ed = new RichEditor { Document = doc };
        object? Held() => Field<object>(ed, "_selectedBlock");
        typeof(RichEditor).GetField("_selectedBlock", NP)!.SetValue(ed, picture);
        CtrlP(ed);
        ed.HandleKeyDown(VirtualKey.F6, false, false, false);
        ed.HandleKeyDown(VirtualKey.F6, true, false, false);
        Assert.Same(picture, Held());
        ed.HandleKeyDown(VirtualKey.Right, false, false, false); // control
        Assert.Null(Held());
    });

    [Fact]
    public void AnExportThatFails_SaysSo() => UiThread.RunAsync(async () =>
    {
        int faults = 0;
        EventHandler<RichEditorFaultEventArgs> h = (_, _) => faults++;
        RichEditorDiagnostics.Fault += h;
        try
        {
            var tb = new RichEditorToolbar { Target = new RichEditor { Document = Doc() } };
            await tb.ExportAsync(() => Task.CompletedTask);
            Assert.Null(tb._failed); // control
            await tb.ExportAsync(() => throw new UnauthorizedAccessException());
            Assert.Equal(RichEditorLocalization.GetString("ExportFailed"), ((TextBlock)tb._failed!.Content).Text);
            Assert.Equal(1, faults);
        }
        finally { RichEditorDiagnostics.Fault -= h; }
    });

    // ---- F6 ----

    private static RichEditor? Focused(UIElement inside)
    {
        var at = FocusManager.GetFocusedElement(inside.XamlRoot) as DependencyObject;
        while (at != null && at is not RichEditor) at = VisualTreeHelper.GetParent(at);
        return at as RichEditor;
    }

    [Fact]
    public void F6_LeavesForTheNextControl_AndShiftF6ForTheOneBefore()
    {
        var (panel, editors) = UiThread.Run(() =>
        {
            var three = new[] { "one", "two", "three" }.Select(t => new RichEditor { Document = Doc(t), Height = 60 }).ToArray();
            var stack = new StackPanel { Width = 300 };
            foreach (var e in three) stack.Children.Add(e);
            return (stack, three);
        });
        UiThread.Host(panel);
        UiThread.Run(() => Leave(panel, editors));
    }

    private static void Leave(StackPanel panel, RichEditor[] editors)
    {
        editors[1].FocusEditor();
        Assert.Same(editors[1], Focused(panel));
        string before = editors[1].ToJson();

        Assert.True(editors[1].HandleKeyDown(VirtualKey.F6, shift: false, ctrl: false, alt: false));
        Assert.Same(editors[2], Focused(panel));
        Assert.True(editors[2].HandleKeyDown(VirtualKey.F6, shift: true, ctrl: false, alt: false));
        Assert.Same(editors[1], Focused(panel));
        Assert.True(editors[1].HandleKeyDown(VirtualKey.F6, shift: true, ctrl: false, alt: false));
        Assert.Same(editors[0], Focused(panel));
        Assert.Equal(before, editors[1].ToJson());

        editors[0].IsReadOnly = true; // Tab leaves a viewer: F6 is the host's there
        Assert.False(editors[0].HandleKeyDown(VirtualKey.F6, shift: false, ctrl: false, alt: false));
        Assert.Same(editors[0], Focused(panel));
    }
}
