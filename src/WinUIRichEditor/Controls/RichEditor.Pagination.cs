using System;
using System.Collections.Generic;
using Windows.Foundation;
using Microsoft.UI.Xaml;
using Microsoft.Graphics.Canvas.Text;
using WinUIRichEditor.Documents;

namespace WinUIRichEditor.Controls;

// Pagination — increment 1: page-size/orientation properties, paper dimensions, and a paged wrap width
// (text reflows to the paper's content width). The visual page stack + line-aware breaks (the doc→view
// coordinate transform), print, and PDF build on this in later increments. Default PageSize is
// Continuous, so the existing continuous rendering is unchanged unless a host opts into a paper size.
public partial class RichEditor
{
    internal const double A4PageWidth = 794;
    internal const double A4PageHeight = 1123;
    // The page margins in DIPs, from PageMargin (millimetres). Every reader of the margins goes through these
    // four, so the conversion lives in one place. They were two constants (48 x 40 DIP) until the margins
    // became a document setting (upstream PR #50/#52, ported 2026-09-24).
    //
    // Rounded to whole DIPs (at most 0.13 mm off; the document keeps the exact millimetres): 15 mm is 56.69 DIP,
    // which puts the content box — and the page clip, which Win2D antialiases — on a fractional pixel. A table's
    // outer border there came out at 60% of an interior line even drawn inside its box (measured). Every walker,
    // the clip, the transforms and the hit-tests read these four, so the rounding cannot make them disagree.
    internal double PagePadLeft => Math.Round(Margins.LeftDips);
    internal double PagePadRight => Math.Round(Margins.RightDips);
    internal double PagePadTop => Math.Round(Margins.TopDips);
    internal double PagePadBottom => Math.Round(Margins.BottomDips);
    private Documents.PageMargins Margins => _shownSetup?.Margin ?? PageMargin;
    internal const double PageGap = 14;    // grey desk gap between stacked pages (page view)

    // ---- visual zoom -------------------------------------------------------
    // Engine-level zoom: the document lays out in LOGICAL coordinates exactly as at 1.0, then the render
    // session is scaled and the canvas sized by this factor, so glyphs re-rasterize crisply at any zoom
    // (no bitmap scaling). All view↔doc coordinate conversion folds the factor in at one place
    // (ViewToDoc / DocToView), so input, caret, and hit-testing stay correct under zoom.
    internal const double MinZoom = 0.25, MaxZoom = 5.0;

    /// <summary>Visual zoom for the document (1.0 = 100%). Text stays crisp at any factor; clamped to
    /// [0.25, 5.0]. The host chrome (toolbar/status bar) is unaffected.</summary>
    public static readonly DependencyProperty ZoomProperty = DependencyProperty.Register(
        nameof(Zoom), typeof(double), typeof(RichEditor), new PropertyMetadata(1.0, OnZoomChanged));

    /// <summary>Visual zoom for the document (1.0 = 100%); clamped to [0.25, 5.0].</summary>
    public double Zoom
    {
        get => (double)GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    private static void OnZoomChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ed = (RichEditor)d;
        ed.KeepReadingPlace(System.Math.Clamp((double)e.OldValue, MinZoom, MaxZoom), () =>
        {
            ed.ClearLayoutCache();      // wrap width changes in continuous mode → rebuild layouts
            ed.RelayoutToViewport();
        });
        ed.RaiseStatusChanged();
    }

    // The clamped, effective zoom used by all engine math.
    internal double EffectiveZoom => System.Math.Clamp(Zoom, MinZoom, MaxZoom);

    // The canvas size in LOGICAL (pre-zoom) units. The physical canvas is this × EffectiveZoom; draw and
    // desk-geometry code works in logical units under the zoom transform.
    private double CanvasLogicalWidth => _canvas.Width / EffectiveZoom;

    // ---- fit-to-width ------------------------------------------------------
    // When true, the zoom auto-recomputes on every viewport resize so the page/content width keeps filling
    // the view. Cleared when a host sets an explicit zoom via SetZoom.
    private bool _fitWidth;

    /// <summary>True while fit-to-width is active (zoom tracks the viewport width).</summary>
    public bool IsFitWidth => _fitWidth;

    /// <summary>Sets an explicit zoom factor and leaves fit-to-width mode. Clamped to [0.25, 5.0].</summary>
    public void SetZoom(double factor)
    {
        _fitWidth = false;
        Zoom = System.Math.Clamp(factor, MinZoom, MaxZoom);
    }

    /// <summary>Zooms so the page (paged) or content (continuous) width fills the viewport, and keeps it
    /// fitted as the view resizes. The chrome's "Fit width" item and Ctrl+0 call this.</summary>
    public void FitToWidth()
    {
        _fitWidth = true;
        double z = ComputeFitWidthZoom();
        if (z > 0)
        {
            double clamped = System.Math.Clamp(z, MinZoom, MaxZoom);
            if (System.Math.Abs(clamped - EffectiveZoom) > 0.001) { Zoom = clamped; return; } // relayouts via OnZoomChanged
        }
        RelayoutToViewport(); // viewport not laid out yet, or zoom unchanged — still refresh
        RaiseStatusChanged();
    }

    // The zoom that makes the page/content width fill the viewport (0 if the viewport isn't laid out yet).
    private double ComputeFitWidthZoom()
    {
        double vw = _scroll.ViewportWidth;
        if (vw <= 1) return 0;
        if (!IsPaged) return 1.0; // continuous already reflows to the viewport width
        const double inset = 24;   // small desk margin so the page isn't edge-to-edge
        double target = PagedChrome ? PaperWidth : PaperLayoutWidth;
        return (vw - inset) / target;
    }

    // Viewport resized: in fit mode, re-fit the zoom; otherwise just relayout to the new width.
    private void OnViewportResized()
    {
        if (_fitWidth)
        {
            double z = ComputeFitWidthZoom();
            if (z > 0)
            {
                double clamped = System.Math.Clamp(z, MinZoom, MaxZoom);
                if (System.Math.Abs(clamped - EffectiveZoom) > 0.001) { Zoom = clamped; return; } // relayouts via OnZoomChanged
            }
        }
        // Without paper the text is as wide as the window: another width reflows it.
        if (!IsPaged && System.Math.Abs(_scroll.ViewportWidth / EffectiveZoom - _layoutWidth) > 0.01) KeepReadingPlace(EffectiveZoom, RelayoutToViewport);
        else RelayoutToViewport();
    }

    // ---- page setup <-> document model ------------------------------------
    // Page setup (paper/orientation/header/footer/page numbers) is a DOCUMENT property persisted in
    // JSON/.flow, but the live source of truth is the control's DPs. These keep the two in sync, guarded
    // against the apply->DP-change->capture feedback loop.
    private bool _syncingPageSetup;

    // What the HOST asked for, as opposed to what the open document carries. A document with no page setup
    // of its own — and a new one (Clear) — starts from this. It used to adopt whatever the DPs held, which
    // after opening an A5-landscape file was THAT file's setup: the next plain document opened as A5
    // landscape with its header, and saving it wrote them in (decided 2026-09-12; upstream has the same
    // adopt-current design). A page DP set by code counts as the host's; values applied from a document do
    // not (_syncingPageSetup), and neither do the toolbar's paper/orientation pickers, which edit the open
    // document (EditDocumentPageSetup). Recorded PER PROPERTY: the DP callback is shared with unrelated DPs
    // (DefaultFontSize…), and snapshotting every page DP there would promote the open document's A5 to a
    // host default.
    private readonly Documents.PageSetup _hostPageSetup = new(); // starts equal to the DP defaults
    private int _documentPageSetupEdit;

    // Runs a page-setup change that edits the OPEN DOCUMENT (the toolbar's pickers), not the host defaults. It is saved
    // with the document, so it counts as a change to it and is an undo step of its own (1.5.0); a page property the host
    // sets is neither, nor is a viewer's, which has nothing to save.
    internal void EditDocumentPageSetup(System.Action change)
    {
        var before = (PageSize, PageOrientation, ShowPageBoundaries, PageMargin);
        var old = Document?.PageSetup;
        _documentPageSetupEdit++;
        try { change(); }
        finally { _documentPageSetupEdit--; }
        if (Document == null || IsReadOnly || before == (PageSize, PageOrientation, ShowPageBoundaries, PageMargin)) return;
        // Checkpointed only now, with the setup of before put back for it: picking what is there already is no step.
        var picked = Document.PageSetup;
        Document.PageSetup = old;
        PushUndo();
        Document.PageSetup = picked;
        RaiseStatusChanged();
    }

    private void RecordHostPageSetup(DependencyProperty changed)
    {
        if (_syncingPageSetup || _documentPageSetupEdit > 0) return;
        if (changed == PageSizeProperty) _hostPageSetup.PageSize = PageSize;
        else if (changed == PageOrientationProperty) _hostPageSetup.Orientation = PageOrientation;
        else if (changed == ShowPageBoundariesProperty) _hostPageSetup.ShowPageBoundaries = ShowPageBoundaries;
        else if (changed == PageHeaderProperty) _hostPageSetup.Header = PageHeader;
        else if (changed == PageFooterProperty) _hostPageSetup.Footer = PageFooter;
        else if (changed == ShowPageNumbersProperty) _hostPageSetup.ShowPageNumbers = ShowPageNumbers;
        else if (changed == PageMarginProperty) _hostPageSetup.Margin = PageMargin;
    }

    // On Document change: a document that specifies a PageSetup drives the control's page DPs (model ->
    // control); a document that doesn't starts from the HOST's setup, which is then captured into it
    // (control -> model) so a later save persists what's shown. Called from OnDocumentChanged before the
    // status flush updates the chrome.
    private void SyncPageSetupOnDocumentChanged()
    {
        var doc = Document;
        if (doc == null) return;
        if (doc.PageSetup is { } ps) ApplyPageSetup(ps);
        else
        {
            ApplyPageSetup(_hostPageSetup);
            CapturePageSetupToDocument();
        }
    }

    private void ApplyPageSetup(Documents.PageSetup ps)
    {
        _syncingPageSetup = true;
        try
        {
            PageSize = ps.PageSize;
            PageOrientation = ps.Orientation;
            ShowPageBoundaries = ps.ShowPageBoundaries;
            PageHeader = ps.Header;
            PageFooter = ps.Footer;
            ShowPageNumbers = ps.ShowPageNumbers;
            PageMargin = ps.Margin;
        }
        finally { _syncingPageSetup = false; }
    }

    // Writes the control's current page DPs into Document.PageSetup (control -> model) so serialization
    // captures them. Stores null when everything is default, keeping plain documents' format unchanged.
    private void CapturePageSetupToDocument()
    {
        if (_syncingPageSetup) return;
        var doc = Document;
        if (doc == null) return;
        var ps = new Documents.PageSetup
        {
            PageSize = PageSize,
            Orientation = PageOrientation,
            ShowPageBoundaries = ShowPageBoundaries,
            Header = PageHeader,
            Footer = PageFooter,
            ShowPageNumbers = ShowPageNumbers,
            Margin = PageMargin,
        };
        // Null — "no setup", read back as the HOST's — only when the host's defaults are plain too. Under a host
        // that defaults to A4, a document switched to Continuous stored null, saved without a setup and reopened as
        // A4 (measured 2026-09-14). A default host keeps plain documents byte-identical, as before.
        doc.PageSetup = ps.IsDefault && _hostPageSetup.IsDefault ? null : ps;
    }

    /// <summary>Paper size for the document. <see cref="RichEditorPageSize.Continuous"/> (the default
    /// here) reflows to the control width; a concrete size wraps text to that paper's content width.</summary>
    public static readonly DependencyProperty PageSizeProperty = DependencyProperty.Register(
        nameof(PageSize), typeof(RichEditorPageSize), typeof(RichEditor),
        new PropertyMetadata(RichEditorPageSize.Continuous, OnPaperChanged));

    /// <summary>Gets or sets the paper size. Default <see cref="RichEditorPageSize.Continuous"/>.</summary>
    public RichEditorPageSize PageSize
    {
        get => (RichEditorPageSize)GetValue(PageSizeProperty);
        set => SetValue(PageSizeProperty, value);
    }

    /// <summary>For a concrete <see cref="PageSize"/>, whether to draw page boundaries. Ignored for
    /// Continuous. Default true.</summary>
    public static readonly DependencyProperty ShowPageBoundariesProperty = DependencyProperty.Register(
        nameof(ShowPageBoundaries), typeof(bool), typeof(RichEditor),
        new PropertyMetadata(true, (d, e) => ((RichEditor)d).KeepReadingPlaceAcross(e, () => OnLayoutAffectingChanged(d, e))));

    /// <summary>Gets or sets whether page boundaries are drawn for a concrete <see cref="PageSize"/>.</summary>
    public bool ShowPageBoundaries
    {
        get => (bool)GetValue(ShowPageBoundariesProperty);
        set => SetValue(ShowPageBoundariesProperty, value);
    }

    /// <summary>Page orientation. Landscape swaps the paper's width and height. No effect for Continuous.</summary>
    public static readonly DependencyProperty PageOrientationProperty = DependencyProperty.Register(
        nameof(PageOrientation), typeof(RichEditorPageOrientation), typeof(RichEditor),
        new PropertyMetadata(RichEditorPageOrientation.Portrait, OnPaperChanged));

    /// <summary>Gets or sets the page orientation. Default Portrait.</summary>
    public RichEditorPageOrientation PageOrientation
    {
        get => (RichEditorPageOrientation)GetValue(PageOrientationProperty);
        set => SetValue(PageOrientationProperty, value);
    }

    /// <summary>Header text drawn in each page's top margin (page view and print). Null/empty = none.</summary>
    public static readonly DependencyProperty PageHeaderProperty = DependencyProperty.Register(
        nameof(PageHeader), typeof(string), typeof(RichEditor), new PropertyMetadata(null, OnLayoutAffectingChanged));

    /// <summary>Gets or sets the page header text (top margin).</summary>
    public string? PageHeader
    {
        get => (string?)GetValue(PageHeaderProperty);
        set => SetValue(PageHeaderProperty, value);
    }

    /// <summary>Footer text drawn in each page's bottom margin (page view and print). Null/empty = none.</summary>
    public static readonly DependencyProperty PageFooterProperty = DependencyProperty.Register(
        nameof(PageFooter), typeof(string), typeof(RichEditor), new PropertyMetadata(null, OnLayoutAffectingChanged));

    /// <summary>Gets or sets the page footer text (bottom margin).</summary>
    public string? PageFooter
    {
        get => (string?)GetValue(PageFooterProperty);
        set => SetValue(PageFooterProperty, value);
    }

    /// <summary>Draws "page / total" in each page's bottom-right margin. Default false.</summary>
    public static readonly DependencyProperty ShowPageNumbersProperty = DependencyProperty.Register(
        nameof(ShowPageNumbers), typeof(bool), typeof(RichEditor), new PropertyMetadata(false, OnLayoutAffectingChanged));

    /// <summary>Gets or sets whether page numbers are drawn (bottom margin).</summary>
    public bool ShowPageNumbers
    {
        get => (bool)GetValue(ShowPageNumbersProperty);
        set => SetValue(ShowPageNumbersProperty, value);
    }

    /// <summary>The page margins in MILLIMETRES — the band between the paper's edge and the text, where the
    /// header, footer and page number are drawn. Four sides, as Word, HWP and RTF have them; part of the
    /// document's <see cref="Documents.PageSetup"/>, so it is saved with the document and applied on load. Only
    /// meaningful for a concrete paper size. A margin that leaves no page to write on (negative, NaN, or two
    /// sides swallowing the paper) is refused: the editor keeps the last usable margins. Changing the paper size or
    /// orientation to one the margins do not fit puts them back to <see cref="Documents.PageSetup.DefaultMargin"/>.</summary>
    public static readonly DependencyProperty PageMarginProperty = DependencyProperty.Register(
        nameof(PageMargin), typeof(Documents.PageMargins), typeof(RichEditor),
        new PropertyMetadata(Documents.PageSetup.DefaultMargin, OnPageMarginChanged));

    /// <summary>Gets or sets the page margins (millimetres, four sides). Defaults to
    /// <see cref="Documents.PageSetup.DefaultMargin"/>.</summary>
    public Documents.PageMargins PageMargin
    {
        get => (Documents.PageMargins)GetValue(PageMarginProperty);
        set => SetValue(PageMarginProperty, value);
    }

    // WinUI has no coerce callback, so an unusable value is put back here — the layout width would be zero or
    // negative, and every page-view measurement divides by it. A DP is reachable from XAML and bindings, so the
    // refusal lives here rather than at the dozen places that read it.
    private static void OnPageMarginChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ed = (RichEditor)d;
        var (w, h) = Documents.PageSetup.PaperMillimetres(ed.PageSize, ed.PageOrientation);
        if (!Documents.PageSetup.IsUsableMargin((Documents.PageMargins)e.NewValue, w, h))
        {
            ed.SetValue(PageMarginProperty, e.OldValue); // re-enters with the old (usable) value
            return;
        }
        ed.KeepReadingPlaceAcross(e, () => OnLayoutAffectingChanged(d, e));
    }

    // The other half of that refusal: a margin is usable only for a paper, and the paper changes too. 80 mm margins fit
    // A4 and leave A5 a content box of negative width, which threw out of the page draw and out of SavePdf. The margins
    // then become the default, as a file holding such a pair reads (DocumentSerializer.ReadMargin). Before the relayout,
    // which must not run on them. A setup being applied (a load, undo) sets its own margins after the paper.
    private static void OnPaperChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ed = (RichEditor)d;
        ed.KeepReadingPlaceAcross(e, () =>
        {
            var (w, h) = Documents.PageSetup.PaperMillimetres(ed.PageSize, ed.PageOrientation);
            if (!Documents.PageSetup.IsUsableMargin(ed.PageMargin, w, h)) ed.PageMargin = Documents.PageSetup.DefaultMargin;
            OnLayoutAffectingChanged(d, e);
        });
    }

    /// <summary>Identifies the <see cref="ViewMode"/> dependency property.</summary>
    public static readonly DependencyProperty ViewModeProperty = DependencyProperty.Register(
        nameof(ViewMode), typeof(RichEditorViewMode), typeof(RichEditor),
        new PropertyMetadata(RichEditorViewMode.Continuous, OnViewModeChanged));

    /// <summary>How the document shows on screen: <see cref="RichEditorViewMode.Continuous"/> (the default) reflows the
    /// text to the control's width whatever paper the document names; <see cref="RichEditorViewMode.Page"/> draws pages at
    /// <see cref="PageSize"/> (<see cref="RichEditorView"/> opens in it). Not part of the document: the page setup is kept,
    /// saved and printed either way.</summary>
    public RichEditorViewMode ViewMode
    {
        get => (RichEditorViewMode)GetValue(ViewModeProperty);
        set => SetValue(ViewModeProperty, value);
    }

    // A view change, not a page-setup change: nothing is recorded into the document or taken as the host's default
    // (OnLayoutAffectingChanged does both, so it is not the callback here).
    private static void OnViewModeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ed = (RichEditor)d;
        ed.KeepReadingPlaceAcross(e, () =>
        {
            ed._pageBreaks = null;
            ed.ClearLayoutCache(); // shaped at the other mode's width
            if (ed._fitWidth) ed.FitToWidth(); // the fitted zoom differs between a page and a reflowed column
            else ed.RelayoutToViewport();
        });
        ed.RaiseStatusChanged(); // the toolbar rebuilds its paper fields from this (see RichEditorToolbar.Sync)
    }

    /// <summary>True when pages are drawn: page view at a concrete (non-Continuous) paper size. Otherwise the text
    /// reflows to the control width.</summary>
    internal bool IsPaged => (_shownSetup?.View ?? ViewMode) == RichEditorViewMode.Page && (_shownSetup?.Size ?? PageSize) != RichEditorPageSize.Continuous;

    // The paper's pixel size at 96 DPI, accounting for orientation. Continuous reports its A4 fallback.
    // The table itself lives in Documents.PageSetup so the RTF writer uses the very same numbers.
    private (double w, double h) PaperDims => Documents.PageSetup.PaperDips(_shownSetup?.Size ?? PageSize, _shownSetup?.Orientation ?? PageOrientation);

    internal double PaperWidth => PaperDims.w;
    internal double PaperHeight => PaperDims.h;
    internal double PaperContentWidth => PaperWidth - PagePadLeft - PagePadRight;
    internal double PaperContentHeight => PaperHeight - PagePadTop - PagePadBottom;

    /// <summary>The current paper's pixel size at 96 DPI (accounts for <see cref="PageOrientation"/>).
    /// Continuous reports its A4 fallback. Useful for host fit-to-width and print math.</summary>
    public Size GetPaperPixelSize() => new(PaperWidth, PaperHeight);

    // ---- page-view geometry (increment 2) ---------------------------------
    // Paged AND boundaries enabled = stack white pages on a grey desk (the doc->view transform path).
    private bool PagedChrome => IsPaged && (_shownSetup?.Boundaries ?? ShowPageBoundaries);

    internal const double DocContentLeft = 10; // listIndent: the doc-space left origin of content

    // The layout has room of its own beside the text, which keeps it off the edges of a view without paper: DocContentLeft
    // before it and 20 after it (ParagraphWrapWidth). A page has its margins for that, and the lines ended 30 before the right
    // one (AvaloniaRichEditor #147): so on paper the layout is that much wider than the room between the margins.
    internal double PaperLayoutWidth => PaperContentWidth + DocContentLeft + 20;
    // What starts at DocContentLeft and is no text — a table, a divider — goes to the margin on paper too, and 10 farther than
    // the text elsewhere. A picture goes 10 less far there.
    private double BlockRoom => IsPaged ? PaperContentWidth : _layoutWidth - 20;
    private double PictureRoom => IsPaged ? PaperContentWidth : _layoutWidth - 40;
    // On paper a quote's bar stands 10 out into the page's margin: a page is drawn from there on, from the paper's left edge,
    // and the bar goes no farther than that edge (MinBarX, in document space).
    private double PageClipLeft => Math.Max(0, PagePadLeft - DocContentLeft);
    private double MinBarX => PagedChrome || _printMode ? DocContentLeft - PagePadLeft : 0;

    // Page-start positions in continuous document space, recomputed on relayout. Line-aware: a page
    // breaks between paragraph lines / table rows so glyphs, and rows that fit a page, are never sliced.
    private PageList? _pageBreaks;

    private PageList EnsurePageBreaks()
        => _pageBreaks ??= ComputePageBreaks(PaperLayoutWidth, PaperContentHeight);

    private int PageOfDocY(double docY)
    {
        var br = EnsurePageBreaks();
        int i = br.Count - 1;
        while (i > 0 && docY < br[i] - 0.001) i--; // a line's top is added up in another order than the break made at it
        return i;
    }

    // Per-paragraph (height, visual-line bottoms) for pagination. Cached like the cheap height cache
    // (a double[] per paragraph, not a native layout) and measured with a TRANSIENT layout, so
    // recomputing page breaks — which happens on every relayout — neither inflates the heavy layout
    // cache with the whole document nor rebuilds DirectWrite layouts for unchanged paragraphs.
    // Weak-keyed for the reason spelled out on _heightCache: these entries must not outlive the
    // paragraph they describe.
    private sealed class LineEntry(long sig, double width, double height, double[] bottoms)
    {
        public readonly long Sig = sig; public readonly double Width = width;
        public readonly double Height = height; public readonly double[] Bottoms = bottoms;
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Paragraph, LineEntry> _lineCache = new();

    private (double height, double[] bottoms) ParagraphLines(Paragraph p, double width)
    {
        long sig = ParagraphSig(p);
        if (_lineCache.TryGetValue(p, out var hc) && hc.Sig == sig && hc.Width == width)
            return (hc.Height, hc.Bottoms);
        if (_carriedLines != null && _carriedLines.TryGetValue((sig, width), out var carried))
        {
            _lineCache.AddOrUpdate(p, carried);
            return (carried.Height, carried.Bottoms);
        }
        double h;
        double[] bottoms;
        // Measurement only: no colour or decoration is applied (see CreateLayout's forMeasure).
        using (var layout = CreateLayout(p, width, forMeasure: true))
        {
            h = System.Math.Max(EmptyLineHeight(p), layout.LayoutBounds.Height);
            bottoms = ParagraphLineBottoms(layout, h, GetParagraphLength(p)).ToArray();
        }
        _lineCache.AddOrUpdate(p, new LineEntry(sig, width, h, bottoms));
        // The height this just measured is exactly what ParagraphHeight would build a SECOND transient
        // layout for. In paged mode both run over the whole document on every relayout, so publish it.
        _heightCache.AddOrUpdate(p, new HeightEntry(sig, width, h));
        return (h, bottoms);
    }

    // Where each page starts in the document, and where it ends. The two differ where a page ends inside the cells of a
    // table: the next page starts at the first line that did not fit, whichever cell it is in, and a line that began above it
    // in the cell beside goes on below that place, on the page it began on (`Over`). What stands in a cell is on the page its
    // top is on (ItemOnPage).
    internal sealed class PageList : List<double>
    {
        // What goes on there, from x to right, and where it ends. (No Rect, which has no room without end: see AddOver.)
        // `Again`: taller than a page, and on the next one too (ItemOnPage).
        internal readonly record struct Part(double X, double Right, double Bottom, bool Again);

        private readonly List<(double End, List<Part> Over)> _ends = new();

        public PageList() => Add(0);

        public void Break(double at, double end, List<Part> over) { _ends.Add((end, over)); Add(at); }

        public double EndOf(int page) => page < _ends.Count ? _ends[page].End : double.PositiveInfinity;

        // Where a page (not the last) ends at x: the foot of the line or picture that goes on there below where the next one
        // starts, or that place when nothing does.
        public double FootAt(int page, double x)
        {
            foreach (var r in _ends[page].Over)
                if (x >= r.X && x < r.Right) return r.Bottom;
            return this[page + 1];
        }

        // Where a page begins at x: under what of the page before goes on past its start there, and is not on it.
        public double HeadAt(int page, double x)
        {
            if (page > 0)
                foreach (var r in _ends[page - 1].Over)
                    if (x >= r.X && x < r.Right) return r.Again ? this[page] : r.Bottom;
            return this[page];
        }
    }

    private const double BreakEps = 0.01; // float noise must not split an exactly-full page
    private static readonly List<PageList.Part> NothingOver = new();

    // Walks the document (mirroring the render advance) and returns the doc-space Y where each page
    // begins. Atoms are paragraph lines and table rows; an atom that would overflow the current page
    // starts the next one. A row taller than a page goes on at a line of its cells (CellBreaker): it was one atom too, and
    // what its page did not hold was on none. Mirrors the Avalonia original's ComputePageBreaks.
    internal PageList ComputePageBreaks(double contentWidth, double pageContentHeight)
    {
        var breaks = new PageList();
        if (Document == null || pageContentHeight <= 0) return breaks;

        const double listIndent = 10;
        double y = 0, pageStart = 0;
        const double eps = BreakEps;
        CellBreaker? cells = null;

        void PlaceAtom(double height)
        {
            if (y + height > pageStart + pageContentHeight + eps && y > pageStart)
            { breaks.Break(y, y, NothingOver); pageStart = y; }
            y += height;
        }

        // A table that ends at `bottom` goes on over as many pages as it takes.
        void GoOn(TableBlock tb, in TableLayout tl, double bottom)
        {
            while (bottom > pageStart + pageContentHeight + eps)
            {
                var (at, end, over) = (cells ??= new CellBreaker(this, pageContentHeight)).NextPage(tb, tl, pageStart);
                // The rest is room with nothing in it, or a picture taller than the page; or so far down (a file may state
                // a height of 1e300) that a page more is the same number.
                if (!(at < bottom - eps && at > pageStart)) break;
                breaks.Break(at, end, over);
                pageStart = at;
            }
        }

        foreach (var block in Document.Blocks)
        {
            y += TopGapOf(block);
            if (block is Paragraph p)
            {
                double px = ParaLeft(p);
                double pWidth = Math.Max(10, contentWidth - 20 - px - p.MarginRight);
                var (paraH, bottoms) = ParagraphLines(p, pWidth);
                double paraTop = y;
                double atomTop = 0;
                foreach (double atomBottom in bottoms)
                {
                    if (paraTop + atomBottom > pageStart + pageContentHeight + eps && paraTop + atomTop > pageStart)
                    { pageStart = paraTop + atomTop; breaks.Break(pageStart, pageStart, NothingOver); }
                    if (TallTable(p, pWidth, px, paraTop, atomTop, atomBottom, pageContentHeight) is var (table, at)) GoOn(table, at, at.RowY[^1]);
                    atomTop = atomBottom;
                }
                y = paraTop + paraH;
            }
            else if (block is TableBlock tb)
            {
                var tl = LayoutTable(tb, listIndent + tb.Indent, y);
                y += tl.TotalHeight;
                GoOn(tb, tl, y);
            }
            else
            {
                PlaceAtom(BlockHeight(block, contentWidth));
            }
            y += block.MarginBottom;
        }
        return breaks;
    }

    // The table taller than a page that stands in a line of the paragraph at x, y: it goes on over the pages at its own rows and
    // lines, as one that is a block. It was one piece, and what its page did not hold was on none. Of several, the tallest.
    private (TableBlock Table, TableLayout Layout)? TallTable(Paragraph p, double width, double x, double y, double lineTop, double lineBottom, double pageHeight)
    {
        if (lineBottom - lineTop <= pageHeight + BreakEps || !HasInlineTable(p)) return null;
        (TableBlock, TableLayout)? tallest = null;
        using var pin = new LayoutPin(this); // `layout` is used across the cell-layout builds below
        var layout = BuildTextLayout(p, width);
        int off = 0;
        foreach (var inline in p.Inlines)
        {
            if (inline is InlineTable it && layout.GetCharacterRegions(off, 1) is [var region, ..]
                && region.LayoutBounds is var at && at.Y >= lineTop - SliceEdge && at.Y < lineBottom)
            {
                var tl = LayoutTable(it.Table, x + at.X, y + at.Y);
                if (tl.TotalHeight > Math.Max(pageHeight + BreakEps, tallest?.Item2.TotalHeight ?? 0)) tallest = (it.Table, tl);
            }
            off += InlineLen(inline);
        }
        return tallest;
    }

    // The doc-relative bottom Y of each visual line in a paragraph layout (the page-break atom edges).
    private List<double> ParagraphLineBottoms(CanvasTextLayout layout, double paraH, int textLength)
    {
        var result = new List<double>();
        var lm = LineMetricsOf(layout, textLength);
        if (lm.Length <= 1) return new List<double> { paraH };
        double acc = 0;
        for (int i = 0; i < lm.Length; i++)
        {
            acc += lm[i].Height;
            result.Add(i == lm.Length - 1 ? paraH : acc);
        }
        return result;
    }

    private double PageDeskX => System.Math.Max(0, (CanvasLogicalWidth - PaperWidth) / 2); // centered on the desk

    // How much of the content box page `i` fills: its slice of the document, to where it ends. A page whose slice
    // stops short (a table row or a picture that did not fit moved to the next page) has room left at the bottom, and
    // clipped to the whole box it drew the top of the next page's content there too — the same row on both pages
    // (2026-11-08). As the Avalonia control. An oversized atom keeps the whole box (Min).
    private double PageSliceHeight(PageList breaks, int i) => Math.Min(PaperContentHeight, breaks.EndOf(i) - breaks[i]);

    // Converts a canvas/view point (physical, zoom-scaled) to document space. Zoom is divided out first so
    // the rest works in logical units; the paged page-stack transform is then applied (identity if not paged).
    private Point ViewToDoc(Point v)
    {
        var (i, at) = OnPage(v);
        if (!PagedChrome) return at;
        // Kept in the page's slice: a click on the room left below a short slice (or on a margin) is that page's last line,
        // not the next page's first content, which is no longer drawn there (PageSliceHeight). Clamped to the slice's very
        // end it landed in the grab zone of the object that moved (its top edge sits at the break), and the room acted like
        // that table or picture — so kept clear of every edge grab zone (≤ 5). 2026-11-08. An edge that stands higher than
        // the foot, a table's in a line of text or in a cell, is kept clear of where it is.
        var br = EnsurePageBreaks();
        double local = at.Y, x = at.X, foot = PageFoot(i, x);
        if (br[i] + local > foot - 0.01) local = AboveRowEdges(x, foot - 6.01) - br[i];
        if (br.Count > 1) local = Math.Max(0, local); // a page's top margin is that page's, not the one before
        var doc = new Point(x, br[i] + local);
        _fromView = (doc.Y, i, br);
        return doc;
    }

    // How far down the point was that ViewToDoc gave last, and the page it was on. The point alone does not say: where a line in
    // a cell goes on past the start of the next page (PageList.Over), the foot of the one is the top of the other. And it holds
    // floats: a page far down begins at a number that is none, and rounded down it is the page before's.
    private (double Y, int Page, PageList? Of) _fromView;

    private int PageOfPoint(Point p)
    {
        var br = EnsurePageBreaks();
        return ReferenceEquals(_fromView.Of, br) && _fromView.Y == p.Y ? _fromView.Page : PageOfDocY(p.Y);
    }

    // The page a view point is on or beside, and where it is from the top of that page's content (its x is the document's).
    private (int page, Point at) OnPage(Point v)
    {
        double z = EffectiveZoom;
        v = new Point(v.X / z, v.Y / z);
        if (!PagedChrome) return (0, v);
        double stride = PaperHeight + PageGap;
        int i = Math.Clamp((int)((v.Y - PageGap) / Math.Max(1, stride)), 0, EnsurePageBreaks().Count - 1);
        return (i, new Point(v.X - (PageDeskX + PagePadLeft - DocContentLeft), v.Y - (PageGap + i * stride + PagePadTop)));
    }

    // Where in the document what a page shows at x ends. A line taller than a page ends below it, on the last page too. That
    // one has no other end: a table is drawn past it.
    private double PageFoot(int page, double x)
    {
        var br = EnsurePageBreaks();
        double end = br[page] + PaperContentHeight;
        if (page + 1 < br.Count) return Math.Min(br.FootAt(page, x), end);
        return EnsureBlockLayout(_layoutWidth) is [.., var last] && last.top + last.height > end + BreakEps ? end : double.PositiveInfinity;
    }

    // Where in the document to look for what is under the pointer: Nowhere on a page's margins, in the gap between two pages
    // and in the room below a short one. The caret goes from there to the nearest line (ViewToDoc), but what stands on that
    // line is not under the pointer: a drag made a row higher or a column wider, or moved the selected text or the picture or
    // table the page began with, and a click opened the link. The edge of a table at the page's very top is, to its width, and
    // so is the handle of the selected picture at its foot. In a cell the page may begin farther down (PageList.HeadAt): over
    // that there is nothing but the edges of the table, and a click selected the picture the page before shows there.
    private Point HitPoint(Point v)
    {
        var at = ViewToDoc(v);
        double off = OffPage(v);
        if (PagedChrome && EnsurePageBreaks() is var pages && PageOfPoint(at) is var page && pages.HeadAt(page, at.X) is var head && head > pages[page] && at.Y < head)
            return off == 0 && OnEdgeThrough(at, new Point(at.X, head + SliceEdge)) ? at : Nowhere;
        bool there = off == 0
            || (off < 0 && off >= -TableBorderGrab && (OverRowBoundary(at) || OnTableSelectBorder(at, out _) || OverInlineTableBorder(at)))
            || (off > 0 && off < HandleReach && !IsReadOnly && SelectedGripAt(at).grip != ResizeGrip.None);
        return there ? at : Nowhere;
    }

    private static readonly Point Nowhere = new(-1e7, -1e7);
    private const double HandleReach = 9;

    // How far a view point is above (less than 0) or below what its page shows; 0 on the page.
    private double OffPage(Point v)
    {
        if (!PagedChrome) return 0;
        var (page, at) = OnPage(v);
        return at.Y < 0 ? at.Y : Math.Max(0, EnsurePageBreaks()[page] + at.Y - (PageFoot(page, at.X) - 0.01));
    }

    // Converts a document point to canvas/view space (physical, zoom-scaled). The paged transform maps to
    // logical view units; the zoom factor then scales to physical canvas coordinates.
    private Point DocToView(Point d) => DocToViewOn(PagedChrome ? PageOfDocY(d.Y) : 0, d);

    private Point DocToViewOn(int page, Point d)
    {
        double z = EffectiveZoom;
        Point lv;
        if (!PagedChrome) lv = d;
        else
        {
            var br = EnsurePageBreaks();
            double stride = PaperHeight + PageGap;
            double viewContentLeft = PageDeskX + PagePadLeft;
            double viewContentTop = PageGap + page * stride + PagePadTop;
            lv = new Point(d.X + (viewContentLeft - DocContentLeft), viewContentTop + (d.Y - br[page]));
        }
        return new Point(lv.X * z, lv.Y * z);
    }

    // The caret at `tp`, on the page its line is on: a line of a split row may go on below the start of the next page
    // (PageList), and the caret stand in that part of it. In a table that stands in a line, it is that line's page.
    private Point CaretToView(TextPointer tp, (double X, double Y, double Height, double LineTop, double LineBottom) at)
    {
        var place = new Point(at.X, at.Y);
        if (!PagedChrome) return DocToView(place);
        double lineTop = CaretsLineAt(at.Y, at.Height, at.LineTop, at.LineBottom);
        for (var p = tp.Paragraph; p != null && FindInlineTableHost(p) is { } host; p = host.host)
            if (CaretToDocPoint(new TextPointer(host.host, host.objOffset)) is { } line && line.LineBottom - line.LineTop <= PaperContentHeight)
                lineTop = line.LineTop;
        return DocToViewOn(PageOfDocY(lineTop + SliceEdge), place);
    }

    // What says the page of a caret: the top of its line, or the caret itself in one that goes on over the pages. Text beside
    // a table taller than a page stands at the foot of it.
    private double CaretsLineAt(double y, double height, double lineTop, double lineBottom)
        => lineBottom - lineTop > PaperContentHeight + SliceEdge ? y + height / 2 : lineTop;

    // Finds where a page ends in a table. Made for one walk over the pages: it keeps where the blocks of a cell stand, which
    // every page of a cell that takes a hundred of them asks for.
    private sealed class CellBreaker(RichEditor editor, double pageHeight)
    {
        private readonly Dictionary<TableCell, List<CellSlot>> _slots = new();
        private readonly Dictionary<TableBlock, List<(int r, int c, Rect rect)>> _spans = new();
        private readonly Dictionary<(Paragraph, int), (TableBlock Table, TableLayout Layout)?> _tall = new();
        private bool _wholeRows = true; // see InTable

        // The end of the page that starts at `pageStart` and that the table goes on past: where the next one starts, where
        // this one's cells end, and what of them goes on below that start.
        public (double at, double end, List<PageList.Part> over) NextPage(TableBlock tb, in TableLayout tl, double pageStart)
        {
            double limit = pageStart + pageHeight, at = InTable(tb, tl, limit, pageStart);
            // A row kept whole beside a merged cell begins a page that ends a few pixels on where that cell goes on with what has
            // no room there either: a page with nothing on it. That row is split in any case, so it is split here.
            if (CellsAcross(tb, tl, at).Any())
            {
                _wholeRows = false;
                double split = InTable(tb, tl, limit, pageStart);
                _wholeRows = true;
                if (split > at + BreakEps && split <= limit + BreakEps && InTable(tb, tl, at + pageHeight, at) <= split + BreakEps) at = split;
            }
            double end = at;
            var over = new List<PageList.Part>();
            foreach (var (r, c, rect) in CellsAcross(tb, tl, at)) AddOver(tb.Cells[r][c], tl, rect, at, over, double.NegativeInfinity, double.PositiveInfinity);
            foreach (var o in over) end = Math.Max(end, o.Bottom);
            return (at, Math.Min(end, limit), over);
        }

        // Where a page with room down to `limit` ends in the table, which goes on past it: at a row that fits a page, or at
        // the first thing in the cells that is not above the limit.
        private double InTable(TableBlock tb, in TableLayout tl, double limit, double pageStart)
        {
            int row = RowAt(tl, limit);
            double top = tl.RowY[row], at = tl.RowY[row + 1];
            bool whole = top >= limit - BreakEps || (_wholeRows && Fits(tl, row, pageStart));
            if (whole) at = top;
            foreach (var (r, c, rect) in CellsAcross(tb, tl, limit))
                if (!whole || rect.Y < top - BreakEps) // not the cells of a row that moves whole
                    at = Math.Min(at, InCell(tb.Cells[r][c], rect, limit, pageStart));
            // Not between a row's edge and its first line; and a row that fits a page is not split for the sake of a merged
            // cell beside it (except to see where it would be, NextPage).
            if (!_wholeRows) return at;
            int cut = RowAt(tl, at);
            top = tl.RowY[cut];
            if (top > pageStart + BreakEps && at > top + BreakEps && (at <= top + CellPad + BreakEps || Fits(tl, cut, pageStart))) at = top;
            return at;
        }

        private bool Fits(in TableLayout tl, int row, double pageStart)
            => tl.RowY[row + 1] - tl.RowY[row] <= pageHeight + BreakEps && tl.RowY[row] > pageStart + BreakEps;

        // The first of `count` that ends below y, by where each ends; `count` when none does.
        private static int FirstBelow(int count, Func<int, double> bottom, double y)
        {
            int lo = 0, hi = count;
            while (lo < hi) { int mid = (lo + hi) >> 1; if (bottom(mid) > y + BreakEps) hi = mid; else lo = mid + 1; }
            return lo;
        }

        private static int RowAt(TableLayout tl, double y) => Math.Min(FirstBelow(tl.RowY.Length - 1, r => tl.RowY[r + 1], y), tl.RowY.Length - 2);

        // The cells that begin above `y` and end below it. (By row, not all of them: a table may have thousands.)
        private IEnumerable<(int r, int c, Rect rect)> CellsAcross(TableBlock tb, TableLayout tl, double y)
        {
            if (!_spans.TryGetValue(tb, out var spans)) _spans[tb] = spans = tl.AnchorRects.FindAll(a => tb.SpanOf(a.r, a.c).rs > 1);
            int row = RowAt(tl, y);
            if (tl.RowY[row] < y - BreakEps && tl.RowY[row + 1] > y + BreakEps)
                for (int i = FirstBelow(tl.AnchorRects.Count, a => tl.AnchorRects[a].r, row - 1); i < tl.AnchorRects.Count && tl.AnchorRects[i].r == row; i++)
                    if (tb.SpanOf(row, tl.AnchorRects[i].c).rs <= 1) yield return tl.AnchorRects[i];
            foreach (var a in spans)
                if (tl.RowY[a.r] < y - BreakEps && tl.RowY[Math.Min(a.r + tb.SpanOf(a.r, a.c).rs, tb.Rows)] > y + BreakEps) yield return a;
        }

        // Where the blocks of a cell stand: as the walks that draw it and look for a click in it place them.
        private List<CellSlot> Slots(TableCell cell, Rect rect)
        {
            if (_slots.TryGetValue(cell, out var slots)) return slots;
            _slots[cell] = slots = new List<CellSlot>(cell.Blocks.Count);
            double y = rect.Y + CellPad + editor.CellContentOffsetY(cell, rect);
            List<int>? ord = null;
            foreach (var b in cell.Blocks)
            {
                var slot = editor.NextCellSlot(b, rect.X + CellPad, y, Math.Max(10, rect.Width - 2 * CellPad), ref ord);
                slots.Add(slot);
                y += slot.Height;
            }
            return slots;
        }

        private static int SlotAt(List<CellSlot> slots, double y) => FirstBelow(slots.Count, i => slots[i].Y + slots[i].Height, y);

        private (TableBlock Table, TableLayout Layout)? Tall(Paragraph p, in CellSlot slot, double[] bottoms, int line)
        {
            if (!_tall.TryGetValue((p, line), out var tall))
                _tall[(p, line)] = tall = editor.TallTable(p, slot.ParaWidth, slot.ParaX, slot.Y, line == 0 ? 0 : bottoms[line - 1], bottoms[line], pageHeight);
            return tall;
        }

        // The top of the first line, picture, rule or row of the cell that does not end above the limit; infinity when all do.
        // One that began the page and is taller than it has had its page: what comes after it, or after as much of its table.
        private double InCell(TableCell cell, Rect rect, double limit, double pageStart)
        {
            var slots = Slots(cell, rect);
            int i = SlotAt(slots, limit);
            if (i == slots.Count) return double.PositiveInfinity;
            double top = slots[i].Y, after = i + 1 < slots.Count ? slots[i + 1].Y : double.PositiveInfinity;
            if (top >= limit - BreakEps) return top;
            // What begins under the padding of a cell that begins the page begins it too: else that page held the padding alone.
            if (rect.Y <= pageStart + BreakEps) pageStart = Math.Max(pageStart, rect.Y + CellPad);
            switch (cell.Blocks[i])
            {
                case Paragraph p:
                    var bottoms = editor.ParagraphLines(p, slots[i].ParaWidth).bottoms;
                    double LineTop(int l) => l == 0 ? top : top + bottoms[l - 1];
                    int line = FirstBelow(bottoms.Length, l => top + bottoms[l], limit);
                    if (LineTop(line) <= pageStart + BreakEps)
                    {
                        if (Tall(p, slots[i], bottoms, line) is var (table, at) && at.RowY[^1] > limit + BreakEps) return InTable(table, at, limit, pageStart);
                        line++;
                    }
                    return line < bottoms.Length ? LineTop(line) : after;
                case TableBlock nt:
                    return InTable(nt, slots[i].Table!.Value, limit, pageStart);
                default:
                    return top > pageStart + BreakEps ? top : after;
            }
        }

        // What began above `y` in the cell at `rect` of a table laid out at `table`, and goes on below it: as wide as the cell. At a
        // side of its table it has the room beside that too, to `left` or `right`, where a press is on its lines (HitTestCells).
        private void AddOver(TableCell cell, in TableLayout table, Rect rect, double y, List<PageList.Part> over, double left, double right)
        {
            if (rect.X > table.ColX[0] + BreakEps) left = rect.X;
            if (rect.Right < table.ColX[^1] - BreakEps) right = rect.Right;
            var slots = Slots(cell, rect);
            int i = SlotAt(slots, y);
            if (i == slots.Count || slots[i].Y >= y - SliceEdge) return; // by as much as ItemOnPage lets a page begin with
            double top = slots[i].Y, bottom = top + slots[i].Height;
            if (cell.Blocks[i] is TableBlock nt)
            {
                var tl = slots[i].Table!.Value;
                foreach (var (r, c, inner) in CellsAcross(nt, tl, y)) AddOver(nt.Cells[r][c], tl, inner, y, over, left, right);
                return;
            }
            if (cell.Blocks[i] is Paragraph p)
            {
                var bottoms = editor.ParagraphLines(p, slots[i].ParaWidth).bottoms;
                int line = FirstBelow(bottoms.Length, l => top + bottoms[l], y);
                if (line >= bottoms.Length || (line > 0 && top + bottoms[line - 1] >= y - SliceEdge)) return;
                if (Tall(p, slots[i], bottoms, line) is var (tall, at))
                {
                    foreach (var (r, c, inner) in CellsAcross(tall, at, y)) AddOver(tall.Cells[r][c], at, inner, y, over, left, right);
                    return;
                }
                bottom = top + bottoms[line];
                if (line > 0) top += bottoms[line - 1];
            }
            over.Add(new(left, right, bottom, bottom - top > pageHeight + SliceEdge));
        }
    }
}
