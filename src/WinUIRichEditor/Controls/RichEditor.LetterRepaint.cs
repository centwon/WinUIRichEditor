using System;
using System.Collections.Generic;
using Windows.Foundation;
using WinUIRichEditor.Documents;

namespace WinUIRichEditor.Controls;

// A typed letter changes its own paragraph. It repainted everything in view: 0.7 ms of the 2.5 a letter took in a
// 960 x 740 window of plain text (measured 2027-01-01), more with tables and pictures in it. Now it asks for that
// paragraph's own strip of the canvas where nothing outside the strip can look different, and for the whole view in every
// case that is not plainly so: page view, a selection, a cell, a paragraph with a picture, one that grew by a line.
//
// The pixels are those of a whole repaint (ControlLetterRepaintTests). On the screen one letter of a line may differ by a
// shade, as it does between two whole repaints: where its left edge falls on the border of a subpixel, Direct2D's rounding
// goes by the place in the atlas the pass draws to (see UseExactPixelOrigin).
public partial class RichEditor
{
    // What an edit of letters started from (BeforeLetters): its paragraph, the places of all blocks, and the size of the canvas.
    private sealed record BeforeEdit(Paragraph Paragraph, List<(Block block, double top, double height, int orderedStart)> Map,
        double LayoutWidth, double CanvasWidth, double CanvasHeight);

    // Asked for since the last draw pass: everything, or so much of it. What the whole view was asked for stays whole.
    internal bool WholeAsked { get; private set; }
    internal Rect? StripAsked { get; private set; } // in the canvas's own DIPs

    private void RepaintsDrawn() { WholeAsked = false; StripAsked = null; }

    // Taken before an edit that only writes or takes out letters at the caret, and before the undo step, which drops the
    // places of the blocks. Null where the edit could change the look of more than the caret's paragraph, or where what
    // the screen shows of it is not known.
    private BeforeEdit? BeforeLetters()
    {
        if (_caret.Paragraph is not { } p || IsPaged || HasSelection || HasBlockSelection || PointerDragLive) return null;
        if (_blockLayout is not { } map || _blockLayoutWidth != _layoutWidth || !IsLettersOnly(p)) return null;
        // As it was drawn: text that left its lines may have to be wiped from the paragraph next to it.
        if (!_layoutCache.TryGetValue(p, out var drawn) || drawn.Width != TopLevelTextWidth(p) || drawn.Sig != ParagraphSig(p)
            || LeavesItsLines(p, drawn)) return null;
        return new(p, map, _layoutWidth, _canvas.Width, _canvas.Height);
    }

    // A paragraph of the document itself, not of a cell, with nothing in it but text.
    private bool IsLettersOnly(Paragraph p)
    {
        if (_blockLayoutIndex == null || !_blockLayoutIndex.ContainsKey(p)) return false;
        foreach (var inl in p.Inlines) if (inl is not Run) return false;
        return true;
    }

    private double TopLevelTextWidth(Paragraph p) => Math.Max(10, _layoutWidth - 20 - ParaLeft(p) - p.MarginRight);

    // Repaints the strip of the caret's paragraph, once the document is measured again. False: nothing was asked for, and
    // the whole view has to be.
    private bool RepaintLetters(BeforeEdit? was)
    {
        try
        {
            if (was == null || !ReferenceEquals(_caret.Paragraph, was.Paragraph) || IsPaged || HasSelection || HasBlockSelection) return false;
            var p = was.Paragraph;
            if (was.LayoutWidth != _layoutWidth || was.CanvasWidth != _canvas.Width || was.CanvasHeight != _canvas.Height) return false;
            // Before the canvas has been drawn there is nothing to add to, and while it waits for another size a strip may
            // lie outside of it (see InvalidatePart).
            if (!_canvas.IsLoaded || !_canvas.ReadyToDraw || Math.Abs(_canvas.ActualWidth - _canvas.Width) > 1
                || Math.Abs(_canvas.ActualHeight - _canvas.Height) > 1) return false;

            // Every block where it was, as high as it was, and the lists as they were numbered.
            var map = EnsureBlockLayout(_layoutWidth);
            if (!IsLettersOnly(p) || !SamePlaces(was.Map, map)) return false;
            var (_, top, height, _) = map[_blockLayoutIndex![p]];
            double z = EffectiveZoom;
            if (height * z > _scroll.ViewportHeight / 2) return false; // most of the view: nothing to save

            var layout = BuildTextLayout(p, TopLevelTextWidth(p));
            if (!AllTextStaysInItsLines()) return false;

            var strip = new Rect(0, top * z, _canvas.Width, height * z);
            var (_, caretTop, caretHeight, _, _) = CaretInLayout(layout, p, _caret.Offset, _caret.AtLineEnd);
            if (caretTop < 0 || caretTop + caretHeight > height) return false;
            // Where the last pass drew it, it would stay if that is not in the strip.
            if (_caretDrawnAt is { } at && (at.Top < strip.Top - 0.5 || at.Bottom > strip.Bottom + 0.5)) return false;

            if (!InvalidatePart(strip)) return false;
            RepaintsAsked++;
            StripAsked = strip;
            return true;
        }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); return false; }
    }

    private static bool SamePlaces(List<(Block block, double top, double height, int orderedStart)> a,
        List<(Block block, double top, double height, int orderedStart)> b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Count != b.Count) return false;
        for (int i = 0; i < a.Count; i++)
        {
            var (x, y) = (a[i], b[i]);
            if (!ReferenceEquals(x.block, y.block) || x.top != y.top || x.height != y.height || x.orderedStart != y.orderedStart) return false;
        }
        return true;
    }

    // ---- text that leaves its lines ---------------------------------------
    // A strip is drawn with the blocks that lie in it. Text of another paragraph that reaches into it from outside would be
    // cut there: spacing tighter than the text, marks piled up on a letter, a font with tall flourishes. So with any such
    // text drawn, in a cell or not, the whole view is repainted. Every layout drawn since the last whole pass is in the
    // cache, unless some were dropped since (_wholeDrawnAt).
    private bool AllTextStaysInItsLines()
    {
        if (_wholeDrawnAt != _layoutsDropped) return false;
        foreach (var (p, entry) in _layoutCache)
            if (LeavesItsLines(p, entry)) return false;
        return true;
    }

    private int _layoutsDropped;     // how often layouts were dropped from the cache
    private int _wholeDrawnAt = -1;  // that count when the whole view was last drawn, with everything it drew still cached

    private bool LeavesItsLines(Paragraph p, LayoutEntry entry) => entry.LeavesItsLines ??= MeasureLeavesItsLines(p, entry.Layout);

    private bool MeasureLeavesItsLines(Paragraph p, Microsoft.Graphics.Canvas.Text.CanvasTextLayout layout)
    {
        if (ReachesPastItsLines(p) > 0) return true;
        // A list marker has the size of the first run, which the line does not go by when nothing is written in it.
        if (p.ListType != ListKind.None && p.Inlines.Count > 1 && p.Inlines[0] is Run { Text: null or "" }) return true;
        if (GetParagraphLength(p) == 0) return false;
        Rect ink = layout.DrawBounds, lines = layout.LayoutBounds;
        return ink.Height > 0 && (ink.Top < lines.Top || ink.Bottom > lines.Bottom);
    }
}
