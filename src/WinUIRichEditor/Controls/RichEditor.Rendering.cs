using System;
using System.Collections.Generic;
using Windows.Foundation;
using Windows.UI;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using WinUIRichEditor.Documents;

namespace WinUIRichEditor.Controls;

// The read-only render pass (Phase 2a): a CanvasVirtualControl region callback that walks the document
// in continuous coordinates and draws each block. Caret/selection/tables grow on this in later phases.
public partial class RichEditor
{
    // The fixed fallback; actual drawing uses EffectiveTextColor (DefaultForeground DP, themeable).
    private static readonly Color DefaultTextColor = Color.FromArgb(255, 0, 0, 0);
    private static readonly Color GrayBorderColor = Color.FromArgb(255, 128, 128, 128);
    private static readonly Color TableGuideColor = Color.FromArgb(0x66, 0x7F, 0x9F, 0xCF); // ShowTableGuides
    private static readonly Color QuoteBarColor = Colors.Silver;
    private static readonly Color PlaceholderFill = Color.FromArgb(255, 244, 244, 244);
    private static readonly Color PlaceholderBorder = Color.FromArgb(255, 200, 200, 200);

    // CanvasVirtualControl invalidates in regions; each region draws only the blocks intersecting it
    // (plain paragraphs outside the clip advance by their cached height — see DrawContentWalk).
    private void OnRegionsInvalidated(CanvasVirtualControl sender, CanvasRegionsInvalidatedEventArgs args)
    {
        long passStart = _layoutStamp; // layouts used from here on are this pass's own (TrimLayoutCache)
        int dropped = _layoutsDropped;
        LastDrawArea = 0;
        foreach (var region in args.InvalidatedRegions)
        {
            try
            {
                using var ds = sender.CreateDrawingSession(region);
                // Engine zoom: scale the whole render. Content draws at logical coords, so glyphs re-rasterize
                // crisply at this scale. The paged page transform composes with this base (see DrawPagedDocument).
                _originShift = UseExactPixelOrigin(ds, EffectiveZoom);
                LastDrawUnits = ds.Units;
                LastDrawArea += region.Width * region.Height;
                DrawDocument(ds, region);
            }
            catch (Exception ex) when (ex.HResult == unchecked((int)0x80070057)) // E_INVALIDARG
            {
                // A zoom/resize storm (Ctrl+wheel) can shrink the canvas between the invalidation and
                // this callback, leaving a stale region outside the new bounds — CreateDrawingSession
                // then throws E_INVALIDARG. Skip it: the resize already queued a fresh invalidation for
                // the new size. Left unhandled this is app-fatal (a stowed 0xc000027b XAML crash).
                // Reported like every other swallow: a host debugging "the canvas went blank" otherwise
                // has no way to tell a skipped region from a document that drew nothing. Diagnostics
                // dedupes per site, so a persistent fault cannot flood the render path.
                RichEditorDiagnostics.Report(ex);
            }
        }
        // The draw pass is over and nothing holds a layout or a bitmap: bound what scrolling left behind. Not after a pass
        // that added none — a blink's, which draws one paragraph: the rest of the view would count as left behind, and a
        // table of 400 cells in view was shaped again by the next keystroke. Nor after a typed letter's, for the same reason.
        bool keptAll = WholeAsked && dropped == _layoutsDropped;
        if (LayoutBuilds != _buildsTrimmed) { if (WholeAsked || StripAsked == null) TrimLayoutCache(passStart); _buildsTrimmed = LayoutBuilds; }
        if (WholeAsked) _wholeDrawnAt = keptAll ? _layoutsDropped : -1;
        RepaintsDrawn();
        TrimOffscreenImages(ImageOffscreenBytes);
        DrawPasses++;
    }

    private int _buildsTrimmed; // LayoutBuilds at the last trim
    internal int DrawPasses; // test hook: lets a test wait for a real draw pass
    internal double LastDrawArea; // test hook: how much of the canvas the last screen draw pass repainted (DIPs)
    internal CanvasUnits LastDrawUnits; // test hook: the units the last screen draw pass ran in

    // Puts the session in PIXEL units with the DIP scale (and the zoom) in its transform, so the content still
    // draws in logical DIPs but the session's origin is an exact whole pixel.
    //
    // Why (measured 2026-10-02, 150 %): a CanvasVirtualControl session draws into a slot of XAML's shared atlas
    // surface, and Win2D hides the slot's pixel offset in the device context's transform — in DIP units that
    // offset is converted to DIPs as a float. The two slots a full redraw alternated between sat at y = 2 px and
    // y = 288 px, i.e. 1.3333334 DIP (not exact) and 192 DIP (exact). Direct2D snaps each text baseline to a
    // device pixel, and through the inexact offset the two slots rasterized the same text differently — fitted,
    // the body lines a quarter pixel up, the heading three quarters down. So every full redraw drew all the text
    // a fraction of a pixel off the last one, alternating (10,538 pixels of a short document's text, on every
    // caret blink). Pixel snapping is what turns the float error into a visible step: with NoPixelSnap the two
    // slots drew identical text — but giving up the snap that keeps text crisp is no fix. In pixel units Win2D
    // keeps the offset in pixels, (1, 2) / (1, 288) — exact — and the two slots draw the same pixels.
    // Which slots XAML picks depends on the surface size, which is why it showed only from a certain window
    // width on (the slots stacked vertically once two no longer fit side by side) and never in a long document.
    // Side by side (x = 1 / 1281) there is no vertical difference; one glyph at a horizontal subpixel boundary
    // can still differ there (6 px measured, before and after this) — Direct2D's own float math, not the offset.
    //
    // Win2D's own pixel offset can be one pixel short, though (measured 2026-12-25, 175 %): it carries the offset as
    // float DIPs and rounds DOWN, so -64 px, -36.57143 DIP, came back as -65. At 125, 175, 225 and 250 % that hits one
    // place in 11 to 44, a full pass's or a small region's: the strip a scroll brings into view, or the caret's own when
    // it blinks, was drawn a pixel to the left of or above its surroundings. The DIPs, read from the device context
    // before the switch, say which pixel was meant; the rest goes into the transform.
    //
    // Everything below draws through the transform, so nothing else changes — except what reads the session's
    // scale: see SessionToControlDips, which takes the correction (the return value) back out.
    internal static System.Numerics.Vector2 UseExactPixelOrigin(CanvasDrawingSession ds, double zoom)
    {
        float dipScale = ds.Dpi / 96f; // read before the switch: in pixel units the DPI is no longer applied
        var dips = SessionOrigin.Read(ds);
        ds.Units = CanvasUnits.Pixels;
        var scale = System.Numerics.Matrix3x2.CreateScale((float)(zoom * dipScale));
        ds.Transform = scale;
        if (dips is not { } meant || SessionOrigin.Read(ds) is not { } got) return default;
        var shift = new System.Numerics.Vector2(MathF.Round(meant.X * dipScale) - got.X, MathF.Round(meant.Y * dipScale) - got.Y);
        if (shift != default) ds.Transform = scale * System.Numerics.Matrix3x2.CreateTranslation(shift);
        return shift;
    }

    private System.Numerics.Vector2 _originShift; // the running screen session's correction (UseExactPixelOrigin)

    // The session's transform as a map to the CONTROL's DIPs, whichever units it draws in: a screen pass draws in
    // pixel units (UseExactPixelOrigin) and carries the DIP scale in its transform; a print session is in DIPs.
    internal static System.Numerics.Matrix3x2 SessionToControlDips(CanvasDrawingSession ds, System.Numerics.Vector2 originShift = default)
        => ds.Units == CanvasUnits.Pixels
            ? ds.Transform * System.Numerics.Matrix3x2.CreateTranslation(-originShift) * System.Numerics.Matrix3x2.CreateScale(96f / ds.Dpi)
            : ds.Transform;

    // The cell-block selection, computed ONCE per draw pass. CellBlockSelection() walks the whole
    // document twice (FindCell per endpoint); calling it per drawn paragraph made selection rendering
    // O(paragraphs × document). Print paths bypass DrawDocument, but every consumer gates on _printMode.
    private (TableBlock tb, int r0, int c0, int r1, int c1)? _renderCellSel;

    // Hit-test geometry (inline-object rects, table outers/boundaries) is recorded as objects DRAW and
    // invalidated on relayout (ClearRecordedGeometry) — the walk no longer needs a document-wide
    // geometry pass per frame, so everything culls against the clip.
    private void DrawDocument(CanvasDrawingSession ds, Rect region)
    {
        if (Document == null) return;
        _renderCellSel = CellBlockSelection();

        double z = EffectiveZoom;
        if (PagedChrome) DrawPagedDocument(ds, region);
        else
        {
            // The region is physical (zoom-scaled); the walk works in logical doc space. ±1 avoids seams.
            // Tightly spaced text above the region can reach down into it: start from that paragraph.
            double top = region.Top / z - 1, from = top;
            var map = EnsureBlockLayout(_layoutWidth);
            for (int i = BlockIndexAtY(map, top) - 1; i >= 0 && map[i].block is Paragraph above
                 && map[i].top + TextBottom(above, map[i].height) > top; i--)
                from = map[i].top + map[i].height;
            DrawContentWalk(ds, from, region.Bottom / z + 1);
            FlushOutsideChrome(ds);
        }
        DrawTableDrawRubberBand(ds); // "draw table" overlay, on top of content
    }

    // Everything painted for ONE paragraph, in the order it has to go down. Shared by the top-level walk
    // (DrawContentWalk) and the cell walk (DrawCellBlockList).
    //
    // These were two copies, and the cell copy was missing something the top-level one drew THREE times:
    // the list markers, then the paragraph's own fill, then the quote bar. Every one of them was found by
    // a human looking at the demo — no model or formatter test can see this class of defect, because
    // nothing about the model is wrong and the page still renders. The roadmap's standing contract
    // ("문단 레벨 속성을 새로 살리면 최상위 루프와 DrawCellBlockList 둘 다 볼 것") was the code asking a
    // person to hold an invariant it can hold itself. One function now holds it.
    //
    // `leftLimit` is the left edge the quote bar may not cross: the paper's at the top level, where the bar sits out
    // in the page margin (MinBarX), and the cell's content-box left inside a cell, which has no margin to sit in —
    // unclamped it would straddle the cell border.
    private void DrawParagraphContent(CanvasDrawingSession ds, Paragraph p, CanvasTextLayout layout,
        double px, double y, double pw, double h, double leftLimit, int orderedStart, bool drawText = true)
    {
        // Fill and quote bar go down BEFORE the run backgrounds and the text, or they paint over them.
        if (p.Background is { } bg)
            ds.FillRectangle(new Rect(px, y, pw, h), bg);
        if (p.IsQuote)
            ds.FillRectangle(new Rect(Math.Max(leftLimit, px - 10), y, 3, h), QuoteBarColor);

        DrawRunBackgrounds(ds, p, layout, px, y);
        DrawFindHighlights(ds, p, layout, px, y);
        DrawSelectionHighlight(ds, p, layout, px, y);

        if (p.ListType != ListKind.None)
        {
            int orderedIndex = orderedStart; // numbering consumed before this paragraph
            // BuildPlain only here: it is the marker walk's only consumer, and hoisting it to the caller
            // cost a StringBuilder + string per VISIBLE paragraph per frame — on every caret blink and
            // every pointer move of a drag-selection, for documents with no lists at all.
            DrawListMarkers(ds, p, layout, BuildPlain(p), px, y, ref orderedIndex);
        }

        if (drawText) ds.DrawTextLayout(layout, (float)px, (float)y, EffectiveTextColor);
        DrawInlineObjects(ds, p, layout, px, y);
        DrawTabLeaders(ds, p, layout, px, y);
        DrawCompositionUnderline(ds, p, layout, px, y);
        DrawCaret(ds, p, layout, px, y);
        DrawDropPreview(ds, p, layout, px, y);
    }

    // Hard-line count of a list paragraph (its marker count), for advancing the ordered-list numbering
    // past paragraphs the clip culled without building their text.
    private static int HardLineCount(Paragraph p)
    {
        int n = 1;
        foreach (var inl in p.Inlines)
            if (inl is Run r && r.Text is { } t)
                foreach (char ch in t) if (ch == '\n') n++;
        return n;
    }

    // The clipped document walk (also reused per page, under a transform, in paged mode). Positions come
    // from the shared block layout map: a binary search finds the first block in [clipTop, clipBottom]
    // and the loop stops past the clip, so a draw pass costs O(visible) with no per-block advance work at
    // all for off-screen content (the map froze positions at the last relayout). Hit-test rects for
    // inline objects/tables record as they draw and persist until relayout (see ClearRecordedGeometry).
    // `page`: the bounds are that page's slice, and text that reaches past them is left for FlushPageEdgeText.
    private void DrawContentWalk(CanvasDrawingSession ds, double clipTop, double clipBottom, int page = -1)
    {
        _pageEdgeText.Clear();
        _page = page < 0 ? null : PageBounds(page);
        if (Document == null) return;
        (_drawTop, _drawBottom) = (clipTop, clipBottom);
        double width = _layoutWidth;
        const double listIndent = 10;
        var map = EnsureBlockLayout(width);

        for (int i = BlockIndexAtY(map, clipTop); i < map.Count; i++)
        {
            var (block, y, h, orderedStart) = map[i];
            if (y > clipBottom) break;

            if (block is Paragraph paragraph)
            {
                double px = ParaLeft(paragraph);
                double pWidth = Math.Max(10, width - 20 - px - paragraph.MarginRight);
                var layout = BuildTextLayout(paragraph, pWidth);
                // At the top level the quote bar sits 10px out in the page margin.
                bool atEdge = ReachesPastPage(paragraph, y, h);
                DrawParagraphContent(ds, paragraph, layout, px, y, pWidth, h, leftLimit: MinBarX, orderedStart, drawText: !atEdge);
                if (atEdge) _pageEdgeText.Add(d => DrawLinesOnPage(d, paragraph, px, y, pWidth));
            }
            else if (block is ImageBlock img)
            {
                double imgX = listIndent + img.Indent;
                var (w, _) = BlockImageDims(img); // single source with measure/hit-test (no drift)
                var rect = new Rect(imgX, y, w, h);
                var bmp = ImageToDraw(ds, img, img.RawBytes, img.Image, rect);
                if (bmp != null)
                    DrawPicture(ds, bmp, rect);
                else
                    DrawPlaceholder(ds, rect, "loading image…");
                DrawBlockImageChrome(ds, img, rect);
            }
            else if (block is DividerBlock)
            {
                double ly = y + DividerHeight / 2;
                ds.DrawLine((float)listIndent, (float)ly, (float)Math.Max(listIndent + 1, width - (IsPaged || _printMode ? 20 : 10)), (float)ly, GrayBorderColor, 1f);
            }
            else if (block is TableBlock tb)
            {
                double startX = listIndent + tb.Indent;
                var tl = LayoutTable(tb, startX, y);
                DrawTableBlock(ds, tb, startX, y, tl);
                RecordTopLevelTableRect(tb, y, tl);
                DrawTableSelectionChrome(ds, tb, startX, y, tl);
            }
        }
    }

    // The slice of the document the current walk draws, for the cells of its tables: a table was drawn whole whenever any
    // of it showed, so each caret blink and scroll step redrew all of it — 230 ms a frame at 1,000 rows (measured
    // 2026-12-25), and past LayoutCacheCap cells every one of them was shaped again each time. A cell, or a block in
    // one, outside the slice is stepped over by its height.
    private double _drawTop, _drawBottom;
    private bool OutsideDrawn(double top, double bottom)
        => _page is { } page ? bottom <= page.Top + SliceEdge || top >= page.Bottom - SliceEdge : bottom < _drawTop - 2 || top > _drawBottom + 2;

    // The page being drawn: the part of the document on it, and how far down its cells go (PageList). Null where the
    // document is drawn in one piece, and in a table that stands in a line, which is on that line's page whole.
    private (double Top, double Bottom, double End)? _page;

    private (double Top, double Bottom, double End) PageBounds(int page)
    {
        var breaks = EnsurePageBreaks();
        double top = breaks[page];
        return (top, page + 1 < breaks.Count ? breaks[page + 1] : double.PositiveInfinity, top + PageSliceHeight(breaks, page));
    }

    // Whether a line, a picture or a rule is on the page being drawn: the one its top is on. One taller than a page shows on
    // each page it reaches.
    private bool ItemOnPage(double top, double bottom)
        => _page is not { } page || bottom - top > PaperContentHeight + SliceEdge ? !OutsideDrawn(top, bottom)
            : top >= page.Top - SliceEdge && top < page.Bottom - SliceEdge;

    // The box of a cell as far as it is on the page being drawn. The edges at the ends of the page are drawn, inside them: the
    // clip took half of a line right on them, and a cell that goes on over the page had none there.
    private Rect OnPage(Rect box)
    {
        if (_page is not { } page) return box;
        double top = Math.Max(box.Y, page.Top + 0.5), bottom = Math.Min(box.Bottom, page.End - 0.5);
        return new Rect(box.X, top, box.Width, Math.Max(0, bottom - top));
    }

    // (The last page has no Bottom, but its content box ends all the same.)
    private bool ReachesPastPage(Paragraph p, double y, double h)
        => _page is { } page && ReachesPastItsLines(p) is > 0 and var reach
            && (y - reach < page.Top || y + h + reach > Math.Min(page.Bottom, page.End));

    // A paragraph of a cell. Where only some of its lines are on the page being drawn, what belongs to the others (marks,
    // fills, pictures, their text) is held back: beside a line that goes on below the next page's start they are not one
    // piece of the document.
    private void DrawCellParagraph(CanvasDrawingSession ds, Paragraph p, in CellSlot slot, double leftLimit)
    {
        double px = slot.ParaX, y = slot.Y, width = slot.ParaWidth, h = slot.Height;
        CanvasActiveLayer? onlyThese = null;
        if (_page is { } page && (y < page.Top - SliceEdge || y + h > page.Bottom + SliceEdge))
        {
            double from = double.NaN, to = y, top = y;
            foreach (double b in ParagraphLines(p, width).bottoms)
            {
                if (ItemOnPage(top, y + b)) { if (double.IsNaN(from)) from = top; to = y + b; }
                top = y + b;
            }
            if (double.IsNaN(from)) return;
            const double wide = 100_000; // sideways the page's own clip holds
            onlyThese = ds.CreateLayer(1f, new Rect(-wide, from, 2 * wide, to - from));
        }
        bool atEdge = ReachesPastPage(p, y, h);
        using (onlyThese)
            DrawParagraphContent(ds, p, BuildTextLayout(p, width), px, y, width, h, leftLimit, slot.OrderedStart, drawText: !atEdge);
        if (atEdge) _pageEdgeText.Add(d => DrawLinesOnPage(d, p, px, y, width));
    }

    // The paragraphs at the edges of the page being drawn whose text reaches past its line boxes (spacing under 120 %).
    // The page's content clip ends exactly at the box of its last line, so that line lost its bottom, what was cut showed
    // at the top of the next page when the paragraph went on there, and a page's first line lost what rises above it.
    // Their text is drawn after the walk instead, under the paper's clip and without the lines of the other pages.
    private readonly List<Action<CanvasDrawingSession>> _pageEdgeText = new();

    private void FlushPageEdgeText(CanvasDrawingSession ds, Rect clip, System.Numerics.Matrix3x2 docToPage)
    {
        if (_pageEdgeText.Count == 0) return;
        using (ds.CreateLayer(1f, clip))
        {
            var saved = ds.Transform;
            ds.Transform = docToPage * saved;
            foreach (var draw in _pageEdgeText) draw(ds);
            ds.Transform = saved;
        }
        _pageEdgeText.Clear();
    }

    // Win2D draws a layout whole, so the lines of the other pages are made transparent — in a layout of its own: the
    // cached one is shared by every page and by the hit tests.
    private void DrawLinesOnPage(CanvasDrawingSession ds, Paragraph p, double px, double y, double width)
    {
        var layout = BuildTextLayout(p, width); // asked for again: a page of thousands of cells may have dropped it since
        CanvasTextLayout? own = null;
        try
        {
            int start = 0;
            double top = y;
            foreach (var line in LineMetricsOf(layout, GetParagraphLength(p)))
            {
                double bottom = top + line.Height;
                if (!ItemOnPage(top, bottom) && line.CharacterCount > 0)
                    (own ??= CreateLayout(p, width)).SetColor(start, line.CharacterCount, Colors.Transparent);
                start += line.CharacterCount;
                top = bottom;
            }
            ds.DrawTextLayout(own ?? layout, (float)px, (float)y, EffectiveTextColor);
        }
        finally { own?.Dispose(); }
    }

    private static readonly Color DeskColor = Color.FromArgb(255, 0xDA, 0xDA, 0xDA);
    private static readonly Color PageBorderColor = Color.FromArgb(255, 0xC0, 0xC0, 0xC0);

    // Paged render: stacks white pages on a grey desk and draws each page's content slice via a
    // translate+clip, reusing the continuous walk. Only pages intersecting the invalidated region are
    // walked, each clipped to its own doc range; hit-test geometry records during those walks (doc
    // space — the page translate lives in the transform) and persists until relayout, so no page is
    // ever walked just for geometry.
    // Each page walks only the blocks that overlap its slice by more than SliceEdge: a table, picture or divider that starts
    // at the slice's end belongs to the next page (it moved there whole), and one that ends at the slice's top to the previous
    // one. Walked here, it left its edge as a 1-px line on this page and its selection frame in the room it left (2026-11-08).
    // The walk is block by block, so a paragraph that crosses the break is still drawn (and clipped).
    private const double SliceEdge = 0.5;
    private const double ChromeOutset = 8; // a selection frame and its handles past the object's edge

    private void DrawPagedDocument(CanvasDrawingSession ds, Rect region)
    {
        var breaks = EnsurePageBreaks();
        int pages = breaks.Count;
        double pageContentH = PaperContentHeight;
        double z = EffectiveZoom;
        double rTop = region.Top / z, rBottom = region.Bottom / z; // region in logical view coords

        double deskW = Math.Max(CanvasLogicalWidth, PaperWidth), deskH = pages * (PaperHeight + PageGap) + PageGap;
        ds.FillRectangle(new Rect(0, 0, deskW, deskH), DeskColor);

        for (int i = 0; i < pages; i++)
        {
            double pageTop = PageGap + i * (PaperHeight + PageGap);
            bool pageVisible = pageTop <= rBottom && pageTop + PaperHeight >= rTop;
            if (!pageVisible) continue;

            var pageRect = new Rect(PageDeskX, pageTop, PaperWidth, PaperHeight);
            ds.FillRectangle(pageRect, Colors.White);
            ds.DrawRectangle(pageRect, PageBorderColor, 1f);

            double viewContentLeft = PageDeskX + PagePadLeft;
            double viewContentTop = pageTop + PagePadTop;
            double sliceH = PageSliceHeight(breaks, i);
            // To the edge of the paper: a table a little wider than the text, as Word's are, lost its right border at the margin.
            // To the left as far as a quote's bar stands out of the text.
            var clip = new Rect(PageDeskX + PageClipLeft, viewContentTop, PaperWidth - PageClipLeft, sliceH);
            using (ds.CreateLayer(1f, clip))
            {
                var saved = ds.Transform; // the zoom base; compose so the page translate happens in logical units
                ds.Transform = System.Numerics.Matrix3x2.CreateTranslation(
                    (float)(viewContentLeft - DocContentLeft),
                    (float)(viewContentTop - breaks[i])) * saved; // map this page's doc-top to the content box
                DrawContentWalk(ds, breaks[i] + SliceEdge, breaks[i] + sliceH - SliceEdge, page: i);
                ds.Transform = saved;
            }
            FlushPageEdgeText(ds, new Rect(PageDeskX + PageClipLeft, pageTop, PaperWidth - PageClipLeft, PaperHeight),
                System.Numerics.Matrix3x2.CreateTranslation(
                    (float)(viewContentLeft - DocContentLeft), (float)(viewContentTop - breaks[i])));
            // A selected picture's or table's border lies OUTSIDE it, and one on the content box's edge lost that side
            // to the content clip. Drawn here under the PAPER's clip instead (see FlushOutsideChrome).
            // Clipped to the paper, but only down to a little past this page's slice: below it is the room a moved object
            // left, or the next page's part of a split table.
            if (_outsideChrome.Count > 0)
                using (ds.CreateLayer(1f, new Rect(pageRect.X, pageRect.Y, pageRect.Width,
                           Math.Min(pageRect.Height, viewContentTop + sliceH + ChromeOutset - pageRect.Y))))
                {
                    var saved = ds.Transform;
                    ds.Transform = System.Numerics.Matrix3x2.CreateTranslation(
                        (float)(viewContentLeft - DocContentLeft), (float)(viewContentTop - breaks[i])) * saved;
                    FlushOutsideChrome(ds);
                    ds.Transform = saved;
                }
            DrawPageMarginChrome(ds, pageRect, i, pages);
        }
    }

    private static readonly Color MarginChromeColor = Color.FromArgb(255, 0x80, 0x80, 0x80);

    // Header/footer/page-number drawn in the page's margin bands (outside the content box, so pagination
    // is unaffected). `pageRect` is in view space.
    //
    // A band too thin to hold the line is left empty (upstream user decision, 2026-09-20): centred in a 12 DIP
    // band an 11pt line runs off the paper at one end and over the body text at the other. Skipping keeps the
    // margins EXACTLY what was asked for, which pushing the body down would not.
    private void DrawPageMarginChrome(CanvasDrawingSession ds, Rect pageRect, int pageIndex, int pageCount)
    {
        if (string.IsNullOrEmpty(PageHeader) && string.IsNullOrEmpty(PageFooter) && !ShowPageNumbers) return;
        using var fmt = new CanvasTextFormat
        {
            FontFamily = DefaultFontFamily, FontSize = 11f, WordWrapping = CanvasWordWrapping.NoWrap,
            TrimmingGranularity = CanvasTextTrimmingGranularity.Character, TrimmingSign = CanvasTrimmingSign.Ellipsis,
        };
        double left = pageRect.X + PagePadLeft, room = PaperContentWidth; // of the header and the footer, which ends before the page's number

        void DrawSmall(string text, bool top, bool right)
        {
            double band = top ? PagePadTop : PagePadBottom;
            using var tl = new CanvasTextLayout(ds, text, fmt, (float)Math.Max(1, room), (float)Math.Max(1, band));
            if (tl.LayoutBounds.Height > band) return;
            if (right) room -= tl.LayoutBounds.Width + 12;
            double x = right ? left + PaperContentWidth - tl.LayoutBounds.Width : left;
            double bandCenter = top ? pageRect.Y + band / 2 : pageRect.Bottom - band / 2;
            ds.DrawTextLayout(tl, (float)x, (float)(bandCenter - tl.LayoutBounds.Height / 2), MarginChromeColor);
        }

        if (!string.IsNullOrEmpty(PageHeader)) DrawSmall(PageHeader!, top: true, right: false);
        if (ShowPageNumbers) DrawSmall($"{pageIndex + 1} / {pageCount}", top: false, right: true);
        if (!string.IsNullOrEmpty(PageFooter)) DrawSmall(PageFooter!, top: false, right: false);
    }

    // Draws one marker per hard line (\n) of a list paragraph, right-aligned just left of the text and
    // BASELINE-aligned with that line's text. Top-aligning (the old GetCharacterRegions Y) drifted
    // whenever the text baseline moved inside the line box — custom LineSpacing sets a uniform line with
    // LineSpacingBaseline, so at 200% the bullet floated well above the text it labels.
    private void DrawListMarkers(CanvasDrawingSession ds, Paragraph p, CanvasTextLayout layout, string fullText, double px, double oy, ref int orderedIndex)
    {
        if (fullText.Length == 0)
        {
            // An empty item: on the baseline the first typed character will have. The empty layout is built in the
            // default size, so its line put a 24 pt item's marker a whole line above where the text goes (upstream
            // 1.4.0 audit) — measure a copy holding one character in the empty run's format instead.
            var probe = (Paragraph)p.Clone();
            if (probe.Inlines.FirstOrDefault() is Run pr) pr.Text = "X";
            else probe.Inlines.Add(new Run { Text = "X", Parent = probe });
            using var probeLayout = CreateLayout(probe, layout.RequestedSize.Width, forMeasure: true);
            var probeLines = LineMetricsOf(probeLayout, 1);
            int num = p.ListType == ListKind.Ordered ? ++orderedIndex : 0;
            DrawOneMarker(ds, p, num, px, oy, probeLines.Length > 0 ? probeLines[0].Baseline : double.NaN);
            return;
        }

        var lines = LineMetricsOf(layout, fullText.Length);

        int segStart = 0;
        for (int i = 0; i <= fullText.Length; i++)
        {
            if (i == fullText.Length || fullText[i] == '\n')
            {
                int marker = p.ListType == ListKind.Ordered ? ++orderedIndex : 0;
                // The visual line containing this hard line's first character: its top (accumulated
                // heights) and its baseline (distance from the line top, per DirectWrite).
                double lineTop = 0, lineBaseline = double.NaN;
                int acc = 0; double yAcc = 0;
                for (int li = 0; li < lines.Length; li++)
                {
                    if (segStart < acc + lines[li].CharacterCount || li == lines.Length - 1)
                    {
                        lineTop = yAcc;
                        lineBaseline = lines[li].Baseline;
                        break;
                    }
                    yAcc += lines[li].Height;
                    acc += lines[li].CharacterCount;
                }
                DrawOneMarker(ds, p, marker, px, oy + lineTop, lineBaseline);
                segStart = i + 1;
            }
        }
    }

    private void DrawOneMarker(CanvasDrawingSession ds, Paragraph p, int num, double textLeft, double lineTopY, double lineBaseline)
    {
        string m = ListMarkers.Text(p.ListType, p.ListMarker, num);
        Run? first = null;
        foreach (var inl in p.Inlines) if (inl is Run r) { first = r; break; }
        double size = first is { FontSize: > 0 } ? first.FontSize : DefaultFontSize;
        string family = first != null && !string.IsNullOrEmpty(first.FontFamily) ? first.FontFamily! : DefaultFontFamily;
        var weight = first?.FontWeight ?? FontWeights.Normal;
        // The marker follows the first run, heading or not (a heading's format is on its runs). With no run
        // yet, it takes the heading's preset — the format the first typed character will get.
        if (first == null && p.HeadingLevel is >= 1 and <= 6)
        {
            size = HeadingFontSize(p.HeadingLevel);
            weight = FontWeights.Bold;
        }
        var color = first?.Foreground ?? EffectiveTextColor;

        var ml = GetMarkerLayout(m, family, size, weight); // cached across frames (cache owns/disposes it)
        const double gap = 6;
        double mw = ml.LayoutBounds.Width;
        // Baseline-align: the marker's own baseline sits on the text line's baseline. Where the line's is not to be had,
        // under AOT in a line with a tall picture, as if the line were no higher than the marker.
        if (double.IsNaN(lineBaseline)) lineBaseline = PtToPx(size) * NaturalLineFactor * BaselineFraction;
        double y = lineTopY + lineBaseline - MarkerBaseline(size);
        ds.DrawTextLayout(ml, (float)(textLeft - gap - mw), (float)y, color);
    }

    // List markers repeat heavily and change rarely; caching their small layouts across frames avoids
    // allocating a CanvasTextFormat + CanvasTextLayout per marker per draw pass (a measurable cost when
    // scrolling long lists). Keyed by text + face; disposed with the main layout cache.
    private readonly Dictionary<(string text, string family, double sizePt, ushort weight), CanvasTextLayout> _markerLayouts = new();

    private CanvasTextLayout GetMarkerLayout(string m, string family, double sizePt, Windows.UI.Text.FontWeight weight)
    {
        var key = (m, family, sizePt, weight.Weight);
        if (_markerLayouts.TryGetValue(key, out var cached)) return cached;
        if (_markerLayouts.Count > 256) ClearMarkerLayouts(); // tiny working set; clear-all is fine
        using var fmt = new CanvasTextFormat { FontFamily = family, FontSize = (float)PtToPx(sizePt), FontWeight = weight, WordWrapping = CanvasWordWrapping.NoWrap };
        // With a baseline of its own saying: asked for a font's, Win2D does not answer under AOT (RichEditor.LineMetrics.cs), and
        // the markers stood at the top of their lines there.
        var layout = new CanvasTextLayout(CanvasDevice.GetSharedDevice(), m, fmt, 1000f, 0f)
        {
            LineSpacingMode = CanvasLineSpacingMode.Uniform,
            LineSpacing = LayoutDip(MarkerBaseline(sizePt) * 1.5),
            LineSpacingBaseline = LayoutDip(MarkerBaseline(sizePt)),
        };
        _markerLayouts[key] = layout;
        return layout;
    }

    // How far below the top of its layout a marker stands.
    private static double MarkerBaseline(double sizePt) => PtToPx(sizePt) * 1.5;

    private void ClearMarkerLayouts()
    {
        foreach (var l in _markerLayouts.Values) l.Dispose();
        _markerLayouts.Clear();
    }

    // Paints each atomic inline (image or table) over the U+FFFC slot the layout reserved (the spacer
    // object only sized it). Drawing happens here, after the text layout, so a cached layout never holds
    // a stale drawing session.
    private void DrawInlineObjects(CanvasDrawingSession ds, Paragraph p, CanvasTextLayout layout, double px, double oy)
    {
        using var pin = new LayoutPin(this); // `layout` (host) is used across DrawNestedTable's cell builds
        int off = 0;
        foreach (var inl in p.Inlines)
        {
            // GetCharacterRegions can throw (a transient device/layout race, an out-of-range slot during
            // a resize storm); every OTHER caller wraps it in a try/catch, but this one didn't — and
            // OnRegionsInvalidated only rescues E_INVALIDARG, so any other HResult here killed the app.
            try
            {
                if (inl is InlineImage ii)
                {
                    var regions = layout.GetCharacterRegions(off, 1);
                    if (regions.Length > 0)
                    {
                        var lb = regions[0].LayoutBounds;
                        double w = Math.Max(8, ii.Width > 0 ? ii.Width : 16);
                        double h = Math.Max(8, ii.Height > 0 ? ii.Height : 16);
                        var rect = new Rect(px + lb.X, oy + lb.Bottom - h, w, h);
                        var bmp = ImageToDraw(ds, ii, ii.RawBytes, ii.Image, rect);
                        if (bmp != null) DrawPicture(ds, bmp, rect);
                        else DrawPlaceholder(ds, rect, "");
                        TrackInlineImage(ds, p, ii, rect);
                    }
                }
                else if (inl is InlineTable it)
                {
                    var regions = layout.GetCharacterRegions(off, 1);
                    if (regions.Length > 0)
                    {
                        var lb = regions[0].LayoutBounds;
                        if (ItemOnPage(oy + lb.Y, oy + lb.Bottom)) DrawInlineTable(ds, it.Table, px + lb.X, oy + lb.Y, lb.Height);
                        TrackInlineTable(ds, p, it, new Rect(px + lb.X, oy + lb.Y, lb.Width, lb.Height));
                    }
                }
            }
            catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
            off += InlineLen(inl);
        }
    }

    // It is on the page of its line, all of it, though the page may end beside it above its foot (PageList).
    private void DrawInlineTable(CanvasDrawingSession ds, TableBlock table, double x, double y, double height)
    {
        var drawn = (_page, _drawTop, _drawBottom);
        if (_page != null && height <= PaperContentHeight) (_page, _drawTop, _drawBottom) = (null, double.NegativeInfinity, double.PositiveInfinity);
        try { DrawNestedTable(ds, table, x, y); }
        finally { (_page, _drawTop, _drawBottom) = drawn; }
    }

    // Fills the highlight (run background) color behind each run that has one (CanvasTextLayout has no
    // per-range background, so it's painted manually from the character regions, under the text).
    private void DrawRunBackgrounds(CanvasDrawingSession ds, Paragraph p, CanvasTextLayout layout, double px, double oy)
    {
        int off = 0;
        foreach (var inl in p.Inlines)
        {
            int len = InlineLen(inl);
            if (inl is Run r && r.Background is { } bg && len > 0)
            {
                try
                {
                    foreach (var reg in layout.GetCharacterRegions(off, len))
                    {
                        var lb = reg.LayoutBounds;
                        ds.FillRectangle(new Rect(px + lb.X, oy + lb.Y, lb.Width, lb.Height), bg);
                    }
                }
                catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
            }
            off += len;
        }
    }

    // Highlight-all overlay for the active find query (browser-style): every occurrence in a drawn
    // paragraph is tinted amber; the (stronger, blue) selection highlight paints the current match on
    // top. Only runs while a find UI is open (FindHighlightQuery non-null), so the per-paragraph
    // IndexOf scan costs nothing in normal editing.
    private static readonly Color FindMatchFill = Color.FromArgb(70, 255, 190, 0);

    private void DrawFindHighlights(CanvasDrawingSession ds, Paragraph p, CanvasTextLayout layout, double px, double oy)
    {
        if (_printMode || FindHighlightQuery is not { } query) return;
        string q = Searched(query);
        var cmp = FindHighlightMatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        string text = Searched(BuildPlain(p));

        // The CURRENT match is already marked by the selection, so it must not be tinted as well: amber
        // over the translucent selection blue blends into a muddy low-contrast fill and the user loses
        // track of which match the caret is on. Highlight-all marks the OTHER matches (browser / VS Code
        // behaviour). Same "the selection IS a match" test as GetFindMatchPosition.
        int selStart = -1;
        if (_selStart.Paragraph != null && ReferenceEquals(_selStart.Paragraph, p)
            && ReferenceEquals(_selEnd.Paragraph, p))
        {
            int a = Math.Min(_selStart.Offset, _selEnd.Offset);
            int b = Math.Max(_selStart.Offset, _selEnd.Offset);
            if (b - a == q.Length) selStart = a;
        }

        int from = 0;
        while (from <= text.Length)
        {
            int idx = IndexOfWhole(text, q, from, cmp);
            if (idx < 0) break;
            if (idx != selStart)
            {
                try
                {
                    foreach (var r in layout.GetCharacterRegions(idx, q.Length))
                    {
                        var lb = r.LayoutBounds;
                        ds.FillRectangle(new Rect(px + lb.X, oy + lb.Y, lb.Width, lb.Height), FindMatchFill);
                    }
                }
                catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
            }
            from = idx + q.Length; // the matches the counter counts (GetFindMatchPosition)
        }
    }

    // Grey preview caret at the pending drop position while dragging selected text or an object (see
    // RichEditor.DragText.cs / RichEditor.DragBlock.cs).
    private void DrawDropPreview(CanvasDrawingSession ds, Paragraph p, CanvasTextLayout layout, double px, double oy)
    {
        if (_printMode || !DropPreviewActive || _dropPreview is not { } dp || !ReferenceEquals(dp.Paragraph, p)) return;
        var (cx, cy, ch, _, _) = CaretInLayout(layout, p, dp.Offset, dp.AtLineEnd);
        float x = (float)(px + cx), top = (float)(oy + cy);
        ds.DrawLine(x, top, x, (float)(oy + cy + ch), GrayBorderColor, 2f);
        // Ctrl at the release makes it a copy: a "+" beside the caret says so before the release does.
        if (Ctrl)
        {
            ds.DrawLine(x + 4, top + 4, x + 12, top + 4, GrayBorderColor, 2f);
            ds.DrawLine(x + 8, top, x + 8, top + 8, GrayBorderColor, 2f);
        }
    }

    private void DrawPlaceholder(CanvasDrawingSession ds, Rect rect, string label)
    {
        ds.FillRectangle(rect, PlaceholderFill);
        ds.DrawRectangle(rect, PlaceholderBorder, 1f);
        if (!string.IsNullOrEmpty(label) && rect.Width > 40 && rect.Height > 14)
            ds.DrawText(label, (float)(rect.X + 6), (float)(rect.Y + 4), GrayBorderColor);
    }
}
