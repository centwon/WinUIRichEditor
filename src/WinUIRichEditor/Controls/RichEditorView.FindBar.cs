using Microsoft.UI.Xaml;

namespace WinUIRichEditor.Controls;

// The view's find bar: a RichEditorFindBar above its editor. A host that wants its own find UI subscribes to
// RichEditor.FindRequested itself and sets ShowBuiltInFindBar to false.
public partial class RichEditorView
{
    internal RichEditorFindBar FindBar { get; } = new();

    /// <summary>When false, Ctrl+F/Ctrl+H do not open the built-in bar (for hosts with their own find
    /// UI subscribed to <see cref="RichEditor.FindRequested"/>), and one that is open closes. Default true.</summary>
    public bool ShowBuiltInFindBar
    {
        get => (bool)GetValue(ShowBuiltInFindBarProperty);
        set => SetValue(ShowBuiltInFindBarProperty, value);
    }

    /// <summary>Identifies the <see cref="ShowBuiltInFindBar"/> dependency property.</summary>
    public static readonly DependencyProperty ShowBuiltInFindBarProperty = DependencyProperty.Register(
        nameof(ShowBuiltInFindBar), typeof(bool), typeof(RichEditorView),
        new PropertyMetadata(true, (d, e) => { var view = (RichEditorView)d; view.FindBar.Target = (bool)e.NewValue ? view.Editor : null; }));

    /// <summary>Opens the find bar (with the replace row when <paramref name="withReplace"/> and the
    /// editor is editable) and focuses the query box, pre-filled with the last query.</summary>
    public void ShowFindBar(bool withReplace) => FindBar.Open(withReplace);

    /// <summary>Hides the find bar and returns focus to the editor.</summary>
    public void HideFindBar() => FindBar.Close();
}
