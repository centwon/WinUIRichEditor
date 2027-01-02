using System;
using WinUIRichEditor.Documents;

namespace WinUIRichEditor.Controls;

// The place being read stays on screen across a zoom and a change of width. Both reflow a document without paper, and a zoom
// makes its pages larger: the scroll offset, a number of pixels, then points somewhere else. The caret's line, when it is
// on screen, else the top of the window, stays where it is on the screen. (As AvaloniaRichEditor, RichEditor.ReadingPlace.cs.)
public partial class RichEditor
{
    // `Part` of the way down the line of a position in the text, or down a block without one. Neither on pages, where a zoom
    // moves nothing: there `Y` is the place itself. It is where the place is now, in the view before zoom.
    private readonly record struct ReadingPlace(TextPointer? At, Block? Block, double Part, double Y);

    // The place kept last, and where the view was put for it. While the view is there it is kept again, not read anew from
    // the top of the window: a line begins elsewhere at each width, and a window dragged narrower went further up at each step.
    private (ReadingPlace Place, double Offset, int Stamp)? _keptPlace;

    // Where the view is to be once the layout that is running is done: until then the scroller stops at its old end.
    private double? _jumpTo;

    private void KeepReadingPlace(double zoomBefore, Action relayout)
    {
        double height = _scroll.ViewportHeight;
        if (!_scroll.IsLoaded || height <= 0) { relayout(); return; }
        double offset = _jumpTo ?? ViewTarget().V ?? _scroll.VerticalOffset, top = offset / zoomBefore;
        var place = ReadingPlaceIn(top, top + height / zoomBefore, offset);
        relayout();
        if (YOf(place) is not { } y) return;
        double lowest = Math.Max(0, height - 40); // on the screen: a window can be made lower, too
        if (offset <= 0 && y * EffectiveZoom <= lowest) return; // at the very top nothing above is to be lost
        double at = Math.Clamp(y * EffectiveZoom - Math.Min((place.Y - top) * zoomBefore, lowest), 0, MaxCanvasExtent);
        _keptPlace = place is { At: null, Block: null } ? null : (place, at, EditStamp);
        JumpTo(at);
    }

    private ReadingPlace ReadingPlaceIn(double top, double bottom, double offset)
    {
        if (_hasFocus && (!IsReadOnly || ShowCaretWhenReadOnly) && !HasBlockSelection && CaretToDocPoint(_caret) is { } caret)
        {
            double y = CaretToView(_caret, caret).Y / EffectiveZoom;
            if (y >= top && y + caret.Height <= bottom) return IsPaged ? new(null, null, 0, y) : new(_caret, null, 0, caret.LineTop);
        }
        if (IsPaged) return new(null, null, 0, top);
        if (_keptPlace is { } kept && Math.Abs(kept.Offset - offset) < 1 && kept.Stamp == EditStamp && YOf(kept.Place) is { } now) return kept.Place with { Y = now };

        var map = EnsureBlockLayout(_layoutWidth);
        if (map.Count == 0) return new(null, null, 0, top);
        var (block, blockTop, blockHeight, _) = map[Math.Min(BlockIndexAtY(map, top), map.Count - 1)];
        if (top < blockTop) return new(null, block, 0, blockTop); // in the gap above it
        if (block is Paragraph p)
        {
            double lineTop = blockTop;
            int start = 0;
            foreach (var line in LineMetricsOf(BuildTextLayout(p, Math.Max(10, _layoutWidth - 20 - ParaLeft(p) - p.MarginRight)), GetParagraphLength(p)))
            {
                if (top < lineTop + line.Height) return new(new TextPointer(p, start), null, (top - lineTop) / line.Height, top);
                lineTop += line.Height;
                start += line.CharacterCount;
            }
        }
        return new(null, block, blockHeight > 0 ? (top - blockTop) / blockHeight : 0, top);
    }

    // Where a place is now; null when it has left the document.
    private double? YOf(ReadingPlace place)
    {
        if (place.At is { } at) return CaretToDocPoint(at) is { } c ? c.LineTop + place.Part * (c.LineBottom - c.LineTop) : null;
        if (place.Block is not { } block) return place.Y;
        var map = EnsureBlockLayout(_layoutWidth);
        return _blockLayoutIndex != null && _blockLayoutIndex.TryGetValue(block, out int i) ? map[i].top + place.Part * map[i].height : null;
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
