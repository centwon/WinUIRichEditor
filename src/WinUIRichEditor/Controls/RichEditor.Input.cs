using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using WinUIRichEditor.Documents;

namespace WinUIRichEditor.Controls;

// Phase 3a: focus, pointer hit-testing, caret, drag/keyboard selection and a self-contained editing
// core (text insert, backspace/delete, Enter split, caret navigation) for top-level paragraphs.
public partial class RichEditor
{
    private readonly UndoManager _undo = new();
    // Coalescing token: consecutive edits sharing a key (typing, deleting, IME) form one undo group.
    private string? _coalesceKey;

    private TextPointer _caret = new(null, 0);
    private TextPointer _selStart = new(null, 0);
    private TextPointer _selEnd = new(null, 0);
    // The one pointer gesture in progress: drag-select, a resize, an object or text drag (PointerGesture).
    internal readonly PointerGesture _gesture = new();
    private bool _hasFocus;
    private bool _caretOn = true;
    private double _desiredCaretX; // remembered x for vertical (up/down) caret movement
    private DispatcherTimer? _blink;

    // Manual multi-click tracking: WinUI pointer events expose no ClickCount, so double/triple-click
    // (word / paragraph selection) is detected from press timing + proximity.
    private DateTime _lastPressTime;
    private Point _lastPressPos;
    private int _clickCount;
    private const double MultiClickSlop = 6;

    // OS-owned timings, re-read on focus gain (see RefreshSystemInputTimings). _blinkMs is null when the
    // user has turned caret blinking off.
    private double _multiClickMs = SystemInputSettings.FallbackDoubleClickMs;
    private double? _blinkMs = SystemInputSettings.FallbackBlinkMs;

    // SelectionFill / CaretColor are now instance-computed from SelectionBrush / CaretBrush
    // (see RichEditor.Appearance.cs).

    // Called from the constructor to wire input once the visual tree exists. Focus + keyboard live on
    // the CanvasVirtualControl (the element actually under the pointer), not the outer ContentControl —
    // otherwise a click focuses the canvas and the outer control's key/char handlers never fire.
    private void SetupInput()
    {
        IsTabStop = false;
        _scroll.IsTabStop = false;
        _canvas.IsTabStop = true;
        _canvas.UseSystemFocusVisuals = false;
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.IBeam); // text I-beam by default

        // The pointer, the keys and the focus: RichEditor.Listening.cs.

        // Drag-and-drop of image files onto the editor (inserts each as a block image).
        AllowDrop = true;
        DragOver += OnEditorDragOver;
        Drop += OnEditorDrop;

        // Seeded with the fallback so the interval is never TimeSpan.Zero: RefreshSystemInputTimings
        // leaves it untouched when the user has blinking off (nothing starts the timer then), and a
        // zero-interval timer that some later path did start would tick the UI thread without pause.
        _blink = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(SystemInputSettings.FallbackBlinkMs) };
        _blink.Tick += (_, _) => { _caretOn = !_caretOn; InvalidateCaret(); };
        RefreshSystemInputTimings(); // sets the blink interval; there is no meaningful built-in default

        SetupIme();
    }

    private void OnCanvasGotFocus()
    {
        _hasFocus = true;
        ImeNotifyFocusEnter();
        RefreshSystemInputTimings(); // the user may have changed them while we were away
        RestartBlink();
        InvalidateCanvas();
    }

    private void OnCanvasLostFocus()
    {
        _hasFocus = false;
        ImeNotifyFocusLeave();
        StopBlink();
        InvalidateCanvas();
    }

    // Re-reads the caret blink rate and double-click interval from the OS. Called at setup and on every
    // focus gain: this control has no WM_SETTINGCHANGE hook, and focus gain is exactly when the user
    // comes back — including from the Settings page they just changed.
    private void RefreshSystemInputTimings()
    {
        _blinkMs = SystemInputSettings.CaretBlinkMs();
        _multiClickMs = SystemInputSettings.DoubleClickMs();
        if (_blink != null && _blinkMs is { } ms) _blink.Interval = TimeSpan.FromMilliseconds(ms);
    }

    // Puts the caret in its "on" phase and restarts blinking. A READ-ONLY editor never runs the timer:
    // when ShowCaretWhenReadOnly is set the viewer's caret is deliberately static (a blinking caret reads
    // as "type here"), and when it isn't set DrawCaret suppresses the caret anyway, so a timer ticking
    // twice a second would only invalidate the canvas for nothing.
    //
    // _blinkMs == null means the USER turned blinking off. That leaves the caret parked in its "on"
    // phase — steady, not hidden — which is the same shape as the read-only caret above.
    private void RestartBlink()
    {
        _caretOn = true;
        _blink?.Stop();
        if (_hasFocus && !IsReadOnly && _blinkMs != null) _blink?.Start();
    }
    private void StopBlink() { _blink?.Stop(); _caretOn = false; }
    private void InvalidateCanvas() { RepaintsAsked++; WholeAsked = true; _canvas.Invalidate(); }
    internal int RepaintsAsked; // test hook: a change that asks for none stays off the screen (no blink repaints it any more)

    // Where the last draw put the caret, lit or not, in the canvas's own DIPs (DrawCaret).
    private Rect? _caretDrawnAt;

    // A blink repaints the caret's own few pixels. It repainted everything in view, twice a second for as long as the
    // editor had the focus: drawing took 1.7 ms for a screen of text and 6 ms for a table, now 0.3 (measured 2026-12-25).
    // A caret that is out of view leaves its old place behind, which costs nothing; a place not known yet, everything.
    private void InvalidateCaret()
    {
        if (_caretDrawnAt is not { } at || !InvalidatePart(at)) InvalidateCanvas();
    }

    // Has a part of the canvas repainted. False when the canvas has no size yet.
    private bool InvalidatePart(Rect at)
    {
        // Within the canvas as it is AND as it is about to be (a resize takes effect in the next layout pass): a region
        // outside the surface is an E_INVALIDARG.
        double w = Math.Min(_canvas.Width, _canvas.ActualWidth), h = Math.Min(_canvas.Height, _canvas.ActualHeight);
        if (!(w > 0 && h > 0)) return false;
        if (WholePixels(at, _canvas.Dpi / 96.0, w, h) is { } part) _canvas.Invalidate(part);
        return true;
    }

    // Out to whole pixels, and one more for the soft edge of what is in it: a region's edge inside a pixel would blend it.
    // Null when nothing of it is on the canvas (w x h).
    internal static Rect? WholePixels(Rect at, double scale, double w, double h)
    {
        double Down(double v) => Math.Max(0, Math.Floor(v * scale - 1) / scale);
        double Up(double v, double max) => Math.Min(max, Math.Ceiling(v * scale + 1) / scale);
        double left = Down(at.Left), top = Down(at.Top), right = Up(at.Right, w), bottom = Up(at.Bottom, h);
        return right > left && bottom > top ? new Rect(left, top, right - left, bottom - top) : null;
    }

    private bool IsCaretInParagraph(Paragraph p) => ReferenceEquals(_caret.Paragraph, p);
    // A selection to act on: a non-empty range, or a one-cell block — which spans an EMPTY cell as a zero-length
    // range, so an empty cell's F5 read as "nothing selected" and a right-click dropped the block (it moved the caret
    // there and opened the text menu). Found 2026-09-14 by the cell-block right-click test.
    /// <summary>True when text, or a block of table cells, is selected. A caret with no selection is false.</summary>
    public bool HasSelection => (_selStart.Paragraph != null && _selEnd.Paragraph != null && ComparePositions(_selStart, _selEnd) != 0)
                                 || MarkedCell() != null;

    // Document-order paragraph index, built lazily and dropped on any mutation (MarkTextChanged — every
    // edit path goes through PushUndo) and on relayout. Comparing selection endpoints in different
    // paragraphs otherwise walks the whole document (TextPointer.CompareTo); called per drawn paragraph
    // during a drag selection, that made selection rendering O(visible × document).
    private Dictionary<Paragraph, int>? _paraIndexMap;

    private Dictionary<Paragraph, int> ParaIndexMap()
    {
        if (_paraIndexMap != null) return _paraIndexMap;
        var map = new Dictionary<Paragraph, int>();
        int i = 0;
        foreach (var p in AllParagraphs()) map[p] = i++;
        return _paraIndexMap = map;
    }

    // Fast document-order comparison of two positions. Same relative order as TextPointer.CompareTo
    // (both walks are document-order recursive); a paragraph not in the map sorts first, matching
    // CompareTo's "not found keeps index -1".
    private int ComparePositions(TextPointer a, TextPointer b)
    {
        if (ReferenceEquals(a.Paragraph, b.Paragraph)) return a.Offset.CompareTo(b.Offset);
        // The position order TextRange goes by (PositionOrder): an inline table's cells sit inside their host at the
        // table's place, not after the host's whole text. The paragraph index alone read a selection from after an
        // inline table back into it inside out (pre-publish audit, 2026-10-18).
        return PositionOrder.Compare(a.Paragraph, a.Offset, b.Paragraph, b.Offset, ParaIndex);
    }

    private int ParaIndex(Paragraph p) => ParaIndexMap().TryGetValue(p, out var i) ? i : -1;

    private static bool KeyDownState(VirtualKey k)
        => (InputKeyboardSource.GetKeyStateForCurrentThread(k) & CoreVirtualKeyStates.Down) != 0;
    private static bool Shift => KeyDownState(VirtualKey.Shift);
    private static bool Ctrl => KeyDownState(VirtualKey.Control);
    private static bool Alt => KeyDownState(VirtualKey.Menu);

    // ---- parent wiring + initial caret (called when Document changes) ------
    private void OnDocumentAssigned(bool history)
    {
        ResetInteractionState();
        if (Document != null)
        {
            // A document from before heading formats lived on their runs (an older file, upstream's, a host's
            // own model) gets them now, once — the flag rides along in undo snapshots and saved files, so text
            // the user un-bolded is never re-bolded. See HeadingStyle.Materialize.
            HeadingStyle.Materialize(Document);
            if (!history) NormalizeRunLineBreaks(Document);
            // A host's own model is trusted no more than a file: spans describing no grid took the editor down on
            // its first layout, or hid cells (see TableBlock.EnsureSpanConsistency). Undo swaps in clones, which are
            // consistent already, so this is a no-op there.
            NormalizeTableSpans(Document.Blocks);
            UpdateParents(Document);
            var first = FirstParagraph();
            _caret = new TextPointer(first, 0);
            _selStart = new TextPointer(first, 0);
            _selEnd = new TextPointer(first, 0);
        }
        else { _caret = _selStart = _selEnd = new TextPointer(null, 0); }
    }

    // Interaction state that belongs to the document as it was: a selected object, an armed drag of any kind, the
    // format painter, a pending caret style. Dropped when a document is assigned and when the host says it changed
    // the one in place (NotifyDocumentChanged) — any of them may refer to what the host removed.
    private void ResetInteractionState()
    {
        ClearObjectSelection();
        _pendingCaretStyles = null;
        // A drag-select too, with its auto-scroll: left on, the next move went on selecting in the NEW document and the
        // timer kept scrolling it (upstream ends it here). Not in CancelAllInteractiveModes: a viewer selects too.
        EndDragSelect();
        StopAutoScroll();
        CancelAllInteractiveModes();
    }

    // Every drag, resize, armed pick and open menu: shared by a document swap (ResetInteractionState) and a switch to
    // read-only (OnReadOnlyChanged), so the two lists cannot drift apart (upstream #115). A read-only switch used to
    // leave a resize or drag armed, and its next pointer move edited the viewer's document.
    private void CancelAllInteractiveModes()
    {
        // A resize (picture, inline picture, column, row) ends below, after the drags that end theirs with a repaint.
        // The table drags too, not only the image ones — every drag belongs to a block of the document being
        // replaced. Left armed, the first pointer move after a load (or an undo, which swaps in a snapshot)
        // wrote into the old table and pushed an undo step onto the NEW document, marking a file that had just
        // been opened as modified (measured 2026-09-15). Upstream's ResetInteractionState clears them all.
        CancelObjectDrag(); // the dragged object is the old document's; a release would drop it into the new one
        CancelTableDraw();  // an armed "draw table" pick too: its first click would insert into the new document
        // An armed TEXT drag likewise belongs to the document being replaced. The drop itself cannot reach the
        // new document (the swap collapses the selection and PerformTextDrop needs one), but the arming left a
        // drop caret following the pointer over a file just opened, and the next release took the deferred
        // click path instead of an ordinary one.
        CancelTextDrag();
        // A drag-select goes on: a viewer selects too (ResetInteractionState ends it with the document).
        if (!_gesture.IsSelecting) _gesture.Reset();
        // State that belongs to the document being replaced: an armed format painter would paint the NEW
        // document's next selection with the OLD one's format, and a pending caret style would land on the
        // new document's first typed text (upstream's ResetInteractionState drops the latter the same way).
        _painterFmt = null;
        CloseOpenContextMenu();
    }

    // Every table in the blocks — in cells (covered ones too) and inside inline tables — made consistent. Its own
    // walk, not BlockWalk.DocumentOrder: that one yields the blocks INSIDE an inline table but not the inline
    // table's grid itself, which is exactly where a bad span crashed the first layout (the test caught it).
    // A host's own model is trusted with its line breaks no more than a file: with a "\r\n" in a run the caret stopped
    // between the two, and Backspace took half of the break.
    private static void NormalizeRunLineBreaks(FlowDocument doc)
    {
        foreach (var p in ParagraphsInBlocks(doc.Blocks))
            foreach (var inl in p.Inlines)
                if (inl is Run { Text: { } t } r && NormalizeLineBreaks(t) is var n && !ReferenceEquals(n, t)) r.Text = n;
    }

    private static void NormalizeTableSpans(IEnumerable<Block> blocks)
    {
        foreach (var b in blocks)
        {
            if (b is TableBlock tb)
            {
                tb.EnsureSpanConsistency();
                foreach (var row in tb.Cells)
                    foreach (var cell in row) NormalizeTableSpans(cell.Blocks);
            }
            else if (b is Paragraph p)
                foreach (var inl in p.Inlines)
                    if (inl is InlineTable it) NormalizeTableSpans(new Block[] { it.Table });
        }
    }

    private Paragraph? FirstParagraph() => AllParagraphs().FirstOrDefault();

    private List<Paragraph> AllParagraphs()
        => Document == null ? new() : ParagraphsInBlocks(Document.Blocks).ToList();

    // The document's paragraph order — see BlockWalk, which owns it now. This used to be the original of
    // four copies (TextRange, TextPointer and UndoManager each carried one, each with a comment saying it
    // mirrors this method).
    private static IEnumerable<Paragraph> ParagraphsInBlocks(IEnumerable<Block> blocks)
        => BlockWalk.Paragraphs(blocks);

    private void UpdateParents(FlowDocument doc)
    {
        NormalizeBlockList(doc.Blocks, doc);
        foreach (var block in doc.Blocks) WireBlockParents(block, doc);
    }

    private static void NormalizeBlockList(IList<Block> blocks, object parent)
    {
        if (blocks.Count == 0 || blocks[0] is not Paragraph)
            blocks.Insert(0, new Paragraph { Parent = parent, Inlines = { new Run { Text = "" } } });
        if (blocks[blocks.Count - 1] is not Paragraph)
            blocks.Add(new Paragraph { Parent = parent, Inlines = { new Run { Text = "" } } });
        for (int i = 0; i < blocks.Count - 1; i++)
            if (blocks[i] is not Paragraph && blocks[i + 1] is not Paragraph)
                blocks.Insert(i + 1, new Paragraph { Parent = parent, Inlines = { new Run { Text = "" } } });
        foreach (var b in blocks)
        {
            if (b is TableBlock tb)
                foreach (var row in tb.Cells)
                    foreach (var cell in row)
                        NormalizeBlockList(cell.Blocks, cell);
            // An INLINE table's cells are recursive containers too (rules #4/#5), but they hang off a
            // paragraph's inlines rather than the block list, so this walk used to skip them entirely.
            // The deserializer only injects a paragraph when a cell has ZERO blocks, so a .flow whose
            // inline-table cell holds just an image kept a paragraph-less cell: FirstCellPara/
            // TableCaretParas returned nothing and the caret could never enter it.
            else if (b is Paragraph p)
                foreach (var inl in p.Inlines)
                    if (inl is InlineTable it)
                        foreach (var row in it.Table.Cells)
                            foreach (var cell in row)
                                NormalizeBlockList(cell.Blocks, cell);
        }
    }

    private static void WireBlockParents(Block block, object parent)
    {
        block.Parent = parent;
        switch (block)
        {
            case Paragraph p:
                foreach (var inline in p.Inlines)
                {
                    inline.Parent = p;
                    if (inline is InlineTable it) WireBlockParents(it.Table, it);
                }
                break;
            case TableBlock tb:
                for (int r = 0; r < tb.Rows; r++)
                    for (int c = 0; c < tb.Columns; c++)
                    {
                        var cell = tb.Cells[r][c];
                        cell.Parent = tb;
                        foreach (var cb in cell.Blocks) WireBlockParents(cb, cell);
                    }
                break;
        }
    }

    // ---- pointer ----------------------------------------------------------
    // Read-only viewer: link armed at press, launched on RELEASE if the press didn't become a drag —
    // opening on press would make link text unselectable (browser convention: click opens, drag selects).
    private (string uri, Point pos)? _pressLink;

    /// <summary>Starts whichever resize drag a press at <paramref name="pt"/> begins — the press handler minus its
    /// pointer capture, so a test can drive the ORDER. A selected picture's handles come before the table
    /// boundaries: a picture that fills its cell has its right-edge and corner handles ON the column boundary, and
    /// with the boundary first they could not be grabbed at all. Selecting the picture is the sign the user means
    /// it (the peer's order; decided 2026-09-19). Everywhere else the boundary is grabbed as before.</summary>
    internal bool BeginResizeDragAt(Point pt)
        => BeginImageResizeAt(pt) || BeginColumnResizeAt(pt) || BeginRowResizeAt(pt);

    private void OnCanvasPointerPressed(object sender, PointerRoutedEventArgs e) => PointerPressedCore(StepFrom(e));

    // A row or picture resize measures the pointer's travel in view space (zoom removed), not document space: in page view a
    // row or picture that grows past the page moves to the next one, the page breaks move with it, and the same screen
    // point maps to another document Y — the travel shrank, the row fitted again and came back, and the next move pushed it
    // over: the page flickered while dragging (2026-11-08, upstream same day). The press-time helpers keep their document
    // points (the tests drive them); a real press re-bases their starting point here.
    private Point SurfacePoint(Point viewPos) => new(viewPos.X / EffectiveZoom, viewPos.Y / EffectiveZoom);

    private void MeasureResizeOnSurface(Point viewPos)
    {
        var p = SurfacePoint(viewPos);
        if (_gesture.ResizingRowTable != null) _rowResizeStartY = p.Y;
        if (_gesture.ResizingImage != null || _gesture.ResizingInline != null) { _resizeStartX = p.X; _resizeStartY = p.Y; }
    }

    /// <summary>The press, driven by a <see cref="PointerStep"/> so a test can run a whole gesture in
    /// order (see RichEditor.PointerPipeline.cs). The handler above only adapts the event.</summary>
    internal void PointerPressedCore(PointerStep s)
    {
        _pressLink = null; // every press re-arms; a stale value must never fire on a later release
        _gestureEndedByKey = false;
        _canvas.Focus(FocusState.Pointer);
        // Right button is handled by RightTapped (context menu); don't collapse the selection here. The middle and side
        // buttons do nothing.
        if (s.RightButton) return;
        var ptp = ViewToDoc(s.ViewPos); // doc space (identity unless paged): the caret's place
        var on = HitPoint(s.ViewPos);   // and that of what is under the pointer
        if (TableDrawPointerPressed(ptp, s)) return;  // "draw table" mode: drag from the caret to size it
        if (BeginResizeDragAt(on)) { MeasureResizeOnSurface(s.ViewPos); s.Capture.Capture(); return; } // picture handle / table boundary
        // Table left/top border -> select the whole table, and arm dragging it (RichEditor.DragBlock.cs).
        if (TrySelectTableBlock(on)) { ArmObjectDrag(_selectedBlock, ptp, s); return; }
        if (TrySelectInlineTable(on)) { ArmObjectDrag(_selectedInlineTable?.it, ptp, s); return; }
        if (TryBeginImageInteraction(on, s)) { MeasureResizeOnSurface(s.ViewPos); return; } // image resize handle or selection
        ClearObjectSelection(); // any other press clears an image selection
        var tp = GetPositionFromPoint(ptp);
        if (tp == null) return;

        var now = DateTime.UtcNow;
        bool repeat = (now - _lastPressTime).TotalMilliseconds < _multiClickMs
            && Math.Abs(ptp.X - _lastPressPos.X) + Math.Abs(ptp.Y - _lastPressPos.Y) < MultiClickSlop;
        var press = ChooseTextPress(s.Ctrl, s.Shift, repeat, on != Nowhere && CanArmTextDragAt(tp));

        // Ctrl+click on a hyperlink opens it (Word/browser convention); the caret still moves there.
        if (press == TextPress.CtrlClick && tp.Paragraph != null && !s.Alt)
        {
            _caret = tp;
            _desiredCaretX = ptp.X;
            EndTypingRun();
            CollapseSelectionToCaret();
            // The link under the POINTER, not the run before the caret (see LinkRunAtPoint).
            if (LinkRunAtPoint(on)?.NavigateUri is { Length: > 0 } link)
            {
                RestartBlink();
                SyncIme();
                InvalidateCanvas();
                RaiseStatusChanged();
                _ = ActivateLinkAsync(link);
                return;
            }
        }

        // A PLAIN click on a link opens it — in a viewer and in the editor alike, as upstream does (user decision,
        // 2026-11-01; it was Ctrl+click only while editing). Armed here, launched on release only when no
        // drag-selection happened in between; Ctrl+click is the branch above.
        // Alt places the caret inside the link text to edit it, and Shift extends the selection: neither opens it
        // (upstream #115).
        if (!s.Shift && !s.Ctrl && !s.Alt && LinkRunAtPoint(on)?.NavigateUri is { Length: > 0 } roUri)
            _pressLink = (roUri, new Point(ptp.X, ptp.Y));

        _clickCount = repeat ? _clickCount + 1 : 1;
        _lastPressTime = now;
        _lastPressPos = new Point(ptp.X, ptp.Y);

        // A single (non-repeat) press strictly inside the existing selection arms text drag & drop —
        // caret/selection stay put; release decides click vs move/copy (RichEditor.DragText.cs).
        if (press == TextPress.ArmDrag) { ArmTextDrag(new Point(ptp.X, ptp.Y), s); return; }

        _caret = tp;
        _desiredCaretX = ptp.X;
        EndTypingRun();
        s.Capture.Capture();

        // Double-click selects the word under the caret; triple-click (or more) selects the paragraph.
        // No drag-select in these modes — keep the word/paragraph selection intact.
        if (_clickCount >= 2 && !s.Shift && tp.Paragraph != null)
        {
            if (_clickCount == 2)
            {
                var (ws, we) = WordBoundsAt(BuildPlain(tp.Paragraph), tp.Offset);
                _selStart = new TextPointer(tp.Paragraph, ws);
                _selEnd = new TextPointer(tp.Paragraph, we);
                _caret = new TextPointer(tp.Paragraph, we);
            }
            else
            {
                int len = GetParagraphLength(tp.Paragraph);
                _selStart = new TextPointer(tp.Paragraph, 0);
                _selEnd = new TextPointer(tp.Paragraph, len);
                _caret = new TextPointer(tp.Paragraph, len);
            }
            EndDragSelect();
            RestartBlink();
            SyncIme();
            InvalidateCanvas();
            RaiseStatusChanged();
            return;
        }

        if (s.Shift) { _selEnd = Clone(tp); }
        else { _selStart = Clone(tp); _selEnd = Clone(tp); }
        _gesture.BeginSelecting();
        RestartBlink();
        SyncIme();
        InvalidateCanvas();
        RaiseStatusChanged();
    }

    private void OnCanvasPointerMoved(object sender, PointerRoutedEventArgs e) => PointerMovedCore(StepFrom(e));

    /// <summary>The move, driven by a <see cref="PointerStep"/> (see RichEditor.PointerPipeline.cs).</summary>
    internal void PointerMovedCore(PointerStep s)
    {
        if (EndDragsIfAppInactive(s)) return;            // another window came to the front mid-drag
        var vpos = s.ViewPos;                             // canvas (physical) coords
        var pt = ViewToDoc(vpos);                         // doc space (identity unless paged)
        if (TableDrawPointerMoved(pt)) return;        // "draw table" mode: extend the rubber-band
        if (_gesture.ResizingColumnTable != null) { ResizeColumn(pt); return; }
        if (_gesture.ResizingRowTable != null) { ResizeRow(SurfacePoint(vpos)); return; }
        if (_gesture.ResizingImage != null || _gesture.ResizingInline != null) { TryResizeImage(SurfacePoint(vpos)); return; }
        if (_gesture.DraggedObject != null) { DragObjectMoved(pt, s.Ctrl); return; }
        if (_gesture.IsTextDrag) { DragTextMoved(pt); return; }
        UpdateHoverCursor(HitPoint(vpos), s.Alt || s.Shift);
        if (!_gesture.IsSelecting) return;
        var tp = GetPositionFromPoint(pt);
        if (tp == null) return;
        _caret = tp;
        _selEnd = Clone(tp);
        UpdateAutoScroll(vpos); // drag past the viewport edge keeps scrolling + extending
        InvalidateCanvas();
    }

    // ---- drag-selection auto-scroll ----------------------------------------
    // While drag-selecting past the viewport's top/bottom edge, scroll repeatedly toward the pointer
    // and keep extending the selection — without this, a selection couldn't grow beyond the visible
    // area (the pointer stops producing new positions once it leaves the viewport band).
    private DispatcherTimer? _autoScroll;
    private double _autoScrollVel;      // signed px per tick, canvas (physical) units
    private Point _lastPointerCanvas;   // last pointer position in canvas coords

    private void UpdateAutoScroll(Point canvasPos)
    {
        _lastPointerCanvas = canvasPos;
        double viewTop = _scroll.VerticalOffset, viewBottom = viewTop + _scroll.ViewportHeight;
        const double band = 24; // edge band that triggers scrolling; speed grows with distance
        double vel = 0;
        if (canvasPos.Y < viewTop + band) vel = -Math.Max(4, (viewTop + band - canvasPos.Y) * 0.5);
        else if (canvasPos.Y > viewBottom - band) vel = Math.Max(4, (canvasPos.Y - (viewBottom - band)) * 0.5);
        _autoScrollVel = vel;
        if (vel != 0)
        {
            if (_autoScroll == null)
            {
                _autoScroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                _autoScroll.Tick += OnAutoScrollTick;
            }
            _autoScroll.Start();
        }
        else _autoScroll?.Stop();
    }

    private void OnAutoScrollTick(object? sender, object e)
    {
        if (!_gesture.IsSelecting || _autoScrollVel == 0) { _autoScroll?.Stop(); return; }
        double cur = _scroll.VerticalOffset;
        double target = Math.Clamp(cur + _autoScrollVel, 0, Math.Max(0, _scroll.ScrollableHeight));
        if (Math.Abs(target - cur) < 0.5) { _autoScroll?.Stop(); return; } // reached the end
        _scroll.ChangeView(null, target, null, disableAnimation: true);
        // The pointer is stationary on screen while the canvas scrolls under it, so its CANVAS position
        // advances by the scrolled delta each tick; track that and re-hit to extend the selection.
        _lastPointerCanvas = new Point(_lastPointerCanvas.X, _lastPointerCanvas.Y + (target - cur));
        var tp = GetPositionFromPoint(ViewToDoc(_lastPointerCanvas));
        if (tp != null) { _caret = tp; _selEnd = Clone(tp); InvalidateCanvas(); }
    }

    private void StopAutoScroll() { _autoScroll?.Stop(); _autoScrollVel = 0; }

    // Ends a drag-select, and only that: the places that end one have no other gesture to end.
    private void EndDragSelect() { if (_gesture.IsSelecting) _gesture.Reset(); }

    // Shows the resize cursor of whatever a press here would drag (same order as BeginResizeDragAt), else an I-beam.
    // ProtectedCursor is set on the editor (this control); it resolves up the tree for the inner canvas.
    private InputSystemCursorShape _cursorShape = InputSystemCursorShape.IBeam;

    private void UpdateHoverCursor(Point pt, bool bypassLink = false)
    {
        // Hand cursor over a hyperlink a plain click would open, in a viewer and in the editor alike (as upstream).
        // Not with Alt or Shift held, which a click then does not open (upstream #115).
        if (!bypassLink && LinkAtPoint(pt)) { SetCursorShape(InputSystemCursorShape.Hand); return; }
        // Same order as the press: a selected picture's handle before a table boundary under it.
        var grip = IsReadOnly ? ResizeGrip.None : SelectedGripAt(pt).grip;
        if (grip != ResizeGrip.None) { SetCursorShape(GripCursor(grip)); return; }
        if (OverColumnBoundary(pt)) { SetCursorShape(InputSystemCursorShape.SizeWestEast); return; }
        if (OverRowBoundary(pt)) { SetCursorShape(InputSystemCursorShape.SizeNorthSouth); return; }
        // Table block-select cursor, matching TrySelectTableBlock / TrySelectInlineTable — in a viewer too, where
        // it is the sign that a click here takes the whole table (OverColumnBoundary / OverRowBoundary, the
        // resize cursors above, stay edit-only: they self-gate on IsReadOnly).
        if (OnTableSelectBorder(pt, out _) || OverInlineTableBorder(pt)) { SetCursorShape(InputSystemCursorShape.SizeAll); return; }
        SetCursorShape(InputSystemCursorShape.IBeam);
    }

    // Whether the character under the point is hyperlinked (see LinkRunAtPoint).
    private bool LinkAtPoint(Point pt) => LinkRunAtPoint(pt) != null;

    private void SetCursorShape(InputSystemCursorShape shape)
    {
        if (shape == _cursorShape) return; // avoid re-creating the cursor every pointer move
        _cursorShape = shape;
        ProtectedCursor = InputSystemCursor.Create(shape);
    }

    // Ctrl+wheel zoom (Word/browser convention): ~10% per notch, clamped by SetZoom, which also leaves
    // fit-to-width mode. Handled so the ScrollViewer doesn't scroll instead; a plain wheel falls through.
    private void OnCanvasPointerWheel(object sender, PointerRoutedEventArgs e)
        => e.Handled = PointerWheelCore(e.GetCurrentPoint(_canvas).Properties.MouseWheelDelta, Ctrl);

    /// <summary>The wheel, driven by its two inputs. Returns whether it was handled — the ScrollViewer
    /// scrolls when it was not (see RichEditor.PointerPipeline.cs for why the modifier is a parameter).</summary>
    internal bool PointerWheelCore(int delta, bool ctrl)
    {
        if (!ctrl || delta == 0) return false;
        SetZoom(EffectiveZoom * Math.Pow(1.1, delta / 120.0));
        return true;
    }

    // Capture can end without a release reaching the canvas (the window deactivated mid-drag, another element
    // took the pointer). Nothing else clears a drag, so it outlived the button: the next plain hover went on
    // resizing the column, row or image under the pointer, or extending the selection. End whatever is live.
    // A normal release clears its own drag first (see EndColumnResize), so arriving after one is a no-op.
    // An object drag and a text drag are CANCELLED, not finished — a lost capture is not a drop. (Leaving
    // the text drag alone was once written here as deliberate, on the grounds that ending it would drop the
    // text; ending is not dropping, and left armed it made the user's next click perform the drop —
    // measured 2026-09-20.)
    private void OnCanvasPointerCaptureLost(object sender, PointerRoutedEventArgs e) => PointerCaptureLostCore();

    /// <summary>What a lost capture runs. A test's <c>IPointerCapture.Release</c> calls this the way WinUI
    /// does — synchronously (see RichEditor.PointerPipeline.cs).</summary>
    internal void PointerCaptureLostCore() => EndPointerDrags();

    private void EndPointerDrags()
    {
        if (_gesture.ResizingColumnTable != null) FinishColumnResize();
        if (_gesture.ResizingRowTable != null) FinishRowResize();
        if (_gesture.ResizingImage != null || _gesture.ResizingInline != null) FinishImageResize();
        CancelObjectDrag();
        CancelTextDrag();
        if (_tableDrawStart != null) CancelTableDraw(); // abandoned, not inserted: a lost capture is not a release
        if (_gesture.IsSelecting) { _gesture.Reset(); StopAutoScroll(); }
    }

    private void OnCanvasPointerReleased(object sender, PointerRoutedEventArgs e) => PointerReleasedCore(StepFrom(e));

    /// <summary>The release, driven by a <see cref="PointerStep"/>. Each branch below finishes its work
    /// BEFORE <c>s.Capture.Release()</c>, because that raises capture-lost synchronously and capture-lost
    /// abandons whatever is live (see RichEditor.PointerPipeline.cs).</summary>
    internal void PointerReleasedCore(PointerStep s)
    {
        if (EndDragsIfAppInactive(s)) return;            // ended, not completed: see EndDragsIfAppInactive
        if (TableDrawPointerReleased(s)) return;     // "draw table" mode: insert at the caret, dragged size
        if (EndColumnResize(s)) return;
        if (EndRowResize(s)) return;
        if (EndImageResize(s)) return;
        if (_gesture.DraggedObject != null) { EndObjectDrag(s); return; }
        if (_gesture.IsTextDrag) { EndTextDrag(s); return; }
        EndDragSelect();
        StopAutoScroll();
        s.Capture.Release();
        bool endedByKey = _gestureEndedByKey;
        _gestureEndedByKey = false;
        // The left button's: a right-click painted the selection on the way to its menu.
        if (IsFormatPainterActive && !endedByKey && !s.RightButton) ApplyFormatPainterToSelection();
        // Link click: launch only if the press stayed a CLICK (no selection was dragged out
        // and the pointer didn't travel) — a drag over link text selects, exactly like a browser.
        if (_pressLink is { } pl)
        {
            _pressLink = null;
            var rp = ViewToDoc(s.ViewPos);
            if (!HasSelection && Math.Abs(rp.X - pl.pos.X) + Math.Abs(rp.Y - pl.pos.Y) < MultiClickSlop)
                _ = ActivateLinkAsync(pl.uri); // the URI captured at press, not a re-read of the caret
        }
        RaiseStatusChanged();
    }

    private static TextPointer Clone(TextPointer t) => new(t.Paragraph, t.Offset);

    // The place for a point of the pointer (ViewToDoc): the nearest line of the page the point is on, when that has one. The
    // room under a page's last line is that page's, and from its lower half the next page's first line is nearer: over a wide
    // gap between two paragraphs, or beside a picture the page ends with. So is the last line of the page before, from the top
    // of a page that begins with a picture. A key goes on over it (NearestPosition).
    private TextPointer? GetPositionFromPoint(Point point)
    {
        if (!PagedChrome) return NearestPosition(point);
        var pages = EnsurePageBreaks();
        int page = PageOfPoint(point);
        double head = pages.HeadAt(page, point.X), end = page + 1 < pages.Count ? pages[page + 1] : double.PositiveInfinity;
        if (head >= end) head = pages[page]; // nothing of the cell is on the page
        _pointPage = (head, end);
        point.Y = Math.Max(point.Y, head + 1); // clear of a line or a row that ends right where the page begins
        try { return UnderTheLastTable(point) ?? NearestPosition(point); }
        finally { _pointPage = AnyPage; }
    }

    // In the gap a page ends in, under a table: the last line there is in the table. (Elsewhere the gap under a table is not
    // the table's.) As far above its foot as where there is no gap (ViewToDoc), in the nearest column with a line on the page:
    // the cell above the point may have ended pages before.
    private TextPointer? UnderTheLastTable(Point point)
    {
        var map = EnsureBlockLayout(_layoutWidth);
        int next = BlockIndexAtY(map, point.Y);
        if (next == 0 || next == map.Count || map[next].top < _pointPage.End - SliceEdge) return null;
        if (map[next - 1] is not (TableBlock tb, var top, var height, _)) return null;
        double y = top + height - 6.01;
        double Off(Rect cell) => Math.Max(0, Math.Max(cell.X - point.X, point.X - cell.Right));
        foreach (var (_, _, rect) in LayoutTable(tb, 10 + tb.Indent, top).AnchorRects.Where(a => a.rect.Y < y && a.rect.Bottom > y).OrderBy(a => Off(a.rect)))
            if (NearestPosition(new Point(Math.Clamp(point.X, rect.X + 1, rect.Right - 1), y)) is { } hit
                && CaretToDocPoint(hit) is { } line && line.LineBottom > _pointPage.Top + SliceEdge) return hit;
        return null;
    }

    private static readonly (double Top, double End) AnyPage = (double.NegativeInfinity, double.PositiveInfinity);
    private (double Top, double End) _pointPage = AnyPage; // while GetPositionFromPoint looks

    // Whether any of what stands from `top` to `foot` is on the point's page. A line that is goes before a nearer one that is not.
    private bool OnPointPage(double top, double foot) => top < _pointPage.End - SliceEdge && foot > _pointPage.Top + SliceEdge;

    // Maps a document-space point to the nearest caret position (descends into table cells). Positions
    // come from the block layout map: a binary search lands on the candidate block, and the nearest-
    // paragraph fallback scans outward from it with a sorted-tops early exit — so a click/drag costs
    // O(log blocks), not a whole-document walk per pointer event.
    private TextPointer? NearestPosition(Point point)
    {
        if (Document == null) return null;
        double width = _layoutWidth;
        const double listIndent = 10;
        var map = EnsureBlockLayout(width);
        int at = BlockIndexAtY(map, point.Y);
        if (at > 0 && at < map.Count && map[at].top >= _pointPage.End - SliceEdge) at--; // the next page's: from the block above

        // Direct hit on the candidate block (the first whose bottom reaches point.Y).
        if (at < map.Count)
        {
            var (block, y, h, _) = map[at];
            if (point.Y >= y && point.Y <= y + h)
            {
                if (block is Paragraph p)
                {
                    double px = ParaLeft(p);
                    double pWidth = Math.Max(10, width - 20 - px - p.MarginRight);
                    var layout = BuildTextLayout(p, pWidth); // hit paragraph: now the layout is needed
                    if (HitInlineTable(p, layout, px, y, point) is { } itp) return itp;
                    int off = HitOffset(layout, p, point.X - px, point.Y - y, out bool ate);
                    return new TextPointer(p, off) { AtLineEnd = ate };
                }
                if (block is TableBlock tb && HitTestCells(tb, LayoutTable(tb, listIndent + tb.Indent, y), point) is { } tp) return tp;
            }
        }

        // Nearest paragraph by vertical distance (a point in an inter-paragraph margin / on a non-text
        // block snaps to the closest line). Tops are sorted, so scan outward and stop once the gap
        // already exceeds the best distance.
        Paragraph? nearPara = null;
        double nearDist = double.MaxValue, nearY = 0, nearH = 0;
        for (int i = Math.Min(at, map.Count - 1); i >= 0; i--)
        {
            var (block, y, h, _) = map[i];
            if (nearPara != null && point.Y - (y + h) > nearDist) break;
            if (block is not Paragraph q) continue;
            double d = point.Y < y ? y - point.Y : (point.Y > y + h ? point.Y - (y + h) : 0);
            if (d < nearDist) { nearDist = d; nearPara = q; nearY = y; nearH = h; }
        }
        for (int i = at + 1; i < map.Count; i++)
        {
            var (block, y, h, _) = map[i];
            bool on = OnPointPage(y, y + h), nearOn = nearPara != null && OnPointPage(nearY, nearY + nearH);
            if (nearOn && !on || nearPara != null && nearOn == on && y - point.Y > nearDist) break;
            if (block is not Paragraph q) continue;
            double d = point.Y < y ? y - point.Y : (point.Y > y + h ? point.Y - (y + h) : 0);
            if (on && !nearOn || d < nearDist) { nearDist = d; nearPara = q; nearY = y; nearH = h; }
        }
        if (nearPara != null)
        {
            double px = ParaLeft(nearPara);
            double pWidth = Math.Max(10, width - 20 - px - nearPara.MarginRight);
            var nearLayout = BuildTextLayout(nearPara, pWidth); // built lazily, only for the winner
            double ly = Math.Clamp(point.Y - nearY, 0, nearH); // clamp into the paragraph -> top/bottom line
            int noff = HitOffset(nearLayout, nearPara, point.X - px, ly, out bool nate);
            return new TextPointer(nearPara, noff) { AtLineEnd = nate };
        }
        return new TextPointer(FirstParagraph(), 0);
    }

    // The place at a point in the cells of a table laid out at `tl`. Beside the table it is on the line there, in the nearest
    // column: it was in the text outside the table nearest in height, pages from there beside a row taller than a page. Null
    // over the table and under it.
    private TextPointer? HitTestCells(TableBlock tb, in TableLayout tl, Point point)
    {
        (int r, int c, Rect rect)? near = null;
        double off = double.MaxValue;
        foreach (var at in tl.AnchorRects)
        {
            if (point.Y < at.rect.Y || point.Y > at.rect.Bottom) continue;
            double d = Math.Max(0, Math.Max(at.rect.X - point.X, point.X - at.rect.Right));
            if (d < off) (near, off) = (at, d);
        }
        if (near is not var (r, c, rect)) return null;
        var cell = tb.Cells[r][c];
        return HitTestBlockList(cell.Blocks, rect.X + CellPad, rect.Y + CellPad + CellContentOffsetY(cell, rect),
            Math.Max(10, rect.Width - 2 * CellPad), point);
    }

    // Hit-tests a cell's block list (mirrors DrawCellBlockList's advance), returning a caret position
    // in the nearest paragraph. Recurses into nested tables. Returns the closest paragraph even if the
    // point lands between blocks, so a click anywhere in a cell places the caret — on its nearest line, as outside a
    // table: above the text it went to the end of the cell's last paragraph, below it to the end of the line.
    private TextPointer? HitTestBlockList(System.Collections.Generic.IList<Block> blocks, double ox, double oy, double innerW, Point point)
    {
        double by = 0;
        Paragraph? near = null;
        double nearDist = double.MaxValue, nearX = 0, nearY = 0, nearH = 0, nearW = 0;
        List<int>? ord = null;
        foreach (var b in blocks)
        {
            // Position and size come from the shared walk (NextCellSlot); the layout for a paragraph is
            // still built only on a hit.
            var slot = NextCellSlot(b, ox, oy + by, innerW, ref ord);
            by += slot.Height;
            bool on = OnPointPage(slot.Y, slot.Y + slot.Height), nearOn = near != null && OnPointPage(nearY, nearY + nearH);
            if (nearOn && !on) break;

            if (b is Paragraph para)
            {
                if (point.Y >= slot.Y && point.Y <= slot.Y + slot.Height)
                {
                    var layout = BuildTextLayout(para, slot.ParaWidth);
                    if (HitInlineTable(para, layout, slot.ParaX, slot.Y, point) is { } itp) return itp;
                    int off = HitOffset(layout, para, point.X - slot.ParaX, point.Y - slot.Y, out bool ate);
                    return new TextPointer(para, off) { AtLineEnd = ate };
                }
                double d = point.Y < slot.Y ? slot.Y - point.Y : point.Y - (slot.Y + slot.Height);
                if (on && !nearOn || d < nearDist) (near, nearDist, nearX, nearY, nearH, nearW) = (para, d, slot.ParaX, slot.Y, slot.Height, slot.ParaWidth);
            }
            else if (b is TableBlock nt && slot.Table is { } tl && HitTestCells(nt, tl, point) is { } tp) return tp;
        }
        if (near == null) return null;
        int noff = HitOffset(BuildTextLayout(near, nearW), near, point.X - nearX, Math.Clamp(point.Y - nearY, 0, nearH), out bool nate);
        return new TextPointer(near, noff) { AtLineEnd = nate };
    }

    // Descends into an inline table embedded in paragraph p when the point lands on it, returning a
    // caret position inside the hit cell (so inline tables are clickable/editable like block tables).
    // When set, hit-testing treats inline tables as opaque (the U+FFFC char) instead of descending into
    // their cells — used by vertical caret movement so Up/Down past a table lands on the host text.
    private bool _suppressInlineTableHit;

    private TextPointer? HitInlineTable(Paragraph p, CanvasTextLayout layout, double px, double oy, Point point)
    {
        if (_suppressInlineTableHit) return null;
        using var pin = new LayoutPin(this); // `layout` (host) is used across the cell-layout builds below
        int off = 0;
        foreach (var inl in p.Inlines)
        {
            if (inl is InlineTable it)
            {
                try
                {
                    var regions = layout.GetCharacterRegions(off, 1);
                    if (regions.Length > 0)
                    {
                        var lb = regions[0].LayoutBounds;
                        double tx = px + lb.X, ty = oy + lb.Y;
                        var tl = LayoutTable(it.Table, tx, ty);
                        if (point.X >= tx && point.X <= tx + tl.TableWidth && point.Y >= ty && point.Y <= ty + tl.TotalHeight)
                            foreach (var (r, c, rect) in tl.AnchorRects)
                                if (rect.Contains(point))
                                {
                                    var cell = it.Table.Cells[r][c];
                                    var tp = HitTestBlockList(cell.Blocks, rect.X + CellPad,
                                        rect.Y + CellPad + CellContentOffsetY(cell, rect),
                                        Math.Max(10, rect.Width - 2 * CellPad), point);
                                    if (tp != null) return tp;
                                }
                    }
                }
                catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
            }
            off += InlineLen(inl);
        }
        return null;
    }

    private int HitOffset(CanvasTextLayout layout, Paragraph p, double localX, double localY)
        => HitOffset(layout, p, localX, localY, out _);

    private int HitOffset(CanvasTextLayout layout, Paragraph p, double localX, double localY, out bool atLineEnd)
    {
        atLineEnd = false;
        int len = GetParagraphLength(p);
        if (len == 0) return 0;
        layout.HitTest((float)Math.Max(0, localX), (float)Math.Max(0, localY), out CanvasTextLayoutRegion region);
        int idx = region.CharacterIndex;
        // Trailing half of the glyph -> caret after it. That position may coincide with the next visual
        // line's start (soft-wrap boundary); the affinity flag keeps the caret drawn on THIS line's end.
        // Not past a line break: a point right of a line that ends in a soft break ('\n') hits the break itself,
        // and "after it" is the START OF THE NEXT LINE. Up from the empty line after "one\n" with the column
        // remembered from a longer line landed back where it started (offset 4, not 3) — the caret could not
        // leave — and a click right of such a line put the caret on the line below (found 2026-09-19 through an
        // order-dependent test: it failed only when an earlier test had left a wide remembered column).
        if (region.CharacterCount > 0 && localX > region.LayoutBounds.X + region.LayoutBounds.Width / 2
            && !IsLineBreakAt(p, idx))
        {
            idx += region.CharacterCount;
            atLineEnd = true;
        }
        return Math.Clamp(idx, 0, len);
    }

    // Whether the character at `offset` in p is a soft line break (the '\n' Shift+Enter inserts).
    private static bool IsLineBreakAt(Paragraph p, int offset)
    {
        int pos = 0;
        foreach (var inl in p.Inlines)
        {
            int len = InlineLen(inl);
            if (offset < pos + len) return inl is Run { Text: { } t } && IsBreakChar(t[offset - pos]);
            pos += len;
        }
        return false;
    }

    private static bool IsBreakChar(char c) => c == (char)10 || c == (char)13 || c == (char)0x2028; // LF, CR, LINE SEPARATOR

    // ---- keyboard ---------------------------------------------------------
    private void OnEditorCharacterReceived(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        if (HandleCharacter(e.Character)) e.Handled = true;
    }

    // The character handler minus its event args (see HandleKeyDown): true when the character was typed.
    internal bool HandleCharacter(char ch)
    {
        // While a CoreTextEditContext composition is active, TextUpdating owns the text; otherwise (incl.
        // plain English and IME-committed characters in WinUI 3 desktop) characters arrive here.
        if (_composing) return false;
        if (IsReadOnly || _caret.Paragraph == null) return false;
        if (char.IsControl(ch) && ch != '\t') return false; // control chars (Ctrl+Backspace is U+007F) handled in KeyDown
        TypeText(ch.ToString());
        return true;
    }

    // ---- drag & drop ------------------------------------------------------
    private void OnEditorDragOver(object sender, DragEventArgs e)
    {
        bool ok = !IsReadOnly && AllowImages
            && e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems);
        e.AcceptedOperation = ok
            ? Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy
            : Windows.ApplicationModel.DataTransfer.DataPackageOperation.None;
    }

    private async void OnEditorDrop(object sender, DragEventArgs e)
    {
        if (IsReadOnly || !AllowImages
            || !e.DataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems)) return;
        // Insert at the DROP POINT, not wherever the caret happened to be before the drag.
        if (GetPositionFromPoint(ViewToDoc(e.GetPosition(_canvas))) is { Paragraph: not null } dropTp)
        {
            _caret = dropTp;
            EndTypingRun();
            ClearObjectSelection(); // an insert goes after a selected object, wherever the file was dropped
            CollapseSelectionToCaret();
        }
        var deferral = e.GetDeferral();
        try
        {
            var pictures = new List<byte[]>();
            foreach (var item in await e.DataView.GetStorageItemsAsync())
            {
                if (item is not Windows.Storage.StorageFile file) continue;
                try
                {
                    // Bounded as a package's pictures are: a dropped multi-gigabyte file was read whole first.
                    if ((await file.GetBasicPropertiesAsync()).Size > (ulong)Formatters.DocumentPackage.MaxPictureBytes) continue;
                    var buffer = await Windows.Storage.FileIO.ReadBufferAsync(file);
                    var bytes = new byte[buffer.Length];
                    using (var reader = Windows.Storage.Streams.DataReader.FromBuffer(buffer)) reader.ReadBytes(bytes);
                    // Only insert recognized image formats (a non-image file otherwise becomes a broken
                    // 200×200 box). GetPixelSize returns (0,0) for unrecognized headers.
                    var (iw, _) = ImageInfo.GetPixelSize(bytes);
                    if (iw > 0) pictures.Add(bytes);
                }
                catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
            }
            InsertDroppedPictures(pictures);
        }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
        finally { deferral.Complete(); }
    }

    // One drop, one undo step, however many files it was — in one document: a host may answer the first with another one.
    internal void InsertDroppedPictures(IReadOnlyList<byte[]> pictures)
    {
        FlowDocument? stepIn = null;
        foreach (var bytes in pictures)
        {
            var document = Document;
            InsertImageBlock(ImageDecoder.Upright(bytes), null, 0, 0, pushUndo: stepIn != document);
            stepIn = document;
        }
    }

    // A key with an object selected (a picture, or a table selected as an object): Delete/Backspace removes it; Ctrl+C/X
    // copy and cut it; an arrow steps out of a selected block to the adjacent paragraph; any other (non-modifier) key
    // clears it. True when the key is used up here.
    private bool HandleObjectSelectionKey(VirtualKey key, bool ctrl, bool shift)
    {
        EndResizeOnKey(key);
        if (!HasBlockSelection) return false;
        if (key is VirtualKey.Delete or VirtualKey.Back)
        {
            if (IsReadOnly) return true;
            if (key == VirtualKey.Delete && shift && !ctrl) _ = CutAsync();
            else DeleteSelectedObject();
            return true;
        }
        if (ctrl && !shift && key == VirtualKey.Insert) { _ = CopyAsync(); return true; }
        // Copy/Cut act on the object itself — must run before the "clear on any other key" below, which
        // would otherwise deselect the object before the clipboard sees it. `!shift` matters: these
        // match on the bare key, so without it Ctrl+SHIFT+X (strikethrough) was swallowed here and cut
        // the object instead — the same defect the original hit on its plain-text cut branch.
        if (ctrl && !shift && key == VirtualKey.C) { _ = CopyAsync(); return true; }
        if (ctrl && !shift && key == VirtualKey.X) { if (!IsReadOnly) _ = CutAsync(); return true; }
        // Block caret: an arrow steps out of the selected top-level object to the adjacent paragraph.
        if (_selectedBlock is { } selBlk
            && key is VirtualKey.Left or VirtualKey.Right or VirtualKey.Up or VirtualKey.Down)
        {
            ExitBlockSelection(selBlk, forward: key is VirtualKey.Right or VirtualKey.Down);
            return true;
        }
        if (key is not (VirtualKey.Control or VirtualKey.Shift or VirtualKey.Menu))
        {
            // Ctrl+←/→ go on by a word from right after a selected inline picture or table, as upstream (2026-11-09) —
            // they moved from the caret, which a click on the object leaves where it was, maybe far away.
            if (ctrl && key is VirtualKey.Left or VirtualKey.Right)
            {
                if (_selectedInline is { } si && si.p.Inlines.IndexOf(si.img) is int ii and >= 0)
                    _caret = new TextPointer(si.p, si.p.Inlines.Take(ii + 1).Sum(InlineLen));
                else if (_selectedInlineTable is { } st && st.host.Inlines.IndexOf(st.it) is int ti and >= 0)
                    _caret = new TextPointer(st.host, st.host.Inlines.Take(ti + 1).Sum(InlineLen));
                CollapseSelectionToCaret();
            }
            ClearObjectSelection();
            InvalidateCanvas();
        }
        return false;
    }

    // A key ends a picture, column or row resize the way a release does, and then does what it does. The object
    // selection stays through such a drag (the press on a boundary or handle comes first), so Delete removed the table
    // being dragged while the drag went on: the next move wrote widths into the removed table and pushed the drag's
    // pending undo checkpoint after the deletion — an empty step, so one Undo did not bring the table back (upstream,
    // same day). A modifier alone changes nothing mid-drag, so it ends nothing. Called first in
    // HandleObjectSelectionKey, the step every key takes after the AltGr check — tests reach it there.
    private void EndResizeOnKey(VirtualKey key)
    {
        if (key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl or VirtualKey.Shift
            or VirtualKey.LeftShift or VirtualKey.RightShift or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
            or VirtualKey.LeftWindows or VirtualKey.RightWindows) return;
        if (_gesture.ResizingColumnTable != null) FinishColumnResize();
        else if (_gesture.ResizingRowTable != null) FinishRowResize();
        else if (_gesture.ResizingImage != null || _gesture.ResizingInline != null) FinishImageResize();
        else return;
        _gestureEndedByKey = true;
    }

    // The press that is still down began a resize a key has ended, or a drag Esc has. Its release then finds nothing live
    // and takes the plain path, which must not apply an armed format painter: the painter belongs to the end of a
    // drag-select (upstream applies it only there), and here a selection made by Shift+→ mid-drag was painted on letting go
    // of a column edge. Every press clears it.
    private bool _gestureEndedByKey;

    private void OnEditorKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Control && DropPreviewActive) OnDragModifierChanged(); // copy mark follows Ctrl
        if (_composing) return; // let the IME consume keys while a composition is active
        if (HandleKeyDown(e.Key, Shift, Ctrl, Alt)) e.Handled = true;
    }

    // The key handler minus its event args, which have no public constructor: true when the key is used up. The
    // modifier state is passed in (the handler reads the live keyboard), so a test drives the same path a key takes —
    // CommandMatrixTests runs every shortcut through it.
    internal bool HandleKeyDown(VirtualKey key, bool shift, bool ctrl, bool alt)
    {
        if (_composing) return false;
        if (key == VirtualKey.Escape && _pendingTableDraw != null) { CancelTableDraw(); return true; }
        // Esc lets go of what is being dragged, where it was (as upstream). It fell through, and the release dropped it.
        if (key == VirtualKey.Escape && (_gesture.DraggedObject != null || _gesture.IsTextDrag))
        {
            CancelObjectDrag();
            CancelTextDrag();
            _gestureEndedByKey = true;
            return true;
        }
        // AltGr arrives as Ctrl+Alt. When this layout makes a character of it (German AltGr+2 = ², Polish
        // AltGr+C = ć), it is typing: leave the key unhandled so CharacterReceived inserts it, instead of running a
        // Ctrl+Alt shortcut (the heading keys took ² and ³) or the object Copy below (which took ć). See AltGrKeys.
        if (AltGrKeys.IsTyping(ctrl, alt, () => AltGrKeys.TextForCtrlAlt(key, shift))) return false;

        if (WindowKey(key, shift, ctrl, alt) is { } used) return used;

        // A formatting key, or the link key, is for the picture or table held selected, which stays so (see HeldObjectHost).
        // Any other lets go of it.
        if (HasBlockSelection && RichEditorShortcuts.TryMatch(ctrl, shift, alt, key, out var fid)
            && fid is (>= RichEditorShortcutId.Bold and <= RichEditorShortcutId.LineSpacingDouble) or RichEditorShortcutId.InsertLink)
            EndResizeOnKey(key);
        else if (HandleObjectSelectionKey(key, ctrl, shift)) return true;

        if (_caret.Paragraph == null) return false;

        // Ctrl + arrows/Home/End/Back/Delete: word- and document-level navigation/deletion (handled before
        // the plain-key switch so the modified forms don't fall through to single-character movement).
        if (ctrl)
        {
            switch (key)
            {
                case VirtualKey.Home: GoToDocEdge(true, shift); return true;
                case VirtualKey.End: GoToDocEdge(false, shift); return true;
                case VirtualKey.Left: WordMove(false, shift); return true;
                case VirtualKey.Right: WordMove(true, shift); return true;
                case VirtualKey.Back: if (!IsReadOnly) { WordDelete(false); return true; } return false;
                case VirtualKey.Delete: if (!IsReadOnly) { WordDelete(true); return true; } return false;
                case VirtualKey.Number0:
                case (VirtualKey)0x60: // NumberPad0
                    FitToWidth(); return true;
            }
        }

        // Command shortcuts (Word-standard) via the central table — a single source shared with the context
        // menu and toolbar hints. All command shortcuts are modified, so this runs before the plain-key
        // navigation switch. Ctrl+nav (word/doc movement) above already returned.
        // Shift+Delete with nothing to cut deletes ahead, as it always has.
        if ((ctrl || shift) && RichEditorShortcuts.TryMatch(ctrl, shift, alt, key, out var sid)
            && !(key == VirtualKey.Delete && !HasSelection))
            return RunShortcut(sid);

        if (TryCellBlockKey(key, shift, ctrl, alt)) return true;

        switch (key)
        {
            case VirtualKey.Left: if (shift || !LeaveSelection(forward: false)) MoveCaretLeft(shift); return true;
            case VirtualKey.Right: if (shift || !LeaveSelection(forward: true)) MoveCaretRight(shift); return true;
            case VirtualKey.Up: MoveCaretVertical(false, shift); return true;
            case VirtualKey.Down: MoveCaretVertical(true, shift); return true;
            case VirtualKey.Home: MoveToLineEdge(false, shift); return true;
            case VirtualKey.End: MoveToLineEdge(true, shift); return true;
            case VirtualKey.PageUp: MovePage(false, shift); return true;
            case VirtualKey.PageDown: MovePage(true, shift); return true;
            case VirtualKey.Back: if (!IsReadOnly) { Backspace(); return true; } return false;
            case VirtualKey.Delete: if (!IsReadOnly) { DeleteForward(); return true; } return false;
            case VirtualKey.Enter: if (!IsReadOnly) { InsertParagraphBreak(shift); return true; } return false;
            case VirtualKey.Tab:
                if (IsReadOnly) return false;
                if (ctrl && !shift && _caret.Paragraph is { } cp && FindCell(cp) != null) TypeText("\t"); // Tab goes to the next cell (as Word)
                else HandleTab(shift);
                return true;
            case VirtualKey.F3: return AllowFindReplace && FindAgain(shift);
            default: return false;
        }
    }

    // A key about the window and not about the document, where nothing changes by it: a picture held selected stays so. Null
    // when it is none; false when the host is to have it.
    private bool? WindowKey(VirtualKey key, bool shift, bool ctrl, bool alt)
    {
        if (!RichEditorShortcuts.TryMatch(ctrl, shift, alt, key, out var id)) return null;
        switch (id)
        {
            case RichEditorShortcutId.Print:
                EndResizeOnKey(key);
                var asked = new System.ComponentModel.HandledEventArgs();
                PrintAsked?.Invoke(this, asked);
                return asked.Handled;
            case RichEditorShortcutId.FocusNext or RichEditorShortcutId.FocusPrevious:
                if (IsReadOnly) return false; // Tab leaves a viewer
                EndResizeOnKey(key);
                return MoveFocusOut(forward: id == RichEditorShortcutId.FocusNext);
            default: return null;
        }
    }

    // Ctrl+P: the toolbars answer, and the one that has something to print with takes it.
    internal event EventHandler<System.ComponentModel.HandledEventArgs>? PrintAsked;

    // Tab and Ctrl+Tab are taken in here (an indent, the next cell, a tab character), so nothing on the keyboard led out.
    private bool MoveFocusOut(bool forward)
        => XamlRoot?.Content is { } root && Microsoft.UI.Xaml.Input.FocusManager.TryMoveFocus(
            forward ? Microsoft.UI.Xaml.Input.FocusNavigationDirection.Next : Microsoft.UI.Xaml.Input.FocusNavigationDirection.Previous,
            new Microsoft.UI.Xaml.Input.FindNextElementOptions { SearchRoot = root });

    // Cell-block keys (unified with upstream, 2026-09-13). F5 (HWP) selects the caret's cell as a one-cell
    // block. Shift+arrow on a cell block grows or shrinks it by whole cells (ExtendCellBlock). A plain arrow is
    // not handled here: it ends the block like any caret move. Split from OnEditorKeyDown so it can be driven
    // without a KeyRoutedEventArgs (no public constructor) and the live Shift state.
    private bool TryCellBlockKey(VirtualKey key, bool shift, bool ctrl, bool alt)
    {
        if (ctrl || alt) return false;
        if (key == VirtualKey.F5) return !shift && SelectCellAtCaret();
        if (!shift || CellBlockSelection() is not { } blk) return false;
        switch (key)
        {
            case VirtualKey.Left: ExtendCellBlock(blk.tb, 0, -1); return true;
            case VirtualKey.Right: ExtendCellBlock(blk.tb, 0, 1); return true;
            case VirtualKey.Up: ExtendCellBlock(blk.tb, -1, 0); return true;
            case VirtualKey.Down: ExtendCellBlock(blk.tb, 1, 0); return true;
            default: return false;
        }
    }

    // Runs a matched command shortcut. Copy / Select All work read-only; everything else is editing and is
    // gated by IsReadOnly: false there, so the key goes on to the host, whose own Ctrl+B or Ctrl+K a viewer swallowed.
    // Object-selection Copy/Cut is handled earlier in OnEditorKeyDown.
    private bool RunShortcut(RichEditorShortcutId id)
    {
        switch (id)
        {
            case RichEditorShortcutId.Copy: _ = CopyAsync(); return true;
            case RichEditorShortcutId.SelectAll: SelectAll(); return true;
            case RichEditorShortcutId.Find: if (AllowFindReplace) RaiseFindRequested(false); return true; // works read-only
        }
        if (IsReadOnly) return false;
        switch (id)
        {
            case RichEditorShortcutId.FindReplace: if (AllowFindReplace) RaiseFindRequested(true); break;
            case RichEditorShortcutId.InsertLink: _ = EditHyperlinkAsync(); break;
            case RichEditorShortcutId.Cut: _ = CutAsync(); break;
            case RichEditorShortcutId.Paste: _ = PasteAsync(false); break;
            case RichEditorShortcutId.PastePlain: _ = PasteAsync(true); break;
            case RichEditorShortcutId.Undo: Undo(); break;
            case RichEditorShortcutId.Redo: Redo(); break;
            case RichEditorShortcutId.Bold: ToggleBold(); break;
            case RichEditorShortcutId.Italic: ToggleItalic(); break;
            case RichEditorShortcutId.Underline: ToggleUnderline(); break;
            case RichEditorShortcutId.Strikethrough: ToggleStrikethrough(); break;
            case RichEditorShortcutId.FontLarger: IncreaseFontSize(); break;
            case RichEditorShortcutId.FontSmaller: DecreaseFontSize(); break;
            case RichEditorShortcutId.IndentIncrease: Indent(20); break;
            case RichEditorShortcutId.IndentDecrease: Indent(-20); break;
            case RichEditorShortcutId.AlignLeft: SetTextAlignment(Microsoft.UI.Xaml.TextAlignment.Left); break;
            case RichEditorShortcutId.AlignCenter: SetTextAlignment(Microsoft.UI.Xaml.TextAlignment.Center); break;
            case RichEditorShortcutId.AlignRight: SetTextAlignment(Microsoft.UI.Xaml.TextAlignment.Right); break;
            case RichEditorShortcutId.AlignJustify: SetTextAlignment(Microsoft.UI.Xaml.TextAlignment.Justify); break;
            case RichEditorShortcutId.Heading1: SetHeading(1); break;
            case RichEditorShortcutId.Heading2: SetHeading(2); break;
            case RichEditorShortcutId.Heading3: SetHeading(3); break;
            case RichEditorShortcutId.Heading4: SetHeading(4); break;
            case RichEditorShortcutId.Heading5: SetHeading(5); break;
            case RichEditorShortcutId.Heading6: SetHeading(6); break;
            case RichEditorShortcutId.BodyText: SetHeading(0); break;
            case RichEditorShortcutId.BulletList: ToggleBullet(); break;
            case RichEditorShortcutId.NumberedList: ToggleNumbering(); break;
            case RichEditorShortcutId.LineSpacingSingle: SetLineSpacing(1.0); break;
            case RichEditorShortcutId.LineSpacingOneHalf: SetLineSpacing(1.5); break;
            case RichEditorShortcutId.LineSpacingDouble: SetLineSpacing(2.0); break;
        }
        return true;
    }

    // ---- editing core -----------------------------------------------------
    /// <summary>Inserts plain text at the caret, replacing any selection. Each call is its own undo step.</summary>
    public void InsertText(string text) => InsertTextCore(text, typed: false);

    // The keystroke path: consecutive typed characters coalesce into one undo step. A one-character InsertText used
    // to take the same coalescing key, so a host's insert joined the user's typing run and one Ctrl+Z took both
    // (measured 2026-10-17, porting upstream PR #67, where InsertText pushed no step at all).
    private void TypeText(string text) => InsertTextCore(text, typed: true);

    // The model's line break is '\n'. The layout breaks a line at every Unicode line-break character, so one left in
    // a run looks like a line break and is not one: Word's manual line break comes in plain text as U+000B (its page
    // break as U+000C), web text carries U+2028/U+2029, and the HTML writer put those out as a space (upstream audit,
    // 2026-12-18). The scan keeps single-character typing allocation-free. (Every run of a document read from a file
    // goes through it too, RunNormalizer: the set is made once, since looking for six characters given as a string
    // set the search up again for every run.)
    private static readonly System.Buffers.SearchValues<char> OtherLineBreaks = System.Buffers.SearchValues.Create("\r\v\f\u0085\u2028\u2029");

    internal static string NormalizeLineBreaks(string text)
    {
        if (text.AsSpan().IndexOfAny(OtherLineBreaks) < 0) return text;
        return text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\v', '\n').Replace('\f', '\n')
                   .Replace('\u0085', '\n').Replace('\u2028', '\n').Replace('\u2029', '\n');
    }

    private void InsertTextCore(string text, bool typed)
    {
        if (Document == null || IsReadOnly || _caret.Paragraph == null) return;
        if (string.IsNullOrEmpty(text) && !HasSelection) return; // nothing to insert, nothing to replace: no undo step
        text = NormalizeLineBreaks(text ?? "");
        bool countPictures = !_picturesCounted || HasSelection;
        var was = BeforeLetters();
        ClearObjectSelection(); // no key let go of it: the next Backspace took the picture, not the text
        // Typed over a selection, the text begins a run of its own, with the deletion in it: that was a step of its own, so
        // one Undo gave back neither the typing nor the selection.
        if (HasSelection) _coalesceKey = null;
        PushUndo(typed && text.Length == 1 && text != "\n" ? "type" : null);
        if (HasSelection) DeleteSelectionCore();
        int preCaret = _caret.Offset;
        var para = _caret.Paragraph!;
        TryInsertTextCore(para, text, preCaret);
        _caret = new TextPointer(para, preCaret + text.Length);
        ApplyPendingStyles(para, preCaret, text.Length);
        // A typed whitespace completes the token before it — auto-link it if it's a URL.
        if (AutoLinkOnType && text.Length == 1 && (text[0] == ' ' || text[0] == '\t'))
            TryAutoLink(para, preCaret);
        CollapseSelectionToCaret();
        AfterLetters(countPictures, was);
    }

    // Inserts text at localIndex, formatted by TypingSource — the rule the caret report shows. Next to an
    // image this used to write a plain new run (the formatting of the text around the image was lost).
    private void TryInsertTextCore(Paragraph p, string text, int localIndex)
    {
        var (src, into, at, link) = TypingSource(p, localIndex);
        if (src != null && into >= 0)
        {
            src.Text = (src.Text ?? "").Insert(into, text);
            return;
        }
        var run = src != null ? (Run)src.Clone() : new Run();
        // No text in the paragraph to take a format from: in a heading the typed text gets the heading's
        // preset, which the caret report and the caret size already assume.
        if (src == null && HeadingStyle.IsHeading(p.HeadingLevel)) HeadingStyle.ApplyPreset(run, p.HeadingLevel);
        run.Text = text;
        run.Parent = p;
        if (!link) run.NavigateUri = null;
        p.Inlines.Insert(at, run);
    }

    /// <summary>Deletes the current selection - text, a block of table cells (emptying the cells), or a selected
    /// picture or table - as the Delete key and the context menu's Delete do. One undo step; does nothing when
    /// nothing is selected or the editor is read-only.</summary>
    public void DeleteSelection()
    {
        if (Document == null || IsReadOnly) return;
        if (HasBlockSelection) { DeleteSelectedObject(); return; } // takes its own undo step
        if (!HasSelection) return;
        if (!SelectionDeleteIsNoOp()) PushUndo(null);
        DeleteSelectionCore();
        AfterEdit();
    }

    // True when DeleteSelectionCore would leave the document as it is: a block of cells that are each already what
    // clearing makes them, or a range that covers no character and no block (Shift+Left from right behind a table
    // reaches into its last cell). Asked before the undo checkpoint — no undo step that undoes nothing (upstream
    // audit, 2026-12-18).
    private bool SelectionDeleteIsNoOp()
    {
        if (!HasSelection) return true;
        if (CellBlockSelection() is { } cb)
            return cb.tb.LogicalCells().All(x => x.r < cb.r0 || x.r > cb.r1 || x.c < cb.c0 || x.c > cb.c1 || IsClearedCell(x.cell));
        return new TextRange(_selStart, _selEnd).DeletesNothing();
    }

    // What ClearCellRange leaves in a cell: one empty paragraph, of whatever format.
    private bool IsClearedCell(TableCell cell) => cell.Blocks is [Paragraph p] && GetParagraphLength(p) == 0;

    private void DeleteSelectionCore()
    {
        if (!HasSelection) return;
        // Nothing to delete: the selection collapses where a delete would leave the caret, and the document is
        // not touched.
        if (SelectionDeleteIsNoOp())
        {
            if (CellBlockSelection() is { } untouched)
            {
                var first = untouched.tb.LogicalCells().First(x => x.r >= untouched.r0 && x.r <= untouched.r1 && x.c >= untouched.c0 && x.c <= untouched.c1).cell;
                _caret = new TextPointer((Paragraph)first.Blocks[0], 0);
            }
            else
            {
                var start = new TextRange(_selStart, _selEnd).Start;
                _caret = new TextPointer(start.Paragraph, start.Offset);
            }
            CollapseSelectionToCaret();
            return;
        }
        // A rectangular table-cell block selection: clear the content of every selected cell (keep the
        // grid). The linear TextRange.Delete below would only partially clear the first/last cell and,
        // walking cells row-major, would erase cells outside the selected column band — not the highlight.
        if (CellBlockSelection() is { } cb) { ClearCellRange(cb.tb, cb.r0, cb.c0, cb.r1, cb.c1); return; }
        // Cells the caret does not end in can lose content too, and AfterEdit measures the caret's table alone.
        if (!ReferenceEquals(_selStart.Paragraph, _selEnd.Paragraph)) _tableRowHeights.Clear();
        var range = new TextRange(_selStart, _selEnd);
        range.Delete();
        _caret = new TextPointer(range.Start.Paragraph, range.Start.Offset);
        if (Document != null) UpdateParents(Document);
        CollapseSelectionToCaret();
    }

    // Empties every logical cell whose anchor is inside the rectangle [r0..r1]×[c0..c1] — the same cells the
    // renderer tints — and lands the caret in the first of them. Matches the visual cell-block selection (unlike the
    // linear TextRange.Delete). The cells keep their format, as a line emptied by the same key does: the alignment and
    // the list went too, and what was typed next came out plain.
    private void ClearCellRange(TableBlock tb, int r0, int c0, int r1, int c1)
    {
        Paragraph? caretPara = null;
        foreach (var (r, c, cell) in tb.LogicalCells())
        {
            if (r < r0 || r > r1 || c < c0 || c > c1) continue;
            var empty = SetCellTextKeepingFormat(cell, "");
            caretPara ??= empty;
        }
        if (Document != null) UpdateParents(Document);
        if (caretPara != null) _caret = new TextPointer(caretPara, 0);
        CollapseSelectionToCaret();
    }

    // One caret step through a paragraph's plain text: one character as it is seen (a grapheme cluster): an emoji with what
    // is joined to it, a flag, a letter with its accents. A step into one parks the caret where nothing shows it, and
    // Backspace there leaves a part that is another character, or none: "a😀" became [0061 D83D] by UTF-16 units, and a family
    // lost its members one by one by code points (1.5.0; upstream the same). An object in the line is always one.
    internal static int StepOffset(string text, int offset, bool forward)
    {
        if (forward)
        {
            if (offset < 0 || offset >= text.Length) return offset;
            if (text[offset] == ObjChar) return offset + 1;
            int len = StringInfo.GetNextTextElementLength(text, offset);
            int obj = text.IndexOf(ObjChar, offset, len);
            return obj < 0 ? offset + len : obj;
        }
        if (offset <= 0 || offset > text.Length) return offset;
        // Forward from the nearest place that is a boundary whatever stands further back, not from the paragraph's start:
        // where the letter before it ends, with its marks. (Two halves of flags are never told apart: those are counted.)
        int at = LetterBefore(text, offset);
        for (int before; at > 0; at = before)
        {
            before = LetterBefore(text, at);
            if (StringInfo.GetNextTextElementLength(text.AsSpan(before, Math.Min(at + 2, text.Length) - before)) == at - before) break;
        }
        for (int next; (next = StepOffset(text, at, forward: true)) < offset;) at = next;
        return at;
    }

    // The last one before i that is no mark, skin tone or joiner to what is before it.
    private static int LetterBefore(string text, int i)
    {
        do i--;
        while (i > 0 && (char.IsSurrogatePair(text[i - 1], text[i]) || text[i] is '\uFF9E' or '\uFF9F' // marks too, though they count as letters
            || CharUnicodeInfo.GetUnicodeCategory(text, i) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark or UnicodeCategory.ModifierSymbol or UnicodeCategory.Format));
        return i;
    }

    // Where the character that `offset` is inside of starts; `offset` itself between two.
    internal static int CharacterStart(string text, int offset)
        => offset > 0 && offset < text.Length && StepOffset(text, offset, forward: false) is var start
            && StepOffset(text, start, forward: true) > offset ? start : offset;

    // PushUndo runs only once an edit is certain — a no-op keypress (Backspace at the document start,
    // Delete at the end) must not leave an empty undo step or fire a phantom TextChanged.
    private void Backspace()
    {
        if (HasSelection) { if (!SelectionDeleteIsNoOp()) PushUndo(null); DeleteSelectionCore(); AfterEdit(); return; }
        var p = _caret.Paragraph!;
        if (_caret.Offset > 0)
        {
            int to = StepOffset(BuildPlain(p), _caret.Offset, forward: false);
            bool countPictures = !_picturesCounted || HoldsObject(p, to, _caret.Offset);
            var was = BeforeLetters();
            PushUndo("del");
            DeleteLocalText(p, to, _caret.Offset - to);
            _caret = new TextPointer(p, to);
            CollapseSelectionToCaret();
            AfterLetters(countPictures, was);
        }
        else
        {
            MergeWithPrevious();
        }
    }

    private void DeleteForward()
    {
        if (HasSelection) { if (!SelectionDeleteIsNoOp()) PushUndo(null); DeleteSelectionCore(); AfterEdit(); return; }
        var p = _caret.Paragraph!;
        int len = GetParagraphLength(p);
        if (_caret.Offset < len)
        {
            int to = StepOffset(BuildPlain(p), _caret.Offset, forward: true);
            bool countPictures = !_picturesCounted || HoldsObject(p, _caret.Offset, to);
            var was = BeforeLetters();
            PushUndo("del");
            DeleteLocalText(p, _caret.Offset, to - _caret.Offset);
            CollapseSelectionToCaret();
            AfterLetters(countPictures, was);
        }
        else
        {
            MergeWithNext();
        }
    }

    // Replaces `length` characters at `index`, in the format of the first of them, as Word does. (Deleted first, the new
    // text took the format of the text before it, and the match's bold or link was gone.) A picture first has no format to
    // give: then as typed text.
    private void ReplaceLocalText(Paragraph p, int index, int length, string replacement)
    {
        int start = 0;
        foreach (var inl in replacement.Length > 0 ? p.Inlines.ToList() : [])
        {
            int end = start + InlineLen(inl);
            if (index < end)
            {
                if (inl is not Run r) break;
                r.Text = (r.Text ?? "").Insert(index - start, replacement);
                DeleteLocalText(p, index + replacement.Length, length);
                return;
            }
            start = end;
        }
        DeleteLocalText(p, index, length);
        if (replacement.Length > 0) TryInsertTextCore(p, replacement, index);
    }

    // Deletes [index, index+length) from a paragraph, spanning runs; collapses to text via TextRange.
    private void DeleteLocalText(Paragraph p, int index, int length)
    {
        if (length <= 0) return;
        new TextRange(new TextPointer(p, index), new TextPointer(p, index + length)).Delete();
        if (p.Inlines.Count == 0) p.Inlines.Add(new Run { Text = "", Parent = p });
    }

    // The block list that OWNS a block: Document.Blocks at the top level, the cell's own list inside a
    // table (rule #3: containers generalize). Takes a Block, not a Paragraph — the block↔inline image
    // conversions need the same lookup for an ImageBlock, and hard-coding Document.Blocks there is what
    // made those commands silently do nothing inside a cell.
    //
    // For the merge/split callers this container boundary is also the MERGE boundary — cell paragraphs
    // never merge across cells. They must look at the actual adjacent block in this list, NOT at
    // AllParagraphs, whose flattened order would offer a preceding table's last cell as "previous".
    private static IList<Block>? BlockContainerOf(Block b) => b.Parent switch
    {
        FlowDocument d => d.Blocks,
        TableCell tc => tc.Blocks,
        _ => null
    };

    private void MergeWithPrevious()
    {
        if (Document == null) return;
        var cur = _caret.Paragraph!;
        if (BlockContainerOf(cur) is not { } container) return;
        int idx = container.IndexOf(cur);
        // A picture or table before it: the first Backspace selects it, the next deletes it (Word/HWP; user decision,
        // 2026-11-01 — it did nothing at all here, and upstream deleted the whole block at once).
        if (idx > 0 && container[idx - 1] is ImageBlock or TableBlock) { SelectBlockObject(container[idx - 1]); return; }
        // A divider goes, as upstream: neither key did anything beside one, so only a selection across it deleted it.
        if (idx > 0 && container[idx - 1] is DividerBlock) { RemoveBeside(container, idx - 1, cur, 0); return; }
        if (idx <= 0 || container[idx - 1] is not Paragraph prev) return;
        // A blank line above goes whole. Read into it, a heading, a list item or a centred line became a plain one.
        if (GetParagraphLength(prev) == 0 && GetParagraphLength(cur) > 0) { RemoveBeside(container, idx - 1, cur, 0); return; }
        PushUndo("del"); // after validation; keeps coalescing with the char-delete run
        int joinAt = GetParagraphLength(prev);
        foreach (var inl in cur.Inlines.ToList()) { inl.Parent = prev; prev.Inlines.Add(inl); }
        container.Remove(cur);
        TextRange.CoalesceRuns(prev);
        _caret = new TextPointer(prev, joinAt);
        UpdateParents(Document);
        CollapseSelectionToCaret();
        AfterEdit();
    }

    private void MergeWithNext()
    {
        if (Document == null) return;
        var cur = _caret.Paragraph!;
        if (BlockContainerOf(cur) is not { } container) return;
        int idx = container.IndexOf(cur);
        // See MergeWithPrevious: a picture or table after it is selected by the first Delete.
        if (idx >= 0 && idx + 1 < container.Count && container[idx + 1] is ImageBlock or TableBlock) { SelectBlockObject(container[idx + 1]); return; }
        if (idx >= 0 && idx + 1 < container.Count && container[idx + 1] is DividerBlock) { RemoveBeside(container, idx + 1, cur, _caret.Offset); return; }
        if (idx < 0 || idx + 1 >= container.Count || container[idx + 1] is not Paragraph next) return;
        if (GetParagraphLength(cur) == 0 && GetParagraphLength(next) > 0) { RemoveBeside(container, idx, next, 0); return; } // see MergeWithPrevious
        PushUndo("del"); // after validation; keeps coalescing with the char-delete run
        int joinAt = GetParagraphLength(cur);
        foreach (var inl in next.Inlines.ToList()) { inl.Parent = cur; cur.Inlines.Add(inl); }
        container.Remove(next);
        TextRange.CoalesceRuns(cur);
        _caret = new TextPointer(cur, joinAt);
        UpdateParents(Document);
        CollapseSelectionToCaret();
        AfterEdit();
    }

    // Backspace or Delete taking a whole block beside the caret: the block goes, and the caret stands at (land, offset).
    private void RemoveBeside(IList<Block> container, int index, Paragraph land, int offset)
    {
        PushUndo("del");
        container.RemoveAt(index);
        _caret = new TextPointer(land, offset);
        UpdateParents(Document!);
        CollapseSelectionToCaret();
        AfterEdit();
    }

    private void InsertParagraphBreak(bool soft)
    {
        if (Document == null || _caret.Paragraph == null) return;
        // A hard break needs a splittable container; validate BEFORE PushUndo so an impossible split
        // doesn't leave an empty undo step / a phantom modified flag (same rule as Backspace).
        if (!soft && !HasSelection && BlockContainerOf(_caret.Paragraph) == null) return;
        PushUndo(null);
        if (HasSelection) DeleteSelectionCore();
        // Enter also completes the token before the caret (Word/HWP auto-link on line commit).
        if (AutoLinkOnType && _caret.Paragraph is { } alp) TryAutoLink(alp, _caret.Offset);
        if (soft)
        {
            TryInsertTextCore(_caret.Paragraph!, "\n", _caret.Offset);
            _caret = new TextPointer(_caret.Paragraph, _caret.Offset + 1);
            CollapseSelectionToCaret();
            AfterEdit();
            return;
        }
        // On an empty list item Enter ends the list (Word, HWP, upstream); it only ever added another item.
        if (_caret.Paragraph is { IsListItem: true } item && GetParagraphLength(item) == 0)
        {
            ClearList(item);
            CollapseSelectionToCaret();
        }
        else SplitParagraphAtCaret();
        AfterEdit();
    }

    private void SplitParagraphAtCaret()
    {
        var p = _caret.Paragraph!;
        IList<Block>? container = p.Parent switch
        {
            FlowDocument d => d.Blocks,
            TableCell tc => tc.Blocks,
            _ => null
        };
        if (container == null) return;
        int idx = container.IndexOf(p);
        if (idx < 0) return;
        // Taken before the split: a new line goes on in the format of the text it leaves (Word, HWP). A heading's next
        // line is body text, and the heading left empty keeps its own preset.
        bool heading = HeadingStyle.IsHeading(p.HeadingLevel);
        var below = heading ? new Run { Text = "" } : EmptyRunInCaretFormat();
        var above = heading ? HeadingStyle.EmptyRun(p.HeadingLevel) : (Run)below.Clone();
        int insertAt = SplitInlinesAt(p, _caret.Offset);
        // Full paragraph-format inheritance (list marker style, line spacing, quote, margins…) — the
        // old hand-picked copy dropped ListMarker (a ◦/"a)" list changed glyph after Enter) and
        // LineSpacing (a 200% paragraph continued at 100%). Heading deliberately resets to body:
        // Enter in a heading starts normal text (Word's "following style" behavior, unchanged).
        var np = p.CloneFormat();
        np.HeadingLevel = 0;
        while (p.Inlines.Count > insertAt)
        {
            var inl = p.Inlines[insertAt];
            p.Inlines.RemoveAt(insertAt);
            inl.Parent = np;
            np.Inlines.Add(inl);
        }
        // The text carried into the new body paragraph leaves the heading's format behind; a heading left
        // empty keeps it on its empty run, so typing there still writes heading text.
        HeadingStyle.Retype(np, p.HeadingLevel, 0, DefaultFontSize);
        if (np.Inlines.Count == 0) np.Inlines.Add(below);
        if (p.Inlines.Count == 0) p.Inlines.Add(above);
        np.Parent = p.Parent;
        container.Insert(idx + 1, np);
        _caret = new TextPointer(np, 0);
        CollapseSelectionToCaret();
        if (Document != null) UpdateParents(Document);
    }

    // The empty run on a line Enter opens: the format text typed at the caret takes, without its link (nor the blue an
    // HTML import writes on a link's run).
    private Run EmptyRunInCaretFormat()
    {
        var run = CaretFormatRun() is { } typed ? (Run)typed.Clone() : new Run();
        run.Text = "";
        run.NavigateUri = null;
        if (TypingSource(_caret.Paragraph!, _caret.Offset).Run is { NavigateUri: not (null or "") } && Equals(run.Foreground, Microsoft.UI.Colors.Blue)) run.Foreground = null;
        return run;
    }

    // Splits the run containing offset so offset lands on an inline boundary; returns that inline index.
    private int SplitInlinesAt(Paragraph p, int offset)
    {
        int pos = 0;
        for (int i = 0; i < p.Inlines.Count; i++)
        {
            int len = InlineLen(p.Inlines[i]);
            if (p.Inlines[i] is Run run)
            {
                if (offset > pos && offset < pos + len)
                {
                    int local = offset - pos;
                    var tail = (Run)run.Clone();
                    tail.Text = run.Text!.Substring(local);
                    tail.Parent = p;
                    run.Text = run.Text!.Substring(0, local);
                    p.Inlines.Insert(i + 1, tail);
                    return i + 1;
                }
                if (offset == pos) return i;
            }
            else if (offset == pos) return i;
            pos += len;
        }
        return p.Inlines.Count;
    }

    // Ctrl+A. In a table cell it selects in STAGES like HWP/Excel: the cell's content first, then the
    // whole (enclosing) table, climbing through any nesting, and finally the whole document; each press
    // advances one stage and the last stays put. Outside a table it selects the whole document at once.
    /// <summary>Selects all content in the document - or, inside a table, expands the selection one stage at a time
    /// (cell, table, enclosing table, document), as Ctrl+A does. A selected picture or table is let go of first.
    /// Works in a read-only editor.</summary>
    public void SelectAll()
    {
        if (Document == null) return;
        // A selected object stays selected beside the text selection otherwise, and Delete then removed only the
        // object (upstream #115).
        ClearObjectSelection();
        if (_caret.Paragraph is { } cp && FindCell(cp) is { } loc)
        {
            var stages = new List<(Paragraph s, int so, Paragraph e, int eo)>();
            void Add(Paragraph first, Paragraph last) => stages.Add((first, 0, last, GetParagraphLength(last)));

            // A cell ends where its content does in POSITION order (CellContentEnds): with text after an inline table in
            // its last line, the stage ended inside that table's last cell and left the text out.
            var (ar, ac) = loc.tb.AnchorOf(loc.r, loc.c);
            if (CellContentEnds(loc.tb.Cells[ar][ac]) is { } own) Add(own.first, own.last); // 1: the cell's content
            for (TableBlock? t = loc.tb; t != null; t = EnclosingTableOf(t)) // 2..: each enclosing table
            {
                var cells = t.LogicalCells().ToList();
                if (cells.Count > 0 && CellContentEnds(cells[0].cell) is { } head && CellContentEnds(cells[^1].cell) is { } tail)
                    Add(head.first, tail.last);
            }
            var whole = CaretParagraphs();                             // last: the whole document (see below)
            if (whole.Count > 0) Add(whole[0], whole[^1]);
            if (stages.Count == 0) return;

            bool Eq((Paragraph s, int so, Paragraph e, int eo) st)
            {
                TextPointer a = _selStart, b = _selEnd;
                if (ComparePositions(a, b) > 0) (a, b) = (b, a);
                return ReferenceEquals(a.Paragraph, st.s) && a.Offset == st.so
                    && ReferenceEquals(b.Paragraph, st.e) && b.Offset == st.eo;
            }

            // Advance from whichever stage currently matches (the outermost, if several coincide) to the
            // next; clamp at the last so repeated Ctrl+A settles on the document.
            int cur = -1;
            for (int i = 0; i < stages.Count; i++) if (Eq(stages[i])) cur = i;
            var pick = stages[Math.Min(cur + 1, stages.Count - 1)];
            _selStart = new TextPointer(pick.s, pick.so);
            _selEnd = new TextPointer(pick.e, pick.eo);
            _caret = Clone(_selEnd);
            InvalidateCanvas();
            RaiseStatusChanged();
            return;
        }

        // Caret order, not AllParagraphs: that lists an inline table's cells AFTER its host paragraph, so the selection
        // ended inside a last-line inline table instead of at the document's end (upstream #117).
        var docParas = CaretParagraphs();
        if (docParas.Count == 0) return;
        _selStart = new TextPointer(docParas[0], 0);
        _selEnd = new TextPointer(docParas[^1], GetParagraphLength(docParas[^1]));
        _caret = Clone(_selEnd);
        InvalidateCanvas();
        RaiseStatusChanged(); // flush SelectionChanged now, not with the next unrelated input
    }

    // The table one level further out: a table nested in a cell, or — for an inline table — the table holding the
    // cell its host paragraph is in (upstream's EnclosingTableOf). Climbing through TableCell parents only stopped at
    // an inline table, so Ctrl+A went from an inline table straight to the whole document, skipping the table
    // around it (measured 2026-09-14).
    private static TableBlock? EnclosingTableOf(TableBlock t)
    {
        if (t.Parent is TableCell c && c.Parent is TableBlock outer) return outer;
        if (t.Parent is InlineTable it && it.Parent is Paragraph host
            && host.Parent is TableCell hc && hc.Parent is TableBlock ht) return ht;
        return null;
    }

    private void CollapseSelectionToCaret()
    {
        _selStart = Clone(_caret);
        _selEnd = Clone(_caret);
    }

    // ---- undo / redo ------------------------------------------------------
    // Snapshots the document before an edit. Edits sharing a non-null coalesce key (consecutive typing,
    // deleting, IME) collapse into one undo group; a null key always starts a new group.
    internal void PushUndo(string? coalesceKey = null)
    {
        if (Document == null) return;
        CancelTableDraw(); // an edit goes on past the table: armed, it came with a click much later
        MarkTextChanged(); // a mutation is imminent; flushed as TextChanged from RaiseStatusChanged
        if (coalesceKey != null && coalesceKey == _coalesceKey) return;
        _undo.PushState(Document, _caret);
        _coalesceKey = coalesceKey;
    }

    /// <summary>Undoes the last edit group.</summary>
    public void Undo()
    {
        if (Document == null) return;
        var st = _undo.Undo(Document, _caret);
        if (st != null) ApplyHistoryState(st.Value);
    }

    /// <summary>Redoes the last undone edit group.</summary>
    public void Redo()
    {
        if (Document == null) return;
        var st = _undo.Redo(Document, _caret);
        if (st != null) ApplyHistoryState(st.Value);
    }

    private void ApplyHistoryState(UndoState st)
    {
        _applyingHistory = st; // OnDocumentChanged keeps the history, and the pictures this step removes (see ImageRetainBytes)
        try { Document = st.Document; } // and places the step's caret, before DocumentChanged goes out
        finally { _applyingHistory = null; }
        if (!ReferenceEquals(Document, st.Document)) return; // a DocumentChanged handler opened another one
        _coalesceKey = null;
        RelayoutToViewport();
        EndCarriedMeasures();
        UpdateDesiredX();
        // What the step changed may be off screen: the view goes there, as it does for typing (and as upstream's does).
        // It stayed where it was, so an undo of something scrolled away from looked like nothing had happened. A step
        // whose place is on screen moves nothing, and none goes to the top (OnDocumentChanged).
        ScrollCaretIntoView();
        RestartBlink();
        SyncIme();
        InvalidateCanvas();
        RaiseStatusChanged();
    }

    // After a content edit: re-measure and repaint (the changed paragraph reshapes via ParagraphSig).
    private void AfterEdit() => AfterLetters(countPictures: true, was: null);

    // The same after an edit that wrote letters or took some out: no need to count the pictures again, unless one may have
    // been among them or their number was not known before (_picturesCounted), nor to repaint the paragraphs it left alone
    // (was: see BeforeLetters).
    private void AfterLetters(bool countPictures, BeforeEdit? was)
    {
        DropDetachedObjectSelection();
        InvalidateCaretTableMeasure();
        Relayout(was);
        RestartBlink();
        SyncIme();
        UpdateDesiredX(); // the next Up/Down goes by where the edit left the caret, not by the click before it
        ScrollCaretIntoView();
        if (countPictures) CheckImageLimit(); else _picturesCounted = true;
        RaiseStatusChanged();
    }

    // Drops cached row heights for every table on the caret's ancestor chain, so editing a cell's
    // content re-measures the row (the per-table rowH cache is otherwise only cleared on document change).
    private void InvalidateCaretTableMeasure()
    {
        // Through inline tables too (InvalidateTableMeasure): the walk stopped at one, so the row of the cell holding it
        // kept its height while the inline table grew over the next row.
        if (_caret.Paragraph?.Parent is TableCell { Parent: TableBlock tb }) InvalidateTableMeasure(tb);
    }

    // ---- caret navigation -------------------------------------------------
    // Caret paragraph order: like AllParagraphs but EXCLUDING inline-table cells — those are entered and
    // exited at the host paragraph's U+FFFC, not in the linear flow. (Block-table cells stay in the flow.)
    private List<Paragraph> CaretParagraphs()
        => Document == null ? new() : CaretParagraphsIn(Document.Blocks).ToList();

    private static IEnumerable<Paragraph> CaretParagraphsIn(IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
        {
            if (block is Paragraph p) yield return p; // do not descend into the paragraph's inline tables
            else if (block is TableBlock tb)
                foreach (var (_, _, cell) in tb.LogicalCells())
                    foreach (var q in CaretParagraphsIn(cell.Blocks)) yield return q;
        }
    }

    // Whether the paragraph hosts any inline table (its cells may contain the caret paragraph, so the
    // caret/hit walks must build this paragraph's layout to descend; plain paragraphs skip it).
    private static bool HasInlineTable(Paragraph p)
    {
        foreach (var inl in p.Inlines) if (inl is InlineTable) return true;
        return false;
    }

    // The inline table whose U+FFFC sits at `offset` in p (caret right before it), or null.
    private static InlineTable? InlineTableForwardOf(Paragraph p, int offset)
    {
        int pos = 0;
        foreach (var inl in p.Inlines)
        {
            if (inl is InlineTable it && offset == pos) return it;
            pos += InlineLen(inl);
        }
        return null;
    }

    // The inline table whose U+FFFC ends at `offset` in p (caret right after it), or null.
    private static InlineTable? InlineTableBackwardOf(Paragraph p, int offset)
    {
        int pos = 0;
        foreach (var inl in p.Inlines)
        {
            if (inl is InlineTable it && offset == pos + 1) return it;
            pos += InlineLen(inl);
        }
        return null;
    }

    // The nearest inline table p lies in — directly in one of its cells, or in a block table nested in one — as the
    // table, its host paragraph and the host offset of the table's U+FFFC; null outside every inline table, where
    // the document's caret order applies. Only the DIRECT case was recognised, and a paragraph of a table nested in
    // an inline table's cell is in neither order (CaretParagraphsIn leaves inline tables out), so ←/→ stopped dead
    // at its edge (upstream 1.3.0 audit, AvaloniaRichEditor PR #70; measured here too).
    private (InlineTable it, Paragraph host, int objOffset)? FindInlineTableHost(Paragraph p)
    {
        for (object? cur = p.Parent; cur is TextElement te; cur = te.Parent)
            if (te is InlineTable it)
            {
                if (it.Parent is not Paragraph host) return null;
                int pos = 0;
                foreach (var inl in host.Inlines) { if (ReferenceEquals(inl, it)) return (it, host, pos); pos += InlineLen(inl); }
                return null;
            }
        return null;
    }

    // Caret-navigable paragraphs inside a table's cells, in logical order — including those of block tables nested
    // in its cells (the same walk as the document's caret order), so FindInlineTableHost's paragraphs are all in it.
    private static List<Paragraph> TableCaretParas(TableBlock tb)
    {
        var list = new List<Paragraph>();
        foreach (var (_, _, cell) in tb.LogicalCells())
            list.AddRange(CaretParagraphsIn(cell.Blocks));
        return list;
    }

    // An arrow leaves a selection at that end of it, as everywhere else and upstream (round 37). It moved on from the caret:
    // past the end, or into the middle of what was selected. False when no text is selected.
    private bool LeaveSelection(bool forward)
    {
        if (_selStart.Paragraph == null || _selEnd.Paragraph == null) return false;
        int order = ComparePositions(_selStart, _selEnd);
        if (order == 0) return false;
        var edge = (order < 0) == forward ? _selEnd : _selStart;
        bool here = ReferenceEquals(edge.Paragraph, _caret.Paragraph) && edge.Offset == _caret.Offset;
        if (!here) _caret = new TextPointer(edge.Paragraph, edge.Offset); // the caret's own end keeps its line (AtLineEnd)
        UpdateDesiredX();
        ApplyArrowSelection(false);
        return true;
    }

    private void MoveCaretLeft(bool shift)
    {
        var p = _caret.Paragraph!;

        // Caret just after an inline table's U+FFFC -> step into the end of its last cell.
        if (InlineTableBackwardOf(p, _caret.Offset) is { } enter && TableCaretParas(enter.Table) is { Count: > 0 } cs)
        {
            var lc = cs[^1];
            _caret = new TextPointer(lc, GetParagraphLength(lc));
            UpdateDesiredX(); ApplyArrowSelection(shift); return;
        }

        // StepOffset, not -1: a character is one caret position, however many it is in the text.
        if (_caret.Offset > 0) { _caret = new TextPointer(p, StepOffset(BuildPlain(p), _caret.Offset, forward: false)); UpdateDesiredX(); ApplyArrowSelection(shift); return; }

        // Paragraph start. Inside an inline-table cell: prev cell, or exit just before the table.
        if (FindInlineTableHost(p) is { } ctx)
        {
            var cells = TableCaretParas(ctx.it.Table);
            int ci = cells.IndexOf(p);
            if (ci > 0) { var prev = cells[ci - 1]; _caret = new TextPointer(prev, GetParagraphLength(prev)); }
            else _caret = new TextPointer(ctx.host, ctx.objOffset);
            UpdateDesiredX(); ApplyArrowSelection(shift); return;
        }

        // Block caret: the previous top-level block is an image — select it as an object instead of
        // skipping past (keyboard-only access to image selection; another arrow steps out, Delete removes).
        if (!shift && AdjacentTopLevelImage(p, forward: false) is { } prevImg) { SelectBlockObject(prevImg); return; }

        var paras = CaretParagraphs();
        int i = paras.IndexOf(p);
        if (i > 0) _caret = new TextPointer(paras[i - 1], GetParagraphLength(paras[i - 1]));
        UpdateDesiredX();
        ApplyArrowSelection(shift);
    }

    private void MoveCaretRight(bool shift)
    {
        var p = _caret.Paragraph!;
        int len = GetParagraphLength(p);

        // Caret just before an inline table's U+FFFC -> step into the start of its first cell.
        if (InlineTableForwardOf(p, _caret.Offset) is { } enter && TableCaretParas(enter.Table) is { Count: > 0 } cs)
        {
            _caret = new TextPointer(cs[0], 0);
            UpdateDesiredX(); ApplyArrowSelection(shift); return;
        }

        if (_caret.Offset < len) { _caret = new TextPointer(p, StepOffset(BuildPlain(p), _caret.Offset, forward: true)); UpdateDesiredX(); ApplyArrowSelection(shift); return; }

        // Paragraph end. Inside an inline-table cell: next cell, or exit just after the table.
        if (FindInlineTableHost(p) is { } ctx)
        {
            var cells = TableCaretParas(ctx.it.Table);
            int ci = cells.IndexOf(p);
            if (ci >= 0 && ci + 1 < cells.Count) _caret = new TextPointer(cells[ci + 1], 0);
            else _caret = new TextPointer(ctx.host, ctx.objOffset + 1);
            UpdateDesiredX(); ApplyArrowSelection(shift); return;
        }

        // Block caret: the next top-level block is an image — select it as an object (see MoveCaretLeft).
        if (!shift && AdjacentTopLevelImage(p, forward: true) is { } nextImg) { SelectBlockObject(nextImg); return; }

        var paras = CaretParagraphs();
        int i = paras.IndexOf(p);
        if (i >= 0 && i + 1 < paras.Count) _caret = new TextPointer(paras[i + 1], 0);
        UpdateDesiredX();
        ApplyArrowSelection(shift);
    }

    // ---- block caret (keyboard object selection) ----------------------------
    // The ImageBlock directly before/after the caret's TOP-LEVEL paragraph, or null. Tables keep their
    // richer cell-entry navigation; dividers keep the skip-over fallback — only images become a "block
    // caret" stop (they're otherwise unreachable without a mouse).
    private ImageBlock? AdjacentTopLevelImage(Paragraph p, bool forward)
        => AdjacentTopLevelBlock(p, forward) as ImageBlock;

    // The top-level block immediately before/after p, or null when p isn't top-level / has no neighbour.
    private Block? AdjacentTopLevelBlock(Paragraph p, bool forward)
    {
        if (Document == null || p.Parent is not FlowDocument) return null;
        int bi = Document.Blocks.IndexOf(p);
        if (bi < 0) return null;
        int at = forward ? bi + 1 : bi - 1;
        return at >= 0 && at < Document.Blocks.Count ? Document.Blocks[at] : null;
    }

    // The block immediately before/after p among its SIBLINGS — Document.Blocks for a top-level
    // paragraph, the cell's block list for a cell paragraph (the same container generalization as
    // BlockContainerOf). Works at any nesting depth, unlike AdjacentTopLevelBlock.
    private static Block? AdjacentSiblingBlock(Paragraph p, bool forward)
    {
        if (BlockContainerOf(p) is not { } container) return null;
        int bi = container.IndexOf(p);
        if (bi < 0) return null;
        int at = forward ? bi + 1 : bi - 1;
        return at >= 0 && at < container.Count ? container[at] : null;
    }

    // Enters a table from an adjacent sibling paragraph with ↑/↓, landing in the entry row's cell
    // nearest the desired column. The point-based path normally handles this, but its vertical nudge
    // lands in the INTER-BLOCK MARGIN when the paragraph's MarginBottom plus the table's MarginTop
    // exceed it — NearestPosition then rejects the table (it requires the point inside the block).
    // Both fallbacks that follow would skip the table: AdjacentTopLevelParagraph does so by design, and
    // VerticalInCell's next step jumps to the OUTER table's adjacent row.
    private TextPointer? EnterAdjacentTable(TableBlock tb, bool down)
    {
        if (Document == null || tb.Rows <= 0) return null;
        if (TableOrigin(tb) is not { } origin) return null;

        var tl = LayoutTable(tb, origin.X, origin.Y);
        int entryRow = down ? 0 : tb.Rows - 1;

        // The anchor covering the entry row whose column band is nearest the desired X (a row-spanning
        // anchor starting further up still owns that row).
        Rect? bestRect = null;
        TableCell? bestCell = null;
        double bestDist = double.MaxValue;
        foreach (var (r, c, rect) in tl.AnchorRects)
        {
            var (_, rs) = tb.SpanOf(r, c);
            if (entryRow < r || entryRow >= r + Math.Max(1, rs)) continue;
            double d = _desiredCaretX < rect.X ? rect.X - _desiredCaretX
                     : _desiredCaretX > rect.Right ? _desiredCaretX - rect.Right : 0;
            if (d < bestDist) { bestDist = d; bestRect = rect; bestCell = tb.Cells[r][c]; }
        }
        if (bestRect is not { } cellRect || bestCell is not { } cell) return null;

        // Enter on the cell's near LINE at the remembered column: the FIRST paragraph's first line coming
        // down, the LAST paragraph's last line coming up. Point-hitting inside the cell instead is
        // unreliable — when the cell opens with a non-paragraph block (a nested table or an image)
        // HitTestBlockList matches nothing and falls back to the cell's LAST paragraph, dumping the caret
        // at the far end of the cell just entered. Resolving the paragraph ourselves and only then
        // applying _desiredCaretX keeps entry consistent with every other vertical move, which preserves
        // the column (that is why ApplyArrowSelection never rewrites _desiredCaretX).
        if ((down ? FirstCellPara(cell) : LastCellPara(cell)) is { } edgePara)
            return AtDesiredXInCell(edgePara, cellRect, firstLine: down);

        // The cell has no direct paragraph on that side (it starts/ends with a nested table): fall back
        // to a point hit, which descends into whatever is actually there.
        double loX = cellRect.X + CellPad + 1;
        double x = Math.Clamp(_desiredCaretX, loX, Math.Max(loX, cellRect.Right - CellPad - 1));
        double y = down ? cellRect.Y + CellPad + 2 : cellRect.Bottom - CellPad - 2;
        _suppressInlineTableHit = false;
        try { return NearestPosition(new Point(x, y)); }
        finally { _suppressInlineTableHit = false; }
    }

    private void SelectBlockObject(Block blk)
    {
        ClearObjectSelection();
        _selectedBlock = blk;
        EndTypingRun();
        EndDragSelect();
        CollapseSelectionToCaret();
        RestartBlink();
        InvalidateCanvas();
        RaiseStatusChanged();
    }

    // An arrow while a block object is selected: deselect and land the caret on the adjacent paragraph
    // (its start when moving forward, its end when moving back). NormalizeBlocks guarantees a paragraph
    // borders every non-paragraph block, so the scan always finds one.
    private void ExitBlockSelection(Block blk, bool forward)
    {
        ClearObjectSelection();
        if (Document != null)
        {
            // Its own container — the document, or a table cell (a cell image; a table nested in a cell, which
            // its border selects since 2026-09-13). Looking in Document.Blocks alone left the caret where it was.
            var blocks = BlockContainerOf(blk);
            int bi = blocks?.IndexOf(blk) ?? -1;
            if (blocks != null && bi >= 0)
                for (int i = forward ? bi + 1 : bi - 1; i >= 0 && i < blocks.Count; i += forward ? 1 : -1)
                    if (blocks[i] is Paragraph q)
                    {
                        _caret = new TextPointer(q, forward ? 0 : GetParagraphLength(q));
                        break;
                    }
        }
        CollapseSelectionToCaret();
        UpdateDesiredX();
        EndTypingRun();
        RestartBlink();
        SyncIme();
        ScrollCaretIntoView();
        InvalidateCanvas();
        RaiseStatusChanged();
    }

    private void MoveCaretVertical(bool down, bool shift)
    {
        // Inside a table cell the cell's padding (and the tall inline-table box) swallow the small caret
        // nudge, so pure hit-testing gets stuck in the same cell. Navigate cells logically first.
        if (_caret.Paragraph is { } curp && FindCell(curp) is { } loc && VerticalInCell(loc, _caret, down, shift)) return;

        // Navigate the current top-level paragraph's own visual lines first (precise, multi-line safe);
        // only fall through to a cross-paragraph hit when already on its top/bottom line.
        if (TryMoveCaretByLine(down)) { ApplyArrowSelection(shift); return; }

        // Leaving the paragraph into an adjacent sibling TABLE: enter it deterministically. This must
        // run BEFORE the point-based path below, not as its fallback — once the vertical probe lands
        // inside a cell, HitTestBlockList returns that cell's LAST paragraph (at its end) whenever the
        // point matches no block, which happens as soon as the cell opens with a nested table or an
        // image. That result is a different paragraph than the one we started in, so the point path
        // happily accepted it and ↓ dropped the caret at the far end of the cell it had just entered.
        // TryMoveCaretByLine above already consumed any remaining line inside this paragraph.
        if (_caret.Paragraph is { } fromP && AdjacentSiblingBlock(fromP, down) is TableBlock nextTable
            && EnterAdjacentTable(nextTable, down) is { Paragraph: not null } intoTable)
        {
            _caret = intoTable;
            ApplyArrowSelection(shift);
            return;
        }
        // The line next to it, whatever its height: a point 14 px on was past a paragraph of small text.
        if (_caret.Paragraph is { Parent: FlowDocument } fromTop && AdjacentSiblingBlock(fromTop, down) is Paragraph nextPara)
        {
            _caret = AtDesiredX(nextPara, firstLine: down);
            ApplyArrowSelection(shift);
            return;
        }

        if (CaretToDocPoint(_caret) is not { } cp) return;
        var fromPara = _caret.Paragraph;
        // Cross-paragraph: nudge generously past the inter-paragraph margin so the move clears the gap
        // (a small ±2 nudge lands inside the margin and snaps back to the same line).
        double targetY = down ? cp.LineBottom + 14 : cp.LineTop - 14;
        // From outside an inline table, vertical movement should land on the host text, not dive into a
        // cell; from inside a cell it navigates normally.
        bool inInlineCell = _caret.Paragraph != null && FindInlineTableHost(_caret.Paragraph) != null;
        _suppressInlineTableHit = !inInlineCell;
        TextPointer? tp;
        try { tp = NearestPosition(new Point(_desiredCaretX, targetY)); }
        finally { _suppressInlineTableHit = false; }
        if (tp?.Paragraph != null && !ReferenceEquals(tp.Paragraph, fromPara))
            _caret = tp;
        // A non-caret block (divider, block image) between paragraphs leaves a gap the nudge can't cross
        // (the hit snaps back to the same paragraph). Step to the adjacent top-level paragraph instead.
        else if (fromPara != null && AdjacentTopLevelParagraph(fromPara, down) is { } adj)
            _caret = AtDesiredX(adj, firstLine: down);
        ApplyArrowSelection(shift);
    }

    // The next/previous top-level Paragraph in document order (skips dividers, images, and tables — tables
    // have caret positions reached by the point-hit path, so only no-caret gaps fall back here).
    private Paragraph? AdjacentTopLevelParagraph(Paragraph p, bool down)
    {
        if (Document == null) return null;
        var blocks = Document.Blocks;
        int idx = blocks.IndexOf(p);
        if (idx < 0) return null;
        for (int i = down ? idx + 1 : idx - 1; i >= 0 && i < blocks.Count; i += down ? 1 : -1)
            if (blocks[i] is Paragraph q) return q;
        return null;
    }

    // The position on a CELL paragraph's first (firstLine) or last visual line nearest the desired caret
    // column. The top-level AtDesiredX below can't serve here: it derives the wrap width and left
    // origin from the document content box, while a cell paragraph wraps at the cell's inner width and
    // starts at the cell's content left — using the wrong pair would land on the wrong visual line.
    private TextPointer AtDesiredXInCell(Paragraph p, Rect cellRect, bool firstLine)
    {
        double pl = CellParaLeft(p); // list/indent gutter, as every other cell walk applies
        return AtDesiredX(p, cellRect.X + CellPad + pl, Math.Max(10, cellRect.Width - 2 * CellPad - pl), firstLine);
    }

    // The position on p's first (firstLine) or last visual line nearest the desired caret column.
    private TextPointer AtDesiredX(Paragraph p, bool firstLine)
    {
        double px = ParaLeft(p);
        return AtDesiredX(p, px, Math.Max(10, _layoutWidth - 20 - px - p.MarginRight), firstLine);
    }

    // With the line it is on (AtLineEnd): past the end of a line that wraps between two characters, the offset alone is the
    // next line's start, and the caret drew there.
    private TextPointer AtDesiredX(Paragraph p, double left, double width, bool firstLine)
    {
        var layout = BuildTextLayout(p, width);
        var lines = LineMetricsOf(layout, GetParagraphLength(p));
        if (lines.Length == 0) return new TextPointer(p, 0);
        int line = firstLine ? 0 : lines.Length - 1;
        double yTop = 0;
        for (int i = 0; i < line; i++) yTop += lines[i].Height;
        int off = HitOffset(layout, p, _desiredCaretX - left, yTop + lines[line].Height / 2, out bool ate);
        return new TextPointer(p, off) { AtLineEnd = ate };
    }

    // The document x where the text of the cell paragraph holding `at` starts, whatever its table is nested in: where the
    // caret is drawn, less where it stands in its own layout.
    private double? CellTextLeft(TextPointer at)
    {
        if (at.Paragraph is not { } p || FindCell(p) == null || CaretToDocPoint(at) is not { } cp) return null;
        return cp.X - CaretInLayout(BuildTextLayout(p, ParagraphWrapWidth(p)), p, at.Offset, at.AtLineEnd).Item1;
    }

    // Moves the caret to the visual line above/below within the SAME paragraph (top-level or a cell's), keeping the
    // desired x. Returns false when the caret is already on the paragraph's top/bottom line (or it's a
    // single line) so the caller crosses to the adjacent paragraph.
    private bool TryMoveCaretByLine(bool down)
    {
        if (_caret.Paragraph is not { } p || Document == null) return false;
        if ((p.Parent is FlowDocument ? ParaLeft(p) : CellTextLeft(_caret)) is not { } px) return false;
        var layout = BuildTextLayout(p, ParagraphWrapWidth(p));
        var lines = LineMetricsOf(layout, GetParagraphLength(p));
        if (lines.Length <= 1) return false;

        int len = GetParagraphLength(p);
        int off = Math.Clamp(_caret.Offset, 0, len);
        // Affinity caret at a wrap boundary belongs to the EARLIER line (see MoveToLineEdge) — without
        // the bias, Down after End would skip a line and Up would stay put.
        if (_caret.AtLineEnd && off > 0) off--;
        int cur = 0, acc = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            acc += lines[i].CharacterCount;
            if (off < acc) { cur = i; break; }
            cur = i; // last line if never short-circuited (caret at end)
        }
        int target = down ? cur + 1 : cur - 1;
        if (target < 0 || target >= lines.Length) return false; // top/bottom line -> cross paragraphs

        double yTop = 0;
        for (int i = 0; i < target; i++) yTop += lines[i].Height;
        double localY = yTop + lines[target].Height / 2;
        int noff = HitOffset(layout, p, _desiredCaretX - px, localY, out bool ate);
        _caret = new TextPointer(p, noff) { AtLineEnd = ate };
        return true;
    }

    // Vertical caret navigation when the caret sits in a table cell. Order: (a) another visual line in the
    // SAME cell, (b) the cell in the row above/below (same column), (c) exit past the whole table box.
    // Returns false (caller's point-based path takes over) only when no table geometry is available.
    private bool VerticalInCell((TableBlock tb, int r, int c) loc, TextPointer cur, bool down, bool shift)
    {
        var (tb, r, c) = loc;

        // (a) Within the same cell: the paragraph's own next line, then the next block that takes a caret. By the lines and
        // the block list, not by a point: a probe just past the line landed on a picture or a divider, where the hit falls
        // back to the cell's LAST paragraph - so Up from below a picture left the cell, past the paragraph above it, and
        // Down skipped to the cell's end.
        if (TryMoveCaretByLine(down)) { ApplyArrowSelection(shift); return true; }
        if (cur.Paragraph is { } from && BlockContainerOf(from) is { } siblings && CellTextLeft(cur) is { } textLeft)
        {
            double paraLeft = CellParaLeft(from);
            var cellRect = new Rect(textLeft - paraLeft - CellPad, 0, ParagraphWrapWidth(from) + paraLeft + 2 * CellPad, 0);
            for (int i = siblings.IndexOf(from) + (down ? 1 : -1); i >= 0 && i < siblings.Count; i += down ? 1 : -1)
            {
                var next = siblings[i] switch
                {
                    Paragraph q => AtDesiredXInCell(q, cellRect, firstLine: down),
                    TableBlock nested => EnterAdjacentTable(nested, down),
                    _ => null, // a picture or a divider holds no caret
                };
                if (next?.Paragraph == null) continue;
                _caret = next; ApplyArrowSelection(shift); return true;
            }
        }

        var trect = TableDocRect(tb);

        // (b) Adjacent row, same column: the cell drawn there, which for a covered slot is its merge's anchor. (Covered
        // slots were skipped, and with them a row merged across.) The caret's own cell, when it spans rows, is passed.
        var own = tb.AnchorOf(r, c);
        for (int step = down ? r + 1 : r - 1; step >= 0 && step < tb.Rows; step += down ? 1 : -1)
        {
            var at = tb.AnchorOf(step, c);
            if (at == own) continue;
            var (tr, tc) = at;
            if (trect is { } rc && CellHitInRow(tb, rc, tr, tc, down) is { } hit)
            {
                _caret = hit; ApplyArrowSelection(shift); return true;
            }
            // No geometry (nested table): land at the start/end of the target cell.
            if (trect == null)
            {
                var cell = tb.Cells[tr][tc];
                var para = down ? FirstCellPara(cell) : LastCellPara(cell);
                if (para == null) return false;
                _caret = new TextPointer(para, down ? 0 : GetParagraphLength(para));
                ApplyArrowSelection(shift); return true;
            }
        }

        // (c) Top/bottom edge of the table: step out just past the whole box (don't dive back in).
        if (trect is { } outer)
        {
            double ty = down ? outer.Bottom + 6 : outer.Top - 6;
            _suppressInlineTableHit = true;
            TextPointer? outp;
            try { outp = NearestPosition(new Point(_desiredCaretX, ty)); }
            finally { _suppressInlineTableHit = false; }
            if (outp?.Paragraph != null && !(FindCell(outp.Paragraph) is { } ol && ReferenceEquals(ol.tb, tb)))
            {
                _caret = outp; ApplyArrowSelection(shift); return true;
            }
        }
        return false;
    }

    // Hit-tests the desired column-X inside cell (tr,c) of a table whose doc rect is known, entering from
    // the top (down) or bottom (up) of the cell. Returns the caret position there, or null if absent.
    private TextPointer? CellHitInRow(TableBlock tb, Rect tableRect, int tr, int c, bool down)
    {
        var tl = LayoutTable(tb, tableRect.X, tableRect.Y);
        foreach (var (rr, cc, rect) in tl.AnchorRects)
            if (rr == tr && cc == c)
            {
                double x = Math.Clamp(_desiredCaretX, rect.X + CellPad + 1, rect.X + rect.Width - CellPad - 1);
                double y = down ? rect.Y + CellPad + 2 : rect.Y + rect.Height - CellPad - 2;
                _suppressInlineTableHit = false;
                try { return NearestPosition(new Point(x, y)); }
                finally { _suppressInlineTableHit = false; }
            }
        return null;
    }

    // The doc-space outer rect of a table whose geometry was recorded this render pass — top-level block
    // tables (block selection rect) and inline tables (their reserved box). Null for nested tables.
    private Rect? TableDocRect(TableBlock tb)
    {
        if (_tableRects.TryGetValue(tb, out var outer)) return outer;
        foreach (var (it, v) in _inlineTableRects) if (ReferenceEquals(it.Table, tb)) return v.rect;
        // NESTED tables are neither block- nor inline-recorded, so this used to return null for them and
        // VerticalInCell's "step out past the whole box" could never fire from inside a nested table.
        // Its origin says where it is, so derive the rect from that.
        if (TableOrigin(tb) is { } org)
        {
            var tl = LayoutTable(tb, org.X, org.Y);
            return new Rect(org.X, org.Y, tl.TableWidth, tl.TotalHeight);
        }
        return null;
    }

    // Where a table stands in the document: as recorded when it was drawn, else by the walk that would draw it. A cell draws
    // only its blocks in view, so a nested table just under the window has no record, and ↓ went past it to the text after.
    // Null for one on a line of text that has not been drawn.
    private Point? TableOrigin(TableBlock tb)
    {
        if (_tableOrigins.TryGetValue(tb, out var drawn)) return drawn;
        if (_blockLayoutIndex != null && _blockLayoutIndex.TryGetValue(tb, out int bi))
            return new Point(10 + tb.Indent, EnsureBlockLayout(_layoutWidth)[bi].top);
        if (tb.Parent is not TableCell { Parent: TableBlock outer } cell || TableOrigin(outer) is not { } at) return null;
        foreach (var (r, c, rect) in LayoutTable(outer, at.X, at.Y).AnchorRects)
        {
            if (!ReferenceEquals(outer.Cells[r][c], cell)) continue;
            double x = rect.X + CellPad, y = rect.Y + CellPad + CellContentOffsetY(cell, rect);
            List<int>? ord = null;
            foreach (var b in cell.Blocks)
            {
                if (ReferenceEquals(b, tb)) return new Point(x, y);
                y += NextCellSlot(b, x, y, Math.Max(10, rect.Width - 2 * CellPad), ref ord).Height;
            }
        }
        return null;
    }

    private static Paragraph? FirstCellPara(TableCell cell)
    {
        foreach (var b in cell.Blocks) if (b is Paragraph p) return p;
        return null;
    }

    private static Paragraph? LastCellPara(TableCell cell)
    {
        Paragraph? last = null;
        foreach (var b in cell.Blocks) if (b is Paragraph p) last = p;
        return last;
    }

    // Home/End: move to the start/end of the caret's current VISUAL line (so a wrapped paragraph stops at
    // the wrap, not the paragraph boundary). Uses the same per-line CharacterCount accounting as the
    // up/down navigation; collapses to paragraph start/end when the paragraph is a single visual line.
    private void MoveToLineEdge(bool toEnd, bool shift)
    {
        var p = _caret.Paragraph!;
        int len = GetParagraphLength(p);
        int target = toEnd ? len : 0;

        // ParagraphWrapWidth, not the top-level formula: a cell paragraph wraps at the cell's inner
        // width, and building at the wrong width would misplace the visual-line boundaries.
        var layout = BuildTextLayout(p, ParagraphWrapWidth(p));
        var lines = LineMetricsOf(layout, len);

        bool atLineEnd = false;
        if (lines.Length > 1)
        {
            int off = Math.Clamp(_caret.Offset, 0, len);
            // An affinity caret sits at a wrap boundary but BELONGS to the earlier line — bias the
            // line search back one position so End/Home act on the line the caret is drawn on.
            if (_caret.AtLineEnd && off > 0) off--;
            int cur = 0, acc = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                acc += lines[i].CharacterCount;
                if (off < acc) { cur = i; break; }
                cur = i; // last line when never short-circuited (caret at paragraph end)
            }
            int lineStart = 0;
            for (int i = 0; i < cur; i++) lineStart += lines[i].CharacterCount;
            if (!toEnd) target = lineStart;
            else
            {
                int next = Math.Min(lineStart + lines[cur].CharacterCount, len), e = next;
                // Drop the soft-wrap/newline trailing whitespace so End lands before the wrap, not at
                // the visual start of the next line — but only on WRAPPED lines: on the paragraph's
                // last visual line, and on one that ends in a line break (its own character alone is dropped),
                // End must reach the true end even past trailing spaces.
                if (cur < lines.Length - 1)
                {
                    string plain = BuildPlain(p);
                    if (e > lineStart && IsBreakChar(plain[e - 1])) e--;
                    else while (e > lineStart && char.IsWhiteSpace(plain[e - 1])) e--;
                    // CJK text wraps without whitespace, so End on a wrapped line usually lands exactly on
                    // the wrap boundary — the affinity keeps the caret drawn at THIS line's end. Nowhere else: on a
                    // blank line it drew the caret at the end of the line above.
                    atLineEnd = e == next && e > lineStart;
                }
                target = e;
            }
        }

        _caret = new TextPointer(p, Math.Clamp(target, 0, len)) { AtLineEnd = atLineEnd };
        UpdateDesiredX();
        ApplyArrowSelection(shift);
    }

    // ---- word / document / page navigation --------------------------------
    // Word boundaries on plain text: a word is a run of non-whitespace (so a Korean eojeol = one word). An object in the
    // line is none of it, but a stop of its own: Ctrl+Backspace after a word took the table before it too.
    private static int PrevWord(string text, int offset)
    {
        int i = Math.Clamp(offset, 0, text.Length);
        if (i > 0 && text[i - 1] == ObjChar) return i - 1;
        while (i > 0 && char.IsWhiteSpace(text[i - 1])) i--;
        while (i > 0 && !char.IsWhiteSpace(text[i - 1]) && text[i - 1] != ObjChar) i--;
        return i;
    }
    private static int NextWord(string text, int offset)
    {
        int i = Math.Clamp(offset, 0, text.Length);
        if (i < text.Length && text[i] == ObjChar) return i + 1;
        while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != ObjChar) i++;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        return i;
    }

    // Ctrl+Left/Right: jump by a word within the paragraph; at the paragraph boundary fall back to the
    // single-step move (which crosses paragraphs / table cells).
    private void WordMove(bool forward, bool shift)
    {
        var p = _caret.Paragraph;
        if (p == null) return;
        int off = _caret.Offset;
        if (forward && off < GetParagraphLength(p))
        {
            _caret = new TextPointer(p, NextWord(BuildPlain(p), off));
            UpdateDesiredX(); ApplyArrowSelection(shift);
        }
        else if (!forward && off > 0)
        {
            _caret = new TextPointer(p, PrevWord(BuildPlain(p), off));
            UpdateDesiredX(); ApplyArrowSelection(shift);
        }
        else if (forward) MoveCaretRight(shift);
        else MoveCaretLeft(shift);
    }

    // Ctrl+Backspace/Delete: delete to the next/previous word boundary (never crosses paragraphs). Pushes
    // an undo checkpoint and fires AfterEdit only when something is actually removed.
    private void WordDelete(bool forward)
    {
        if (HasSelection) { if (!SelectionDeleteIsNoOp()) PushUndo(null); DeleteSelectionCore(); AfterEdit(); return; }
        var p = _caret.Paragraph;
        if (p == null) return;
        int off = _caret.Offset;
        if (forward && off < GetParagraphLength(p))
        {
            PushUndo(null);
            int no = NextWord(BuildPlain(p), off);
            DeleteLocalText(p, off, no - off);
        }
        else if (!forward && off > 0)
        {
            PushUndo(null);
            int no = PrevWord(BuildPlain(p), off);
            DeleteLocalText(p, no, off - no);
            _caret = new TextPointer(p, no);
        }
        else return; // at a paragraph boundary in the delete direction: nothing to remove
        CollapseSelectionToCaret();
        AfterEdit();
    }

    // Ctrl+Home/End: caret to the very start / end of the document (first / last caret paragraph).
    private void GoToDocEdge(bool start, bool shift)
    {
        var paras = CaretParagraphs();
        if (paras.Count == 0) return;
        var target = start ? paras[0] : paras[^1];
        _caret = new TextPointer(target, start ? 0 : GetParagraphLength(target));
        UpdateDesiredX();
        ApplyArrowSelection(shift);
    }

    // Viewport height in document (pre-zoom) pixels, for PageUp/Down — keeps a little overlap between pages.
    private double PageStep()
    {
        double h = _scroll.ViewportHeight;
        if (h < 1) h = 500;
        double z = EffectiveZoom;
        if (z > 0.01) h /= z;
        return Math.Max(100, h - 40);
    }

    // PageUp/PageDown: move the caret ~one viewport up/down, keeping the desired column; the auto-scroll
    // (ScrollCaretIntoView, via ApplyArrowSelection) follows so the caret stays visible.
    private void MovePage(bool down, bool shift)
    {
        if (CaretToDocPoint(_caret) is not { } cp) return;
        double ty = cp.Y + (down ? PageStep() : -PageStep());
        double end = EnsureBlockLayout(_layoutWidth) is { Count: > 0 } map ? map[^1].top + map[^1].height : 0;
        if (NearestPosition(new Point(_desiredCaretX, Math.Max(0, ty))) is { Paragraph: not null } tp
            && (down ? ComparePositions(tp, _caret) > 0 : ComparePositions(tp, _caret) < 0))
            _caret = tp;
        // Beside a picture taller than the window the nearest line was the caret's own, and the key did nothing however
        // often it was pressed: to the line next to it, as the arrow goes. (Not a page at a time: a file may state any
        // height, and 1e300 has no last page.)
        else if (ty > 0 && ty < end) { MoveCaretVertical(down, shift); return; }
        ApplyArrowSelection(shift);
    }

    private void ApplyArrowSelection(bool shift)
    {
        if (shift) _selEnd = Clone(_caret);
        else CollapseSelectionToCaret();
        EndTypingRun();
        RestartBlink();
        SyncIme();
        ScrollCaretIntoView();
        InvalidateCanvas();
        RaiseStatusChanged();
    }

    // The caret was moved, not typed to where it is: what is typed next is an undo step of its own, in the format it finds
    // there (a pending one is for the position it was set at).
    private void EndTypingRun()
    {
        _coalesceKey = null;
        _pendingCaretStyles = null;
    }

    private void UpdateDesiredX()
    {
        if (CaretToDocPoint(_caret) is { } cp) _desiredCaretX = cp.X;
    }

    private int GetParagraphLength(Paragraph? p)
    {
        if (p == null) return 0;
        int len = 0;
        foreach (var inline in p.Inlines) len += InlineLen(inline);
        return len;
    }

    // The top-level Document.Blocks entry containing p, located by walking the PARENT CHAIN (wired by
    // UpdateParents after every structural edit) — O(nesting depth), unlike the old whole-document scan.
    // Chain shapes: p→FlowDocument (top-level), p→TableCell→TableBlock→…→FlowDocument (block table),
    // p→TableCell→TableBlock→InlineTable→hostParagraph→…→FlowDocument (inline table).
    private static Block? TopLevelBlockFor(Paragraph p)
    {
        TextElement? cur = p;
        while (cur != null)
        {
            if (cur.Parent is FlowDocument) return cur as Block;
            cur = cur.Parent as TextElement;
        }
        return null;
    }

    // ---- caret geometry (document space) ----------------------------------
    // The caret's top-level block comes from the parent chain + block layout map (O(depth) + O(1)); the
    // heavy layout is built only for the caret's own paragraph / host cell chain. Previously this
    // advanced from the document start on every caret paint, scroll and IME sync.
    private (double X, double Y, double Height, double LineTop, double LineBottom)? CaretToDocPoint(TextPointer tp)
    {
        if (Document == null || tp.Paragraph == null) return null;
        if (TopLevelBlockFor(tp.Paragraph) is not { } top) return null;
        double width = _layoutWidth;
        const double listIndent = 10;
        var map = EnsureBlockLayout(width);
        if (_blockLayoutIndex == null || !_blockLayoutIndex.TryGetValue(top, out int bi)) return null;
        double y = map[bi].top;

        if (top is Paragraph p)
        {
            double px = ParaLeft(p);
            double pWidth = Math.Max(10, width - 20 - px - p.MarginRight);
            if (ReferenceEquals(p, tp.Paragraph))
            {
                var layout = BuildTextLayout(p, pWidth);
                var (cx, cy, ch, clt, clb) = CaretInLayout(layout, p, tp.Offset, tp.AtLineEnd);
                return (px + cx, y + cy, ch, y + clt, y + clb);
            }
            // tp lives inside one of p's inline tables (the chain ended at the host paragraph).
            var hostLayout = BuildTextLayout(p, pWidth);
            return CaretInInlineTable(p, hostLayout, px, y, tp);
        }
        if (top is TableBlock tb)
        {
            var tl = LayoutTable(tb, listIndent + tb.Indent, y);
            foreach (var (r, c, rect) in tl.AnchorRects)
            {
                // Its own cell alone: every cell before it was laid out for each caret blink, scroll and key.
                if (!IsWithin(tp.Paragraph, tb.Cells[r][c])) continue;
                var res = CaretInBlockList(tb.Cells[r][c].Blocks, rect.X + CellPad,
                    rect.Y + CellPad + CellContentOffsetY(tb.Cells[r][c], rect),
                    Math.Max(10, rect.Width - 2 * CellPad), tp);
                if (res != null) return res;
            }
        }
        return null;
    }

    // Finds the caret paragraph inside a cell block list and returns its document-space caret geometry
    // (mirrors DrawCellBlockList's advance). Recurses through nested tables.
    private (double X, double Y, double Height, double LineTop, double LineBottom)? CaretInBlockList(System.Collections.Generic.IList<Block> blocks, double ox, double oy, double innerW, TextPointer tp)
    {
        double by = 0;
        List<int>? ord = null;
        foreach (var b in blocks)
        {
            // Position and size come from the shared walk (NextCellSlot) — this loop only decides what
            // to do with the block it lands on.
            var slot = NextCellSlot(b, ox, oy + by, innerW, ref ord);
            by += slot.Height;

            if (b is Paragraph para)
            {
                if (ReferenceEquals(para, tp.Paragraph))
                {
                    var layout = BuildTextLayout(para, slot.ParaWidth);
                    var (cx, cy, ch, clt, clb) = CaretInLayout(layout, para, tp.Offset, tp.AtLineEnd);
                    return (slot.ParaX + cx, slot.Y + cy, ch, slot.Y + clt, slot.Y + clb);
                }
                if (HasInlineTable(para) && IsWithin(tp.Paragraph, para))
                {
                    var layout = BuildTextLayout(para, slot.ParaWidth);
                    if (CaretInInlineTable(para, layout, slot.ParaX, slot.Y, tp) is { } itres) return itres;
                }
            }
            else if (b is TableBlock nt && slot.Table is { } tl)
            {
                foreach (var (r, c, rect) in tl.AnchorRects)
                {
                    if (!IsWithin(tp.Paragraph, nt.Cells[r][c])) continue;
                    var res = CaretInBlockList(nt.Cells[r][c].Blocks, rect.X + CellPad,
                        rect.Y + CellPad + CellContentOffsetY(nt.Cells[r][c], rect),
                        Math.Max(10, rect.Width - 2 * CellPad), tp);
                    if (res != null) return res;
                }
            }
        }
        return null;
    }

    // Caret geometry when tp lives inside one of paragraph p's inline-table cells (the offset->geometry
    // dual of HitInlineTable). Lets vertical caret movement read a starting point for a caret parked in
    // an inline-table cell, which CaretToDocPoint's top-level walk would otherwise miss.
    private (double X, double Y, double Height, double LineTop, double LineBottom)? CaretInInlineTable(Paragraph p, CanvasTextLayout layout, double px, double oy, TextPointer tp)
    {
        using var pin = new LayoutPin(this); // `layout` (host) is used across the cell-layout builds below
        int off = 0;
        foreach (var inl in p.Inlines)
        {
            if (inl is InlineTable it && IsWithin(tp.Paragraph, it))
            {
                try
                {
                    var regions = layout.GetCharacterRegions(off, 1);
                    if (regions.Length > 0)
                    {
                        var lb = regions[0].LayoutBounds;
                        double tx = px + lb.X, ty = oy + lb.Y;
                        var tl = LayoutTable(it.Table, tx, ty);
                        foreach (var (r, c, rect) in tl.AnchorRects)
                        {
                            if (!IsWithin(tp.Paragraph, it.Table.Cells[r][c])) continue;
                            var res = CaretInBlockList(it.Table.Cells[r][c].Blocks, rect.X + CellPad,
                                rect.Y + CellPad + CellContentOffsetY(it.Table.Cells[r][c], rect),
                                Math.Max(10, rect.Width - 2 * CellPad), tp);
                            if (res != null) return res;
                        }
                    }
                }
                catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
            }
            off += InlineLen(inl);
        }
        return null;
    }

    // ---- selection + caret painting (called from the render walk) ---------
    private void DrawSelectionHighlight(CanvasDrawingSession ds, Paragraph p, CanvasTextLayout layout, double px, double oy)
    {
        if (_printMode || !HasSelection) return;
        // When a table has a cell-block selection, its selection is drawn as the rectangle tint
        // (DrawNestedTable). Suppress the per-paragraph text highlight for EVERY cell of that table —
        // not just the ones inside the rectangle — otherwise the linear _selStart.._selEnd span (which
        // runs row-major and passes through cells in other columns) would highlight adjacent-column cells
        // that aren't actually selected.
        // Table identity is all this needs, so use the O(1) parent-chain lookup — this runs once per
        // DRAWN paragraph while a cell-block selection is active.
        if (_renderCellSel is { } cb && ReferenceEquals(CellTableOf(p), cb.tb)) return;
        TextPointer s = _selStart, e = _selEnd;
        if (ComparePositions(s, e) > 0) (s, e) = (e, s);

        // The part Delete and Copy take (PositionOrder.Span): a host whose inline table holds an endpoint is lit only
        // on the selected side of the table. Lit from 0 or to the end, it showed text the selection did not cover.
        var (hlStart, hlEnd) = PositionOrder.Span(p, GetParagraphLength(p), s, e, ParaIndex);
        if (hlEnd <= hlStart) return;

        try
        {
            var regions = layout.GetCharacterRegions(hlStart, hlEnd - hlStart);
            foreach (var r in regions)
            {
                var lb = r.LayoutBounds;
                ds.FillRectangle(new Rect(px + lb.X, oy + lb.Y, lb.Width, lb.Height), SelectionFill);
            }
        }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
    }

    private const float CaretThickness = 1.5f;

    private void DrawCaret(CanvasDrawingSession ds, Paragraph p, CanvasTextLayout layout, double px, double oy)
    {
        if (_printMode || !_hasFocus) return;
        if (IsReadOnly && !ShowCaretWhenReadOnly) return; // viewer: no caret unless the host asks for one
        if (!IsCaretInParagraph(p)) return;
        var (cx, cy, ch, lineTop, lineBottom) = CaretInLayout(layout, p, _caret.Offset, _caret.AtLineEnd);
        float x = (float)(px + cx);
        // For the next blink, whether the caret is lit now or not. A paragraph that goes on over a page break is drawn on
        // each of its pages: only the page the caret's line is on counts.
        double line = CaretsLineAt(oy + cy, ch, oy + lineTop, oy + lineBottom);
        if (_page != null ? ItemOnPage(line, line) : oy + cy + ch / 2 is var middle && middle >= _drawTop && middle <= _drawBottom)
            _caretDrawnAt = ControlRect(SessionToControlDips(ds, _originShift), new Rect(x - CaretThickness / 2, oy + cy, CaretThickness, ch));
        if (_caretOn) ds.DrawLine(x, (float)(oy + cy), x, (float)(oy + cy + ch), CaretColor, CaretThickness);
    }

    // Returns the caret's DRAWN geometry plus the bottom of the visual LINE it sits on. The two differ
    // under custom line spacing — the caret is glyph-sized and sits on the baseline, while the line box
    // is taller — and vertical movement must step over the LINE, not over the caret: probing from the
    // caret's bottom lands back inside the same line box at 200% spacing and above.
    private (double X, double Y, double Height, double LineTop, double LineBottom) CaretInLayout(CanvasTextLayout layout, Paragraph p, int offset, bool atLineEnd = false)
    {
        int len = GetParagraphLength(p);
        offset = Math.Clamp(offset, 0, len);
        double h = EmptyLineHeight(p);
        double lineTop = double.NaN, lineBottom = double.NaN;
        double yTop;
        Vector2 pos;
        // Affinity: at a soft-wrap boundary the offset is shared by two visual positions. The trailing
        // side of the PREVIOUS character renders the caret at the end of the earlier line (End key,
        // trailing-half clicks); the default leading side renders it before the next line's first glyph.
        // Off-boundary the two edges coincide, so applying the trailing form there is harmless.
        bool trailing = atLineEnd && offset > 0;
        try { pos = layout.GetCaretPosition(trailing ? offset - 1 : offset, trailing); }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); pos = new Vector2(0, 0); }
        yTop = pos.Y;
        // Caret parked at the very end of a paragraph that ends in a soft break ("…\n"): it belongs on
        // the NEW empty visual line, and GetCaretPosition already puts it there. The region probe below
        // would look at len-1 — the '\n' itself — whose glyph region sits at the END OF THE PREVIOUS
        // line, so taking Y from it drew the caret a line up (after Shift+Enter the caret appeared back
        // on the old line until the next keystroke moved it). Keep GetCaretPosition's Y and the natural
        // empty-line height.
        bool onFreshBreakLine = !trailing && offset == len && EndsWithHardBreak(p);
        // A glyph-less line (empty paragraph, or the fresh line after a soft break) has no region to
        // probe, so h would be the whole line box — a caret taller than the text, and twice its height
        // under custom spacing. Sit it on that line's baseline at text height, the same rule the
        // measured branch below uses, so a blank line's caret matches one on a line with text.
        if (len == 0 || onFreshBreakLine)
        {
            double emptyH = EmptyTextHeight(p);
            var (bl, top) = LineAt(layout, offset, len); // empty: line 0; fresh break: the trailing line
            // The line's TOP comes from the line metrics, not from GetCaretPosition: on a glyph-less line
            // DirectWrite answers with a Y already pushed down toward the baseline (by ~20px on an H1 under
            // uniform spacing, 2.5px on body text), so adding the baseline on top of it drew the caret low
            // and it jumped up as soon as a character was typed (issue #92).
            if (!double.IsNaN(bl))
                return (pos.X, top + bl - emptyH * BaselineFraction, emptyH, top, top + EmptyLineHeight(p));
        }
        if (len > 0 && !onFreshBreakLine)
        {
            try
            {
                int probe = trailing ? offset - 1 : (offset < len ? offset : len - 1);
                var regions = layout.GetCharacterRegions(probe, 1);
                if (regions.Length > 0)
                {
                    var rb = regions[0].LayoutBounds;
                    lineTop = rb.Y;
                    lineBottom = rb.Y + rb.Height;
                    double textH = PtToPx(RunFontSizeAt(p, probe)) * NaturalLineFactor;
                    // A region's LayoutBounds spans the whole LINE BOX, which is taller than the glyphs it
                    // holds — by the font's line gap at natural spacing, and by a lot under custom spacing.
                    // So the caret is placed relative to the line's BASELINE, which is where the glyphs
                    // actually sit, and sized to the run's own text height. One rule at every spacing:
                    // the formula mentions only the baseline and the font size, and neither changes when
                    // line spacing does. (Using the line box instead left the caret sitting low — the same
                    // defect list markers had, fixed the same way on 2026-07-16.)
                    double lineBaseline = BaselineOfLineAt(layout, probe, len);
                    bool tallInlineObject = rb.Height > textH * 1.5
                        && layout.LineSpacingMode != Microsoft.Graphics.Canvas.Text.CanvasLineSpacingMode.Uniform;
                    if (tallInlineObject)
                    {
                        // The line is tall because a big image/table is on it. An inline object's baseline
                        // IS its bottom edge, so bottom-aligning already puts the caret on the baseline.
                        h = textH; yTop = rb.Y + rb.Height - textH;
                    }
                    else if (!double.IsNaN(lineBaseline))
                    {
                        h = textH; yTop = rb.Y + lineBaseline - textH * BaselineFraction;
                    }
                    else { h = rb.Height; yTop = rb.Y; } // no metrics: fall back to the line box
                }
            }
            catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
        }
        // No region probed: the caret IS the line.
        if (double.IsNaN(lineTop)) lineTop = yTop;
        if (double.IsNaN(lineBottom)) lineBottom = yTop + h;
        return (pos.X, yTop, h, lineTop, lineBottom);
    }

    // Baseline offset (from the line's top) of the visual line holding `offset`, or NaN if unavailable.
    // rb.Y from a character region is that same line's top, so the two combine into an absolute baseline.
    private static double BaselineOfLineAt(CanvasTextLayout layout, int offset, int textLength)
        => LineAt(layout, offset, textLength).Baseline;

    // The visual line holding `offset` (offset == textLength: the last line): its baseline from the line's
    // top, and that top from the layout's top (the heights of the lines above it). NaN when unavailable.
    private static (double Baseline, double Top) LineAt(CanvasTextLayout layout, int offset, int textLength)
    {
        var lines = LineMetricsOf(layout, textLength);
        if (lines.Length == 0) return (double.NaN, double.NaN);
        int acc = 0;
        double top = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            acc += lines[i].CharacterCount;
            if (offset < acc || i == lines.Length - 1) return (lines[i].Baseline, top);
            top += lines[i].Height;
        }
        return (double.NaN, double.NaN);
    }

    // Whether the paragraph's last character is a soft line break, so the caret at its end sits on a
    // fresh (empty) visual line. Walks back over the inlines instead of building the whole plain string.
    private static bool EndsWithHardBreak(Paragraph p)
    {
        for (int i = p.Inlines.Count - 1; i >= 0; i--)
        {
            if (p.Inlines[i] is Run r)
            {
                if (r.Text is { Length: > 0 } t) return t[^1] == '\n';
                continue; // empty run: keep looking further back
            }
            return false; // an object inline (image/table) is the last thing in the paragraph
        }
        return false;
    }

    // The font size (pt) the run at a logical offset is DRAWN at — DrawnRunSize, the renderer's own rule,
    // which also feeds the caret format. This used to return the heading size for ANY run in a heading,
    // but the renderer draws an explicitly sized run at its own size: an H1's 36pt run got a 20pt caret,
    // and a 12pt run one taller than its own line box (measured: a 32.0 caret in a 21.3 line box).
    private double RunFontSizeAt(Paragraph p, int offset)
    {
        bool heading = p.HeadingLevel is >= 1 and <= 6;
        double headingSize = heading ? HeadingFontSize(p.HeadingLevel) : 0;
        // On an inline object (no character format) the text typed beside it decides — TypingSource.
        var r = RunAtOffset(p, offset) ?? TypingSource(p, offset).Run;
        return r != null ? DrawnRunSize(r, DefaultFontSize)
                         : heading ? headingSize : DefaultFontSize;
    }
}
