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
        _findMatches = null;
        return FindMatchPosition();
    }

    internal (int current, int total) FindMatchPosition()
    {
        if (FindHighlightQuery is not { } query || Document == null) return (0, 0);
        string q = Searched(query);
        if (_findMatches is not { } found || found.Query != query || found.MatchCase != FindHighlightMatchCase)
            _findMatches = found = (query, FindHighlightMatchCase, FindMatches(q));
        TextPointer s = _selStart, e = _selEnd;
        if (ComparePositions(s, e) > 0) (s, e) = (e, s);
        int current = s.Paragraph != null && ReferenceEquals(s.Paragraph, e.Paragraph) && e.Offset - s.Offset == q.Length
            ? found.At.FindIndex(m => ReferenceEquals(m.In, s.Paragraph) && m.Offset == s.Offset) + 1 : 0;
        return (current, found.At.Count);
    }

    // The matches the find bar's counter counts, kept until the text has changed (RaiseStatusChanged): it asks
    // each time the caret moves, and going through all of a long document took longer than the move.
    private (string Query, bool MatchCase, List<(Paragraph In, int Offset)> At)? _findMatches;

    private List<(Paragraph In, int Offset)> FindMatches(string q)
    {
        var at = new List<(Paragraph, int)>();
        var cmp = FindHighlightMatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        foreach (var p in ParagraphsInBlocks(Document!.Blocks))
        {
            string text = Searched(BuildPlain(p));
            for (int from = 0; from <= text.Length;)
            {
                int idx = IndexOfWhole(text, q, from, cmp);
                if (idx < 0) break;
                at.Add((p, idx));
                from = idx + q.Length; // as Next and Replace All go: "aa" is in "aaaa" twice
            }
        }
        return at;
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
    // (zoomed/paged) canvas is wider than the viewport (used by find and caret navigation). When the turn ends
    // (ShowWhenTheTurnEnds): by where the caret is then.
    private void ScrollCaretIntoView() => ShowWhenTheTurnEnds(null);

    // The same for a place that is not the caret's (the automation peer's ScrollIntoView).
    private void ScrollPointerIntoView(TextPointer at) => ShowWhenTheTurnEnds(at);

    // One look and one request a turn, for the place the last caller of the turn named. Each caller used to look and
    // ask at once, and the scroller does not take a second request in a turn as one would hope (measured, on the
    // scroller alone): one that names a single axis may or may not keep the other axis of the request it replaces; one
    // to where the view already is, which is what calls back a move to the end, leaves the scroller refusing that move
    // from then on; and neither that nor a jump can be relied on to call back a request the scroller has not started
    // on, which is what a document opened in the turn needs. Nor can the second look see where the first request is
    // taking the view. So: a host that went to the end and then found something near the top was left at the end, and
    // Replace on a match scrolled out of sight selected the next match and showed the replaced one (1.4.1's path too).
    private TextPointer? _showPlace; // null: the caret, wherever it is by then
    private bool _showQueued;

    private void ShowWhenTheTurnEnds(TextPointer? place)
    {
        _showPlace = place;
        _jumpedSince = false;
        if (_showQueued) return;
        _showQueued = DispatcherQueue?.TryEnqueue(ShowWhatWasAsked) == true;
        if (!_showQueued) ShowWhatWasAsked(); // no queue to wait on: as it was
    }

    private void ShowWhatWasAsked()
    {
        _showQueued = false;
        var at = _showPlace ?? _caret;
        _showPlace = null;
        if (_jumpedSince) return;
        BringIntoView(at); // a place named earlier in the turn and gone by now has no point to show (CaretToDocPoint)
    }

    // Set by a jump — a document that opens (ShowFromTheTop), a host — until the next caret scroll.
    private bool _viewJumped;

    // The jump came after the caret move it shares the turn with, and has the last word: a host that puts a caret and a
    // scroll position back.
    private bool _jumpedSince;

    // ChangeView is applied at the next layout and against the extent of the last one, and until then the scroller reads
    // back what was (measured): the offsets of the document before the one just opened, which asked for its top, and the
    // extent the content had before it grew. So a caret sent somewhere right after opening was looked for in the old
    // view: a place inside it counted as on screen and the view went to the top without it, and the caret's own scroll
    // was now and then carried out from the wrong offset. And a place past the old extent stopped the view at that end:
    // the end of a long paste was left below the window, and so was the end of a longer document opened over a shorter
    // one (the paste in 1.4.1 too). UpdateLayout applies both. Only where one of the two is so: any other caret scroll
    // reads what is already true and runs no layout.
    private void BringScrollerUpToDate()
    {
        bool resized = Math.Abs(_canvas.Height - _canvas.ActualHeight) > 1 || Math.Abs(_canvas.Width - _canvas.ActualWidth) > 1;
        if (!_viewJumped && !resized) return;
        _viewJumped = false;
        if (_scroll.IsLoaded) _scroll.UpdateLayout();
    }

    // Where the view is going, from the request until it is there. A caret scroll is animated: the request is applied at
    // the next layout and the way takes about 0.4 s, and all that time the scroller reads back where the view is
    // passing. A caret scroll in that time went by those offsets: a place inside the passing view counted as on screen
    // and was left behind when the view moved on (measured 24 of 24, 1.4.1's path too).
    private double? _scrollingToV, _scrollingToH;
    private long _scrollSentAt; // Environment.TickCount64 of the request, or of the last step of the way

    // The view is at rest within 0.6 s of the request (measured). One older than this is not on its way any more: a
    // request the scroller did not take, or one to an editor that left the window, and no event says so.
    internal static int ScrollTargetLifeMs = 1000;

    // Where the view is going, by axis: nothing on an axis no request named, and nothing at all with none on its way.
    private (double? H, double? V) ViewTarget()
    {
        if (Environment.TickCount64 - _scrollSentAt > ScrollTargetLifeMs) _scrollingToV = _scrollingToH = null;
        return (_scrollingToH, _scrollingToV);
    }

    private bool TheViewIsAt(double? h, double? v) =>
        (v is not double y || Math.Abs(_scroll.VerticalOffset - y) <= 1) && (h is not double x || Math.Abs(_scroll.HorizontalOffset - x) <= 1);

    private void TheViewGoesTo(double? h, double? v)
    {
        _scrollingToV = v;
        _scrollingToH = h;
        _scrollSentAt = Environment.TickCount64;
    }

    private void AskTheScrollerFor(double? h, double? v)
    {
        // The axis this request leaves alone goes on to where the one before it is taking the view: a request that
        // names one axis does not always keep the other of the one it replaces.
        var going = ViewTarget();
        h ??= going.H;
        v ??= going.V;
        bool refused = !_scroll.ChangeView(h, v, null);
        if (refused && TheViewIsAt(h, v)) KeepTheViewAt(h, v);
        else if (refused)
        {
            // Refused, with the view elsewhere: the scroller takes itself to be going there already. It does once a
            // request for that place has been called back, before a frame, by one for where the view was — a caret
            // sent far away and back in two turns — and from then on it refuses that place, animated or not, until it
            // is asked for another (measured 23 of 24 on the scroller alone): a caret sent there again stayed off
            // screen. One pixel short of it is another place, and the caret is as much on screen there.
            if (v is double y && Math.Abs(_scroll.VerticalOffset - y) > 1) v = y + (_scroll.VerticalOffset > y ? 1 : -1);
            else if (h is double x) h = x + (_scroll.HorizontalOffset > x ? 1 : -1);
            _scroll.ChangeView(h, v, null);
        }
        TheViewGoesTo(h, v);
    }

    // Refused, with the view there. Nothing to do as a rule, but a request made a moment ago and not started on still
    // stands, and took the view away: Ctrl+End and Ctrl+Home before the next frame left the caret at the top and the
    // view at the end, and a document opened then was shown from its end. The scroller refuses a place so once a jump
    // named it and moved the view along the other axis only — the top, after a document opened over a page scrolled
    // sideways (measured 20 of 20 each). One pixel towards where the view was going, and back, is taken.
    private void KeepTheViewAt(double? h, double? v)
    {
        var (toH, toV) = ViewTarget();
        if (v is double y && toV is double down && Math.Abs(down - y) > 1)
            _scroll.ChangeView(h, y + (down > y ? 1 : -1), null, disableAnimation: true);
        else if (h is double x && toH is double across && Math.Abs(across - x) > 1)
            _scroll.ChangeView(x + (across > x ? 1 : -1), v, null, disableAnimation: true);
        else return;
        _scroll.ChangeView(h, v, null);
    }

    // The scroller names the place a movement ends with each step of it, and a jump at once, whoever made them: this
    // editor is not the only one to move the view, the wheel does and a host with the scroller in hand. Those were not
    // known of: a caret sent into the passing view stayed behind, and a document opened was shown from as far down as the
    // movement still had to go (measured with a real wheel, every time).
    private void OnScrollViewChanging(object? sender, Microsoft.UI.Xaml.Controls.ScrollViewerViewChangingEventArgs e)
    {
        var to = e.FinalView;
        if (!e.IsInertial)
        {
            // There already: content that shrank under the view moved it, and that is nobody's word.
            if (!TheViewIsAt(to.HorizontalOffset, to.VerticalOffset)) _viewJumped = _jumpedSince = true;
        }
        // For a frame it can be the place of a request that has just been replaced; the next one names the new place.
        else TheViewGoesTo(to.HorizontalOffset, to.VerticalOffset);
    }

    // At rest: from here on the scroller's own offsets are the truth again.
    private void OnScrollViewChanged(object? sender, Microsoft.UI.Xaml.Controls.ScrollViewerViewChangedEventArgs e)
    {
        if (!e.IsIntermediate) _scrollingToV = _scrollingToH = null;
    }

    // A document that opens is shown from its top, where the caret is: the view stayed where the previous document had
    // been scrolled to. The scroller goes there at the next layout, and a caret sent somewhere before that must not be
    // looked for in the view that is still read back (BringScrollerUpToDate).
    private void ShowFromTheTop()
    {
        _viewJumped = true;
        (_keptPlace, _jumpTo) = (null, null); // places in the document before
        // At once, for an editor at rest. A movement on its way, a caret scroll or the wheel's, is not ended by a jump:
        // the jump is applied and the rest of the way is then gone from the top, which left the document opened that far
        // down (measured 24 of 24, anywhere in the 0.4 s). Another animated request is what replaces it.
        // (CancelDirectManipulations does not end it either, with a document opening: 24 of 36 went on for a frame or two.)
        bool onItsWay = ViewTarget() is not (null, null);
        bool refused = !_scroll.ChangeView(0, 0, null, disableAnimation: !onItsWay);
        if (refused && TheViewIsAt(0, 0)) KeepTheViewAt(0, 0);
        else if (refused)
        {
            // Refused, with the view elsewhere (AskTheScrollerFor says when): the document opened stayed where the one
            // before it had been scrolled to (measured 3 of 3). A jump to another place is taken, and after it the
            // one to the top, in the same turn (measured 11 of 11).
            if (_scroll.VerticalOffset > 1) _scroll.ChangeView(null, _scroll.VerticalOffset - 1, null, disableAnimation: true);
            else _scroll.ChangeView(_scroll.HorizontalOffset - 1, null, null, disableAnimation: true);
            _scroll.ChangeView(0, 0, null, disableAnimation: true);
        }
        // And the top is where the view goes now: until it is there the scroller reads back where it is passing (a
        // layout does not bring that up to date, as it does a jump), so a caret sent somewhere in the document opened
        // is looked for from the top — not there, and not where the scroll on its way was going.
        if (onItsWay) TheViewGoesTo(0, 0);
    }

    private void BringIntoView(TextPointer at)
    {
        BringScrollerUpToDate(); // first: the layout it runs may move what is measured below
        if (CaretToDocPoint(at) is not { } cp) return;
        // Paged mode stacks pages with gaps; the view also folds in the zoom scale.
        var v = CaretToView(at, cp);
        const double margin = 24;

        double top = v.Y, bottom = v.Y + cp.Height * EffectiveZoom;
        var going = ViewTarget();
        double viewTop = going.V ?? _scroll.VerticalOffset;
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
            double viewLeft = going.H ?? _scroll.HorizontalOffset;
            double viewRight = viewLeft + _scroll.ViewportWidth;
            if (left < viewLeft + margin) newH = Math.Max(0, left - margin);
            else if (right > viewRight - margin) newH = right - _scroll.ViewportWidth + margin;
        }

        // A caret past a picture or margin a file states as 1e308 (or "Infinity" in pasted HTML) sits at a non-finite
        // offset, and ChangeView throws ArgumentException on one — out of the paste (upstream 1.3.0 audit's sizes,
        // measured here). The canvas stops at MaxCanvasExtent anyway.
        if (newV is double nv && !double.IsFinite(nv)) newV = double.IsNaN(nv) ? null : MaxCanvasExtent;
        if (newH is double nh && !double.IsFinite(nh)) newH = double.IsNaN(nh) ? null : MaxCanvasExtent;
        if (newV != null || newH != null) AskTheScrollerFor(newH, newV);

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
