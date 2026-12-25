using System;
using Windows.Foundation;
using Windows.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml.Input;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using WinUIRichEditor.Documents;

namespace WinUIRichEditor.Controls;

// Two-step table insert: the grid picker (toolbar/context menu) chooses rows × columns, then this "draw
// table" mode lets the user drag from the caret to set the table's width and height. The table inserts at
// the caret (rows×cols stay fixed by the pick); a plain click with no drag uses the default size. The
// rubber-band is anchored at the caret and shows the picked grid sized by the drag.
public partial class RichEditor
{
    private (int rows, int cols)? _pendingTableDraw;
    private Point? _tableDrawStart;   // doc space — where the drag began (the caret moves there)
    private Point? _tableDrawCurrent; // doc space — follows the pointer

    /// <summary>Arms "draw table" mode with the picked <paramref name="rows"/>×<paramref name="cols"/>: the
    /// next drag from the caret sets the table's width/height (a click with no drag uses the default size).</summary>
    internal void BeginTableDraw(int rows, int cols)
    {
        if (IsReadOnly || !AllowTables || rows < 1 || cols < 1) return;
        _pendingTableDraw = (rows, cols);
        _tableDrawStart = null;
        _tableDrawCurrent = null;
        SetCursorShape(InputSystemCursorShape.Cross);
    }

    // Also run when the document is replaced (a file opened, an undo/redo swap — the pick belonged to the
    // document being left, and the first click in the new one inserted a table into a file just opened) and
    // when the pointer capture is lost mid-drag (a lost capture is not a release). Measured 2026-09-19.
    private void CancelTableDraw()
    {
        if (_pendingTableDraw == null) return;
        _pendingTableDraw = null;
        _tableDrawStart = null;
        _tableDrawCurrent = null;
        SetCursorShape(InputSystemCursorShape.IBeam);
        InvalidateCanvas();
    }

    private Point ClampDocPoint(Point p)
        => new(Math.Clamp(p.X, 0, Math.Max(0, _layoutWidth)), Math.Clamp(p.Y, 0, Math.Max(0, _measuredHeight)));

    // Pointer hooks, called from the main handlers. Return true when draw mode consumed the event.
    private bool TableDrawPointerPressed(Point docPt, PointerStep s)
    {
        if (!TableDrawPressAt(docPt)) return false;
        s.Capture.Capture();
        return true;
    }

    /// <summary>The draw-mode press minus its pointer capture, so a test can drive it.</summary>
    internal bool TableDrawPressAt(Point docPt)
    {
        if (_pendingTableDraw == null) return false;
        // Anchor where the drag begins, and move the caret there: the table lands under the pointer, as on the Avalonia
        // control (2026-11-08). It was anchored at the caret, wherever that happened to be. The dragged opposite corner sets
        // the size; the caret's cell (now the pressed one) bounds its width (TableDrawRoom). Pressed below the last line, the
        // point is clamped to the content's bottom — where the table goes.
        var at = ClampDocPoint(docPt);
        if (GetPositionFromPoint(at) is { } pos) { _caret = pos; CollapseSelectionToCaret(); }
        ClearObjectSelection(); // an insert goes after a selected object, not where the table was drawn
        _tableDrawStart = at;
        _tableDrawCurrent = at;
        InvalidateCanvas();
        return true;
    }

    // The widest table the caret's container can hold: the content box of the cell the caret is in (at any
    // depth), else the page. The drag is clamped to the DOCUMENT, so drawn from a cell a wide drag made a nested
    // table wider than the cell holding it — 600px in a 200px cell, drawn over its neighbours (measured
    // 2026-09-19; the column drag had the same defect, see EnclosingContentWidth).
    private double TableDrawRoom()
    {
        if (_caret.Paragraph is { } p && FindCell(p) is { } loc)
        {
            var (ar, ac) = loc.tb.AnchorOf(loc.r, loc.c);
            var (cs, _) = loc.tb.SpanOf(ar, ac);
            double w = 0;
            for (int c = ac; c < ac + cs; c++) w += c < loc.tb.ColumnWidths.Count ? loc.tb.ColumnWidths[c] : 100;
            return Math.Max(20, w - 2 * CellPad);
        }
        return Math.Max(20, _layoutWidth - 20);
    }

    // The widths of a web table are those of the page it came from, and a browser narrows it to its window: pasted as it was, it
    // ran past the edge of the text, where nothing scrolls to it. A file that is opened keeps what it says, and so does RTF.
    private FlowDocument FitWebTables(FlowDocument pasted)
    {
        if (_layoutWidth > 60 || (_caret.Paragraph is { } p && FindCell(p) != null)) TableBlock.Fit(pasted.Blocks, TableDrawRoom());
        return pasted;
    }

    // The rectangle a drag has drawn, no wider than the table can be — what the preview shows is what inserts.
    private Rect DrawnTableRect(Point start, Point end)
    {
        double left = Math.Min(start.X, end.X), width = Math.Min(Math.Abs(end.X - start.X), TableDrawRoom());
        if (end.X < start.X) left = start.X - width; // dragged leftwards: keep the edge under the pointer's side
        return new Rect(left, Math.Min(start.Y, end.Y), width, Math.Abs(end.Y - start.Y));
    }

    private bool TableDrawPointerMoved(Point docPt)
    {
        if (_pendingTableDraw == null) return false; // not armed
        // The far corner may go below the content (a table drawn at the end of a document), only not above or left of it.
        // It was clamped to the content's height too, so at the end of a document no drag could make a table taller.
        if (_tableDrawStart != null) { _tableDrawCurrent = new Point(Math.Clamp(docPt.X, 0, Math.Max(0, _layoutWidth)), Math.Max(0, docPt.Y)); InvalidateCanvas(); }
        return true; // consume all moves while armed (keep the cross cursor, skip hover/selection)
    }

    private bool TableDrawPointerReleased(PointerStep s)
    {
        if (_pendingTableDraw == null || _tableDrawStart == null) return false;
        // Insert BEFORE releasing the capture: ReleasePointerCapture raises PointerCaptureLost synchronously, and
        // that (EndPointerDrags) abandons a draw still in progress — releasing first cancelled every draw right
        // before it could insert (live check 2026-09-19: no drag inserted anything). The column drag has the same
        // order for the same reason (EndColumnResize).
        bool inserted = TableDrawReleaseAt();
        s.Capture.Release();
        return inserted;
    }

    /// <summary>The draw-mode release minus its pointer release, so a test can drive it.</summary>
    internal bool TableDrawReleaseAt()
    {
        if (_pendingTableDraw is not { } pd || _tableDrawStart is not { } start) return false;
        var rect = DrawnTableRect(start, _tableDrawCurrent ?? start);
        _pendingTableDraw = null;
        _tableDrawStart = null;
        _tableDrawCurrent = null;
        SetCursorShape(InputSystemCursorShape.IBeam);
        // Insert at the caret — placed where the drag began (TableDrawPressAt).
        if (rect.Width >= 20 && rect.Height >= 16) InsertTableDrawn(pd.rows, pd.cols, rect.Width, rect.Height);
        else InsertTable(pd.rows, pd.cols); // click with no real drag -> the picked default size
        return true;
    }

    // Inserts a block table (at the caret) sized to the drawn rectangle: equal columns across totalWidth,
    // equal minimum row heights across totalHeight.
    private void InsertTableDrawn(int rows, int cols, double totalWidth, double totalHeight)
    {
        if (Document == null || IsReadOnly || !AllowTables || !CaretCanHostBlock) return;
        if (_caret.Paragraph is { } cp && TableNesting.DepthAt(cp) >= TableNesting.Max) return;
        PushUndo(null);
        var tb = new TableBlock(rows, cols);
        double w = Math.Max(20, totalWidth / cols);
        for (int c = 0; c < tb.ColumnWidths.Count; c++) tb.ColumnWidths[c] = w;
        double rh = Math.Max(16, totalHeight / rows);
        tb.RowHeights.Clear();
        for (int r = 0; r < rows; r++) tb.RowHeights.Add(rh);
        InsertBlockAtCaret(tb);
        AfterEdit();
    }

    private static readonly Color RubberFill = Color.FromArgb(40, 0, 120, 215);
    private static readonly Color RubberStroke = Color.FromArgb(220, 0, 120, 215);
    private static readonly Color RubberGrid = Color.FromArgb(140, 0, 120, 215);
    private static readonly CanvasTextFormat RubberLabel = new() { FontSize = 12, WordWrapping = CanvasWordWrapping.NoWrap };

    // Draws the draw-table rubber-band + picked-grid preview (document space; the session carries the zoom).
    private void DrawTableDrawRubberBand(CanvasDrawingSession ds)
    {
        if (_pendingTableDraw is not { } pd || _tableDrawStart is not { } s || _tableDrawCurrent is not { } c) return;
        // In page view the content is drawn page by page, each translated onto its paper (DrawPagedDocument), and this overlay
        // was drawn untranslated — off by the desk and margin offset, while the table still landed under the pointer
        // (2026-11-08). Translate it as the page the drag began on is; the session's own transform carries the zoom.
        var saved = ds.Transform;
        if (PagedChrome)
        {
            var v = DocToView(s);
            double z = EffectiveZoom;
            ds.Transform = System.Numerics.Matrix3x2.CreateTranslation((float)(v.X / z - s.X), (float)(v.Y / z - s.Y)) * saved;
        }
        try { DrawRubberBand(ds, pd, s, c); }
        finally { ds.Transform = saved; }
    }

    private void DrawRubberBand(CanvasDrawingSession ds, (int rows, int cols) pd, Point s, Point c)
    {
        var rect = DrawnTableRect(s, c);
        ds.FillRectangle(rect, RubberFill);
        using var dash = new CanvasStrokeStyle { DashStyle = CanvasDashStyle.Dash };
        ds.DrawRectangle(rect, RubberStroke, 1.5f, dash);

        if (rect.Width >= 20 && rect.Height >= 16)
        {
            for (int col = 1; col < pd.cols; col++)
            {
                float x = (float)(rect.X + rect.Width * col / pd.cols);
                ds.DrawLine(x, (float)rect.Y, x, (float)(rect.Y + rect.Height), RubberGrid, 1f);
            }
            for (int row = 1; row < pd.rows; row++)
            {
                float y = (float)(rect.Y + rect.Height * row / pd.rows);
                ds.DrawLine((float)rect.X, y, (float)(rect.X + rect.Width), y, RubberGrid, 1f);
            }
        }
        ds.DrawText($"{pd.rows} × {pd.cols}", (float)(c.X + 8), (float)(c.Y + 4), RubberStroke, RubberLabel);
    }
}
