using System;
using Microsoft.UI.Xaml;
using Windows.Foundation;
using WinUIRichEditor.Documents;

namespace WinUIRichEditor.Controls;

// The place being read stays on screen across a zoom, a change of width, and another paper or kind of view. All of them
// reflow a document, or make its pages larger: the scroll offset, a number of pixels, then points somewhere else. The
// caret's line, when it is on screen, else the top of the window, stays where it is on the screen. (As AvaloniaRichEditor,
// RichEditor.ReadingPlace.cs.)
public partial class RichEditor
{
    // `Part` of the way down the line of a position in the text, or down a block without one. Neither when pages are zoomed,
    // which moves nothing on them: there `Y` is the place itself. It is where the place is now, in the view before zoom.
    private readonly record struct ReadingPlace(TextPointer? At, Block? Block, double Part, double Y);

    // The place kept last, and where the view was put for it. While the view is there it is kept again, not read anew from
    // the top of the window: a line begins elsewhere at each width, and a window dragged narrower went further up at each step.
    private (ReadingPlace Place, double Offset, int Stamp)? _keptPlace;

    // Where the view is to be once the layout that is running is done: until then the scroller stops at its old end.
    private double? _jumpTo;

    // The page setup that is still on the screen, while the place on it is looked for: the property has changed already.
    private (RichEditorViewMode View, RichEditorPageSize Size, RichEditorPageOrientation Orientation, bool Boundaries, PageMargins Margin)? _shownSetup;

    private bool _keepingPlace; // the zoom that fits another paper to the width comes in the middle of the change of paper

    // `e`: another paper, another way round, other margins, pages with or without their edges, or the other kind of view.
    private void KeepReadingPlaceAcross(DependencyPropertyChangedEventArgs e, Action relayout)
    {
        if (_syncingPageSetup) { relayout(); return; } // a document being opened
        var was = (View: ViewMode, Size: PageSize, Orientation: PageOrientation, Boundaries: ShowPageBoundaries, Margin: PageMargin);
        if (e.Property == ViewModeProperty) was.View = (RichEditorViewMode)e.OldValue;
        else if (e.Property == PageSizeProperty) was.Size = (RichEditorPageSize)e.OldValue;
        else if (e.Property == PageOrientationProperty) was.Orientation = (RichEditorPageOrientation)e.OldValue;
        else if (e.Property == PageMarginProperty) was.Margin = (PageMargins)e.OldValue;
        else was.Boundaries = (bool)e.OldValue;
        var (paperW, paperH) = PageSetup.PaperMillimetres(was.Size, was.Orientation);
        if (!PageSetup.IsUsableMargin(was.Margin, paperW, paperH)) { relayout(); return; } // one refused goes back: it was never shown
        if (IsPaged || was is { View: RichEditorViewMode.Page, Size: not RichEditorPageSize.Continuous }) KeepReadingPlace(EffectiveZoom, relayout, was);
        else relayout();
    }

    private void KeepReadingPlace(double zoomBefore, Action relayout,
        (RichEditorViewMode, RichEditorPageSize, RichEditorPageOrientation, bool, PageMargins)? setupBefore = null)
    {
        double height = _scroll.ViewportHeight;
        if (_keepingPlace || !_scroll.IsLoaded || height <= 0) { relayout(); return; }
        double offset = _jumpTo ?? ViewTarget().V ?? _scroll.VerticalOffset, top = offset / zoomBefore;
        ReadingPlace place;
        _shownSetup = setupBefore;
        try { place = ReadingPlaceIn(top, top + height / zoomBefore, offset, inText: setupBefore != null || !IsPaged); }
        finally { _shownSetup = null; }
        _keepingPlace = true;
        try { relayout(); }
        finally { _keepingPlace = false; }
        if (YOf(place) is not { } y) return;
        double lowest = Math.Max(0, height - 40); // on the screen: a window can be made lower, too
        if (offset <= 0 && y * EffectiveZoom <= lowest) return; // at the very top nothing above is to be lost
        double at = Math.Clamp(y * EffectiveZoom - Math.Min((place.Y - top) * zoomBefore, lowest), 0, MaxCanvasExtent);
        _keptPlace = place is { At: null, Block: null } ? null : (place, at, EditStamp);
        JumpTo(at);
    }

    private ReadingPlace ReadingPlaceIn(double top, double bottom, double offset, bool inText)
    {
        if (_hasFocus && (!IsReadOnly || ShowCaretWhenReadOnly) && !HasBlockSelection && CaretToDocPoint(_caret) is { } caret)
        {
            double y = CaretToView(_caret, caret).Y / EffectiveZoom;
            if (y >= top && y + caret.Height <= bottom)
                return inText ? new(_caret, null, (caret.Y - caret.LineTop) / (caret.LineBottom - caret.LineTop), y) : new(null, null, 0, y);
        }
        if (!inText) return new(null, null, 0, top);
        if (_keptPlace is { } kept && Math.Abs(kept.Offset - offset) < 1 && kept.Stamp == EditStamp && YOf(kept.Place) is { } now) return kept.Place with { Y = now };

        var map = EnsureBlockLayout(_layoutWidth);
        if (map.Count == 0) return new(null, null, 0, top);
        double y0;
        (top, y0) = FirstBelow(top);
        var (block, blockTop, blockHeight, _) = map[Math.Min(BlockIndexAtY(map, top), map.Count - 1)];
        if (top < blockTop) return new(null, block, 0, ViewYOf(blockTop)); // in the gap above it
        if (top < blockTop + blockHeight && block is Paragraph host && HasInlineTable(host) && LineNear(top, host) is { } near) return near with { Y = y0 };
        if (block is Paragraph p)
        {
            double lineTop = blockTop;
            int start = 0;
            foreach (var line in LineMetricsOf(BuildTextLayout(p, Math.Max(10, _layoutWidth - 20 - ParaLeft(p) - p.MarginRight)), GetParagraphLength(p)))
            {
                if (top < lineTop + line.Height) return new(new TextPointer(p, start), null, (top - lineTop) / line.Height, y0);
                lineTop += line.Height;
                start += line.CharacterCount;
            }
        }
        return new(null, block, blockHeight > 0 ? (top - blockTop) / blockHeight : 0, y0);
    }

    // What of the document is at `y` of the view, and where that is: `y` itself, or below it the start of the page, when `y`
    // is on a page's margin or between two pages.
    private (double Doc, double View) FirstBelow(double y)
    {
        if (!PagedChrome) return (y, y);
        var (page, at) = OnPage(new Point(0, y * EffectiveZoom));
        var pages = EnsurePageBreaks();
        double doc = pages[page] + Math.Max(0, at.Y);
        if (page + 1 < pages.Count && doc >= pages.EndOf(page) - SliceEdge) doc = pages[++page];
        return (doc, DocToViewOn(page, new Point(0, doc)).Y / EffectiveZoom);
    }

    // The line of text nearest to `y` in the tables that stand in the lines of `host`, in any of their columns. It may be as far
    // off as the room or the picture in the cell is high. Not a line of `host`: on another paper the table is in another one.
    private ReadingPlace? LineNear(double y, Paragraph host)
    {
        ReadingPlace? best = null;
        double least = double.PositiveInfinity;
        foreach (double x in new[] { DocContentLeft + 12, _layoutWidth * 0.25, _layoutWidth * 0.5, _layoutWidth * 0.75 })
        {
            if (GetPositionFromPoint(new Point(x, y)) is not { Paragraph: { } p } at || p == host || CaretToDocPoint(at) is not { } line || line.LineBottom <= line.LineTop) continue;
            double off = y < line.LineTop ? line.LineTop - y : Math.Max(0, y - line.LineBottom);
            if (off < least) (best, least) = (new(at, null, (y - line.LineTop) / (line.LineBottom - line.LineTop), 0), off);
        }
        return best;
    }

    private double ViewYOf(double doc) => DocToView(new Point(0, doc)).Y / EffectiveZoom;

    private double LineTopInView(TextPointer at, (double X, double Y, double Height, double LineTop, double LineBottom) caret)
        => (CaretToView(at, caret).Y / EffectiveZoom) - (caret.Y - caret.LineTop);

    // Where a place is now; null when it has left the document.
    private double? YOf(ReadingPlace place)
    {
        if (place.At is { } at)
        {
            if (CaretToDocPoint(at) is not { } c) return null;
            double line = c.LineBottom - c.LineTop, down = place.Part * line;
            return line > PaperContentHeight + SliceEdge ? ViewYOf(c.LineTop + down) : LineTopInView(at, c) + down; // over several pages: on its own
        }
        if (place.Block is not { } block) return place.Y;
        var map = EnsureBlockLayout(_layoutWidth);
        return _blockLayoutIndex != null && _blockLayoutIndex.TryGetValue(block, out int i) ? ViewYOf(map[i].top + place.Part * map[i].height) : null;
    }

    private void JumpTo(double v, bool afterLayout = false)
    {
        // Not a jump of the host's, which would have the last word over a caret sent somewhere in the same turn.
        var (jumped, since, document) = (_viewJumped, _jumpedSince, Document);
        _scroll.UpdateLayout(); // the scroller goes by the extent of the last one
        if (!ReferenceEquals(Document, document)) return; // a host opened another one in its SizeChanged
        bool onItsWay = ViewTarget() is not (null, null); // a jump does not end that
        // In a layout already, as when the window gets another width, the call above does nothing.
        if (!onItsWay && v > _scroll.ScrollableHeight + 1 && _canvas.Height - _scroll.ViewportHeight > _scroll.ScrollableHeight + 1 && !afterLayout)
        {
            bool queued = _jumpTo != null;
            _jumpTo = v;
            if (queued || DispatcherQueue?.TryEnqueue(JumpAfterLayout) == true) return;
        }
        _jumpTo = null;
        if (onItsWay) AskTheScrollerFor(null, v);
        else if (Math.Abs(_scroll.VerticalOffset - v) > 0.5)
        {
            _scroll.ChangeView(null, v, null, disableAnimation: true);
            _scroll.UpdateLayout();
        }
        if (_keptPlace is { } kept && !onItsWay) _keptPlace = kept with { Offset = _scroll.VerticalOffset }; // it ends where the document does
        (_viewJumped, _jumpedSince) = (jumped, since);
    }

    private void JumpAfterLayout()
    {
        if (_jumpTo is not { } v) return;
        _jumpTo = null;
        if (ViewTarget().V == null) JumpTo(v, afterLayout: true); // else the caret has been sent somewhere since
    }
}
