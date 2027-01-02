using System;
using Windows.System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace WinUIRichEditor.Controls;

// Built-in find/replace bar for RichEditorView: opened by the editor's Ctrl+F (find) / Ctrl+H (find +
// replace), Enter = next, Shift+Enter = previous, Esc = close. Built lazily in code (no XAML) so hosts
// that never search pay nothing. A host that wants its own find UI subscribes to
// RichEditor.FindRequested itself and can hide this via ShowBuiltInFindBar = false.
public partial class RichEditorView
{
    private Border _findBarHost = null!; // created in the ctor (row 1), collapsed until first use
    private StackPanel? _findBar;        // lazy content
    private TextBox? _findBox, _replaceBox;
    private ToggleButton? _matchCase;
    private ToggleButton? _expandReplace; // ▸/▾ chevron: shows the replace row without reopening via Ctrl+H
    private StackPanel? _replaceRow;
    private Button? _prevBtn, _nextBtn, _closeBtn, _replaceBtn, _replaceAllBtn;

    // Read-only or find switched off while the bar is open (upstream #115): replace is no longer possible, or the bar
    // itself no longer is. Called from the editor's StatusChanged, which both changes raise, and so does whatever the match
    // counter follows: an edit (upstream #117), and a match gone to with F3 in the editor or left by a click.
    private void SyncFindBarState()
    {
        if (_findBar == null || _findBarHost.Visibility != Visibility.Visible) return;
        if (!Editor.AllowFindReplace) { CloseFindBar(); return; }
        if (_expandReplace != null) _expandReplace.Visibility = Editor.IsReadOnly ? Visibility.Collapsed : Visibility.Visible;
        if (Editor.IsReadOnly && _replaceRow != null) SetReplaceVisible(false);
        UpdateMatchLabel();
    }

    // Closed by a setting: the focus is the editor's only if it was in the bar, and some other control's otherwise.
    private void CloseFindBar()
    {
        if (_findBarHost.Visibility != Visibility.Visible) return;
        bool typedIn = false;
        for (var at = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null; at != null && !typedIn; at = VisualTreeHelper.GetParent(at))
            typedIn = at == _findBarHost;
        if (typedIn) { HideFindBar(); return; }
        _findBarHost.Visibility = Visibility.Collapsed;
        Editor.ClearFindHighlight();
    }

    // The bar is built once, so a language switch left its labels in the old language (upstream #115).
    private void RelocalizeFindBar()
    {
        if (_findBar == null) return;
        static void Name(UIElement e, string name) => Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(e, name);
        void Tip(Control c, string tip, string name) { ToolTipService.SetToolTip(c, tip); Name(c, name); }
        if (_findBox != null) { _findBox.PlaceholderText = L("Find"); Name(_findBox, L("Find")); }
        if (_replaceBox != null) { _replaceBox.PlaceholderText = L("Replace"); Name(_replaceBox, L("Replace")); }
        if (_matchCase != null) Tip(_matchCase, L("MatchCase") + " (Alt+C)", L("MatchCase"));
        if (_expandReplace != null) Tip(_expandReplace, L("ToggleReplace") + " (Ctrl+H)", L("ToggleReplace"));
        if (_prevBtn != null) Tip(_prevBtn, L("FindPrevious"), L("FindPrevious"));
        if (_nextBtn != null) Tip(_nextBtn, L("FindNext") + " (F3)", L("FindNext"));
        if (_closeBtn != null) Tip(_closeBtn, L("Cancel"), L("Cancel"));
        if (_replaceBtn != null) { _replaceBtn.Content = L("Replace"); Tip(_replaceBtn, L("Replace"), L("Replace")); }
        if (_replaceAllBtn != null) { _replaceAllBtn.Content = L("ReplaceAll"); Tip(_replaceAllBtn, L("ReplaceAll"), L("ReplaceAll")); }
    }
    private TextBlock? _matchLabel;      // "n/m" match counter (browser-style)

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
        new PropertyMetadata(true, (d, e) => { if (!(bool)e.NewValue) ((RichEditorView)d).CloseFindBar(); }));

    private static string L(string key) => RichEditorLocalization.GetString(key);

    /// <summary>Opens the find bar (with the replace row when <paramref name="withReplace"/> and the
    /// editor is editable) and focuses the query box, pre-filled with the last query.</summary>
    public void ShowFindBar(bool withReplace)
    {
        if (!ShowBuiltInFindBar || !Editor.AllowFindReplace) return;
        BuildFindBar();
        SetReplaceVisible(withReplace && !Editor.IsReadOnly);
        // Read-only can't replace, so the chevron would be a dead control — hide it entirely.
        _expandReplace!.Visibility = Editor.IsReadOnly ? Visibility.Collapsed : Visibility.Visible;
        _findBarHost.Visibility = Visibility.Visible;
        if (string.IsNullOrEmpty(_findBox!.Text) && Editor.LastFindQuery is { } last) _findBox.Text = last;
        // Light up all matches of the (pre-filled) query right away; the counter follows.
        Editor.SetFindHighlight(_findBox.Text, _matchCase?.IsChecked == true);
        UpdateMatchLabel();
        // Deferred focus: the bar just became Visible in THIS tick (usually inside the editor's Ctrl+F
        // KeyDown), and WinUI silently ignores Focus() on an element that hasn't completed layout yet —
        // typing kept going into the document instead of the query box.
        var box = _findBox;
        DispatcherQueue.TryEnqueue(() =>
        {
            box.SelectAll();
            box.Focus(FocusState.Programmatic);
        });
    }

    /// <summary>Hides the find bar and returns focus to the editor.</summary>
    public void HideFindBar()
    {
        _findBarHost.Visibility = Visibility.Collapsed;
        Editor.ClearFindHighlight(); // the highlight-all overlay lives only while the bar is open
        // FocusEditor, not Focus: the control itself is not a tab stop (focus lives on its inner canvas),
        // so Focus() here left the caret unpainted and the keyboard dead after closing the bar.
        Editor.FocusEditor();
    }

    // Single place that drives the replace row + the chevron's checked/glyph state, so opening via Ctrl+H
    // and toggling the chevron can never disagree.
    private void SetReplaceVisible(bool show)
    {
        _replaceRow!.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _expandReplace!.IsChecked = show;
        _expandReplace.Content = show ? "▾" : "▸";
    }

    // Refreshes the "n/m" counter from the editor ("m" when the selection isn't on a match).
    private void UpdateMatchLabel()
    {
        if (_matchLabel == null) return;
        var (cur, total) = Editor.FindMatchPosition();
        _matchLabel.Text = total == 0 ? "0" : cur > 0 ? $"{cur}/{total}" : total.ToString();
    }

    private void BuildFindBar()
    {
        if (_findBar != null) return;

        _findBox = new TextBox { MinWidth = 200, PlaceholderText = L("Find"), FontSize = 12 };
        _findBox.KeyDown += (_, e) => { if (FindBoxKey(e.Key, IsShiftDown(), IsKeyDown(VirtualKey.Control), IsKeyDown(VirtualKey.Menu))) e.Handled = true; };
        // Live highlight-all while the user types (browser find behavior); counter tracks it.
        _findBox.TextChanged += (_, _) =>
        {
            Editor.SetFindHighlight(_findBox.Text, _matchCase?.IsChecked == true);
            UpdateMatchLabel();
        };

        _matchCase = new ToggleButton { Content = "Aa", FontSize = 12, Padding = new Thickness(6, 2, 6, 2) };
        _matchCase.AllowFocusOnInteraction = false;
        ToolTipService.SetToolTip(_matchCase, L("MatchCase"));
        _matchCase.Click += (_, _) =>
        {
            Editor.SetFindHighlight(_findBox.Text, _matchCase.IsChecked == true);
            UpdateMatchLabel();
        };

        _matchLabel = new TextBlock { FontSize = 12, MinWidth = 40, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };

        Button Btn(string text, string tip, Action act)
        {
            var b = new Button { Content = text, FontSize = 12, Padding = new Thickness(8, 2, 8, 2) };
            // Keep focus where it is (the search box), VS Code / browser style: clicking Next should not
            // move focus onto the button, or the next Enter re-fires the button instead of searching on.
            b.AllowFocusOnInteraction = false;
            ToolTipService.SetToolTip(b, tip);
            b.Click += (_, _) => act();
            return b;
        }

        // Leading chevron (VS Code / browser convention): expands the replace row in place, so a search
        // started with Ctrl+F or the toolbar's Find button doesn't have to be reopened with Ctrl+H.
        _expandReplace = new ToggleButton { Content = "▸", FontSize = 12, Padding = new Thickness(6, 2, 6, 2) };
        _expandReplace.AllowFocusOnInteraction = false;
        ToolTipService.SetToolTip(_expandReplace, L("ToggleReplace") + " (Ctrl+H)");
        _expandReplace.Click += (_, _) =>
        {
            bool show = _expandReplace.IsChecked == true && !Editor.IsReadOnly;
            SetReplaceVisible(show);
            if (show) _replaceBox?.Focus(FocusState.Programmatic);
        };

        var findRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        findRow.Children.Add(_expandReplace);
        findRow.Children.Add(_findBox);
        findRow.Children.Add(_matchLabel);
        findRow.Children.Add(_prevBtn = Btn("◀", L("FindPrevious"), () => DoFind(backwards: true)));
        findRow.Children.Add(_nextBtn = Btn("▶", L("FindNext") + " (F3)", () => DoFind(backwards: false)));
        findRow.Children.Add(_matchCase);
        findRow.Children.Add(_closeBtn = Btn("✕", L("Cancel"), HideFindBar));

        _replaceBox = new TextBox { MinWidth = 200, PlaceholderText = L("Replace"), FontSize = 12 };
        _replaceBox.KeyDown += (_, e) => { if (ReplaceBoxKey(e.Key, IsShiftDown(), IsKeyDown(VirtualKey.Control), IsKeyDown(VirtualKey.Menu))) e.Handled = true; };

        _replaceRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        _replaceRow.Children.Add(_replaceBox);
        _replaceRow.Children.Add(_replaceBtn = Btn(L("Replace"), L("Replace"), DoReplace));
        _replaceRow.Children.Add(_replaceAllBtn = Btn(L("ReplaceAll"), L("ReplaceAll"), DoReplaceAll));

        _findBar = new StackPanel { Spacing = 4, Padding = new Thickness(8, 6, 8, 6) };
        _findBar.Children.Add(findRow);
        _findBar.Children.Add(_replaceRow);
        // From its buttons too, reached with Tab: F3 and Esc did nothing there. (A box has handled its own by now.)
        _findBar.KeyDown += (_, e) => { if (FindBarKey(e.Key, IsShiftDown(), IsKeyDown(VirtualKey.Control), IsKeyDown(VirtualKey.Menu))) e.Handled = true; };
        _findBarHost.Child = _findBar;
        // Accessible names: the buttons show only a glyph (◀ ▶ ✕ Aa), which a screen reader read out as the name.
        RelocalizeFindBar();
    }

    // The boxes' keys, split from their handlers so a test can press them (KeyRoutedEventArgs has no public
    // constructor). F3 is handled here too: after Enter the focus stays in the query box, so F3 never reached the
    // editor's own F3 and did nothing (live check, 2026-09-19 — found in the upstream port of this bar first).
    internal bool FindBoxKey(VirtualKey key, bool shift, bool ctrl = false, bool alt = false)
    {
        if (key != VirtualKey.Enter) return FindBarKey(key, shift, ctrl, alt);
        DoFind(backwards: shift);
        return true;
    }

    internal bool ReplaceBoxKey(VirtualKey key, bool shift, bool ctrl = false, bool alt = false)
    {
        if (key != VirtualKey.Enter) return FindBarKey(key, shift, ctrl, alt);
        DoReplace();
        return true;
    }

    // Keys of the whole bar (upstream #117). Ctrl+F / Ctrl+H are the editor's own shortcuts, so with the focus in a
    // box they did nothing; Alt+C toggles match case.
    internal bool FindBarKey(VirtualKey key, bool shift, bool ctrl = false, bool alt = false)
    {
        switch (key)
        {
            case VirtualKey.F3: DoFind(backwards: shift); return true;
            case VirtualKey.Escape: HideFindBar(); return true;
        }
        if (shift || _findBox == null) return false;
        if (alt && !ctrl && key == VirtualKey.C && _matchCase != null)
        {
            _matchCase.IsChecked = _matchCase.IsChecked != true;
            Editor.SetFindHighlight(_findBox.Text, _matchCase.IsChecked == true);
            UpdateMatchLabel();
            return true;
        }
        if (ctrl && !alt && key == VirtualKey.F)
        {
            _findBox.SelectAll();
            _findBox.Focus(FocusState.Keyboard);
            return true;
        }
        if (ctrl && !alt && key == VirtualKey.H && !Editor.IsReadOnly && _replaceRow != null)
        {
            bool show = _replaceRow.Visibility != Visibility.Visible;
            SetReplaceVisible(show);
            if (show) _replaceBox?.Focus(FocusState.Keyboard);
            else _findBox.Focus(FocusState.Keyboard);
            return true;
        }
        return false;
    }

    private static bool IsKeyDown(VirtualKey k)
        => (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(k)
            & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;

    private static bool IsShiftDown()
        => (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
            & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;

    private void DoFind(bool backwards)
    {
        string q = _findBox?.Text ?? "";
        if (q.Length == 0) return;
        bool mc = _matchCase?.IsChecked == true;
        if (backwards) Editor.FindPrev(q, mc); else Editor.FindNext(q, mc);
        UpdateMatchLabel();
    }

    private void DoReplace()
    {
        string q = _findBox?.Text ?? "";
        if (q.Length == 0 || Editor.IsReadOnly) return;
        Editor.ReplaceNext(q, _replaceBox?.Text ?? "", _matchCase?.IsChecked == true);
        UpdateMatchLabel();
    }

    private void DoReplaceAll()
    {
        string q = _findBox?.Text ?? "";
        if (q.Length == 0 || Editor.IsReadOnly) return;
        Editor.ReplaceAll(q, _replaceBox?.Text ?? "", _matchCase?.IsChecked == true);
        UpdateMatchLabel();
    }
}
