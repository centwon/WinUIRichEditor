using System;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Threading.Tasks;
using Windows.UI;
using Windows.UI.Text;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using WinUIRichEditor.Documents;

namespace WinUIRichEditor.Controls;

/// <summary>Optional formatting toolbar for <see cref="RichEditor"/>. Point <see cref="Target"/> at an
/// editor and the toolbar drives it through the editor's public commands and reflects the caret's
/// formatting on its buttons (via <see cref="RichEditor.StatusChanged"/> + <see cref="RichEditor.GetCaretFormat"/>).
/// Labels come from <see cref="RichEditorLocalization"/>. Built in code (no XAML), AOT-friendly.</summary>
public partial class RichEditorToolbar : UserControl
{
    private RichEditor? _target;

    /// <summary>Identifies the <see cref="Target"/> dependency property.</summary>
    // A dependency property so XAML can bind it (Target="{x:Bind Editor}"). It was a plain CLR property, which
    // left a toolbar declared in XAML unbindable to its editor (the 1.1 candidate from the 2026-08-07 surface
    // diff; upstream's is a StyledProperty). _target stays the field every internal path reads.
    // Registered as object, not RichEditor: a {Binding} checks the value against the DP's type through XAML type
    // metadata, which an app only generates for types its own markup names — typed RichEditor, a binding in an
    // app without that metadata delivered null (measured 2026-09-19). The CLR property is still RichEditor-typed;
    // any other value is taken as no target.
    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target), typeof(object), typeof(RichEditorToolbar),
        new PropertyMetadata(null, (d, e) => ((RichEditorToolbar)d).OnTargetChanged(e.NewValue as RichEditor)));

    /// <summary>The editor this toolbar drives.</summary>
    public RichEditor? Target
    {
        get => GetValue(TargetProperty) as RichEditor;
        set => SetValue(TargetProperty, value);
    }

    private void OnTargetChanged(RichEditor? value)
    {
        if (ReferenceEquals(_target, value)) return;
        UnhookTarget();
        _target = value;
        HookTarget();
        Content = Build(); // rebuild so the strip reflects the new target's read-only state
        Sync();
    }

    // Fills the font combo from the editor's FontFamilyChoices (installed system fonts, localized names).
    // Each item renders in its own typeface. Built lazily because Target is usually assigned after Build().
    private void PopulateFontList()
    {
        if (_font == null) return;
        string? prev = (_font.SelectedItem as ComboBoxItem)?.Content as string;
        _font.Items.Clear();
        _fontReflected = null; // items changed; the next Sync must re-resolve the selection
        var choices = Target?.FontFamilyChoices;
        if (choices == null || choices.Count == 0) return;
        foreach (var f in choices)
        {
            var item = new ComboBoxItem { Content = f, FontFamily = SafeFontFamily(f) };
            ReapplyOnRepick(_font, item, static (ed, ci) => ed.SetRunFontFamily((string)ci.Content));
            _font.Items.Add(item);
        }
        if (prev != null) { _suppress = true; try { SelectByContent(_font, prev); } finally { _suppress = false; } }
    }

    // Picking the item already shown applies it again: over a selection that mixes values the box shows the caret's, and
    // that one could not be given to the rest; on a heading it restores the bold and size the user changed
    // (HeadingStyle.Retype). SelectionChanged cannot see that pick: the selection does not change. The press records
    // whether the item was ALREADY the selected one and the release applies only then, so picking a different item is
    // applied once, by SelectionChanged.
    // The handlers know the toolbar and the box weakly: the collector does not see what an AddHandler handler refers to, and
    // a toolbar that had shown one size never went away, nor did the editor it was for.
    private void ReapplyOnRepick(ComboBox combo, ComboBoxItem item, Action<RichEditor, ComboBoxItem> apply)
    {
        bool shown = false;
        var (toolbar, box) = (new WeakReference<RichEditorToolbar>(this), new WeakReference<ComboBox>(combo));
        item.AddHandler(UIElement.PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler(
            (s, _) => shown = box.TryGetTarget(out var c) && ReferenceEquals(c.SelectedItem, s)), true);
        item.AddHandler(UIElement.PointerReleasedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((s, _) =>
        {
            if (!shown) return;
            shown = false;
            if (toolbar.TryGetTarget(out var t) && t.Target is { } editor) apply(editor, (ComboBoxItem)s);
        }), true);
    }

    private static FontFamily SafeFontFamily(string name)
    {
        try { return new FontFamily(name); }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); return FontFamily.XamlAutoFontFamily; }
    }

    private Func<Task<byte[]?>>? _imagePicker;
    /// <summary>Optional async image-bytes provider (e.g. a file picker). When set, the image button
    /// awaits it and inserts the returned bytes. Hosts supply this because picking a file needs the
    /// owning window handle, which a control in the tree can't reach on its own. Without it the button uses
    /// the built-in file picker once <see cref="WindowHandle"/> is set, and is disabled until one of the two is.</summary>
    public Func<Task<byte[]?>>? ImagePicker
    {
        get => _imagePicker;
        set { _imagePicker = value; Sync(); }
    }

    /// <summary>Host controls shown at the start of the strip, before the formatting buttons (e.g.
    /// app-shell actions like save/open). Add/remove controls and the toolbar rebuilds; they share the
    /// strip's wrapping, so the whole toolbar stays one row that wraps together when narrow.</summary>
    public ObservableCollection<UIElement> LeadingItems { get; } = new();

    /// <summary>Host controls shown at the end of the strip, after the formatting buttons (e.g. zoom).</summary>
    public ObservableCollection<UIElement> TrailingItems { get; } = new();

    // "Active" (toggled-on) face: a soft tint, not the system accent. WinUI's ToggleButton Checked
    // state paints the accent colour with a white glyph, which shouts next to the flat icon strip —
    // ApplyToggleCheckedStyle overrides the template's checked brushes with these.
    //
    // Created LAZILY, not in field initializers. A SolidColorBrush is a XAML object whose construction
    // needs the WinUI runtime, and a static field initializer runs on FIRST TOUCH OF ANY STATIC MEMBER —
    // so `RichEditorToolbar.FontSizes = ...` from a plain unit test (or from Main before
    // Application.Start) used to die with a COMException from the class initializer, nowhere near the
    // line that caused it. Deferring to first USE moves the runtime requirement to where a brush is
    // actually painted, which is always inside a built toolbar.
    //
    // `??=` is not synchronized: these are only ever touched while building/syncing a toolbar, which is
    // UI-thread work. A torn race would cost an extra brush, not correctness.
    // [ThreadStatic]: one set PER UI THREAD. A brush belongs to the thread that made it, and a process-wide set made
    // the first toolbar's thread the owner of every toolbar's brushes — a toolbar in a window on its own thread got
    // RPC_E_WRONG_THREAD (the editor's brush defaults did, measured 2026-09-14; upstream a66b472 is the same shape).
    [ThreadStatic] private static SolidColorBrush? _activeBrush, _activeHoverBrush, _clearBrush, _blackInk;
    private static SolidColorBrush ActiveBrush => _activeBrush ??= new(Color.FromArgb(255, 0xDD, 0xE7, 0xF3));
    private static SolidColorBrush ActiveHoverBrush => _activeHoverBrush ??= new(Color.FromArgb(255, 0xCB, 0xDA, 0xEC));
    private static SolidColorBrush ClearBrush => _clearBrush ??= new(Colors.Transparent);
    private static SolidColorBrush BlackInk => _blackInk ??= new(Colors.Black); // shared: Sync runs per keystroke

    // Variation Selector-15: forces text (monochrome) presentation of an emoji that has no symbol-font
    // glyph, so the leftover emoji fallbacks don't render as colour and clash with the FontIcon set.
    private static readonly string Mono = ((char)0xFE0E).ToString();

    // Reflected controls are nullable: a Minimal / read-only toolbar builds only a subset, so Sync() must
    // null-guard every access. Null = "not built at the current ToolbarLevel".
    private ToggleButton? _bold, _italic, _underline, _strike, _painter;
    private Button? _bullet, _number;                 // list-box icon buttons (toggle the list)
    private Button? _quote;                           // quote toggle
    private TextBlock? _bulletPreview, _numberPreview; // current list marker shown in the list boxes
    [ThreadStatic] private static SolidColorBrush? _dimInk; // per UI thread, as _activeBrush
    private static SolidColorBrush DimInk => _dimInk ??= new(Color.FromArgb(255, 0xBF, 0xC3, 0xC7)); // inactive marker
    private ComboBox? _font, _size, _heading, _align;
    private TextBox? _spacingBox; // editable line-spacing %, reflects/sets the caret paragraph
    private Button? _undo, _redo;
    private Button? _tableBtn, _imageBtn, _dividerBtn, _findBtn;
    private bool _suppress; // guards combo SelectionChanged while syncing toolbar <- caret state
    private bool _builtReadOnly; // read-only state captured at the last Build (to rebuild the view toolbar on toggle)
    private string? _builtLanguage;                 // the language and font list the last Build used (see Loaded)
    private IReadOnlyList<string>? _builtFontChoices;
    private RichEditorViewMode _builtViewMode; // view mode captured at the last Build (the paper fields follow it)
    private string? _fontReflected; // family last reflected into the font combo — skips the O(installed fonts) item scan per keystroke

    private static double[] _fontSizes = { 8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 32, 40, 48, 60, 72 };

    /// <summary>The available font sizes in the toolbar combo box. Hosts can replace this array to customize the options.
    /// <para>Read while the strip is being built, so assign it BEFORE creating the toolbar. Any point
    /// works, including <c>Main</c> before <c>Application.Start</c> — the toolbar's static brushes are
    /// created lazily precisely so that touching this property does not drag in the WinUI runtime. An
    /// existing toolbar keeps the sizes it was built with until something rebuilds it — assigning
    /// <see cref="Target"/> or <see cref="ToolbarLevel"/> does.</para></summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException">The array is empty, or holds a size that is not a positive
    /// finite number.</exception>
    public static double[] FontSizes
    {
        get => _fontSizes;
        // Validated here rather than at the point of use: the array is consumed while the toolbar builds
        // itself, so a bad value would otherwise surface as a crash inside Build() with nothing pointing
        // back at the assignment that caused it. A non-positive or NaN size reaches CanvasTextFormat.
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Length == 0)
                throw new ArgumentException("At least one font size is required.", nameof(value));
            foreach (double pt in value)
                if (!double.IsFinite(pt) || pt <= 0)
                    throw new ArgumentException($"Font size must be a positive finite number, was {pt}.", nameof(value));
            _fontSizes = value;
        }
    }
    private const double BodySizePt = 10; // the model's default run size, shown when a run has none

    // A point-size label ("10 pt", "10.5 pt") — the unit the model, API and serialization all speak.
    private static string PtText(double pt)
        => pt.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + " pt";
    private static readonly int[] SpacingPercents = { 100, 110, 120, 130, 150, 160, 180, 200, 250, 300 };

    // The 40-swatch palette (greys + hues in a few shades) shared by the text-color/highlight pickers,
    // matching the original AvaloniaRichEditor toolbar. Internal: the editor's cell-background
    // context-menu palette reuses it so all color pickers offer the same swatches.
    /// <summary>The color palette (hex strings) shared by the toolbar's text/highlight pickers and the editor's cell background context menu. Hosts can replace this array.
    /// <para>Read when a color picker first opens, so assign it before then (an opened picker keeps its
    /// swatches). Entries are parsed as <c>#RRGGBB</c> or
    /// <c>#AARRGGBB</c>; an entry that does not parse renders as BLACK rather than throwing, so a typo
    /// shows up as an unexpected swatch, not a crash.</para></summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException">The array is empty.</exception>
    public static string[] Palette
    {
        get => _palette;
        // Entry FORMAT is deliberately not validated — ParseHex already falls back to black, and the
        // swatch grid is cosmetic. Null/empty is different: it produces an empty color picker, which
        // reads as a broken toolbar rather than a wrong colour.
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Length == 0)
                throw new ArgumentException("At least one palette entry is required.", nameof(value));
            _palette = value;
        }
    }

    private static string[] _palette =
    {
        "#000000","#444444","#666666","#999999","#BBBBBB","#DDDDDD","#EEEEEE","#FFFFFF",
        "#FF0000","#E67E22","#F1C40F","#2ECC71","#1ABC9C","#3498DB","#9B59B6","#E91E63",
        "#C0392B","#D35400","#F39C12","#27AE60","#16A085","#2980B9","#8E44AD","#AD1457",
        "#7B241C","#935116","#9A7D0A","#196F3D","#0E6251","#1A5276","#5B2C6F","#78281F",
        "#FFCDD2","#FFE0B2","#FFF9C4","#C8E6C9","#B2DFDB","#BBDEFB","#E1BEE7","#F8BBD0",
    };

    [ThreadStatic] private static SolidColorBrush? _noColorBrush; // per UI thread, as _activeBrush
    private static SolidColorBrush NoColorBrush => _noColorBrush ??= new(Color.FromArgb(255, 0xDD, 0xDD, 0xDD)); // "no highlight" face
    private Border? _colorSwatch, _highlightSwatch; // current-colour bars under the picker glyphs

    // Uniform strip metrics: every control renders in a 32px-tall box (the WinUI ComboBox default
    // height) and icon buttons are a FIXED 36px wide, so rows read as one even line — mixed natural
    // heights (buttons ~28, combos ~32, custom boxes 28) and content-driven button widths made the
    // strip look ragged. Gaps come from the wrap panel's spacing ALONE (no per-control margins), so
    // every gap is identical.
    private const double CtlHeight = 28;
    // Icon buttons: 26px wide around a ~15px glyph leaves ~5px each side. 30/36 left so much intra-button
    // whitespace that adjacent icons (indent, table↔image, file) looked far apart even at 4px panel spacing.
    private const double BtnWidth = 26;
    // Uniform combo content point-size. Without it each combo inherited the default and the font-name
    // combo (whose items carry their own FontFamily) rendered its selected value in that face at an
    // apparently different size than the plain-text combos (size/heading/align/zoom/paper/orient).
    private const double ComboFontSize = 12;

    private static string Loc(string key) => RichEditorLocalization.GetString(key);

    // Tooltip with the command's shortcut appended, e.g. "굵게 (Ctrl+B)". Single-sourced from the table.
    private static string TipSc(string key, RichEditorShortcutId id) => Loc(key) + " (" + RichEditorShortcuts.Display(id) + ")";

    public RichEditorToolbar()
    {
        // Changing the host item slots rebuilds the strip so they sit inline with the formatting buttons.
        void Rebuild(object? s, NotifyCollectionChangedEventArgs e) { Content = Build(); Sync(); }
        LeadingItems.CollectionChanged += Rebuild;
        TrailingItems.CollectionChanged += Rebuild;
        Content = Build();
        // Both subscriptions are dropped on Unloaded and restored on Loaded. The target's StatusChanged
        // matters as much as the static LanguageChanged: the EDITOR holds that handler, so a host that
        // detaches the toolbar while keeping the editor alive would otherwise keep the whole toolbar
        // (and its visual subtree) reachable forever.
        // A language or font list that changed while unloaded (a tab switch) raised nothing here, since the handlers are
        // detached then, and left the strip as it was: rebuilt on load — only then, not on every load (upstream #117/#119).
        Loaded += (_, _) =>
        {
            RichEditorLocalization.LanguageChanged += OnLanguageChanged;
            HookTarget();
            if (!string.Equals(_builtLanguage, RichEditorLocalization.Language, StringComparison.OrdinalIgnoreCase)
                || !ReferenceEquals(_builtFontChoices, _target?.FontFamilyChoices))
                Content = Build();
            Sync();
        };
        Unloaded += (_, _) => { RichEditorLocalization.LanguageChanged -= OnLanguageChanged; UnhookTarget(); };
    }

    // Idempotent: a Loaded that arrives while already hooked (reparenting, or Loaded firing after the Target setter
    // already hooked) can't double-subscribe.
    private void HookTarget()
    {
        UnhookTarget();
        if (_target != null) _hook = new TargetHook(this, _target);
    }

    private void UnhookTarget()
    {
        _hook?.Remove();
        _hook = null;
    }

    private TargetHook? _hook;

    // What the target holds instead of the toolbar: one that was never shown is never unloaded either, and stayed, its whole
    // strip with it, for as long as the editor did.
    private sealed class TargetHook
    {
        private readonly WeakReference<RichEditorToolbar> _toolbar;
        private readonly RichEditor _target;
        private readonly List<(DependencyProperty dp, long token)> _tokens = new();

        public TargetHook(RichEditorToolbar toolbar, RichEditor target)
        {
            (_toolbar, _target) = (new(toolbar), target);
            target.StatusChanged += OnChanged;
            target.FindUiChanged += OnChanged;
            target.PrintAsked += OnPrintAsked;
            target.FontFamilyChoicesChanged += OnFontChoicesChanged;
            // Page setup set by host code raises no StatusChanged, so the paper, orientation and margin fields kept showing
            // the old values until the caret next moved (upstream #115, for the margin).
            foreach (var dp in new[] { RichEditor.PageSizeProperty, RichEditor.PageOrientationProperty, RichEditor.PageMarginProperty })
                _tokens.Add((dp, target.RegisterPropertyChangedCallback(dp, (_, _) => { if (_toolbar.TryGetTarget(out var t)) t.Sync(); })));
        }

        public void Remove()
        {
            _target.StatusChanged -= OnChanged;
            _target.FindUiChanged -= OnChanged;
            _target.PrintAsked -= OnPrintAsked;
            _target.FontFamilyChoicesChanged -= OnFontChoicesChanged;
            foreach (var (dp, token) in _tokens) _target.UnregisterPropertyChangedCallback(dp, token);
            _tokens.Clear();
        }

        private void OnChanged(object? sender, EventArgs e) { if (_toolbar.TryGetTarget(out var t)) t.Sync(); else Remove(); }

        private void OnPrintAsked(object? sender, System.ComponentModel.HandledEventArgs e)
        {
            if (!_toolbar.TryGetTarget(out var t)) Remove();
            else if (!e.Handled) e.Handled = t.Print();
        }

        // A rebuild, not an in-place refill: mutating a ComboBox's Items from a sync path is what crashed the toolbar
        // once already (the storm crash), and a curated font list changes rarely.
        private void OnFontChoicesChanged(object? sender, EventArgs e)
        {
            if (_toolbar.TryGetTarget(out var t)) { t.Content = t.Build(); t.Sync(); } else Remove();
        }
    }

    // LanguageChanged is raised synchronously on whatever thread set RichEditorLocalization.Language, and
    // rebuilding the strip touches XAML — so a host that switches language from a background thread (a
    // settings load, a locale watcher) would take the toolbar down with RPC_E_WRONG_THREAD. Marshal.
    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (DispatcherQueue is { } dq && !dq.HasThreadAccess) { dq.TryEnqueue(RebuildForLanguage); return; }
        RebuildForLanguage();
    }

    private void RebuildForLanguage() { Content = Build(); Sync(); }

    private ToolbarWrapPanel? _strip; // current strip, kept so a rebuild can detach reused host items

    // ---- focus discipline --------------------------------------------------------------------------
    // The caret is painted only while the editor's canvas has focus, so anything in the strip that takes
    // focus hides the caret AND sends the next keystroke somewhere else. The commands still ran (they act
    // on the remembered caret position), which is exactly why this looked like it worked while the
    // keyboard had gone dead. Two rules:
    //  (a) nothing in the strip accepts focus on interaction — including host-supplied Leading/Trailing
    //      items, which sit in the same strip and grab focus just the same;
    //  (b) what legitimately needs focus while open (a combo's dropdown, a picker popup) hands it back on
    //      close — on CLOSE, not on selection change, which would yank focus mid-arrowing through a list.

    /// <summary>Marks an element so clicking it does not move keyboard focus. Applied to every button the
    /// toolbar builds; hosts adding their own to <see cref="LeadingItems"/>/<see cref="TrailingItems"/>
    /// get it applied automatically when the strip is built.</summary>
    private static T NoFocus<T>(T element) where T : FrameworkElement
    {
        element.AllowFocusOnInteraction = false;
        return element;
    }

    // Gives focus back to the editing surface. Used by every popup/dropdown close handler.
    private void ReturnFocusToEditor() => Target?.FocusEditor();

    // Wires a picker popup to hand focus back when it closes.
    private FlyoutBase ReturnsFocus(FlyoutBase flyout)
    {
        flyout.Closed += (_, _) => ReturnFocusToEditor();
        return flyout;
    }

    // Clears focus-on-interaction across a built subtree. The factories already do it for what this class
    // creates; this catches host items (whose content we don't control) and anything added later. Walks
    // the LOGICAL structure — at build time nothing is in the visual tree yet, so VisualTreeHelper is
    // empty. Depth is bounded by the strip's own nesting, and host items are shallow wrappers in practice.
    private static void ClearFocusOnInteraction(object? node, int depth = 0)
    {
        if (depth > 12) return; // a host could hand us anything; don't walk an arbitrary graph forever
        // The same pass names every tipped control for assistive tech (upstream #115): most buttons show only an icon, and
        // a screen reader had nothing to read for them. A name the element already has is kept.
        if (node is FrameworkElement fe && ToolTipService.GetToolTip(fe) is string tip && tip.Length > 0
            && string.IsNullOrEmpty(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(fe)))
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(fe, tip);
        switch (node)
        {
            case ButtonBase b: b.AllowFocusOnInteraction = false; break;
            case Panel panel:
                foreach (var child in panel.Children) ClearFocusOnInteraction(child, depth + 1);
                return;
            case Border border: ClearFocusOnInteraction(border.Child, depth + 1); return;
            case ContentControl cc: ClearFocusOnInteraction(cc.Content, depth + 1); return;
        }
    }

    // Builds a picker's panel the first time it opens: the colour palettes and the 80-cell table grid were made with every
    // strip build, and kept, though most are never opened (2026-11-09 — as the upstream toolbar).
    private static void ContentOnFirstOpen(Flyout flyout, Func<UIElement> build)
        => flyout.Opening += (_, _) => flyout.Content ??= build();

    private UIElement Build()
    {
        // Detach reused host (leading/trailing) items from the previous strip. FrameworkElement.Parent is
        // null before the toolbar is loaded, so clearing the old collection is the reliable way to reparent
        // them — adding an element that still has a parent throws (0x800F1000).
        _strip?.Children.Clear();
        var strip = new ToolbarWrapPanel { HorizontalSpacing = 4, VerticalSpacing = 2 };
        _strip = strip;

        // Reset reflected controls; only the ones the current level/state re-builds are re-assigned. Sync()
        // null-guards each, so a Minimal or read-only toolbar (a subset) reflects safely.
        _bold = _italic = _underline = _strike = _painter = null;
        _bullet = _number = _quote = _undo = _redo = _tableBtn = _imageBtn = _dividerBtn = _findBtn = null;
        _bulletPreview = _numberPreview = null;
        _font = _size = _heading = _align = null; _fontReflected = null;
        _spacingBox = null; _colorSwatch = _highlightSwatch = null;
        _zoom = _paper = _orient = null; _zoomFit = null; _marginLabel = null; _marginBox = null;
        _exportBtn = _importBtn = _printBtn = null;

        bool ro = Target?.IsReadOnly == true;
        _builtReadOnly = ro;
        _builtLanguage = RichEditorLocalization.Language;
        _builtFontChoices = Target?.FontFamilyChoices;
        _builtViewMode = Target?.ViewMode ?? RichEditorViewMode.Continuous;
        var lvl = EffectiveLevel();
        bool normal = lvl >= ToolbarLevel.Normal;
        bool maximum = lvl >= ToolbarLevel.Maximum;

        void Add(UIElement c) => strip.Children.Add(c);
        void AddSep() => strip.Children.Add(Sep());

        // Leading host items (always).
        foreach (var c in LeadingItems) Add(c);
        if (LeadingItems.Count > 0) AddSep();

        if (ro)
        {
            // Read-only = view toolbar: find + page/zoom + Export/Print (no editing controls, Import
            // hidden). Find works read-only, so a viewer keeps it.
            _findBtn = IconButton("🔎" + Mono, TipSc("Find", RichEditorShortcutId.Find),
                () => Target?.RaiseFindRequested(false), RichEditorIcon.Find);
            Add(_findBtn);
            if (ShowPageControls) { AddSep(); BuildPageControls(strip); }
            if (ShowFileActions) { AddSep(); BuildFileActions(strip); }
            if (ShowPrintAction) BuildPrintAction(strip);
        }
        else
        {
            // Group order mirrors the AvaloniaRichEditor original toolbar: history → character
            // toggles → colours → font face/size → paragraph style/align → lists·indent·spacing →
            // inserts (table/image/divider) → page/zoom → file actions.
            _undo = IconButton("↶", TipSc("Undo", RichEditorShortcutId.Undo), () => Target?.Undo(), RichEditorIcon.Undo);
            _redo = IconButton("↷", TipSc("Redo", RichEditorShortcutId.Redo), () => Target?.Redo(), RichEditorIcon.Redo);
            Add(_undo); Add(_redo); AddSep();

            _bold = ToggleBtn("B", TipSc("Bold", RichEditorShortcutId.Bold), () => Target?.ToggleBold(), bold: true, icon: RichEditorIcon.Bold);
            _italic = ToggleBtn("I", TipSc("Italic", RichEditorShortcutId.Italic), () => Target?.ToggleItalic(), italic: true, icon: RichEditorIcon.Italic);
            _underline = ToggleBtn("U", TipSc("Underline", RichEditorShortcutId.Underline), () => Target?.ToggleUnderline(), icon: RichEditorIcon.Underline,
                decorations: Windows.UI.Text.TextDecorations.Underline);
            _strike = ToggleBtn("S", TipSc("Strikethrough", RichEditorShortcutId.Strikethrough), () => Target?.ToggleStrikethrough(), icon: RichEditorIcon.Strikethrough,
                decorations: Windows.UI.Text.TextDecorations.Strikethrough);
            Add(_bold); Add(_italic); Add(_underline); Add(_strike);

            if (normal)
            {
                Add(ColorButton("A", Loc("TextColor"), false));
                Add(ColorButton("✎", Loc("Highlight"), true));
                _painter = ToggleBtn("🖌" + Mono, Loc("FormatPainter"), () => Target?.StartFormatPainter(), icon: RichEditorIcon.FormatPainter);
                Add(_painter);
                Add(IconButton("✕", Loc("ClearFormatting"), () => Target?.ClearFormatting(), RichEditorIcon.ClearFormatting));
            }
            AddSep();

            if (normal)
            {
                var font = MakeCombo(160, Loc("FontFamily")); _font = font;
                font.SelectionChanged += (_, _) => { if (!_suppress && font.SelectedItem is ComboBoxItem ci) Target?.SetRunFontFamily((string)ci.Content); };
                PopulateFontList();
                Add(font);
            }

            // Sizes read as points ("10 pt"), so the unit is explicit — the model/API speak pt. The
            // numeric value lives in Tag, keeping display text and the sync/apply value separate.
            var size = MakeCombo(86, Loc("FontSize")); _size = size;
            foreach (var s in FontSizes) size.Items.Add(new ComboBoxItem { Content = PtText(s), Tag = s });
            WidenToEntries(size);
            size.SelectionChanged += (_, _) => { if (!_suppress && size.SelectedItem is ComboBoxItem ci && ci.Tag is double v) Target?.SetFontSize(v); };
            foreach (var item in size.Items.OfType<ComboBoxItem>()) ReapplyOnRepick(size, item, static (ed, ci) => ed.SetFontSize((double)ci.Tag));
            Add(size);

            if (normal)
            {
                AddSep();
                var heading = MakeCombo(108, Loc("ParagraphStyle")); _heading = heading;
                heading.Items.Add(new ComboBoxItem { Content = Loc("BodyText"), Tag = 0 });
                for (int i = 1; i <= 6; i++) heading.Items.Add(new ComboBoxItem { Content = Loc("Heading" + i), Tag = i });
                WidenToEntries(heading);
                heading.SelectionChanged += (_, _) => { if (!_suppress && heading.SelectedItem is ComboBoxItem ci) Target?.SetHeading((int)ci.Tag); };
                foreach (var item in heading.Items.OfType<ComboBoxItem>()) ReapplyOnRepick(heading, item, static (ed, ci) => ed.SetHeading((int)ci.Tag));
                Add(heading);

                var align = MakeCombo(96, Loc("Alignment")); _align = align;
                void AddAlign(string text, TextAlignment a) => align.Items.Add(new ComboBoxItem { Content = text, Tag = a });
                AddAlign(Loc("AlignLeft"), TextAlignment.Left);
                AddAlign(Loc("AlignCenter"), TextAlignment.Center);
                AddAlign(Loc("AlignRight"), TextAlignment.Right);
                AddAlign(Loc("AlignJustify"), TextAlignment.Justify);
                WidenToEntries(align);
                align.SelectionChanged += (_, _) => { if (!_suppress && align.SelectedItem is ComboBoxItem ci) Target?.SetTextAlignment((TextAlignment)ci.Tag); };
                Add(align); AddSep();

                // Lists: each is a combo-style box [icon (toggles the list) | current marker | ▾ (glyph/format)].
                var bullet = BuildListBox(RichEditorIcon.BulletList, Loc("BulletList"), () => Target?.ToggleBullet(),
                    (ListMarkerStyle.Disc, "•"), (ListMarkerStyle.Circle, "◦"), (ListMarkerStyle.Square, "▪"), (ListMarkerStyle.Dash, "–"));
                _bullet = bullet.Icon; _bulletPreview = bullet.Preview;
                Add(bullet.Box);
                var number = BuildListBox(RichEditorIcon.NumberedList, Loc("NumberedList"), () => Target?.ToggleNumbering(),
                    (ListMarkerStyle.Decimal, "1."), (ListMarkerStyle.DecimalParen, "1)"),
                    (ListMarkerStyle.LowerAlpha, "a)"), (ListMarkerStyle.UpperAlpha, "A)"), (ListMarkerStyle.LowerRoman, "i)"));
                _number = number.Icon; _numberPreview = number.Preview;
                Add(number.Box);
                // Quote beside the lists: without it the default UI had no way to set one (the right-click item
                // needs ShowFormattingMenu, and there is no shortcut). Upstream decision, 2026-09-23.
                _quote = IconButton("❝", Loc("Quote"), () => Target?.ToggleQuote(), RichEditorIcon.Quote);
                Add(_quote);
                Add(IconButton("⇥", TipSc("IndentIncrease", RichEditorShortcutId.IndentIncrease), () => Target?.Indent(20), RichEditorIcon.IndentIncrease));
                Add(IconButton("⇤", TipSc("IndentDecrease", RichEditorShortcutId.IndentDecrease), () => Target?.Indent(-20), RichEditorIcon.IndentDecrease));
                Add(BuildLineSpacingControl());
                AddSep();

                _tableBtn = BaseButton("▦", Loc("InsertTable"), RichEditorIcon.InsertTable);
                _tableBtn.Flyout = BuildTableGridPicker();
                // One image button: inserts a block image; the right-click menu then offers "treat as character".
                _imageBtn = IconButton("🖼", Loc("InsertImage"), async () => await PickAndInsertImageAsync(), RichEditorIcon.InsertImage);
                _dividerBtn = IconButton("―", Loc("InsertDivider"), () => Target?.InsertDivider(), RichEditorIcon.InsertDivider);
                Add(_tableBtn); Add(_imageBtn); Add(_dividerBtn);

                // Find: opens whatever find UI the host wired to RichEditor.FindRequested (the built-in
                // bar in RichEditorView), the same path Ctrl+F takes. Hidden when find is disabled.
                AddSep();
                _findBtn = IconButton("🔎" + Mono, TipSc("Find", RichEditorShortcutId.Find),
                    () => Target?.RaiseFindRequested(false), RichEditorIcon.Find);
                Add(_findBtn);
            }

            // Maximum adds the page/zoom controls and file actions.
            if (maximum)
            {
                if (ShowPageControls) { AddSep(); BuildPageControls(strip); }
                if (ShowFileActions) { AddSep(); BuildFileActions(strip); }
                if (ShowPrintAction) BuildPrintAction(strip);
            }
        }

        // Host trailing items, after a separator.
        if (TrailingItems.Count > 0) AddSep();
        foreach (var c in TrailingItems) Add(c);

        // Host-supplied Leading/TrailingItems come through here too — see ClearFocusOnInteraction.
        foreach (var child in strip.Children) ClearFocusOnInteraction(child);
        return new Border { Padding = new Thickness(4), Child = strip };
    }

    // A flyout presenter with no default padding / min-size, so a flyout hugs its content (the default
    // presenter adds ~12px padding and a min-size, which dwarfs the small grid picker).
    internal static Style TightFlyoutPresenter()
    {
        var s = new Style(typeof(FlyoutPresenter));
        s.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
        s.Setters.Add(new Setter(FrameworkElement.MinWidthProperty, 0.0));
        s.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 0.0));
        return s;
    }

    // Draw-to-size table picker: hover the grid to choose rows×columns, click to arm the size drag.
    private const int GridRows = 8, GridCols = 10;
    internal Func<Windows.System.VirtualKey, bool>? _tableGridKey; // the picker's keys, once it has been opened
    private Flyout BuildTableGridPicker()
    {
        var flyout = new Flyout { FlyoutPresenterStyle = TightFlyoutPresenter() };
        ReturnsFocus(flyout); // the popup takes focus while open; give it back on close
        ContentOnFirstOpen(flyout, () =>
        {
        var root = new StackPanel { Spacing = 4, Padding = new Thickness(2) };
        var label = new TextBlock { Text = "1 × 1", HorizontalAlignment = HorizontalAlignment.Center, FontSize = 12 };
        var grid = new Grid();
        for (int c = 0; c < GridCols; c++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int r = 0; r < GridRows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var idle = new SolidColorBrush(Color.FromArgb(255, 0xE4, 0xE4, 0xE4));
        var hot = new SolidColorBrush(Color.FromArgb(255, 0x60, 0xA0, 0xE0));
        var border = new SolidColorBrush(Color.FromArgb(255, 0xAA, 0xAA, 0xAA));
        var cells = new Border[GridRows, GridCols];
        int curR = 0, curC = 0;

        void Highlight(int rr, int cc)
        {
            curR = Math.Clamp(rr, 0, GridRows - 1);
            curC = Math.Clamp(cc, 0, GridCols - 1);
            for (int r = 0; r < GridRows; r++)
                for (int c = 0; c < GridCols; c++)
                    cells[r, c].Background = (r <= curR && c <= curC) ? hot : idle;
            label.Text = $"{curR + 1} × {curC + 1}";
        }

        // Pick rows×cols here; then drag on the document to set the table's size. With the keyboard it goes in at the
        // caret: there is no drag to wait for.
        void Commit(int rr, int cc, bool draw)
        {
            if (draw) Target?.BeginTableDraw(rr + 1, cc + 1); else Target?.InsertTable(rr + 1, cc + 1);
            flyout.Hide();
        }

        for (int r = 0; r < GridRows; r++)
            for (int c = 0; c < GridCols; c++)
            {
                var cell = new Border
                {
                    Width = 16, Height = 16, Margin = new Thickness(1),
                    Background = idle, BorderBrush = border, BorderThickness = new Thickness(0.5),
                };
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                int rr = r, cc = c;
                cell.PointerEntered += (_, _) => Highlight(rr, cc);
                cell.Tapped += (_, _) => Commit(rr, cc, draw: true);
                cells[r, c] = cell;
                grid.Children.Add(cell);
            }
        Highlight(0, 0);
        root.Children.Add(grid);
        root.Children.Add(label);
        // The keyboard picks too (upstream #116): the grid was pointer-only. A panel takes no focus, so a focusable
        // host holds it; it is focused once the popup is up, and each opening starts again from 1 × 1.
        var host = new ContentControl
        {
            Content = root, IsTabStop = true, UseSystemFocusVisuals = true,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(host, Loc("InsertTable"));
        host.KeyDown += (_, e) => { if (_tableGridKey!(e.Key)) e.Handled = true; };
        _tableGridKey = key =>
        {
            switch (key)
            {
                case Windows.System.VirtualKey.Up: Highlight(curR - 1, curC); break;
                case Windows.System.VirtualKey.Down: Highlight(curR + 1, curC); break;
                case Windows.System.VirtualKey.Left: Highlight(curR, curC - 1); break;
                case Windows.System.VirtualKey.Right: Highlight(curR, curC + 1); break;
                case Windows.System.VirtualKey.Enter:
                case Windows.System.VirtualKey.Space: Commit(curR, curC, draw: false); break;
                case Windows.System.VirtualKey.Escape: flyout.Hide(); break;
                default: return false;
            }
            return true;
        };
        flyout.Opened += (_, _) =>
        {
            Highlight(0, 0);
            DispatcherQueue.TryEnqueue(() => host.Focus(FocusState.Keyboard));
        };
        return host;
        });
        return flyout;
    }

    private async Task PickAndInsertImageAsync()
    {
        if (Target == null) return;
        try
        {
            if (_imagePicker == null)
            {
                // No host picker: the editor's own, which only needs the window handle the file actions use.
                if (WindowHandle != 0) await Target.InsertImageFromFileAsync(WindowHandle);
                return;
            }
            var (editor, doc) = (Target, Target.Document);
            var bytes = await _imagePicker();
            // The host's picker can outlast a document swap, as the built-in one can (InsertImageFromFileAsync): the picture
            // went into the document opened meanwhile, or into the next Target.
            if (bytes is { Length: > 0 } && ReferenceEquals(editor.Document, doc)) editor.InsertImageBlock(bytes);
        }
        // host picker failed/cancelled
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
    }

    // A combo-style list control: a bordered box of [icon (toggles the list) | current marker | ▾ (style
    // menu)]. Returns the box plus the icon button and preview label so Sync can highlight the active state
    // and show the caret paragraph's current marker.
    private (Border Box, Button Icon, TextBlock Preview) BuildListBox(
        RichEditorIcon iconKind, string tip, Action toggle, params (ListMarkerStyle Style, string Glyph)[] options)
    {
        var icon = new Button
        {
            Content = IconOrText(iconKind, options[0].Glyph),
            Background = ClearBrush, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(3),
            Padding = new Thickness(4, 2, 2, 2), MinWidth = 0, VerticalAlignment = VerticalAlignment.Center,
        };
        icon.Click += (_, _) => toggle();
        ToolTipService.SetToolTip(icon, tip);

        var preview = new TextBlock
        {
            Text = options[0].Glyph, FontSize = 12, MinWidth = 16,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };

        // Styles only — no "없음" entry. Removal is the icon button immediately to the left of this
        // dropdown (its toggle now clears the whole list state, nesting level included), so a "none"
        // item here was a second door to the same command and mixed a non-style into a style picker.
        // Word/HWP pickers do carry one; Google Docs doesn't, and with a complete toggle the simpler
        // shape wins. The explicit, labelled "목록 제거" survives in the right-click menu.
        var menu = new MenuFlyout();
        ReturnsFocus(menu);
        foreach (var (style, g) in options)
        {
            var s = style;
            var item = new MenuFlyoutItem { Text = g };
            item.Click += (_, _) => Target?.SetListStyle(s);
            menu.Items.Add(item);
        }
        var caret = new Button
        {
            Content = SmallChevron(),
            Background = ClearBrush, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(3),
            Padding = new Thickness(2, 0, 2, 0), MinWidth = 16, VerticalAlignment = VerticalAlignment.Center,
            Flyout = menu,
        };
        ToolTipService.SetToolTip(caret, tip);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(icon);
        row.Children.Add(preview);
        row.Children.Add(caret);
        var box = new Border
        {
            Child = row,
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 0xDC, 0xDC, 0xDC)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(4, 0, 4, 0),
            Height = CtlHeight, VerticalAlignment = VerticalAlignment.Center,
        };
        return (box, icon, preview);
    }

    // Line-spacing control: a bordered box (matching the list boxes) holding the glyph, an editable % box,
    // tight ▲▼ steppers (±10%) and a ▾ presets dropdown. Each maps to Paragraph.LineSpacing = %/100.
    private Border BuildLineSpacingControl()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(AsElement(IconOrText(RichEditorIcon.LineSpacing, "↕")));

        _spacingBox = new TextBox
        {
            Text = "100%", MinWidth = 36, FontSize = 12, MinHeight = 0,
            Padding = new Thickness(2, 1, 2, 1), BorderThickness = new Thickness(0),
            Background = ClearBrush, TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
        };
        // Each commit applies a line spacing, and that pushes an undo checkpoint — so one Enter must
        // produce exactly one. Returning focus below raises LostFocus, whose own Commit is suppressed.
        bool committing = false;
        var box = _spacingBox;
        void Commit()
        {
            // Left as it was shown: a click in and out changes nothing — not even a selection mixing spacings, where the
            // box shows only the caret's. A box the toolbar has replaced since (it was rebuilt while this one had the
            // focus) has nothing more to say: what is read below is the new one's (upstream round 37).
            if (committing || !ReferenceEquals(_spacingBox, box) || box.Text == _spacingShown) return;
            committing = true;
            try { ApplySpacingPercent(CurrentSpacingPercent(), onlyIfChanged: true); }
            finally { committing = false; }
        }
        // The box is a real edit field, so it takes focus on purpose (unlike the buttons). Enter means
        // "done" — commit AND hand focus back, or the caret stays hidden and typing goes on landing here.
        _spacingBox.KeyDown += (_, e) =>
        {
            // Esc abandons the typed value (upstream #116): the box shows the caret paragraph's spacing again.
            if (e.Key == Windows.System.VirtualKey.Escape)
            {
                e.Handled = true;
                committing = true;
                try { ReturnFocusToEditor(); Sync(); }
                finally { committing = false; }
                return;
            }
            if (e.Key != Windows.System.VirtualKey.Enter) return;
            e.Handled = true;
            committing = true;
            // Sync: a value that went nowhere (a picture is held selected) is not left in the box.
            try { ApplySpacingPercent(CurrentSpacingPercent(), onlyIfChanged: true); ReturnFocusToEditor(); Sync(); }
            finally { committing = false; }
        };
        _spacingBox.LostFocus += (_, _) => Commit();
        ToolTipService.SetToolTip(_spacingBox, Loc("LineSpacing"));
        row.Children.Add(_spacingBox);

        var menu = new MenuFlyout();
        ReturnsFocus(menu);
        foreach (var pct in SpacingPercents)
        {
            int p = pct;
            var item = new MenuFlyoutItem { Text = p + "%" };
            item.Click += (_, _) => ApplySpacingPercent(p);
            menu.Items.Add(item);
        }
        var presets = new Button
        {
            Content = SmallChevron(),
            Background = ClearBrush, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(3),
            Padding = new Thickness(2, 0, 2, 0), MinWidth = 16, VerticalAlignment = VerticalAlignment.Center,
            Flyout = menu,
        };
        ToolTipService.SetToolTip(presets, Loc("LineSpacing"));

        var steppers = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
        steppers.Children.Add(StepButton(up: true, +10));
        steppers.Children.Add(StepButton(up: false, -10));

        row.Children.Add(presets);
        row.Children.Add(steppers);
        return new Border
        {
            Child = row,
            BorderBrush = new SolidColorBrush(Color.FromArgb(255, 0xDC, 0xDC, 0xDC)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 0, 4, 0),
            Height = CtlHeight, VerticalAlignment = VerticalAlignment.Center,
        };
    }

    private Button StepButton(bool up, int delta)
    {
        var b = new Button
        {
            Content = new FontIcon { FontFamily = new FontFamily(ToolbarIcons.SymbolFonts), Glyph = ((char)(up ? 0xE70E : 0xE70D)).ToString(), FontSize = 8 },
            Width = 16, Height = 11, Padding = new Thickness(0),
            Background = ClearBrush, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(2),
            VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        b.Click += (_, _) =>
        {
            int cur = CurrentSpacingPercent();
            if (delta < 0 && cur <= 100) return; // below the box's own floor already (90% in a file): a step down went UP to it
            ApplySpacingPercent(cur + delta);
        };
        return b;
    }

    // The percentage in the spacing box, rounded to a whole one; 100 when empty/unparsable. (Read by its digits alone,
    // "112.5%" was 1125.)
    private int CurrentSpacingPercent()
    {
        var m = System.Text.RegularExpressions.Regex.Match(_spacingBox?.Text ?? "", @"[0-9]+(?:[.,][0-9]+)?");
        return m.Success && double.TryParse(m.Value.Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out double p) && p >= 0.5 ? (int)Math.Round(Math.Min(p, 1e6)) : 100;
    }

    private string? _spacingShown; // what Sync last put in the box
    private int _spacingDocument;  // the document it was read from (RichEditor.DocumentLoadGeneration)

    private void ShowSpacing(int pct)
    {
        _spacingShown = pct + "%";
        if (_spacingBox != null) _spacingBox.Text = _spacingShown;
    }

    // Clamps a line-spacing %, reflects it in the box, and applies it to the selected paragraphs.
    // onlyIfChanged (the box's own commit): leaving the box with the value it already showed — a click in and out —
    // pushed an undo step and marked the document modified (upstream #116). The steppers and presets always apply.
    private void ApplySpacingPercent(int pct, bool onlyIfChanged = false)
    {
        // Before the clamp: a file's 90% is below what the box takes, and leaving it alone must not make it 100%. All the
        // selected paragraphs, not the caret's: the value it shows can still be new to the others.
        if (onlyIfChanged && Target?.SelectionShowsLineSpacing(pct) == true) { ShowSpacing(pct); return; }
        pct = Math.Clamp(pct, 100, 1000);
        ShowSpacing(pct);
        Target?.SetLineSpacing(pct / 100.0);
    }

    // ---- caret-state reflection -------------------------------------------
    private void Sync()
    {
        var rt = Target;
        // Read-only toggled since the last Build → rebuild (edit toolbar ⇄ view toolbar).
        if (rt != null && rt.IsReadOnly != _builtReadOnly) Content = Build();
        // Page view toggled → rebuild: the paper, orientation and margin fields exist only in page view.
        else if (rt != null && rt.ViewMode != _builtViewMode) Content = Build();
        if (rt == null) return;

        _suppress = true;
        try
        {
            var f = rt.GetCaretFormat();
            if (_bold != null) SetActive(_bold, f.Bold);
            if (_italic != null) SetActive(_italic, f.Italic);
            if (_underline != null) SetActive(_underline, f.Underline);
            if (_strike != null) SetActive(_strike, f.Strike);
            if (_bullet != null) SetActive(_bullet, f.List == ListKind.Bullet);
            if (_number != null) SetActive(_number, f.List == ListKind.Ordered);
            if (_quote != null) SetActive(_quote, f.Quote);
            if (_painter != null) SetActive(_painter, rt.IsFormatPainterActive);

            // List previews show the caret paragraph's current marker, full-ink when that list kind is
            // active and dimmed otherwise.
            if (_bulletPreview != null)
            {
                bool bulletOn = f.List == ListKind.Bullet;
                _bulletPreview.Text = RichEditor.ListMarkerText(ListKind.Bullet, bulletOn ? f.ListMarker : ListMarkerStyle.Default, 1);
                _bulletPreview.Foreground = bulletOn ? BlackInk : DimInk;
            }
            if (_numberPreview != null)
            {
                bool numberOn = f.List == ListKind.Ordered;
                _numberPreview.Text = RichEditor.ListMarkerText(ListKind.Ordered, numberOn ? f.ListMarker : ListMarkerStyle.Default, 1);
                _numberPreview.Foreground = numberOn ? BlackInk : DimInk;
            }

            // Picker bars follow the caret's run: explicit colours show as-is, defaults fall back to
            // black text / "no highlight" grey. (ReflectPickerColor null-guards the swatches.)
            ReflectPickerColor(false, f.Foreground is { } fg ? new SolidColorBrush(fg) : BlackInk);
            ReflectPickerColor(true, f.Background is { } bg ? new SolidColorBrush(bg) : NoColorBrush);

            if (_font != null)
            {
                string fam = f.FontFamily ?? rt.DefaultFontFamily;
                // Against what the box shows too: a pick that did not take (with a picture selected, say) leaves the caret's
                // font as it was, and the box went on showing the picked one.
                string? shown = (_font.SelectedItem as ComboBoxItem)?.Content as string;
                if (fam != _fontReflected || (shown != null && shown != fam)) { SelectByContent(_font, fam); _fontReflected = fam; }
            }
            if (_size != null)
            {
                // Off-ladder sizes (e.g. 10.5 pt from a pasted document) have no item — show them via
                // PlaceholderText rather than leaving the combo blank (same trick as the zoom combo).
                double fs = f.FontSize > 0 ? f.FontSize : BodySizePt;
                ComboBoxItem? hit = null;
                foreach (var it in _size.Items)
                    if (it is ComboBoxItem ci && ci.Tag is double d && Math.Abs(d - fs) < 0.01) { hit = ci; break; }
                if (hit != null) _size.SelectedItem = hit;
                else { _size.SelectedIndex = -1; _size.PlaceholderText = PtText(fs); }
            }
            if (_heading != null) SelectByTag(_heading, f.Heading);
            if (_align != null) SelectByTag(_align, f.Align);

            // Spacing box shows the caret paragraph's current % (unset = the HWP default 160%). Don't
            // overwrite while the user is editing the field - unless the document changed under it: a value typed for the old
            // one was applied to the new one when the box lost the focus.
            int document = rt.DocumentLoadGeneration;
            if (_spacingBox != null && (_spacingBox.FocusState == FocusState.Unfocused || document != _spacingDocument))
            {
                _spacingDocument = document;
                ShowSpacing(RichEditor.ShownSpacingPercent(f.LineSpacing));
            }

            if (_undo != null) _undo.IsEnabled = rt.CanUndo;
            if (_redo != null) _redo.IsEnabled = rt.CanRedo;
            if (_tableBtn != null) _tableBtn.Visibility = rt.AllowTables ? Visibility.Visible : Visibility.Collapsed;
            if (_imageBtn != null)
            {
                _imageBtn.Visibility = rt.AllowImages ? Visibility.Visible : Visibility.Collapsed;
                // Enabled, it did nothing at all with neither a host picker nor a window handle (measured
                // 2026-09-14): PickAndInsertImageAsync returned silently. Upstream falls back to its own picker.
                _imageBtn.IsEnabled = _imagePicker != null || WindowHandle != 0;
            }
            // The divider belongs to the insert group: shown while tables OR images are allowed, like the
            // context menu's divider item (and upstream's toolbar). It used to stay visible regardless.
            if (_dividerBtn != null) _dividerBtn.Visibility = rt.AllowTables || rt.AllowImages ? Visibility.Visible : Visibility.Collapsed;
            if (_findBtn != null) _findBtn.Visibility = rt.AllowFindReplace && rt.HasFindUi ? Visibility.Visible : Visibility.Collapsed;
            SyncPage();        // reflect zoom/paper/orientation state
            SyncFileActions(); // Print/Import button visibility
            SyncLines();
        }
        finally { _suppress = false; }
    }

    private static void SetActive(ToggleButton b, bool active)
    {
        b.IsChecked = active;
        b.Background = active ? ActiveBrush : ClearBrush;
    }

    // List-box icon buttons aren't ToggleButtons; reflect active state via background only.
    private static void SetActive(Button b, bool active) => b.Background = active ? ActiveBrush : ClearBrush;

    private static void SelectByContent(ComboBox combo, string content)
    {
        foreach (var item in combo.Items)
            if (item is ComboBoxItem ci && (string)ci.Content == content) { combo.SelectedItem = ci; return; }
        combo.SelectedIndex = -1;
    }

    private static void SelectByTag(ComboBox combo, object tag)
    {
        foreach (var item in combo.Items)
            if (item is ComboBoxItem ci && Equals(ci.Tag, tag)) { combo.SelectedItem = ci; return; }
        combo.SelectedIndex = -1;
    }

    // A line stands between two groups that show something: a group can be hidden as a whole (find, print, the inserts).
    // The host's items count whether they show or not, as nothing tells when one of them is shown.
    private void SyncLines()
    {
        if (_strip == null) return;
        UIElement? waiting = null;
        bool any = false;
        foreach (var c in _strip.Children)
        {
            if (c is Border { Tag: { } tag } && tag == Line)
            {
                if (any && waiting == null) waiting = c;
                else c.Visibility = Visibility.Collapsed;
            }
            else if (c.Visibility == Visibility.Visible || LeadingItems.Contains(c) || TrailingItems.Contains(c))
            {
                if (waiting != null) waiting.Visibility = Visibility.Visible;
                (waiting, any) = (null, true);
            }
        }
        if (waiting != null) waiting.Visibility = Visibility.Collapsed;
    }
    private static readonly object Line = new();

    // ---- small widget builders --------------------------------------------
    // Fixed-height group divider (a full-line bar looked heavy; wrap-panel centering aligns it).
    // Small extra margin so group gaps (spacing 4 + 2×2) read wider than in-group gaps (4).
    private static UIElement Sep() => new Border
    {
        Tag = Line,
        Width = 1, Height = 20, Margin = new Thickness(2, 0, 2, 0),
        Background = new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)),
    };

    // Icon precedence: host override (RichEditorIcons.Provider) > built-in vector icon
    // (ToolbarIcons.CreateVector, the upstream peer's pictures) > styled-text fallback (`text` — the letters
    // B/I/U/S by design, as upstream). The Segoe glyphs (ToolbarIcons.Create) are the context menu's.
    private static object IconOrText(RichEditorIcon? icon, string text)
        => (icon is { } k ? RichEditorIcons.TryCreate(k) ?? ToolbarIcons.CreateVector(k) : null) ?? (object)text;

    // A vector icon is drawn in fixed ink, so unlike a FontIcon it does not follow the button's disabled
    // foreground: dim it with the button (undo/redo with no history).
    // A property callback, not IsEnabledChanged: that event is not raised synchronously for a local set (and
    // not at all off the live tree), so the first Sync after a build left undo looking enabled.
    private static void DimVectorIconWhenDisabled(ContentControl button)
    {
        if (button.Content is not Viewbox icon) return;
        void Sync() => icon.Opacity = button.IsEnabled ? 1 : 0.4;
        button.RegisterPropertyChangedCallback(Control.IsEnabledProperty, (_, _) => Sync());
        Sync();
    }

    private Button IconButton(string glyph, string tip, Action act, RichEditorIcon? icon = null)
    {
        var b = BaseButton(glyph, tip, icon);
        b.Click += (_, _) => act();
        return b;
    }

    private Button IconButton(string glyph, string tip, Func<Task> act, RichEditorIcon? icon = null)
    {
        var b = BaseButton(glyph, tip, icon);
        b.Click += async (_, _) => await act();
        return b;
    }

    private static Button BaseButton(string glyph, string tip, RichEditorIcon? icon = null)
    {
        var b = new Button
        {
            // AsElement centres + tightens text fallbacks (▦ table, ✕ clear, ⇥/⇤ indent) so they
            // line up with the FontIcon buttons instead of sitting low as raw strings.
            Content = AsElement(IconOrText(icon, glyph)),
            Width = BtnWidth,
            Height = CtlHeight,
            Padding = new Thickness(0),
            Background = ClearBrush,
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        ToolTipService.SetToolTip(b, tip);
        DimVectorIconWhenDisabled(b);
        return NoFocus(b); // the caret must survive a button click — see the focus discipline section
    }

    private ToggleButton ToggleBtn(string glyph, string tip, Action act, bool bold = false, bool italic = false, RichEditorIcon? icon = null,
        Windows.UI.Text.TextDecorations decorations = Windows.UI.Text.TextDecorations.None)
    {
        var content = AsElement(IconOrText(icon, glyph)); // centred + tight, like the icon buttons
        // The styled letters (B I U S) show what they do — U underlined, S struck through, as upstream.
        if (content is TextBlock letter) letter.TextDecorations = decorations;
        var b = new ToggleButton
        {
            Content = content,
            Width = BtnWidth,
            Height = CtlHeight,
            Padding = new Thickness(0),
            Background = ClearBrush,
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            // Letter styling only matters for the text fallback; a FontIcon ignores it.
            FontWeight = bold ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal,
            FontStyle = italic ? FontStyle.Italic : FontStyle.Normal,
        };
        ToolTipService.SetToolTip(b, tip);
        ApplyToggleCheckedStyle(b);
        // Drive on click; Sync() owns IsChecked, so don't react to Checked/Unchecked (would double-toggle).
        // Even when the command changed nothing (underline on a link, which is always drawn underlined): the click itself
        // flips the button, and with no status event after it the button stayed wrong.
        b.Click += (_, _) => { if (!_suppress) { act(); Sync(); } };
        return NoFocus(b);
    }

    // Retints the ToggleButton template's Checked visual states. Without this the checked background
    // comes from the theme's accent brushes (solid blue + white glyph) regardless of what we assign to
    // Background, because the Checked visual state overwrites it.
    private static void ApplyToggleCheckedStyle(ToggleButton b)
    {
        b.Resources["ToggleButtonBackgroundChecked"] = ActiveBrush;
        b.Resources["ToggleButtonBackgroundCheckedPointerOver"] = ActiveHoverBrush;
        b.Resources["ToggleButtonBackgroundCheckedPressed"] = ActiveHoverBrush;
        b.Resources["ToggleButtonForegroundChecked"] = BlackInk;
        b.Resources["ToggleButtonForegroundCheckedPointerOver"] = BlackInk;
        b.Resources["ToggleButtonForegroundCheckedPressed"] = BlackInk;
        b.Resources["ToggleButtonBorderBrushChecked"] = ClearBrush;
        b.Resources["ToggleButtonBorderBrushCheckedPointerOver"] = ClearBrush;
        b.Resources["ToggleButtonBorderBrushCheckedPressed"] = ClearBrush;
    }

    private const double ComboPadLeft = 10, ComboPadRight = 6;
    private const double ComboArrowWidth = 38; // the arrow's column in WinUI's ComboBox template

    // Widens a filled box to its longest entry, so none is cut in whatever language the strip speaks: the width given to
    // MakeCombo is only the least. Leaving Width unset would not do — a ComboBox then takes the width of the entry that is
    // chosen, and every pick moves what stands after it. The font box is left alone: how long a font's name gets is not ours.
    private static void WidenToEntries(ComboBox c)
    {
        var text = new TextBlock { FontSize = ComboFontSize };
        double widest = 0;
        foreach (var item in c.Items)
        {
            text.Text = (item as ComboBoxItem)?.Content as string ?? "";
            text.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            widest = Math.Max(widest, text.DesiredSize.Width);
        }
        // + 2: at a display scale such as 125 % the padding and the arrow's column are each rounded to whole pixels.
        c.Width = Math.Max(c.Width, Math.Ceiling(widest + ComboPadLeft + ComboPadRight + ComboArrowWidth) + 2);
    }

    // `width` is the least the box gets; see WidenToEntries.
    private ComboBox MakeCombo(double width, string tip)
    {
        // No margin: the wrap panel's HorizontalSpacing is the single source of gaps, so the space
        // between any two strip controls is identical (per-control margins made combo gaps wider).
        // FontSize pinned so every combo's selected value renders at the same point size (the font-name
        // items still show in their own typeface — a feature — just at the uniform size).
        // MinHeight too: the default ComboBox style pins TextControlThemeMinHeight (32), which would
        // clamp a smaller Height right back up and leave the combos taller than the buttons.
        var c = new ComboBox
        {
            Width = width,
            FontSize = ComboFontSize,
            Height = CtlHeight,
            MinHeight = CtlHeight,
            Padding = new Thickness(ComboPadLeft, 0, ComboPadRight, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(c, tip);
        // A combo legitimately needs focus while its list is open, so it can't simply refuse it like the
        // buttons do. Hand focus back once the dropdown CLOSES — doing it on SelectionChanged instead
        // would yank focus away while arrowing through an open list. Every combo in the strip (including
        // the page/zoom ones in RichEditorToolbar.PageFile) is built here, so this is the single point.
        c.DropDownClosed += (_, _) => ReturnFocusToEditor();
        return c;
    }

    // A palette + hex-input flyout button. The face is the picker glyph over a thin bar that shows the
    // caret's current colour (updated in Sync). `highlight` selects foreground vs highlight (background).
    private Button ColorButton(string glyph, string tip, bool highlight)
    {
        var initial = new SolidColorBrush(highlight ? Color.FromArgb(255, 0xFF, 0xF1, 0x76) : Colors.Black);

        // Text colour keeps the plain "A" letter (a FontColor FontIcon carries its own colour element,
        // which doubles up awkwardly with the bar); the highlight face uses the real Highlight pen icon
        // so its visual weight matches the other 16px FontIcons (the ✎ text glyph looked undersized).
        var glyphEl = highlight
            ? RichEditorIcons.TryCreate(RichEditorIcon.Highlight) ?? ToolbarIcons.CreateVector(RichEditorIcon.Highlight, 16) ?? AsElement(glyph)
            : AsElement(glyph);
        var swatch = new Border
        {
            Height = 6, MinWidth = 24, CornerRadius = new CornerRadius(1),
            Background = initial, Margin = new Thickness(0, 2, 0, 0),
        };
        if (highlight) _highlightSwatch = swatch; else _colorSwatch = swatch;
        var face = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        face.Children.Add(glyphEl);
        face.Children.Add(swatch);

        var btn = new Button
        {
            Content = face,
            Width = BtnWidth,
            Height = CtlHeight,
            // Tight: the face stacks a glyph over the colour bar, which needs the full 28px box.
            Padding = new Thickness(0),
            Background = ClearBrush,
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        ToolTipService.SetToolTip(btn, tip);

        var flyout = new Flyout();
        ReturnsFocus(flyout); // ditto — a swatch/hex click must leave the caret where it was
        void Apply(Color? c)
        {
            if (Target == null) return;
            // Before the command: one that does nothing, with a picture held selected, has the button put back (Sync).
            ReflectPickerColor(highlight, c is { } cc ? new SolidColorBrush(cc) : (highlight ? NoColorBrush : BlackInk));
            if (highlight) Target.SetHighlight(c);
            else Target.SetForeground(c); // null = back to the automatic default (theme-aware)
            flyout.Hide();
        }

        ContentOnFirstOpen(flyout, () =>
        {
        // 8-column palette: fixed-size swatches in a width-capped wrap panel wrap to 5 rows of 8.
        var grid = new ToolbarWrapPanel { Width = 8 * 24, HorizontalSpacing = 0, VerticalSpacing = 0 };
        foreach (var hex in Palette)
        {
            var color = ParseHex(hex);
            var sw = new Button
            {
                Background = new SolidColorBrush(color),
                Width = 22, Height = 22, Margin = new Thickness(1), Padding = new Thickness(0),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(255, 0x80, 0x80, 0x80)),
            };
            sw.Click += (_, _) => Apply(color);
            grid.Children.Add(sw);
        }

        var panel = new StackPanel { Spacing = 6, Width = 200, Padding = new Thickness(4) };
        panel.Children.Add(grid);

        // "No highlight" / "Automatic (default)": both clear the explicit color back to null. The
        // foreground previously had no way back to the automatic default short of ClearFormatting.
        var none = new Button { Content = Loc(highlight ? "NoHighlight" : "AutoColor"), HorizontalAlignment = HorizontalAlignment.Stretch };
        none.Click += (_, _) => Apply(null);
        panel.Children.Add(none);

        var hexRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var hexBox = new TextBox { PlaceholderText = "#RRGGBB", Width = 110 };
        var applyBtn = new Button { Content = Loc("Apply") };
        // Enter applies too, and the box has a name for assistive tech: its placeholder is all it showed (upstream #117).
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(hexBox, Loc(highlight ? "Highlight" : "TextColor") + " (#RRGGBB)");
        void ApplyHex() { if (TryParseHex(hexBox.Text, out var c)) Apply(c); }
        hexBox.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { ApplyHex(); e.Handled = true; } };
        applyBtn.Click += (_, _) => ApplyHex();
        hexRow.Children.Add(hexBox);
        hexRow.Children.Add(applyBtn);
        panel.Children.Add(hexRow);

        return panel;
        });
        btn.Flyout = flyout;
        return btn;
    }

    // Pushes `brush` onto the relevant picker's current-colour bar.
    private void ReflectPickerColor(bool highlight, Brush brush)
    {
        if (highlight) { if (_highlightSwatch != null) _highlightSwatch.Background = brush; }
        else { if (_colorSwatch != null) _colorSwatch.Background = brush; }
    }

    // Small dropdown chevron (Segoe Fluent ChevronDown) — the "▾" text glyph rendered at wildly
    // different sizes depending on the fallback font; a 10px FontIcon is identical everywhere.
    private static UIElement SmallChevron() => new FontIcon
    {
        FontFamily = new FontFamily(ToolbarIcons.SymbolFonts),
        Glyph = ((char)0xE70D).ToString(), // ChevronDown
        FontSize = 10,
        VerticalAlignment = VerticalAlignment.Center,
    };

    // Coerces an IconOrText result (UIElement or string) into a centred element for a button face.
    // Text fallbacks render at the object-icon size with TIGHT line bounds — otherwise the glyph's
    // ascent/descent padding pushes it off the vertical centre that FontIcons sit on (this is why a
    // raw-string "▦" table glyph looked low and wide next to the image FontIcon).
    private static UIElement AsElement(object content)
        => content as UIElement ?? new TextBlock
        {
            Text = content.ToString(), FontSize = 15,
            TextLineBounds = Microsoft.UI.Xaml.TextLineBounds.Tight,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

    private static Color ParseHex(string hex) => TryParseHex(hex, out var c) ? c : Colors.Black;

    private static bool TryParseHex(string? hex, out Color color)
    {
        color = Colors.Black;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        var s = hex.Trim().TrimStart('#');
        if (s.Length != 6 && s.Length != 8) return false;
        if (!uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var v)) return false;
        byte a = s.Length == 8 ? (byte)(v >> 24) : (byte)255;
        byte r = (byte)((v >> (s.Length == 8 ? 16 : 16)) & 0xFF);
        byte g = (byte)((v >> 8) & 0xFF);
        byte b = (byte)(v & 0xFF);
        color = Color.FromArgb(a, r, g, b);
        return true;
    }
}
