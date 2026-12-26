using System;
using Windows.Foundation;
using WinUIRichEditor.Documents;

using Microsoft.UI.Xaml;

namespace WinUIRichEditor.Controls;

// Find / replace: linear search over paragraph order with wrap-around, anchored at the selection.
// Ported from the Avalonia original (name adaptations only).
public partial class RichEditor
{
    /// <summary>Identifies the <see cref="AllowFindReplace"/> dependency property.</summary>
    public static readonly DependencyProperty AllowFindReplaceProperty = DependencyProperty.Register(
        nameof(AllowFindReplace), typeof(bool), typeof(RichEditor), new PropertyMetadata(true, OnToolbarFlagChanged));

    /// <summary>Enables find/replace (set false to disable in read-only presets).</summary>
    public bool AllowFindReplace
    {
        get => (bool)GetValue(AllowFindReplaceProperty);
        set => SetValue(AllowFindReplaceProperty, value);
    }

    /// <summary>Raised when the user presses Ctrl+F (arg <see langword="false"/>) or Ctrl+H
    /// (<see langword="true"/> = with the replace row). <see cref="RichEditorView"/> opens its built-in
    /// find bar on this; a host with its own find UI subscribes instead.</summary>
    public event EventHandler<bool>? FindRequested
    {
        add { _findRequested += value; FindUiChanged?.Invoke(this, EventArgs.Empty); }
        remove { _findRequested -= value; FindUiChanged?.Invoke(this, EventArgs.Empty); }
    }
    private EventHandler<bool>? _findRequested;
    internal void RaiseFindRequested(bool withReplace) => _findRequested?.Invoke(this, withReplace);

    // Whether anything answers FindRequested — a RichEditorView's bar, or a host's own find UI. Without one, the
    // toolbar's Find button opened nothing: it showed on a bare editor + toolbar and did nothing when pressed
    // (live check, 2026-09-19). Like Print, it now shows only when something handles it.
    internal bool HasFindUi => _findRequested != null;

    // Raised when a FindRequested handler is added or removed, so a toolbar shows or hides its Find button at once.
    // Internal and separate from StatusChanged, which hosts count.
    internal event EventHandler? FindUiChanged;

    /// <summary>The most recent find query (set by <see cref="FindNext"/>/<see cref="FindPrev"/>);
    /// F3 / Shift+F3 repeat it via <see cref="FindAgain"/>.</summary>
    public string? LastFindQuery { get; private set; }
    /// <summary>Whether the most recent find was case-sensitive.</summary>
    public bool LastFindMatchCase { get; private set; }

    // ---- highlight-all ------------------------------------------------------
    // While non-null, the render walk tints EVERY occurrence of this query (browser/VS Code find UX).
    // Set live by the find bar as the user types, and by FindNext/FindPrev; cleared when the bar closes.
    internal string? FindHighlightQuery { get; private set; }
    internal bool FindHighlightMatchCase { get; private set; }

    /// <summary>Sets (or clears, with null/empty) the query whose matches are all highlighted while a
    /// find UI is open. Independent of the caret selection; purely visual.</summary>
    public void SetFindHighlight(string? query, bool matchCase)
    {
        string? q = string.IsNullOrEmpty(query) ? null : query;
        if (q == FindHighlightQuery && matchCase == FindHighlightMatchCase) return;
        FindHighlightQuery = q;
        FindHighlightMatchCase = matchCase;
        InvalidateCanvas();
    }

    /// <summary>Clears the highlight-all overlay (call when the find UI closes).</summary>
    public void ClearFindHighlight() => SetFindHighlight(null, false);

    // Text as Find compares it: the space a line does not end at (U+00A0, Word's Ctrl+Shift+Space) is a space. It looks like
    // one, and a word typed with a plain space was not found. The same length, so a place in it is a place in the text.
    private static string Searched(string text) => text.Replace('\u00A0', ' ');

    // IndexOf that does not match inside a character. The comparison is by UTF-16 unit, so a query that begins or
    // ends with half of a surrogate pair "matched" in every character that has that half, and replacing the match
    // tore the character in two. A match that starts between the halves of a pair, or ends between them, is
    // skipped; a half that stands alone in the text is still found (upstream audit, 2026-12-18).
    internal static int IndexOfWhole(string text, string query, int from, StringComparison cmp)
    {
        while (from <= text.Length)
        {
            int idx = text.IndexOf(query, from, cmp); // the plain search this wraps
            if (idx < 0 || query.Length == 0) return idx;
            int end = idx + query.Length;
            bool splits = (idx > 0 && char.IsLowSurrogate(text[idx]) && char.IsHighSurrogate(text[idx - 1]))
                       || (end < text.Length && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]));
            if (!splits) return idx;
            from = idx + 1;
        }
        return -1;
    }

    /// <summary>Position of the current selection among all matches of the highlight query:
    /// (current 1-based index or 0 when the selection isn't on a match, total match count).
    /// For the find bar's "n/m" counter.</summary>
    public (int current, int total) GetFindMatchPosition()
    {
        if (FindHighlightQuery is not { } query || Document == null) return (0, 0);
        string q = Searched(query);
        var cmp = FindHighlightMatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        TextPointer s = _selStart, e = _selEnd;
        if (ComparePositions(s, e) > 0) (s, e) = (e, s);
        bool selIsMatch = s.Paragraph != null && ReferenceEquals(s.Paragraph, e.Paragraph)
            && e.Offset - s.Offset == q.Length;
        int total = 0, current = 0;
        foreach (var p in ParagraphsInBlocks(Document.Blocks))
        {
            string text = Searched(BuildPlain(p));
            int from = 0;
            while (from <= text.Length)
            {
                int idx = IndexOfWhole(text, q, from, cmp);
                if (idx < 0) break;
                total++;
                if (selIsMatch && ReferenceEquals(p, s.Paragraph) && idx == s.Offset) current = total;
                from = idx + q.Length; // as Next and Replace All go: "aa" is in "aaaa" twice
            }
        }
        return (current, total);
    }

    /// <summary>Repeats the last find forward (F3) or backward (Shift+F3). False when there is no
    /// previous query or no match.</summary>
    public bool FindAgain(bool backwards)
    {
        if (string.IsNullOrEmpty(LastFindQuery)) return false;
        bool tinted = FindHighlightQuery != null;
        bool found = backwards ? FindPrev(LastFindQuery!, LastFindMatchCase) : FindNext(LastFindQuery!, LastFindMatchCase);
        if (!tinted) ClearFindHighlight(); // the tint belongs to an open find bar: F3 without one left it for good
        return found;
    }

    /// <summary>Selects the next occurrence of <paramref name="query"/> after the caret, wrapping around.</summary>
    public bool FindNext(string query, bool matchCase)
    {
        if (!AllowFindReplace || Document == null || string.IsNullOrEmpty(query)) return false;
        LastFindQuery = query; LastFindMatchCase = matchCase;
        SetFindHighlight(query, matchCase);
        var paras = AllParagraphs();
        // From the selection's end in the text: a match selected right to left was found again.
        var from = ComparePositions(_selStart, _selEnd) > 0 ? _selStart : _selEnd;
        int pi = from.Paragraph != null ? paras.IndexOf(from.Paragraph) : -1;
        bool found = FindCore(query, matchCase, backwards: false, wrap: true, fromPi: pi, fromOff: from.Offset);
        RaiseStatusChanged(); // flush SelectionChanged (and, after ReplaceNext, the pending TextChanged)
        return found;
    }

    /// <summary>Selects the previous occurrence of <paramref name="query"/> before the caret, wrapping around.</summary>
    public bool FindPrev(string query, bool matchCase)
    {
        if (!AllowFindReplace || Document == null || string.IsNullOrEmpty(query)) return false;
        LastFindQuery = query; LastFindMatchCase = matchCase;
        SetFindHighlight(query, matchCase);
        var paras = AllParagraphs();
        var from = ComparePositions(_selStart, _selEnd) > 0 ? _selEnd : _selStart; // see FindNext
        int pi = from.Paragraph != null ? paras.IndexOf(from.Paragraph) : -1;
        bool found = FindCore(query, matchCase, backwards: true, wrap: true, fromPi: pi, fromOff: from.Offset);
        RaiseStatusChanged();
        return found;
    }

    /// <summary>Replaces the current selection if it matches, then advances to the next match.</summary>
    public bool ReplaceNext(string query, string replacement, bool matchCase)
    {
        if (!AllowFindReplace || IsReadOnly || Document == null || string.IsNullOrEmpty(query)) return false;
        var cmp = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        // A match as Find makes one: in the paragraph's own text, where a picture is a character. The range's text leaves
        // pictures out, so "foo[picture]bar" passed for "foobar" and the picture went with it.
        TextPointer ms = _selStart, me = _selEnd;
        if (ComparePositions(ms, me) > 0) (ms, me) = (me, ms);
        bool selMatches = HasSelection && ms.Paragraph is { } mp && ReferenceEquals(mp, me.Paragraph)
            && me.Offset - ms.Offset == query.Length && string.Compare(Searched(BuildPlain(mp)), ms.Offset, Searched(query), 0, query.Length, cmp) == 0;
        string normalized = NormalizeLineBreaks(replacement ?? string.Empty);
        if (selMatches && AlreadyReads(BuildPlain(ms.Paragraph!), ms.Offset, query, normalized))
            (_selStart, _selEnd) = (ms, me); // no edit; on from its end, whichever way it was selected
        else if (selMatches)
        {
            PushUndo(null);
            ReplaceLocalText(ms.Paragraph!, ms.Offset, query.Length, normalized);
            UpdateParents(Document);
            _caret = new TextPointer(ms.Paragraph, ms.Offset + normalized.Length);
            CollapseSelectionToCaret();
            // The replacement changes the paragraph's height; when it lives in a cell the enclosing
            // tables' cached row heights must go too (RelayoutToViewport doesn't clear them).
            InvalidateCaretTableMeasure();
            RelayoutToViewport();
        }
        return FindNext(query, matchCase);
    }

    /// <summary>Replaces every occurrence in the document. Returns the number of occurrences; one that already
    /// reads as the replacement is counted and left as it is.</summary>
    public int ReplaceAll(string query, string replacement, bool matchCase)
    {
        if (!AllowFindReplace || IsReadOnly || Document == null || string.IsNullOrEmpty(query)) return 0;
        var paras = AllParagraphs();
        var cmp = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        // The model's line break is '\n', as typing normalizes: a host's "\r\n" left a raw '\r' in the run.
        string normalized = NormalizeLineBreaks(replacement ?? string.Empty);
        // Nothing to replace, or every occurrence already reads as the replacement: no undo step and no "modified" flag
        // (both came from the checkpoint below). They are counted all the same, as Word does.
        int found = 0;
        query = Searched(query);
        if (!paras.Exists(p =>
            {
                string plain = BuildPlain(p), text = Searched(plain);
                for (int i = IndexOfWhole(text, query, 0, cmp); i >= 0; i = IndexOfWhole(text, query, i + query.Length, cmp), found++)
                    if (!AlreadyReads(plain, i, query, normalized)) return true;
                return false;
            })) return found;
        PushUndo(null);
        // A selected object or cell block would stay selected around text that moved under it (upstream #117).
        ClearObjectSelection();
        // One pass per paragraph over its own text. This used to find each match from the document's start again -
        // rebuilding the paragraph list and every paragraph's text per match - quadratic in the matches (upstream #115).
        // Only a query holding an object character (U+FFFC) can remove an inline table, whose cell paragraphs then
        // leave the document: those are skipped.
        bool canDetach = query.Contains('\uFFFC');
        Paragraph? lastPara = null;
        int lastOff = 0, count = 0;
        foreach (var p in paras)
        {
            if (canDetach && !IsInDocument(p)) continue;
            string plain = BuildPlain(p), text = Searched(plain);
            int searchFrom = 0, delta = 0;
            while (count < 1_000_000 && searchFrom <= plain.Length)
            {
                int idx = IndexOfWhole(text, query, searchFrom, cmp);
                if (idx < 0) break;
                int at = idx + delta;
                if (!AlreadyReads(plain, idx, query, normalized))
                {
                    ReplaceLocalText(p, at, query.Length, normalized);
                }
                delta += normalized.Length - query.Length;
                lastPara = p;
                lastOff = at + normalized.Length;
                searchFrom = idx + query.Length;
                count++;
            }
        }
        if (lastPara != null)
        {
            UpdateParents(Document);
            MarkTextChanged();
            _caret = new TextPointer(lastPara, lastOff);
        }
        else _caret = new TextPointer(paras[0], 0);
        CollapseSelectionToCaret();
        // Replacements can land in any cell of any table, so the caret-ancestor invalidation isn't
        // enough here — drop every cached row height and let the next layout re-measure.
        if (count > 0) _tableRowHeights.Clear();
        RelayoutToViewport();
        // The caret moved to the last replacement: the IME and the blink follow it (each SelectMatch used to do this).
        RestartBlink();
        SyncIme();
        RaiseStatusChanged(); // flush the pending TextChanged/SelectionChanged (FindCore doesn't raise)
        return count;
    }

    // Whether the occurrence of `query` at `idx` already is the replacement. Replacing it would only put its letters back,
    // all in the format of the first.
    private static bool AlreadyReads(string text, int idx, string query, string replacement)
        => replacement.Length == query.Length && string.CompareOrdinal(text, idx, replacement, 0, replacement.Length) == 0;

    private bool FindCore(string query, bool matchCase, bool backwards, bool wrap, int fromPi, int fromOff)
    {
        var paras = AllParagraphs();
        if (paras.Count == 0) return false;
        query = Searched(query);
        var cmp = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        int LastMatchBefore(string text, int limit)
        {
            int best = -1, from = 0;
            while (from <= text.Length)
            {
                int idx = IndexOfWhole(text, query, from, cmp);
                if (idx < 0 || idx >= limit) break;
                best = idx;
                from = idx + query.Length; // the matches Next finds and the counter counts
            }
            return best;
        }

        if (!backwards)
        {
            for (int pi = Math.Max(0, fromPi); pi < paras.Count; pi++)
            {
                string text = Searched(BuildPlain(paras[pi]));
                int start = pi == fromPi ? Math.Max(0, fromOff) : 0;
                if (start > text.Length) continue;
                int idx = IndexOfWhole(text, query, start, cmp);
                if (idx >= 0) { SelectMatch(paras[pi], idx, query.Length); return true; }
            }
            if (wrap)
                for (int pi = 0; pi < paras.Count; pi++)
                {
                    int idx = IndexOfWhole(Searched(BuildPlain(paras[pi])), query, 0, cmp);
                    if (idx >= 0) { SelectMatch(paras[pi], idx, query.Length); return true; }
                }
        }
        else
        {
            for (int pi = Math.Min(fromPi, paras.Count - 1); pi >= 0; pi--)
            {
                string text = Searched(BuildPlain(paras[pi]));
                int idx = LastMatchBefore(text, pi == fromPi ? Math.Min(fromOff, text.Length + 1) : text.Length + 1);
                if (idx >= 0) { SelectMatch(paras[pi], idx, query.Length); return true; }
            }
            if (wrap)
                for (int pi = paras.Count - 1; pi >= 0; pi--)
                {
                    int idx = LastMatchBefore(Searched(BuildPlain(paras[pi])), int.MaxValue);
                    if (idx >= 0) { SelectMatch(paras[pi], idx, query.Length); return true; }
                }
        }
        return false;
    }

    // Whether a paragraph is still reachable from the document (a replacement can remove the inline table holding it).
    private bool IsInDocument(Paragraph p)
    {
        object? node = p;
        while (node != null)
        {
            switch (node)
            {
                case FlowDocument d: return ReferenceEquals(d, Document);
                case Paragraph para: if (para.Parent is TableCell pc && !pc.Blocks.Contains(para)) return false; node = para.Parent; break;
                case TableCell cell: node = cell.Parent; break;
                case TableBlock tb: node = tb.Parent; break;
                case InlineTable it: if (it.Parent is Paragraph host && !host.Inlines.Contains(it)) return false; node = it.Parent; break;
                default: return false;
            }
        }
        return false;
    }

    private void SelectMatch(Paragraph p, int start, int length)
    {
        ClearObjectSelection(); // a match is a text selection, not beside a selected object (upstream #117)
        _selStart = new TextPointer(p, start);
        _selEnd = new TextPointer(p, start + length);
        _caret = new TextPointer(p, start + length);
        UpdateDesiredX();
        RestartBlink();
        SyncIme();
        ScrollCaretIntoView();
        InvalidateCanvas();
    }

    // Scrolls the host so the caret is within the viewport — vertically always, horizontally when the
    // (zoomed/paged) canvas is wider than the viewport (used by find and caret navigation).
    private void ScrollCaretIntoView() => ScrollPointerIntoView(_caret);

    private void ScrollPointerIntoView(TextPointer at)
    {
        if (CaretToDocPoint(at) is not { } cp) return;
        // Paged mode stacks pages with gaps; DocToView also folds in the zoom scale.
        var v = DocToView(new Point(cp.X, cp.Y));
        const double margin = 24;

        double top = v.Y, bottom = v.Y + cp.Height * EffectiveZoom;
        double viewTop = _scroll.VerticalOffset;
        double viewBottom = viewTop + _scroll.ViewportHeight;
        double? newV = null;
        if (top < viewTop + margin) newV = Math.Max(0, top - margin);
        else if (bottom > viewBottom - margin) newV = bottom - _scroll.ViewportHeight + margin;

        // Horizontal tracking: at 200% zoom (or wide paper) the canvas outgrows the viewport and the
        // caret could sit off-screen to the side; vertical-only scrolling never brought it back.
        double? newH = null;
        if (_scroll.ScrollableWidth > 0)
        {
            double left = v.X, right = v.X + 2;
            double viewLeft = _scroll.HorizontalOffset;
            double viewRight = viewLeft + _scroll.ViewportWidth;
            if (left < viewLeft + margin) newH = Math.Max(0, left - margin);
            else if (right > viewRight - margin) newH = right - _scroll.ViewportWidth + margin;
        }

        // A caret past a picture or margin a file states as 1e308 (or "Infinity" in pasted HTML) sits at a non-finite
        // offset, and ChangeView throws ArgumentException on one — out of the paste (upstream 1.3.0 audit's sizes,
        // measured here). The canvas stops at MaxCanvasExtent anyway.
        if (newV is double nv && !double.IsFinite(nv)) newV = double.IsNaN(nv) ? null : MaxCanvasExtent;
        if (newH is double nh && !double.IsFinite(nh)) newH = double.IsNaN(nh) ? null : MaxCanvasExtent;
        if (newV != null || newH != null) _scroll.ChangeView(newH, newV, null);

        // Height following the content (an unbounded parent, MaxHeight not reached): the inner scroller has nothing to
        // scroll, so ask the ancestors (a host page's ScrollViewer) to bring the caret in, as upstream's BringIntoView does.
        // Without this the editor grew past the host's viewport and the caret went off-screen (2026-11-08).
        if (_scroll.ScrollableHeight <= 0 && double.IsFinite(top) && double.IsFinite(bottom))
            AskTheHostToShow(new Rect(v.X, top - margin, 2, bottom - top + 2 * margin));
    }

    // One request for however many came before the UI thread was next free, for the place the last of them named.
    // The framework queues each StartBringIntoView and works them off later, and that work grows faster than their number:
    // 200 made in one go held every frame of the window back for a third of a second, 2,000 for twenty seconds (measured
    // 2026-12-26). A host typing in a loop into an editor that shows all of its text froze its window that way, and so did
    // one undoing in a loop, once an undo asked too.
    private Rect _hostShowTarget;
    private bool _hostShowQueued;

    private void AskTheHostToShow(Rect target)
    {
        _hostShowTarget = target;
        if (_hostShowQueued) return;
        // Low: after the edits already waiting, and not while the framework is still at work on the last request.
        _hostShowQueued = DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _hostShowQueued = false;
            _canvas.StartBringIntoView(new BringIntoViewOptions { TargetRect = _hostShowTarget, AnimationDesired = false });
        });
    }
}
