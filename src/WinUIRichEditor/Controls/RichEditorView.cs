using System;
using System.Threading.Tasks;
using Windows.UI;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinUIRichEditor.Documents;

namespace WinUIRichEditor.Controls;

/// <summary>Drop-in host that bundles a <see cref="RichEditorToolbar"/> (which now carries the zoom · paper
/// size · orientation controls and the Export/Import/Print file actions built in), a <see cref="RichEditor"/>,
/// and a status bar (character/word count, caret line/column, and page count when paged). Built in code
/// (no XAML), AOT-friendly. Set <see cref="Document"/> to load content and <see cref="ImagePicker"/> to
/// enable the toolbar's image button.</summary>
public partial class RichEditorView : UserControl
{
    /// <summary>The embedded editor.</summary>
    public RichEditor Editor { get; }

    /// <summary>The embedded toolbar (owns the page/zoom controls and file actions).</summary>
    public RichEditorToolbar Toolbar { get; }

    private readonly TextBlock _status;
    private Border _statusBar = null!; // the status-bar container, toggled by ShowStatusBar

    /// <summary>Whether the status bar (character/word count · caret line/column · page count) is shown at
    /// the bottom. Default true. Mirrors the original AvaloniaRichEditor's <c>RichEditorView.ShowStatusBar</c>.</summary>
    public bool ShowStatusBar
    {
        get => (bool)GetValue(ShowStatusBarProperty);
        set => SetValue(ShowStatusBarProperty, value);
    }

    /// <summary>Identifies the <see cref="ShowStatusBar"/> dependency property.</summary>
    // The view's own settings are dependency properties so XAML can bind them (upstream's are StyledProperties).
    // Properties that only forward the EDITOR's state (Document, IsReadOnly, ZoomFactor, ...) stay plain: the
    // editor's own are dependency properties already, so a binding goes to Editor.Xxx and nothing has to keep
    // two copies in step.
    public static readonly DependencyProperty ShowStatusBarProperty = DependencyProperty.Register(
        nameof(ShowStatusBar), typeof(bool), typeof(RichEditorView),
        new PropertyMetadata(true, (d, e) =>
        {
            var view = (RichEditorView)d;
            view._statusBar.Visibility = (bool)e.NewValue ? Visibility.Visible : Visibility.Collapsed;
            view.UpdateStatus(); // nothing kept it up to date while it was hidden
        }));

    /// <summary>The editor's zoom factor (1.0 = 100%). A thin proxy over <see cref="RichEditor.Zoom"/> /
    /// <see cref="RichEditor.SetZoom"/> — the port keeps zoom on the editor (engine-level crisp scaling),
    /// and this restores the original AvaloniaRichEditor's <c>RichEditorView.ZoomFactor</c> surface.</summary>
    public double ZoomFactor
    {
        get => Editor.Zoom;
        set => Editor.SetZoom(value);
    }

    /// <summary>The document shown in the editor.</summary>
    public FlowDocument? Document
    {
        get => Editor.Document;
        set => Editor.Document = value;
    }

    /// <summary>Async image-bytes provider used by the toolbar's image button (forwarded to
    /// <see cref="RichEditorToolbar.ImagePicker"/>).</summary>
    public Func<Task<byte[]?>>? ImagePicker
    {
        get => Toolbar.ImagePicker;
        set => Toolbar.ImagePicker = value;
    }

    /// <summary>When true, the editor is read-only (a viewer): rendering + selection/copy, no editing.
    /// Forwards to <see cref="RichEditor.IsReadOnly"/>.</summary>
    public bool IsReadOnly
    {
        get => Editor.IsReadOnly;
        set => Editor.IsReadOnly = value;
    }

    /// <summary>Whether the read-only viewer still shows a (non-blinking) caret, so keyboard navigation
    /// — arrows, Shift+arrows, Home/End, PageUp/Down, Ctrl+F — has a visible position. Default false.
    /// Forwards to <see cref="RichEditor.ShowCaretWhenReadOnly"/>.</summary>
    public bool ShowCaretWhenReadOnly
    {
        get => Editor.ShowCaretWhenReadOnly;
        set => Editor.ShowCaretWhenReadOnly = value;
    }

    public RichEditorView()
    {
        Editor = new RichEditor { ViewMode = RichEditorViewMode.Page }; // the view shows pages; a bare editor reflows
        // The View is the full host, so its toolbar carries everything: page/zoom + file actions.
        Toolbar = new RichEditorToolbar { ToolbarLevel = ToolbarLevel.Maximum, Target = Editor };

        _status = new TextBlock
        {
            Margin = new Thickness(8, 4, 8, 4),
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 0x55, 0x55, 0x55)),
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 0 toolbar (incl. page/zoom + file actions)
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 1 find bar (collapsed until Ctrl+F/H)
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // 2 editor
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 3 status

        var toolbarBar = new Border
        {
            Child = Toolbar,
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)),
        };
        Grid.SetRow(toolbarBar, 0);

        _findBarHost = new Border
        {
            Visibility = Visibility.Collapsed,
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)),
            Background = new SolidColorBrush(Color.FromArgb(10, 0, 0, 0)),
        };
        Grid.SetRow(_findBarHost, 1);

        Grid.SetRow(Editor, 2);

        _statusBar = new Border
        {
            Child = _status,
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)),
            Background = new SolidColorBrush(Color.FromArgb(12, 0, 0, 0)),
        };
        Grid.SetRow(_statusBar, 3);

        grid.Children.Add(toolbarBar);
        grid.Children.Add(_findBarHost);
        grid.Children.Add(Editor);
        grid.Children.Add(_statusBar);
        Content = grid;

        Editor.StatusChanged += (_, _) => { UpdateStatus(); SyncFindBarState(); };
        // The match counter follows edits too: it kept the count from before a typed or deleted match (upstream #117).
        Editor.TextChanged += (_, _) => { if (_findBarHost.Visibility == Visibility.Visible) UpdateMatchLabel(); };
        // The page count follows the paper: it stayed at the old paper's count until the caret next moved.
        // (Upstream code review 2026-11-01.)
        foreach (var dp in new[] { RichEditor.PageSizeProperty, RichEditor.PageOrientationProperty,
                                   RichEditor.PageMarginProperty, RichEditor.ViewModeProperty })
            Editor.RegisterPropertyChangedCallback(dp, (_, _) => UpdateStatus());
        Editor.FindRequested += (_, withReplace) => ShowFindBar(withReplace); // Ctrl+F / Ctrl+H
        // Relocalized on load too: a language switched while unloaded (a tab switch) raised nothing here.
        Loaded += (_, _) => { RichEditorLocalization.LanguageChanged += OnLanguageChanged; UpdateStatus(); RelocalizeFindBar(); };
        Unloaded += (_, _) => RichEditorLocalization.LanguageChanged -= OnLanguageChanged;
    }

    // LanguageChanged is raised on the thread that changed the language: hop to the UI thread first, as the toolbar does
    // (upstream #117).
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (DispatcherQueue is { } dq && !dq.HasThreadAccess) { dq.TryEnqueue(() => OnLanguageChanged(sender, e)); return; }
        UpdateStatus();
        RelocalizeFindBar();
    }

    private void UpdateStatus()
    {
        if (_statusBar.Visibility != Visibility.Visible) return; // counts and page breaks nobody sees
        var (chars, words, line, col) = Editor.GetStatus();
        string text = string.Format(RichEditorLocalization.GetString("StatusFormat"), chars, words, line, col);
        if (Editor.IsPaged)
            text += "   " + string.Format(RichEditorLocalization.GetString("PageCountFormat"), Editor.GetPrintPageCount());
        _status.Text = text;
    }
}
