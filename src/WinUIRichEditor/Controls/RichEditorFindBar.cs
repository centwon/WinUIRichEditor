using System;
using Windows.System;
using Windows.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace WinUIRichEditor.Controls;

/// <summary>A find and replace bar for a <see cref="RichEditor"/>. Put it where it is to appear, above the editor as a rule,
/// and set <see cref="Target"/>: Ctrl+F and Ctrl+H in the editor and the Find button of a <see cref="RichEditorToolbar"/>
/// then open it. Enter and F3 find the next match, Shift with them the one before, and Esc closes the bar. It takes no
/// room while it is closed. <see cref="RichEditorView"/> has one of its own.</summary>
// Built lazily in code (no XAML), so a host that never searches pays nothing.
public sealed partial class RichEditorFindBar : UserControl
{
    private readonly Border _findBarHost = new() // the bar itself: a host's own Visibility stays the host's
    {
        Visibility = Visibility.Collapsed,
        BorderThickness = new Thickness(0, 0, 0, 1),
        BorderBrush = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)),
        Background = new SolidColorBrush(Color.FromArgb(10, 0, 0, 0)),
    };
    private StackPanel? _findBar;        // lazy content
    private TextBox? _findBox, _replaceBox;
    private ToggleButton? _matchCase;
    private ToggleButton? _expandReplace; // ▸/▾ chevron: shows the replace row without reopening via Ctrl+H
    private Grid? _replaceRow;
    private Button? _prevBtn, _nextBtn, _closeBtn, _replaceBtn, _replaceAllBtn;
    private TextBlock? _matchLabel;      // "n/m" match counter (browser-style)

    public RichEditorFindBar()
    {
        Content = _findBarHost;
        Loaded += (_, _) => Connect();
        Unloaded += (_, _) => Disconnect();
    }

    internal void Connect()
    {
        RichEditorLocalization.LanguageChanged += OnLanguageChanged;
        Hook(Target);
        // What changed while it was off the screen (a tab switch) raised nothing here.
        RelocalizeFindBar();
        SyncFindBarState();
    }

    // Off the screen it answers nothing: the editor's Find button and Ctrl+F go back to who else there is.
    internal void Disconnect()
    {
        RichEditorLocalization.LanguageChanged -= OnLanguageChanged;
        Hook(null);
    }

    /// <summary>The editor this bar searches. While one is set, the bar answers its
    /// <see cref="RichEditor.FindRequested"/>. Another editor, or none, closes the bar.</summary>
    public RichEditor? Target
    {
        get => (RichEditor?)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    /// <summary>Identifies the <see cref="Target"/> dependency property.</summary>
    // Typed object for the same reason as RichEditorToolbar.TargetProperty: a {Binding} put null in one typed RichEditor.
    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target), typeof(object), typeof(RichEditorFindBar),
        new PropertyMetadata(null, (d, e) => ((RichEditorFindBar)d).OnTargetChanged(e.OldValue as RichEditor, e.NewValue as RichEditor)));

    /// <summary>Whether the bar is open.</summary>
    public bool IsOpen => _findBarHost.Visibility == Visibility.Visible;

    private void OnTargetChanged(RichEditor? old, RichEditor? target)
    {
        if (old != null) Shut(old);
        Hook(target);
    }

    private TargetHook? _hook;

    private void Hook(RichEditor? target)
    {
        _hook?.Remove();
        _hook = target == null ? null : new TargetHook(this, target);
    }

    // What the editor holds instead of the bar, as with the toolbar's: a bar that was never shown is never unloaded.
    private sealed class TargetHook
    {
        private readonly WeakReference<RichEditorFindBar> _bar;
        private readonly RichEditor _target;

        public TargetHook(RichEditorFindBar bar, RichEditor target)
        {
            (_bar, _target) = (new(bar), target);
            target.FindRequested += OnFindRequested;
            target.StatusChanged += OnStatusChanged;
        }

        public void Remove()
        {
            _target.FindRequested -= OnFindRequested;
            _target.StatusChanged -= OnStatusChanged;
        }

        private void OnFindRequested(object? sender, bool withReplace) { if (_bar.TryGetTarget(out var b)) b.Open(withReplace); else Remove(); }

        private void OnStatusChanged(object? sender, EventArgs e) { if (_bar.TryGetTarget(out var b)) b.SyncFindBarState(); else Remove(); }
    }

    // LanguageChanged is raised on the thread that changed the language: hop to the UI thread first, as the toolbar does.
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (DispatcherQueue is { } dq && !dq.HasThreadAccess) { dq.TryEnqueue(RelocalizeFindBar); return; }
        RelocalizeFindBar();
    }

    // Read-only or find switched off while the bar is open: replace is no longer possible, or the bar
    // itself no longer is. Called from the editor's StatusChanged, which both changes raise, and so does whatever the match
    // counter follows: an edit, and a match gone to with F3 in the editor or left by a click.
    private void SyncFindBarState()
    {
        if (Target is not { } editor || !IsOpen) return;
        if (!editor.AllowFindReplace) { Shut(editor); return; }
        if (_expandReplace != null) _expandReplace.Visibility = editor.IsReadOnly ? Visibility.Collapsed : Visibility.Visible;
        if (editor.IsReadOnly && _replaceRow != null) SetReplaceVisible(false);
        UpdateMatchLabel();
    }

    // Closed by a setting: the focus is the editor's only if it was in the bar, and some other control's otherwise.
    private void Shut(RichEditor editor)
    {
        if (!IsOpen) return;
        bool typedIn = false;
        for (var at = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null; at != null && !typedIn; at = VisualTreeHelper.GetParent(at))
            typedIn = at == _findBarHost;
        Close(editor, focusEditor: typedIn);
    }

    // The bar is built once, so a language switch left its labels in the old language.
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

    private static string L(string key) => RichEditorLocalization.GetString(key);

    /// <summary>Opens the bar, with the replace row when <paramref name="withReplace"/> and the editor can be edited, and
    /// puts the focus in its box, which holds the last query. Does nothing without a <see cref="Target"/>, or with one whose
    /// <see cref="RichEditor.AllowFindReplace"/> is off.</summary>
    public void Open(bool withReplace)
    {
        if (Target is not { AllowFindReplace: true } editor) return;
        BuildFindBar();
        SetReplaceVisible(withReplace && !editor.IsReadOnly);
        // Read-only can't replace, so the chevron would be a dead control — hide it entirely.
        _expandReplace!.Visibility = editor.IsReadOnly ? Visibility.Collapsed : Visibility.Visible;
        _findBarHost.Visibility = Visibility.Visible;
        if (string.IsNullOrEmpty(_findBox!.Text) && editor.LastFindQuery is { } last) _findBox.Text = last;
        // Light up all matches of the (pre-filled) query right away; the counter follows.
        Highlight();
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

    /// <summary>Closes the bar and returns the focus to the editor.</summary>
    public void Close()
    {
        if (Target is { } editor) Close(editor, focusEditor: true);
    }

    private void Close(RichEditor editor, bool focusEditor)
    {
        _findBarHost.Visibility = Visibility.Collapsed;
        editor.ClearFindHighlight(); // the highlight-all overlay lives only while the bar is open
        // FocusEditor, not Focus: the control itself is not a tab stop (focus lives on its inner canvas),
        // so Focus() here left the caret unpainted and the keyboard dead after closing the bar.
        if (focusEditor) editor.FocusEditor();
    }

    // Single place that drives the replace row + the chevron's checked/glyph state, so opening via Ctrl+H
    // and toggling the chevron can never disagree.
    private void SetReplaceVisible(bool show)
    {
        _replaceRow!.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        _expandReplace!.IsChecked = show;
        _expandReplace.Content = show ? "▾" : "▸";
    }

    // Every match of the query as it stands, and the counter with them.
    private void Highlight()
    {
        Target?.SetFindHighlight(_findBox?.Text, _matchCase?.IsChecked == true);
        UpdateMatchLabel();
    }

    // Refreshes the "n/m" counter from the editor ("m" when the selection isn't on a match).
    private void UpdateMatchLabel()
    {
        if (_matchLabel == null || Target is not { } editor) return;
        var (cur, total) = editor.FindMatchPosition();
        _matchLabel.Text = total == 0 ? "0" : cur > 0 ? $"{cur}/{total}" : total.ToString();
    }

    private void BuildFindBar()
    {
        if (_findBar != null) return;

        _findBox = new TextBox { PlaceholderText = L("Find"), FontSize = 12 };
        _findBox.KeyDown += (_, e) => { if (FindBoxKey(e.Key, IsShiftDown(), IsKeyDown(VirtualKey.Control), IsKeyDown(VirtualKey.Menu))) e.Handled = true; };
        // Live highlight-all while the user types (browser find behavior); counter tracks it.
        _findBox.TextChanged += (_, _) =>
        {
            Highlight();
        };

        _matchCase = new ToggleButton { Content = "Aa", FontSize = 12, Padding = new Thickness(6, 2, 6, 2) };
        _matchCase.AllowFocusOnInteraction = false;
        ToolTipService.SetToolTip(_matchCase, L("MatchCase"));
        _matchCase.Click += (_, _) =>
        {
            Highlight();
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
            bool show = _expandReplace.IsChecked == true && Target is { IsReadOnly: false };
            SetReplaceVisible(show);
            if (show) _replaceBox?.Focus(FocusState.Programmatic);
        };

        // The box gives way in a narrow place; at a fixed 200 it pushed the close button out of sight below 400 px.
        static Grid Row(TextBox box, params FrameworkElement[] parts)
        {
            var row = new Grid { ColumnSpacing = 4 };
            foreach (var part in parts)
            {
                row.ColumnDefinitions.Add(ReferenceEquals(part, box)
                    ? new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 200 } : new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(part, row.Children.Count);
                row.Children.Add(part);
            }
            return row;
        }

        _prevBtn = Btn("◀", L("FindPrevious"), () => DoFind(backwards: true));
        _nextBtn = Btn("▶", L("FindNext") + " (F3)", () => DoFind(backwards: false));
        _closeBtn = Btn("✕", L("Cancel"), Close);
        var findRow = Row(_findBox, _expandReplace, _findBox, _matchLabel, _prevBtn, _nextBtn, _matchCase, _closeBtn);

        _replaceBox = new TextBox { PlaceholderText = L("Replace"), FontSize = 12 };
        _replaceBox.KeyDown += (_, e) => { if (ReplaceBoxKey(e.Key, IsShiftDown(), IsKeyDown(VirtualKey.Control), IsKeyDown(VirtualKey.Menu))) e.Handled = true; };

        _replaceBtn = Btn(L("Replace"), L("Replace"), DoReplace);
        _replaceAllBtn = Btn(L("ReplaceAll"), L("ReplaceAll"), DoReplaceAll);
        _replaceRow = Row(_replaceBox, _replaceBox, _replaceBtn, _replaceAllBtn);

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
    // editor's own F3 and did nothing (live check, 2026-09-19).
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

    // Keys of the whole bar. Ctrl+F / Ctrl+H are the editor's own shortcuts, so with the focus in a
    // box they did nothing; Alt+C toggles match case.
    internal bool FindBarKey(VirtualKey key, bool shift, bool ctrl = false, bool alt = false)
    {
        switch (key)
        {
            case VirtualKey.F3: DoFind(backwards: shift); return true;
            case VirtualKey.Escape: Close(); return true;
        }
        if (shift || _findBox == null) return false;
        if (alt && !ctrl && key == VirtualKey.C && _matchCase != null)
        {
            _matchCase.IsChecked = _matchCase.IsChecked != true;
            Highlight();
            return true;
        }
        if (ctrl && !alt && key == VirtualKey.F)
        {
            _findBox.SelectAll();
            _findBox.Focus(FocusState.Keyboard);
            return true;
        }
        if (ctrl && !alt && key == VirtualKey.H && Target is { IsReadOnly: false } && _replaceRow != null)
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
        if (q.Length == 0 || Target is not { } editor) return;
        bool mc = _matchCase?.IsChecked == true;
        if (backwards) editor.FindPrev(q, mc); else editor.FindNext(q, mc);
        UpdateMatchLabel();
    }

    private void DoReplace()
    {
        string q = _findBox?.Text ?? "";
        if (q.Length == 0 || Target is not { IsReadOnly: false } editor) return;
        editor.ReplaceNext(q, _replaceBox?.Text ?? "", _matchCase?.IsChecked == true);
        UpdateMatchLabel();
    }

    private void DoReplaceAll()
    {
        string q = _findBox?.Text ?? "";
        if (q.Length == 0 || Target is not { IsReadOnly: false } editor) return;
        editor.ReplaceAll(q, _replaceBox?.Text ?? "", _matchCase?.IsChecked == true);
        UpdateMatchLabel();
    }
}
