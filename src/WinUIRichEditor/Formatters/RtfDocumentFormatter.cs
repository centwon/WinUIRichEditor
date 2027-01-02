using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Windows.UI;
using Windows.UI.Text;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using TabAlignment = WinUIRichEditor.Documents.TabAlignment; // not Microsoft.UI.Text's
using TabLeader = WinUIRichEditor.Documents.TabLeader;

namespace WinUIRichEditor.Formatters;

/// <summary>
/// Parses a practical subset of RTF — the "Rich Text Format" both Word and the Korean HWP put on
/// the clipboard — into a <see cref="FlowDocument"/>: paragraphs, bold/italic/underline/strike,
/// font size, foreground colour, embedded images (<c>\pict</c> PNG/JPEG, bytes carried inline), and
/// tables (<c>\trowd</c>…<c>\cell</c>…<c>\row</c>) including merged cells, per-cell shading and
/// tables nested in a cell. Zero external dependencies beyond a code-page provider for CJK text
/// (<c>\'hh</c> bytes are decoded with the document's <c>\ansicpg</c>).
/// <para>A horizontal merge is written GEOMETRICALLY — the merged span is one cell whose <c>\cellx</c>
/// sits at its right edge — because HWP dissolves the flag form (<c>\clmgf</c>/<c>\clmrg</c>) that Word
/// also accepts. Reading handles both. Vertical merge has no geometric encoding and keeps the flags.</para>
/// <para>Known loss: a table whose every row is merged identically reads
/// back as one wide column, because nothing in the file then reveals the underlying grid.</para>
/// <para>RTF has no inline table, so an <see cref="InlineTable"/> is written as a block-level table that
/// splits its host paragraph — other applications see exactly that. Our own ignorable
/// <c>{\*\arinline}</c> marker rides along so this reader puts it back on the text line.</para>
/// <para>A heading is its outline level (<c>\outlinelevel</c>), as in Word's files. A quote has no RTF of its own: it goes
/// out as a left border, with an ignorable <c>{\*\arquote}</c> that this reader knows it by.</para>
/// </summary>
public static class RtfDocumentFormatter
{
    // The left gutter a list item at this nesting level gets, in twips. One place, because the writer adds
    // it to \li and the reader subtracts the same amount back out — if these two ever disagree, a list
    // item's indent grows or shrinks on every save.
    internal static int ListGutterTwips(int level) => 720 * (Math.Clamp(level, 0, 8) + 1);

    // Marker style <-> wire code, spelled out in BOTH directions on purpose: a cast would tie the RTF we
    // write to the enum's declaration order, so inserting a style would silently change the format.
    internal static int MarkerCode(ListMarkerStyle s) => s switch
    {
        ListMarkerStyle.Disc => 1,
        ListMarkerStyle.Circle => 2,
        ListMarkerStyle.Square => 3,
        ListMarkerStyle.Dash => 4,
        ListMarkerStyle.Decimal => 5,
        ListMarkerStyle.DecimalParen => 6,
        ListMarkerStyle.LowerAlpha => 7,
        ListMarkerStyle.UpperAlpha => 8,
        ListMarkerStyle.LowerRoman => 9,
        _ => 0,
    };

    internal static ListMarkerStyle MarkerFromCode(int c) => c switch
    {
        1 => ListMarkerStyle.Disc,
        2 => ListMarkerStyle.Circle,
        3 => ListMarkerStyle.Square,
        4 => ListMarkerStyle.Dash,
        5 => ListMarkerStyle.Decimal,
        6 => ListMarkerStyle.DecimalParen,
        7 => ListMarkerStyle.LowerAlpha,
        8 => ListMarkerStyle.UpperAlpha,
        9 => ListMarkerStyle.LowerRoman,
        _ => ListMarkerStyle.Default,
    };

    static RtfDocumentFormatter()
    {
        // CP949 (Korean), Shift-JIS, GB2312 etc. aren't in .NET's default set ??register them so
        // \'hh runs from HWP/Word decode correctly.
        try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
    }

    /// <summary>True if <paramref name="text"/> starts with the RTF signature.</summary>
    public static bool LooksLikeRtf(string? text)
        => text != null && text.TrimStart().StartsWith(@"{\rtf", StringComparison.Ordinal);

    /// <summary>Parses an RTF string into a <see cref="FlowDocument"/> (empty document on failure).
    /// <para>Failure is indistinguishable from a genuinely empty document here. Callers that would
    /// REPLACE open content with the result — loading a file, not pasting a fragment — must use
    /// <see cref="TryParse"/> instead, or a damaged file silently blanks the document and the next
    /// save writes that blank over the original.</para></summary>
    public static FlowDocument Parse(string rtf)
    {
        // Deliberately NOT TryParse: this path is for pasting a fragment, where whatever was readable is
        // better than nothing, and a truncated clipboard flavour should still contribute its text. The
        // strictness that protects an open document belongs only to TryParse.
        try { return RunNormalizer.Compact(new RtfParser(rtf).Run()); }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); return new FlowDocument(); }
    }

    /// <summary>Parses an RTF string, reporting whether it succeeded. Returns <see langword="false"/>
    /// only when the RTF is damaged badly enough to abort the parse; a well-formed but empty document
    /// is a success. On failure <paramref name="document"/> is an empty document (matching
    /// <see cref="Parse"/>) and <paramref name="error"/> describes the fault.
    /// <para>This is the safe entry point for anything that replaces open content — it is the RTF
    /// counterpart of the exception <c>DocumentSerializer.Deserialize</c> throws for damaged JSON.
    /// A parse that aborts part-way reports failure rather than returning what it had read so far:
    /// truncated content that LOOKS like a document is the outcome most likely to be saved over the
    /// original by a host that cannot tell it is incomplete.</para></summary>
    public static bool TryParse(string rtf, out FlowDocument document, out string? error)
    {
        try
        {
            var parser = new RtfParser(rtf);
            var parsed = RunNormalizer.Compact(parser.Run());
            // Truncation is the common damage — a half-copied file, a cut-short download — and it does
            // not throw: the reader just runs out of input and finalizes what it has. That looked like a
            // clean parse of a SHORTER document, so LoadRtf replaced the open one with it and the next
            // save wrote the shorter version over the original. Unclosed groups are the giveaway.
            if (parser.UnclosedGroups > 0)
            {
                document = new FlowDocument();
                error = $"The RTF ends inside {parser.UnclosedGroups} unclosed group(s); the file is truncated.";
                return false;
            }
            document = parsed;
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            // Also reported to RichEditorDiagnostics: Parse() discards `error`, so without this a paste
            // that fell back to plain text would be invisible to a host watching only the fault channel.
            RichEditorDiagnostics.Report(ex);
            document = new FlowDocument();
            error = $"{ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }

    /// <summary>Serializes a <see cref="FlowDocument"/> to an RTF string (the inverse of <see cref="Parse"/>):
    /// paragraphs, runs (bold/italic/underline/strike, size, colour, font family), alignment, indent and margins,
    /// headings, quotes, lists (as literal markers), tables with their row heights, and embedded PNG/JPEG images.</summary>
    public static string Write(FlowDocument document) => new RtfWriter().Build(document);
}

// One pass over the RTF char stream. Group state is pushed on '{' and popped on '}', so nested
// formatting restores correctly. Normal text is buffered as bytes and decoded with the document code
// page so multi-byte CJK characters come out whole.
internal sealed class RtfParser
{
    private readonly string _s;
    private int _i;

    private enum Dest { Normal, Skip, ColorTable, Pict, FontTable, FieldInst, PageChrome, ListText, NestProps, ListTable, LevelText, ListOverrides, ShapeName, ShapeValue, ColumnWidths }

    private struct State
    {
        public bool Bold, Italic, Underline, Strike;
        public double FontSize;   // points; 0 = use the run default
        public int Color;         // index into _colors; -1 = default (black)
        public int Highlight;     // index into _colors (\highlightN); -1 = none
        public int Shade;         // index into _colors (\chcbpatN, the fill Word writes for any other colour); -1 = none
        public int Pattern, PatternColor; // \chshdngN: N/100 percent of \chcfpatN over the shade
        public bool Hidden, Deleted; // \v (hidden text), \deleted (a tracked deletion): not part of the text
        public int Font;          // index into _fontNames (\fN); -1 = default font
        public string? LinkUrl;   // hyperlink applied to runs inside a \fldrslt group; null = none
        public bool LinkUnmarked; // that link has no underline of its own
        public Dest Dest;
        public bool InChrome;     // inside a \header or \footer group, whatever the destination here
        public bool BodyShape;    // inside a shape of the body: not a header's, nor a comment's
        public bool BoxTextOnly;  // inside a text box with no table, so with none in the boxes it holds either
        public int ShapeFrom;     // _shapeContents where the shape (or group of shapes) around this began
        public bool InTable;      // \intbl: the paragraph is a cell's, whether or not a \trowd came first
        public int UnicodeSkip;   // chars to swallow after a \uN (set by \ucN)
        public ParaFormat? Para;  // the paragraph's formatting where the group opened (see CloseGroupFormat) …
        public int Taken;         // … and how many paragraphs had ended by then
    }

    // What \pard resets, as it was at one place in the file …
    private readonly record struct ParaValues(TextAlignment Align, double Indent, Color? Fill, double Spacing, double Height,
        double Top, double Bottom, double Right, bool Quote, int Heading, ListKind List, ListMarkerStyle Marker, int Level,
        int SlTwips, bool SlMult, int Ilvl, int Ls, int Style, bool Tight, int Li, TabWord[]? Tabs);
    // … and the one object every group that opened there holds.
    private sealed class ParaFormat(ParaValues values) { public readonly ParaValues Values = values; }

    private ParaFormat? _lastFormat;
    private int _taken; // paragraphs ended so far
    private int _style; // \sN
    private bool _tight; // \contextualspace

    private void OpenGroup()
    {
        _st.Para = null;
        if (_st.Dest == Dest.Normal)
        {
            var now = new ParaValues(_para.TextAlignment, _para.Indent, _para.Background, _para.LineSpacing, _para.LineHeight,
                _para.MarginTop, _para.MarginBottom, _para.MarginRight, _para.IsQuote, _para.HeadingLevel,
                _para.ListType, _para.ListMarker, _para.ListLevel, _slTwips, _slMult, _ilvl, _ls, _style, _tight, _liTwips, _tabs);
            // One object for all the groups of a paragraph: a file may be nothing but opening braces. (And none made only
            // to be looked at: Word puts every run in a group, and each made one to find it was the last one again.)
            if (_lastFormat is not { } last || !last.Values.Equals(now)) _lastFormat = new ParaFormat(now);
            _st.Para = _lastFormat;
            _st.Taken = _taken;
        }
        _stack.Push(_st);
    }

    // A paragraph's formatting ends with the group it was given in, as Word reads it: "{\pard\qc Title\par}Body\par" has a
    // centred title and a plain body. One that goes on past the group keeps what it was given there, which Word drops too,
    // but not the line spacing: that is Hangul's (see the writer's PlanSpacing). (_st is the state the group opened with.)
    private void CloseGroupFormat()
    {
        if (_st.Para is not { } format) return;
        ref readonly ParaValues f = ref format.Values; // not a copy: it is twenty-one values, and most groups end without needing one
        if (_st.Taken == _taken)
        {
            if (_slTwips == 0) return; // none was given, or {\*\arsl} took it away
            (_para.LineSpacing, _para.LineHeight, _slTwips, _slMult) = (f.Spacing, f.Height, f.SlTwips, f.SlMult);
            return;
        }
        if (_para.Inlines.Count > 0 && OnlyClosingBracesFollow()) return;
        (_para.TextAlignment, _para.Indent, _para.Background) = (f.Align, f.Indent, f.Fill);
        (_para.LineSpacing, _para.LineHeight) = (f.Spacing, f.Height);
        (_para.MarginTop, _para.MarginBottom, _para.MarginRight) = (f.Top, f.Bottom, f.Right);
        (_para.IsQuote, _para.HeadingLevel) = (f.Quote, f.Heading);
        (_para.ListType, _para.ListMarker, _para.ListLevel) = (f.List, f.Marker, f.Level);
        (_slTwips, _slMult, _ilvl, _ls, _style, _tight) = (f.SlTwips, f.SlMult, f.Ilvl, f.Ls, f.Style, f.Tight);
        (_liTwips, _tabs) = (f.Li, f.Tabs);
        _listCarried = f.List != ListKind.None;
    }

    // A file may end inside its last paragraph, and that one in the group it began in ("{\pard\tx1440 a\par b}}", in files
    // WPTools wrote: AvaloniaRichEditor#132): the braces that close the file are not the end of its format, which Word takes them for.
    // Asked at the '}' of a group; one answer holds for all the braces that were looked at, however many there are.
    private int _closersTo; // from the brace asked about last up to here there are only closing braces and line ends …
    private bool _closersEndFile; // … which close the file (a note: its group), or the input ends with them

    private bool OnlyClosingBracesFollow()
    {
        if (_i < _closersTo) return _closersEndFile;
        int open = _stack.Count;
        for (_closersTo = _i + 1; open > 0 && _closersTo < _s.Length && _s[_closersTo] is '}' or '\r' or '\n'; _closersTo++)
            if (_s[_closersTo] == '}') open--;
        return _closersEndFile = open == 0 || _closersTo >= _s.Length;
    }

    // Tab stops (\tx), as the file has them: from the margin, while the model measures from the text start, which is known
    // when the paragraph ends (its \li, and whether it is a list item). The array is replaced, never written to: a group
    // keeps the one it opened with. \tq* and \tl* say how the next \tx is.
    private readonly record struct TabWord(int Twips, TabAlignment Align, TabLeader Leader);
    private TabWord[]? _tabs;
    private int _liTwips;
    private TabAlignment _tabAlign;
    private TabLeader _tabLeader;
    private (TabWord[]? Tabs, int Li, bool List) _stopsOf; // what _stops was worked out from: the paragraphs that follow share it
    private TabStop[] _stops = [];

    private void AddTabStop(int twips)
    {
        if (_tabs is not { Length: >= TabStop.MaxPerParagraph })
            _tabs = [.. _tabs ?? [], new TabWord(twips, _tabAlign, _tabLeader)];
        (_tabAlign, _tabLeader) = (default, default);
    }

    // A stop left of the text start can never be reached and is not the model's. One AT it is the hanging indent's, and in a
    // list item (this writer's, Word's) it is what holds the text beside the marker: not the author's.
    private void ApplyTabStops(Paragraph p)
    {
        if (_tabs == null) return;
        var key = (_tabs, _liTwips, p.IsListItem);
        if (key != _stopsOf)
        {
            _stopsOf = key;
            _stops = TabStop.Normalize(_tabs.Where(t => !p.IsListItem || t.Twips > _liTwips)
                .Select(t => new TabStop(((long)t.Twips - _liTwips) / 15.0, t.Align, t.Leader)));
        }
        p.SharedTabStops = _stops;
    }

    // \contextualspace: no space between paragraphs of one style, which is how Word's lists stand close together while
    // every item has the space after it that the last one shows.
    private readonly Dictionary<Paragraph, (int Style, bool Tight)> _styleOf = new();
    private bool _anyTight;

    private void CloseUp(System.Collections.Generic.IList<Block> blocks)
    {
        Paragraph? above = null;
        foreach (var b in blocks)
        {
            if (b is TableBlock tb)
                foreach (var (_, _, cell) in tb.LogicalCells()) CloseUp(cell.Blocks);
            var p = b as Paragraph;
            if (above != null && p != null)
            {
                _styleOf.TryGetValue(above, out var a);
                _styleOf.TryGetValue(p, out var c);
                if (a.Style == c.Style)
                {
                    if (a.Tight) above.MarginBottom = 0;
                    if (c.Tight) p.MarginTop = 0;
                }
            }
            above = p;
        }
    }

    private State _st = new() { Color = -1, Highlight = -1, Shade = -1, Font = -1, UnicodeSkip = 1 };
    private readonly Stack<State> _stack = new();

    // Its headings carry their look on their runs, as the file says it (HtmlDocumentFormatter.Finish): made over by the
    // editor, one the author had un-bolded was bold again.
    private readonly FlowDocument _doc = new() { HeadingFormatsApplied = true };
    private Paragraph _para = new();
    private readonly StringBuilder _run = new();

    private readonly List<byte> _bytes = new();
    private int _codepage = 1252;
    private Encoding? _enc;
    private Encoding Enc => _enc ??= GetEncoding(_codepage);

    private readonly List<Color> _colors = new();
    private int _ctR, _ctG, _ctB;
    private bool _ctHasColor;

    // \fonttbl: font index -> family name (so \fN runs keep their font — HWP/Word paste otherwise loses
    // every font family), plus per-font \fcharset code pages so CJK bytes (both font NAMES like
    // "맑은 고딕" and run text) decode with the right encoding even when \ansicpg says otherwise.
    private readonly Dictionary<int, string> _fontNames = new();
    private readonly Dictionary<int, int> _fontCodePages = new();
    private readonly Dictionary<int, Encoding> _encCache = new();
    private int _ftblIndex = -1;                      // the \fN entry currently being read
    private readonly List<byte> _ftblBytes = new();   // pending name bytes (code-page text / \'hh)
    private readonly StringBuilder _ftblName = new();

    // \field: the \fldinst instruction is collected here; a HYPERLINK target parsed from it becomes the
    // LinkUrl of the following \fldrslt group's runs (so Word/HWP/own-writer links round-trip).
    private readonly StringBuilder _fldInst = new();
    private string? _pendingFieldUrl;

    private System.IO.MemoryStream _pict = new();  // the picture's bytes, read from its hex as it goes by
    private int _pictNibble = -1;                  // the first digit of a byte still waiting for its second
    private string? _pictMime;
    private int _nextPictKind; // {\*\arpicinl} = 1, {\*\arpicblk} = 2, none = 0 (decide by size)
    private int _pictWTwips, _pictHTwips;
    private int _pictScaleX = 100, _pictScaleY = 100;
    // The shape being read: its rectangle (left, top, right, bottom, twips), the property whose value is next, and whether
    // it gave a picture.
    private int[] _shapeRect = new int[4];
    private readonly StringBuilder _shapeProperty = new();
    private bool _pictInShape;
    private int _shapeContents; // pictures and pieces of text the document's shapes gave so far

    // \sl / \slmult state (line spacing; see Apply's "sl"/"slmult" cases).
    private int _slTwips;
    private bool _slMult;
    private bool _hangul; // \kis94, in the first line of what Hangul writes and of nothing else

    private void ApplyLineSpacingWords()
    {
        if (_slTwips == 0) { _para.LineSpacing = double.NaN; _para.LineHeight = double.NaN; return; }
        // \slmult is Word's multiple of the natural line (≈1.2 × the size); LineSpacing is HWP's ratio of
        // the size, so ratio = N/240 × 1.2 = N/200 (the writer's inverse). Hangul writes its own percent there, a whole one.
        if (_slMult) { _para.LineSpacing = _hangul ? Math.Round(_slTwips / 2.4) / 100 : _slTwips / 200.0; _para.LineHeight = double.NaN; }
        // In double: Math.Abs(int.MinValue) throws, and one \sl-2147483648 emptied the whole document (2026-11-08).
        else { _para.LineHeight = Math.Abs((double)_slTwips) / 15.0; _para.LineSpacing = double.NaN; } // "at least" ≈ exact
    }

    // A cell is a TableCell, not just its paragraph: Word writes a table inside a cell as nested rows,
    // and those become real nested tables (which the model has supported since the cell became a block
    // container). Intra-cell \par still becomes a newline within the cell's paragraph.
    private List<List<TableCell>>? _tableRows;
    private List<TableCell>? _curRow;
    private List<int> _curCellx = new();
    private List<int>? _tableCellx;
    private List<List<int>>? _tableRowCellx;
    private int _curRowLeft, _nestRowLeft;       // \trleft: where the row begins, which its \cellx are not counted from
    private int _curRowHeight, _nestRowHeight;   // \trrh: at least so high, or (negative) exactly
    private List<int>? _tableRowLeft, _tableRowHeight;
    private bool _rowDefined;                    // _curCellx and _curCellDefs are a finished row's; see EndRow

    // Nested tables, keyed by RTF nesting depth (\itap): 2 = a table inside a cell, 3 = one deeper, and
    // so on. _nestRows[d] holds the finished rows at that depth and _nestRow[d] the row being filled;
    // both are consumed when the cell one level up closes. Depth comes from \itap, which is how Word
    // tells the levels apart — every \nestcell looks the same otherwise.
    private readonly Dictionary<int, List<List<TableCell>>> _nestRows = new();
    private readonly Dictionary<int, List<TableCell>> _nestRow = new();
    // Those rows' definitions, from {\*\nesttableprops}: the \cellx boundaries and cell flags of each finished row.
    private readonly Dictionary<int, List<(List<int> Cellx, List<CellDef> Defs, int Left, int Height)>> _nestDefs = new();
    private List<int> _nestCellx = new();
    private List<CellDef> _nestCellDefs = new();
    private int _itap = 1;
    // Paragraphs already closed in the cell being filled, keyed by the depth that cell belongs to: text
    // that preceded a nested table stays with ITS cell instead of being taken by the deeper one.
    private readonly Dictionary<int, List<Block>> _cellPending = new();

    // Merge flags per cell definition (\clmgf/\clmrg horizontal, \clvmgf/\clvmrg vertical). Flags
    // precede their \cellx in the row definition; FinalizeTable turns them back into col/row spans.
    // Shading is a \colortbl index (0 = none), resolved to a colour in FinalizeTable — the colour table
    // is fully read by then, and a row definition can precede it in pathological input.
    private struct CellDef { public bool HFirst, HCont, VFirst, VCont; public CellVerticalAlignment VAlign; public int Shading; }
    private CellDef _pendingCellDef;
    private List<CellDef> _curCellDefs = new();
    private List<List<CellDef>>? _tableRowDefs;

    // Set by our own {\*\arinlineN} marker: the next top-level table was an InlineTable and belongs back
    // on a paragraph's text line.
    private bool _nextTableInline;
    // N = 1 when the table OPENS its host paragraph — nothing preceded it, so the writer emitted no \par
    // (that \par would render as a blank line above the table) and there is no closed host paragraph to
    // reuse. Reattaching to the PREVIOUS paragraph in that case merges two paragraphs and swallows the
    // earlier one — and "a paragraph holding nothing but the table" is the ordinary shape of an inline
    // table, so this is the common case, not an edge one.
    private bool _inlineTableOpensHost;

    public RtfParser(string s) => (_s, _outer) = (s, this);

    // Footnotes and endnotes (1.5.0). The model has none, and the note's text ran into the sentence it hangs from, whose
    // paragraph took the note's alignment and indent too. A note is read by a parser of its own, on the same input from
    // the same place, so nothing it says reaches the paragraph, cell or table around it; its blocks go to the end of the
    // document. \chftn, the number Word works out, is "[1]" in the text and at the note.
    //
    // A text box anchored in a cell is read so too: its paragraphs and tables are its own, and read in the cell's place they
    // ended the cell's paragraph, gave it their format and took the row apart. Its blocks go to the cell (AddBoxes).
    // One of the body with a table in it as well: the text in front of the box was read into the table's first cell, and its
    // rows into the table that stood before the paragraph.
    private readonly RtfParser? _noteOf;
    private readonly RtfParser _outer; // the note or body a box is in, however deep; itself in any other
    private readonly int _boxDepth;
    private const int MaxBoxDepth = 8; // one more round of recursion each; deeper ones are read as part of the box they are in
    private bool _boxRead;
    private List<Block>? _boxes;   // boxes of the paragraph being read, which come after it
    private readonly List<Block> _notes = new();
    private int _noteNumber;       // body: the last number given; note: its own, 0 until it asks for one
    private bool _noteMarkPending; // body: a number was written and its note has not come yet

    private RtfParser(RtfParser body, bool box)
    {
        (_noteOf, _outer, _boxDepth) = box ? (body._noteOf, body._outer, body._boxDepth + 1) : (body._outer, this, 0);
        (_s, _i, _st) = (body._s, body._i, body._st);
        _st.Dest = Dest.Normal;
        _st.LinkUrl = null;
        _st.InTable = false;
        _st.Para = null; // the body's: the note's last paragraph took it when the group closed
        (_fontNames, _fontCodePages, _encCache) = (body._fontNames, body._fontCodePages, body._encCache);
        (_colors, _codepage, _defaultFont) = (body._colors, body._codepage, body._defaultFont);
        (_lists, _listOfLs, _cellBudget) = (body._lists, body._listOfLs, body._cellBudget);
        _hangul = body._hangul; // how its line spacing reads
        _stack.Push(_st); // the note's own group: its closing brace ends this parser
    }

    private void ReadNote()
    {
        FlushRun();
        _outer._notes.AddRange(ReadApart(box: false));
        _outer._noteMarkPending = false;
    }

    // What the group being read holds, by a parser of its own; nothing when that is no text at all.
    private IList<Block> ReadApart(bool box)
    {
        var inner = new RtfParser(this, box);
        var blocks = inner.Run().Blocks;
        _i = inner.UnclosedGroups > 0 ? inner._i : inner._i - 1; // the group's '}' closes it here as well
        _st.Dest = Dest.Skip;
        return blocks.Any(b => b is not Paragraph p || p.Inlines.Any(i => i is not Run { Text: "" or null })) ? blocks : [];
    }

    // In front of the paragraph it hangs from when that has nothing yet, where Word anchors most; else after it.
    private void ReadBoxApart()
    {
        FlushRun();
        var blocks = ReadApart(box: true);
        if (blocks.Count == 0) return;
        _shapeContents++;
        _boxRead = true;
        (_boxes ??= new List<Block>()).AddRange(blocks);
        if (_para.Inlines.Count > 0) return;
        if (InCell) { AddToCell(null); return; }
        FinalizeTable();
        AddBoxes(_doc.Blocks);
    }

    // Whether a cell ends in the group being read.
    private bool GroupHasCell()
    {
        for (int i = _i, depth = 1; i < _s.Length && depth > 0; i++)
            if (_s[i] == '{') depth++;
            else if (_s[i] == '}') depth--;
            else if (_s[i] == '\\' && string.CompareOrdinal(_s, ++i, "cell", 0, 4) == 0 && (i + 4 >= _s.Length || !char.IsAsciiLetter(_s[i + 4]))) return true;
        return false;
    }

    private void AddBoxes(IList<Block> to)
    {
        if (_boxes == null) return;
        foreach (var b in _boxes) to.Add(b);
        _boxes = null;
    }

    private void AddToBody(Paragraph para)
    {
        _doc.Blocks.Add(para);
        AddBoxes(_doc.Blocks);
    }

    private void NoteMark()
    {
        if (_st.Dest != Dest.Normal || _st.Hidden || _st.Deleted) return;
        var at = _outer;
        if (_noteOf is not { } body) { at._noteNumber++; at._noteMarkPending = true; }
        else if (at._noteNumber == 0) at._noteNumber = body._noteMarkPending ? body._noteNumber : ++body._noteNumber;
        foreach (char ch in "[" + at._noteNumber.ToString(CultureInfo.InvariantCulture) + "]") AppendChar(ch);
    }

    public FlowDocument Run()
    {
        while (_i < _s.Length)
        {
            char c = _s[_i];
            // Commit the text collected so far BEFORE descending into a group. A group can switch to a
            // destination we skip ({\*\nesttableprops …}, bookmarks, fields — all normal in Word output),
            // and the closing brace's FlushRun then runs with that destination still active and throws the
            // pending run away. Word documents lost the text preceding any such group.
            // A header's text too: "Report {\*\bkmkstart m}2026" came in as "2026" (upstream round 37).
            if (c == '{') { if (_st.Dest is Dest.Normal or Dest.PageChrome) FlushRun(); OpenGroup(); _i++; }
            else if (c == '}')
            {
                if (_st.Dest == Dest.Pict) FinalizePict();
                else if (_st.Dest == Dest.FieldInst)
                {
                    // Word splits the instruction over groups of its own ({HYPERLINK }{"http://…"}): it is whole when the
                    // group that began it closes. Read at each, the address stood without its keyword and the link was lost.
                    FlushFieldInstBytes();
                    if (_stack.Count <= _fldInstDepth) FinalizeFieldInst();
                }
                else if (_st.Dest == Dest.PageChrome && _stack.Count == _chromeDepth) FinalizePageChrome();
                else if (_st.Dest == Dest.ListText)
                {
                    FlushListTextBytes();
                    if (_stack.Count == _listTextDepth) { _listText = _listTextChars.ToString(); _listTextOld = false; }
                }
                else if (_st.Dest == Dest.LevelText && _stack.Count == _levelTextDepth) FinalizeLevelText();
                else if (_st.Dest == Dest.ColumnWidths) _exactWidths[_itap] = _widthText.ToString();
                else { FlushRun(); if (_symbol != null) TakeSymbol(); }
                bool closedRoot = _stack.Count == 1;
                // The root's end is not the end of a paragraph's format: the last one may have no mark of its own.
                if (_stack.Count > 0) { _st = _stack.Pop(); if (!closedRoot) CloseGroupFormat(); }
                _i++;
                // The document ends with its root group: RTF ignores whatever follows. .NET's clipboard puts a NUL
                // there, which was read as text, and a paste gained a paragraph holding one invisible U+0000.
                if (closedRoot) break;
            }
            else if (c == '\\') ReadControl();
            else if (c == '\r' || c == '\n') _i++;
            else if (_st.Dest == Dest.ColorTable && c == ';') { CloseColorEntry(); _i++; }
            else if (_st.Dest == Dest.Pict) ReadPictHex();
            else if (_st.Dest == Dest.FontTable) { FontTableChar(c); _i++; }
            else if (_st.Dest == Dest.FieldInst) { FieldInstChar(c); _i++; }
            else if (_st.Dest == Dest.ShapeName) { _shapeProperty.Append(c); _i++; }
            else if (_st.Dest == Dest.ColumnWidths) { _widthText.Append(c); _i++; }
            // Page chrome collects plain characters too — its text is ordinary text, just bound for the
            // header/footer band instead of the body. AppendByte itself gates on the destination.
            else { if (_st.Dest is Dest.Normal or Dest.PageChrome or Dest.ListText or Dest.LevelText) AppendByte(c); _i++; }
        }
        if (_curRow is { Count: 0 }) _curRow = null; else EndRow(); // a row that had no cell yet is not one
        FlushRun();
        FinalizeTable();
        if (_para.Inlines.Count > 0) AddToBody(TakeParagraph());
        AddBoxes(_doc.Blocks);
        if (_anyTight) CloseUp(_doc.Blocks);
        foreach (var n in _notes) _doc.Blocks.Add(n);
        if (_boxRead) TableNesting.Flatten(_doc.Blocks, TableNesting.Max); // a box's tables are counted from the box
        if (_doc.Blocks.Count == 0) _doc.Blocks.Add(new Paragraph());
        // RTF is brace-balanced, so groups still open here mean the input ENDED early. Nothing above
        // notices: the loop simply runs out of characters and every partial structure is finalized as
        // though it had been closed properly, which is why a truncated file used to look like a clean
        // parse. See TryParse — a truncated file must not be allowed to replace an open document.
        UnclosedGroups = _stack.Count;
        return _doc;
    }

    /// How many groups were still open when the input ran out. Non-zero means truncated.
    public int UnclosedGroups { get; private set; }

    // ---- control word / symbol ----

    private void ReadControl()
    {
        _i++; // past '\'
        if (_i >= _s.Length) return;
        char c = _s[_i];

        if (c == '\'') { ReadHexChar(); return; }
        // ASCII letters and digits only, here and below: "\par한글" is \par and two letters of text. Taken for one word, it
        // was an unknown one, and the text and the paragraph's end were both gone.
        if (!char.IsAsciiLetter(c))
        {
            _i++;
            // A backslash before a line break is \par (what TextEdit and Cocoa write for every paragraph).
            if (c is '\r' or '\n')
            {
                if (c == '\r' && _i < _s.Length && _s[_i] == '\n') _i++;
                Apply("par", null);
                return;
            }
            // AppendByte keeps these to body and header/footer text: gated on the body alone, a header written as
            // "Report \{draft\}" read back as "Report draft", and Word's non-breaking hyphen "e\_mail" came in as "email".
            // (Upstream code review, 2026-11-01.)
            // A link address is written through the same escaping, so its `\` and braces belong to the instruction.
            if ((c == '\\' || c == '{' || c == '}') && _st.Dest == Dest.FieldInst) FieldInstChar(c);
            else if ((c == '\\' || c == '{' || c == '}') && _st.Dest == Dest.FontTable) FontTableChar(c); // a font's name as well
            else if (c == '\\' || c == '{' || c == '}') AppendByte(c);
            // The space no line ends at stays one, as \u160 and \'a0 did: "10\~000" could part at the line's end, and a
            // saved one was gone from the file (user decision 2026-12-25). In a list's marker it is only the gap after it.
            else if (c == '~') AppendChar('\u00A0');
            else if (c == '_') AppendByte('\u2011');
            if (c == '*') _st.Dest = Dest.Skip;
            return;
        }

        int start = _i;
        while (_i < _s.Length && char.IsAsciiLetter(_s[_i])) _i++;
        string word = _s.Substring(start, _i - start);
        int? param = null;
        // A control word's parameter is an optional '-' followed by DIGITS, and NEITHER half of that may
        // abort the parse. The token loop has no per-word recovery, so anything thrown here costs every
        // character after it.
        //
        // 1. A '-' with no digit after it is not a parameter at all — the control word ends there and the
        //    '-' is literal text. Consuming it produced the substring "-", and int.Parse("-") threw:
        //    `{\rtf1\ansi\fs-x hello}` — brace-balanced, complete, and read by Word as `\fs` followed by
        //    the text "-x hello" — came back as an EMPTY document. (Upstream still consumes the '-' here,
        //    so the character silently disappears from its output: a backport candidate.)
        // 2. Digits too long for an int are treated as ABSENT, which every keyword already handles. The
        //    spec caps parameters at 32 bits, so nothing valid is lost — `\cellx99999999999` is simply a
        //    malformed token, and a malformed TOKEN is not a damaged DOCUMENT. This repo used to throw
        //    here on purpose, to give TryParse/LoadRtf a damage signal, and that was inconsistent with
        //    (1): it refused to open a complete, readable file over one out-of-range number. Real damage
        //    is truncation, and UnclosedGroups still catches that. Converged with the upstream peer,
        //    whose reasoning this is.
        bool hasParam = _i < _s.Length &&
            (char.IsAsciiDigit(_s[_i]) || (_s[_i] == '-' && _i + 1 < _s.Length && char.IsAsciiDigit(_s[_i + 1])));
        if (hasParam)
        {
            int ns = _i;
            if (_s[_i] == '-') _i++;
            while (_i < _s.Length && char.IsAsciiDigit(_s[_i])) _i++;
            if (int.TryParse(_s.AsSpan(ns, _i - ns), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                param = parsed;
        }
        if (_i < _s.Length && _s[_i] == ' ') _i++;

        Apply(word, param);
    }

    private void ReadHexChar()
    {
        _i++; // past '\''
        if (_i + 1 >= _s.Length) return;
        string hex = _s.Substring(_i, 2);
        _i += 2;
        if (!byte.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b)) return;
        // Header/footer text too: a Word/HWP header in code-page bytes (\'b0\'a1…) came in empty.
        if (_st.Dest is Dest.Normal or Dest.PageChrome) _bytes.Add(b);
        else if (_st.Dest == Dest.FieldInst) _fldBytes.Add(b); // a link address with Korean in it lost those (upstream round 37)
        else if (_st.Dest == Dest.ListText) _listTextBytes.Add(b);
        else if (_st.Dest == Dest.LevelText) _levelText.Append((char)b);
        else if (_st.Dest == Dest.FontTable) _ftblBytes.Add(b); // CJK font names arrive as \'hh bytes
    }

    private void Apply(string w, int? p)
    {
        switch (w)
        {
            case "chftn": NoteMark(); break;
            // LibreOffice writes {\*\footnote …}. One inside a note is not RTF: its text stays the note's.
            case "footnote":
                if (_noteOf != null) { if (_stack.Peek().Dest == Dest.Normal) _st.Dest = Dest.Normal; }
                else if (_st.Hidden || _st.Deleted) _st.Dest = Dest.Skip;
                else if (_st.Dest == Dest.Normal || (_st.Dest == Dest.Skip && _stack.Count > 0 && _stack.Peek().Dest == Dest.Normal)) ReadNote();
                break;

            case "ansicpg": _codepage = p ?? 1252; _enc = null; break;
            case "mac": _codepage = 10000; _enc = null; break;
            case "kis": _hangul = p == 94; break;
            case "deff": _defaultFont = p ?? -1; break;
            // N bytes as they are, not RTF: read as RTF, a picture's could close groups and cut the document short.
            case "bin": if (p is > 0) SkipBinary(p.Value); break;

            case "b": SetBold(p != 0); break;
            case "i": SetItalic(p != 0); break;
            // The model has one underline, so every kind of it is that; the others came in as none (upstream round 37).
            case "ul": case "ulw": case "uldb": case "uld": case "uldash": case "uldashd": case "uldashdd": case "ulldash":
            case "ulth": case "ulthd": case "ulthdash": case "ulthdashd": case "ulthdashdd": case "ulthldash":
            case "ulwave": case "ulhwave": case "ululdbwave":
                SetUnderline(p != 0); break;
            case "ulnone": SetUnderline(false); break;
            case "strike": case "striked": SetStrike(p != 0); break;
            case "fs": FlushRun(); _st.FontSize = (p ?? 24) / 2.0; break;
            case "cf": FlushRun(); _st.Color = p ?? -1; break;
            case "highlight": FlushRun(); _st.Highlight = p ?? -1; break;
            case "chcbpat": FlushRun(); _st.Shade = p ?? -1; break;
            case "chshdng": FlushRun(); _st.Pattern = p ?? 0; break;
            case "chcfpat": FlushRun(); _st.PatternColor = p ?? 0; break;
            // Text Word does not show: it came in as body text, pastes included.
            case "v": FlushRun(); _st.Hidden = p != 0; break;
            case "deleted": FlushRun(); _st.Deleted = p != 0; break;
            // Index and contents entries: marks in the text whose own text is for the index.
            case "xe": case "tc": case "tcn": FlushRun(); _st.Dest = Dest.Skip; break;
            case "plain": FlushRun(); if (_st.Dest == Dest.FieldInst) FlushFieldInstBytes(); _st.Bold = _st.Italic = _st.Underline = _st.Strike = false; _st.FontSize = 0; _st.Color = -1; _st.Highlight = -1; _st.Shade = -1; _st.Pattern = _st.PatternColor = 0; _st.Hidden = _st.Deleted = false; _st.Font = -1; break;

            // \fN: inside \fonttbl it BEGINS a font definition; in body text it selects that font for
            // the following run. Pending bytes flush first so they decode with the PREVIOUS font's charset.
            case "f":
                if (_st.Dest == Dest.FontTable) { CommitFontEntry(); _ftblIndex = p ?? 0; }
                // A header's and a list marker's too: it says how their bytes read.
                else if (_st.Dest is Dest.Normal or Dest.PageChrome) { FlushRun(); _st.Font = p ?? -1; }
                else if (_st.Dest == Dest.ListText) { FlushListTextBytes(); _st.Font = p ?? -1; }
                else if (_st.Dest == Dest.FieldInst) { FlushFieldInstBytes(); _st.Font = p ?? -1; } // and a link address's
                break;
            case "fcharset":
                if (_st.Dest == Dest.FontTable && _ftblIndex >= 0 && CharsetCodePage(p ?? -1) is { } fcp)
                    _fontCodePages[_ftblIndex] = fcp;
                break;
            case "cpg":
                if (_st.Dest == Dest.FontTable && _ftblIndex >= 0 && p is > 0) _fontCodePages[_ftblIndex] = p.Value;
                break;

            case "par": case "sect":
                _skipMarkerText = false;
                if (w == "sect" && _st.Dest == Dest.Normal) _sectionEnded = true;
                // Inside a header/footer a \par separates lines of a band this model stores as ONE line —
                // it must not reach EndParagraph, which would append a paragraph to the DOCUMENT.
                if (_st.Dest == Dest.PageChrome) { FlushRun(); _chromeText.Append(' '); break; }
                // A paragraph mark deleted under Track Changes (or hidden) ends nothing: what follows is the same paragraph,
                // with the format and the marker of the next mark, if a \pard says it has any of its own.
                if (_st.Dest == Dest.Normal && (_st.Hidden || _st.Deleted))
                {
                    FlushRun();
                    _markSkipped = true;
                    _listTextOld = _listText != null;
                    _listCarried = _para.ListType != ListKind.None;
                    break;
                }
                // Nor does one inside any other skipped group (a {\*\foo \par} or a picture's): it ended a body
                // paragraph that was still being written (upstream #117).
                if (_st.Dest == Dest.Normal) EndParagraph();
                break;
            // The model has no page break. The text before one and after it are two lines at the least: they ran together.
            case "page": case "column":
                if (_st.Dest != Dest.Normal || _st.Hidden || _st.Deleted) break;
                FlushRun();
                if (_para.Inlines.Count > 0) EndParagraph();
                break;
            case "line":
                if (_st.Dest == Dest.Normal) _bytes.Add(10);
                else if (_st.Dest == Dest.PageChrome) AppendChar(' '); // one line, as at a \par above
                break;
            // A \tab also TERMINATES a list marker's text (see armkb/armkn): that one is structure, so it
            // is consumed rather than emitted. Every other \tab is a real tab.
            case "tab":
                if (_skipMarkerText) { _skipMarkerText = false; break; }
                if (_st.Dest == Dest.Normal) _bytes.Add(9);
                else if (_st.Dest == Dest.PageChrome) AppendChar(' '); // Word's left, centre and right parts ran together
                break;
            // \pard resets paragraph formatting; alignment/indent/spacing control words follow it.
            case "pard":
                // Only the body's: a \pard inside a header/footer or skipped group reset the body paragraph being
                // written (upstream #115).
                if (_st.Dest != Dest.Normal) break;
                _skipMarkerText = false; // a marker's text never spans a paragraph reset
                _para.TextAlignment = TextAlignment.Left; _para.Indent = 0; _para.Background = null;
                _para.MarginTop = _para.MarginBottom = _para.MarginRight = 0; _para.IsQuote = false; _para.HeadingLevel = 0;
                _para.LineSpacing = double.NaN; _para.LineHeight = double.NaN;
                _slTwips = 0; _slMult = false; _ilvl = 0; _ls = 0; _style = 0; _tight = false;
                _liTwips = 0; _tabs = null; (_tabAlign, _tabLeader) = (default, default);
                if (_listCarried) ClearListFormat(); // the paragraph before's; a \pn already read for this one stays
                if (_listTextOld) { _listText = null; _listTextOld = false; } // likewise
                _paraBottomBorder = false; // a border is paragraph formatting, so the reset clears it
                _st.InTable = false;
                SetItap(1); // \itap is a paragraph property, so a reset drops back to the body level
                break;
            // A horizontal rule has no control word of its own in RTF; Word — and our writer — spell it
            // as an empty paragraph carrying a bottom border. Only the writer's half of that existed, so
            // every divider came back as a blank line and was gone for good after one save/load.
            case "brdrb": if (_st.Dest == Dest.Normal && _curRow == null) _paraBottomBorder = true; break;
            // The body's only, as \pard: a centred header centred the document's first paragraph.
            case "ql": if (_st.Dest == Dest.Normal) _para.TextAlignment = TextAlignment.Left; break;
            case "qc": if (_st.Dest == Dest.Normal) _para.TextAlignment = TextAlignment.Center; break;
            case "qr": if (_st.Dest == Dest.Normal) _para.TextAlignment = TextAlignment.Right; break;
            case "qj": if (_st.Dest == Dest.Normal) _para.TextAlignment = TextAlignment.Justify; break;
            case "li": if (_st.Dest == Dest.Normal) { _liTwips = Math.Max(0, p ?? 0); _para.Indent = _liTwips / 15.0; } break; // twips -> px
            case "tx": if (_st.Dest == Dest.Normal) AddTabStop(p ?? 0); break;
            case "tqc": if (_st.Dest == Dest.Normal) _tabAlign = TabAlignment.Center; break;
            case "tqr": if (_st.Dest == Dest.Normal) _tabAlign = TabAlignment.Right; break;
            case "tqdec": if (_st.Dest == Dest.Normal) _tabAlign = TabAlignment.Decimal; break;
            case "tldot": case "tlmdot": if (_st.Dest == Dest.Normal) _tabLeader = TabLeader.Dot; break;
            case "tlhyph": if (_st.Dest == Dest.Normal) _tabLeader = TabLeader.Hyphen; break;
            case "tlul": case "tlth": if (_st.Dest == Dest.Normal) _tabLeader = TabLeader.Underline; break;
            case "deftab": if (_st.Dest == Dest.Normal && p > 0) _doc.DefaultTabStop = p.Value / 15.0; break;
            case "ri": if (_st.Dest == Dest.Normal) _para.MarginRight = Math.Max(0, (p ?? 0) / 15.0); break;
            case "sb": if (_st.Dest == Dest.Normal) _para.MarginTop = Math.Max(0, (p ?? 0) / 15.0); break;
            case "sa": if (_st.Dest == Dest.Normal) _para.MarginBottom = Math.Max(0, (p ?? 0) / 15.0); break;
            case "s": if (_st.Dest == Dest.Normal) _style = p ?? 0; break; // only to tell one from another (CloseUp)
            case "contextualspace": if (_st.Dest == Dest.Normal) _tight = p != 0; break;
            // What makes a paragraph a heading, in Word's file too (its style is in the stylesheet, which is not read).
            // Counted from 0; 9 is body text, and a level past h6 is none this model has.
            case "outlinelevel": if (_st.Dest == Dest.Normal) _para.HeadingLevel = p is >= 0 and <= 5 ? p.Value + 1 : 0; break;
            // Ours: a quote. The bar beside it goes out as a left border, which in another file is no quote.
            case "arquote": if (_stack.Count > 0 && _stack.Peek().Dest == Dest.Normal) _para.IsQuote = true; break;

            // Line spacing: \slN (+\slmult1 = proportional, N/240 lines; \slmult0 = absolute twips,
            // negative meaning "exactly"). The two words arrive in either order, so both re-apply.
            case "sl": if (_st.Dest == Dest.Normal) { _slTwips = p ?? 0; ApplyLineSpacingWords(); } break;
            case "slmult": if (_st.Dest == Dest.Normal) { _slMult = (p ?? 0) != 0; ApplyLineSpacingWords(); } break;

            // Structure control words act only in the body. Word puts a nested table's row definition in
            // {\*\nesttableprops \trowd …\cellx…\nestrow} — an ignorable group we skip — and acting on it
            // restarted the row we were building, discarding the parent cell's accumulated text.
            case "trowd":
                if (_st.Dest == Dest.Normal) StartRow();
                else if (_st.Dest == Dest.NestProps) { _nestCellx = new(); _nestCellDefs = new(); _pendingCellDef = default; _nestRowLeft = _nestRowHeight = 0; }
                break;
            case "trleft":
                if (_st.Dest == Dest.Normal) _curRowLeft = p ?? 0;
                else if (_st.Dest == Dest.NestProps) _nestRowLeft = p ?? 0;
                break;
            case "trrh":
                if (_st.Dest == Dest.Normal) _curRowHeight = p ?? 0;
                else if (_st.Dest == Dest.NestProps) _nestRowHeight = p ?? 0;
                break;
            // A nested table's row definition: its widths, merges and shading are read, and nothing else in the group is.
            case "nesttableprops": if (_stack.Count > 0 && _stack.Peek().Dest == Dest.Normal) _st.Dest = Dest.NestProps; break;
            case "cell": if (_st.Dest == Dest.Normal) EndCell(); break;
            case "row": if (_st.Dest == Dest.Normal) EndRow(); break;
            case "intbl": if (_st.Dest == Dest.Normal) _st.InTable = true; break;
            case "cellx":
                if (_st.Dest == Dest.Normal)
                {
                    if (_rowDefined) NewRowDefinition(); // a definition of its own, for all that no \trowd says so
                    _curCellx.Add(p ?? 0);
                    _curCellDefs.Add(_pendingCellDef);
                    _pendingCellDef = default;
                }
                else if (_st.Dest == Dest.NestProps)
                {
                    _nestCellx.Add(p ?? 0);
                    _nestCellDefs.Add(_pendingCellDef);
                    _pendingCellDef = default;
                }
                break;

            case "clmgf": _pendingCellDef.HFirst = true; break;
            case "clmrg": _pendingCellDef.HCont = true; break;
            case "clvmgf": _pendingCellDef.VFirst = true; break;
            case "clvmrg": _pendingCellDef.VCont = true; break;
            case "clvertalt": _pendingCellDef.VAlign = CellVerticalAlignment.Top; break;
            case "clvertalc": _pendingCellDef.VAlign = CellVerticalAlignment.Center; break;
            case "clvertalb": _pendingCellDef.VAlign = CellVerticalAlignment.Bottom; break;
            // The writer has always been able to emit cell shading and Word/HWP honour it, but the reader
            // skipped it — so a cell background exported and reloaded through our OWN format came back
            // colourless.
            case "clcbpat": _pendingCellDef.Shading = p ?? 0; break;
            // Paragraph shading — the counterpart of \clcbpat for a paragraph rather than a cell. Word
            // writes it too, so this also reads a shaded paragraph pasted IN from Word.
            // Indexed exactly like \clcbpat above: _colors is already RTF-indexed (entry 0 is the
            // colour table's leading ';' = "default"), so the index is used as-is, and A == 0 means
            // that default rather than a real colour.
            case "cbpat":
                if (_st.Dest == Dest.Normal && p is { } shade && shade > 0 && shade < _colors.Count && _colors[shade].A != 0)
                    _para.Background = _colors[shade];
                break;

            // A table inside a cell: the model nests, and the writer emits these, so they come back as a
            // real nested TableBlock in the parent cell rather than flattened tab/newline text.
            case "itap": if (_st.Dest == Dest.Normal) SetItap(p ?? 1); break;
            case "nestcell": if (_st.Dest == Dest.Normal) EndNestedCell(); break;
            case "nestrow": EndNestedRow(); break; // see EndNestedRow: intentionally not destination-gated
            // The fallback copy of a nested table, for readers that can't nest. We flatten instead, so
            // skip it — otherwise its \par landed as a stray line break in the parent cell and its text
            // arrived twice.
            case "nonesttables": _st.Dest = Dest.Skip; break;
            // Our own inline-table marker (see the InlineTable branch in WriteParagraph). It arrives as
            // {\*\arinline}, so \* has already switched this group to Skip — the group is empty and only
            // the flag matters. A parser field rather than pushed/popped group state, because the marker
            // group CLOSES before the table it describes begins.
            // A table still pending ends here: unread until then, two tables side by side on one line came back as one. The
            // paragraph that table left open is this table's host too, whatever the marker says (it was written as if the
            // line were empty after a table).
            case "arinline":
                bool opens = (p ?? 0) != 0;
                if (_curRow == null && _tableRows != null)
                {
                    FinalizeTable();
                    if (_para.Inlines.Count > 0) { AddToBody(TakeParagraph()); opens = false; }
                }
                _nextTableInline = true; _inlineTableOpensHost = opens;
                break;
            // Ours as well: the widths of the table this cell is in, exactly (see WithExactWidths).
            case "arcw":
                if (_st.Dest == Dest.Skip && _stack.Count > 0 && _stack.Peek().Dest == Dest.Normal) { _st.Dest = Dest.ColumnWidths; _widthText.Clear(); }
                break;

            // ...but not inside a header/footer, whose text box is not body text (upstream #115), or in a comment.
            case "shptxt":
                if (!_st.BodyShape) break;
                if (_boxDepth < MaxBoxDepth && (InCell || (!_st.BoxTextOnly && GroupHasCell()))) { ReadBoxApart(); break; }
                _st.Dest = Dest.Normal;
                _st.BoxTextOnly = true; // or too deep to ask again
                break;
            // A shape's properties: {\sp{\sn name}{\sv value}}. A picture the text flows around is a shape whose "pib" is the
            // picture, drawn over the shape's rectangle; every other property is skipped (so was that one: upstream round 37).
            case "shp":
                _shapeRect = new int[4];
                _st.ShapeFrom = _shapeContents;
                if (_st.Dest == Dest.Normal) _st.BodyShape = true;
                break;
            case "shpleft": _shapeRect[0] = p ?? 0; break;
            case "shptop": _shapeRect[1] = p ?? 0; break;
            case "shpright": _shapeRect[2] = p ?? 0; break;
            case "shpbottom": _shapeRect[3] = p ?? 0; break;
            case "shpgrp": // the rectangle is the group's, not each picture's
                _shapeRect = new int[4];
                _st.ShapeFrom = _shapeContents;
                if (_st.Dest == Dest.Normal) _st.BodyShape = true;
                break;
            case "sp": _st.Dest = Dest.Skip; break;
            case "sn": _st.Dest = Dest.ShapeName; _shapeProperty.Clear(); break;
            case "sv": _st.Dest = Dest.ShapeValue; break;
            // The same shape again for a reader that knows no shapes: read only when nothing came of the shape itself. A shape
            // it holds in turn is not one of the body then: a text box inside a text box was read here once more.
            case "shprslt":
                if (_shapeContents > _st.ShapeFrom) { _st.Dest = Dest.Skip; _st.BodyShape = false; }
                break;

            // \field {\*\fldinst HYPERLINK "url"}{\fldrslt text}: read the instruction (overriding the
            // \* skip, like \shppict) and hand the parsed URL to the result group's runs.
            case "field": _pendingFieldUrl = null; _pageField = false; break;
            case "arnoul": MarkLink(); break; // ours: the \ul that follows is the link's look, not the run's own
            case "fldinst": _st.Dest = Dest.FieldInst; _fldInst.Clear(); _fldBytes.Clear(); _fldInstDepth = _stack.Count; break;
            case "fldrslt":
                if (_pageField && _st.Dest == Dest.PageChrome) { _st.Dest = Dest.Skip; break; } // one page's number
                // The result group already reads as its field does — only the link is added. Switching to Normal
                // put the text of a field in a skipped destination (or a footer's NUMPAGES) into the document body.
                // A field of another kind inside a link's result (a date, a cross reference) is part of the link's text.
                if (_st.Dest == Dest.Normal && _pendingFieldUrl != null) { _st.LinkUrl = _pendingFieldUrl; _st.LinkUnmarked = false; }
                break;

            case "u": EmitUnicode(p ?? 0); break;
            case "uc": _st.UnicodeSkip = p ?? 1; break;

            // Typographic control words Word emits pervasively (smart quotes for every apostrophe,
            // em/en dashes, bullets). Dropping them silently loses characters ("don't" -> "dont").
            case "rquote": AppendChar('’'); break;
            case "lquote": AppendChar('‘'); break;
            case "rdblquote": AppendChar('”'); break;
            case "ldblquote": AppendChar('“'); break;
            case "emdash": AppendChar('—'); break;
            case "endash": AppendChar('–'); break;
            case "bullet": AppendChar('•'); break;
            case "emspace": AppendChar(' '); break;
            case "enspace": AppendChar(' '); break;
            case "qmspace": AppendChar(' '); break;

            // {\*\pn …} — the legacy list definition (see WriteListMarker). `\*` has already set this
            // group to Skip, which is what keeps {\pntxtb •} out of the text; the control words inside
            // still reach here, because Apply runs for every one of them regardless of destination. That
            // is what makes reading the definition possible without also reading its fallback text.
            //
            // Applied to _para directly: the definition precedes the paragraph's text, and \pard (which
            // resets paragraph formatting) precedes the definition, so nothing later clears it.
            // The marker words also sit in Word's section-level {\*\pnseclvlN …} groups, which make no list: taken only
            // after a \pn (or level word) has made this paragraph one, they no longer leave a stray marker on body text.
            // A list definition counts only in the body (directly, or in its {\*\pn ...} group): one in a header made
            // the body paragraph a list (upstream #117).
            case "pn":
                if (_st.Dest == Dest.Normal || (_stack.Count > 0 && _stack.Peek().Dest == Dest.Normal))
                { _para.ListType = ListKind.Bullet; _para.ListMarker = ListMarkerStyle.Default; _listCarried = false; }
                break;
            case "pnlvlblt":
                if (_st.Dest == Dest.Normal || (_stack.Count > 0 && _stack.Peek().Dest == Dest.Normal))
                { _para.ListType = ListKind.Bullet; _listCarried = false; }
                break;
            case "pnlvlbody":
                if (_st.Dest == Dest.Normal || (_stack.Count > 0 && _stack.Peek().Dest == Dest.Normal))
                { _para.ListType = ListKind.Ordered; _listCarried = false; }
                break;

            // Word's own lists (97 on) are \lsN\ilvlN plus the marker as literal text in {\listtext …}: that text is the
            // marker, not content ("·<tab>item" was the paragraph's text). What it looks like says which list it is.
            case "ilvl": if (_st.Dest == Dest.Normal) _ilvl = Math.Clamp(p ?? 0, 0, 8); break;
            // \lsN names the paragraph's list. Hangul writes only that and the list tables, no marker text at all, so its
            // bullets and numbers came in as plain paragraphs. The tables are read for it (ApplyListTable).
            case "ls":
                if (_st.Dest == Dest.Normal) _ls = p ?? 0;
                else if (_st.Dest == Dest.ListOverrides) { _overrideLs = p ?? 0; CommitOverride(); }
                break;
            case "listtable": _st.Dest = _stack.Count > 0 && _stack.Peek().Dest == Dest.Normal ? Dest.ListTable : Dest.Skip; break;
            case "listoverridetable": _st.Dest = _stack.Count > 0 && _stack.Peek().Dest == Dest.Normal ? Dest.ListOverrides : Dest.Skip; break;
            case "list": if (_st.Dest == Dest.ListTable) _levels = new(); break;
            case "listlevel": if (_st.Dest == Dest.ListTable && _levels.Count < 9) _levels.Add((0, "")); break;
            case "levelnfc": if (_st.Dest == Dest.ListTable && _levels.Count > 0) _levels[^1] = (p ?? 0, _levels[^1].Text); break;
            case "leveltext":
                if (_st.Dest != Dest.ListTable) break;
                _st.Dest = Dest.LevelText;
                _levelTextDepth = _stack.Count;
                _levelText.Clear();
                break;
            case "listid":
                if (_st.Dest == Dest.ListTable) _lists[p ?? 0] = _levels;
                else if (_st.Dest == Dest.ListOverrides) { _overrideId = p; CommitOverride(); }
                break;
            case "listoverride": _overrideId = null; _overrideLs = 0; break;

            // \pntext is the same for the older \pn lists (WordPad, and Word's compatible ones): the marker as text, with the
            // gutter in \li. Only skipped, such a list came in one gutter too deep.
            case "listtext": case "pntext":
                if (_st.Dest != Dest.Normal) { _st.Dest = Dest.Skip; break; }
                _st.Dest = Dest.ListText;
                _listTextDepth = _stack.Count;
                _listTextChars.Clear();
                _listTextBytes.Clear();
                break;
            case "pndec": if (_para.ListType != ListKind.None) _para.ListMarker = ListMarkerStyle.Default; break;
            case "pnlcltr": if (_para.ListType != ListKind.None) _para.ListMarker = ListMarkerStyle.LowerAlpha; break;
            case "pnucltr": if (_para.ListType != ListKind.None) _para.ListMarker = ListMarkerStyle.UpperAlpha; break;
            case "pnlcrm": if (_para.ListType != ListKind.None) _para.ListMarker = ListMarkerStyle.LowerRoman; break;
            // Ours (see WriteListMarker): the list kind + exact marker style, and a signal that the text up
            // to the next \tab is the MARKER rather than content. Every other reader skips the group and
            // renders that text — the only spelling both Word and HWP show — while we drop it.
            // Ours: the \sl just seen is the DEFAULT single spacing this writer states for other readers,
            // not a value the author chose. Put the paragraph back to unset, which is a different rule
            // from 1.0 in this model (natural baseline vs uniform spacing).
            case "arsl": _para.LineSpacing = double.NaN; _para.LineHeight = double.NaN; _slTwips = 0; _slMult = false; break;

            // Ours: the list nesting level, announced before the marker tag. It restores ListLevel (which
            // RTF has no standard place for) and says how much gutter the \li above carried.
            case "arlvl":
                _para.ListLevel = Math.Clamp(p ?? 0, 0, 8);
                _pendingListGutter = RtfDocumentFormatter.ListGutterTwips(_para.ListLevel);
                break;

            case "armkb": _para.ListType = ListKind.Bullet; _listCarried = false; StartMarkerText(p); break;
            case "armkn": _para.ListType = ListKind.Ordered; _listCarried = false; StartMarkerText(p); break;

            // {\header …}/{ooter …} and their left/right/first-page variants. Until this existed they
            // were UNKNOWN destinations, so their text flowed straight into the body: opening a Word
            // document with a header put that header in as the document's first paragraph.
            case "header": case "headerl": case "headerr": case "headerf":
                StartPageChrome(header: true); break;
            case "footer": case "footerl": case "footerr": case "footerf":
                StartPageChrome(header: false); break;
            // The page-number placeholders. Inside the chrome they mean "this document wants page numbers",
            // and contribute no text — otherwise a literal "3" would be baked into the footer string. A separator after one
            // goes with it: our own writer follows \chpgn with " / " and a NUMPAGES field, and collecting that made the
            // separator accumulate — "꼬리말/" then "꼬리말//" on the next save.
            case "chpgn": case "pgnstart":
                if (_st.Dest != Dest.PageChrome) break;
                FlushRun();
                _chromeNumbers = true;
                _chromeWordAt = _chromeText.Length;
                if (_chromeNumberAt < 0) _chromeNumberAt = _chromeWordAt;
                break;

            // Paper size. Only the dimensions are in the file, so the page size is recovered by matching them
            // against the table the control lays out with — an unrecognised paper leaves PageSize alone rather
            // than guessing. Document level (Word) and section level (HWP) carry the same paper; both are read.
            // (Ported from upstream with the page margins, 2026-09-24: this reader dropped the paper entirely.)
            // One paper for the document: a later section's own (a landscape page for one wide table) is not it.
            case "paperw": case "pgwsxn":
                if (PageWord(w) && p is int pw) { _paperW = pw; MatchPaper(); } break;
            case "paperh": case "pghsxn":
                if (PageWord(w) && p is int ph) { _paperH = ph; MatchPaper(); } break;
            case "landscape": case "lndscpsxn":
                if (PageWord(w)) { _landscape = true; MatchPaper(); } break;

            // Page margins, in twips — document level (Word) and section level (HWP) again. A file from another
            // word processor carries its own margins; dropping them paginated it differently from its author.
            case "margl": case "marglsxn":
                if (PageWord(w) && p is int ml) { _marginTwips[0] = ml; ApplyMargins(); } break;
            case "margt": case "margtsxn":
                if (PageWord(w) && p is int mt) { _marginTwips[1] = mt; ApplyMargins(); } break;
            case "margr": case "margrsxn":
                if (PageWord(w) && p is int mr) { _marginTwips[2] = mr; ApplyMargins(); } break;
            case "margb": case "margbsxn":
                if (PageWord(w) && p is int mb) { _marginTwips[3] = mb; ApplyMargins(); } break;

            case "colortbl": _st.Dest = Dest.ColorTable; _colors.Clear(); _ctR = _ctG = _ctB = 0; _ctHasColor = false; break;
            case "fonttbl": _st.Dest = Dest.FontTable; _ftblIndex = -1; _ftblName.Clear(); _ftblBytes.Clear(); break;
            case "stylesheet": case "info": case "themedata":
            case "datastore": case "xmlnstbl": case "rsidtbl": case "generator": case "revtbl":
                _st.Dest = Dest.Skip; break;

            case "red": _ctR = p ?? 0; _ctHasColor = true; break;
            case "green": _ctG = p ?? 0; _ctHasColor = true; break;
            case "blue": _ctB = p ?? 0; _ctHasColor = true; break;

            // \*\shppict wraps the modern (PNG/JPEG) pict: un-skipped only when its enclosing group is body content (not
            // inside \nonshppict or a header/footer), and \pict is read only in the body - a skipped picture landed in
            // the document (upstream #115).
            case "shppict":
                if (_stack.Count == 0 || _stack.Peek().Dest == Dest.Normal) _st.Dest = Dest.Normal;
                break;
            case "nonshppict": _st.Dest = Dest.Skip; break;
            case "pict":
                bool shapePicture = _st.Dest == Dest.ShapeValue && _st.BodyShape && _shapeProperty.ToString().Trim() == "pib";
                if (_st.Hidden || _st.Deleted) _st.Dest = Dest.Skip;
                else if (_st.Dest == Dest.Normal || shapePicture)
                {
                    FlushRun();
                    _st.Dest = Dest.Pict;
                    _pict.SetLength(0);
                    _pictNibble = -1;
                    _pictMime = null;
                    _pictWTwips = _pictHTwips = 0;
                    _pictScaleX = _pictScaleY = 100;
                    _pictInShape = shapePicture;
                }
                break;
            case "pngblip": _pictMime = "image/png"; break;
            case "jpegblip": _pictMime = "image/jpeg"; break;
            case "arpicinl": _nextPictKind = 1; break; // ours: the next picture is inline (see WritePict)
            case "arpicblk": _nextPictKind = 2; break; // ours: the next picture is a block
            case "dibitmap": _pictMime = "dib"; break; // raw DIB (no BMP file header); wrapped in FinalizePict
            case "picwgoal": _pictWTwips = p ?? 0; break;
            case "pichgoal": _pictHTwips = p ?? 0; break;
            // The goal is the picture's own size; these are how much of it the text shows (a photo shrunk in Word came in
            // full size: upstream round 37).
            case "picscalex": _pictScaleX = p is > 0 ? p.Value : 100; break;
            case "picscaley": _pictScaleY = p is > 0 ? p.Value : 100; break;

            default: break;
        }
    }

    // ---- fields (hyperlinks) ----

    private readonly List<byte> _fldBytes = new(); // the instruction's code-page bytes, decoded as body text's are
    private int _fldInstDepth = -1;                // the group \fldinst began
    private bool _pageField;                       // the field being read is a header or footer's page number

    private void FieldInstChar(char c)
    {
        if (c < 256) { _fldBytes.Add((byte)c); return; }
        FlushFieldInstBytes();
        _fldInst.Append(c);
    }

    private void FlushFieldInstBytes()
    {
        if (_fldBytes.Count == 0) return;
        _fldInst.Append(RunEnc.GetString(_fldBytes.ToArray()));
        _fldBytes.Clear();
    }

    // Called when the group \fldinst began closes.
    private void FinalizeFieldInst()
    {
        string inst = _fldInst.ToString().Trim();
        _fldInst.Clear();
        if (inst.Length == 0) return;
        if (_st.InChrome)
        {
            string field = inst.Split(' ', 2)[0].ToUpperInvariant();
            if (field is "PAGE" or "NUMPAGES") { PageNumberField(total: field == "NUMPAGES"); return; }
        }
        if (inst.StartsWith("SYMBOL ", StringComparison.OrdinalIgnoreCase)) { SymbolField(inst); return; }
        int at = inst.IndexOf("HYPERLINK", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return;
        // The address is the first word that is neither a switch nor a switch's argument; \l names a place inside it. With
        // the first word taken as it stood, a link to a bookmark (HYPERLINK \l "bm") went to the address "\l".
        string? url = null, place = null;
        char sw = '\0';
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(inst[(at + 9)..], "\"([^\"]*)\"|(\\S+)"))
        {
            bool quoted = m.Groups[1].Success;
            string word = quoted ? m.Groups[1].Value : m.Groups[2].Value;
            if (!quoted && word.Length == 2 && word[0] == '\\') { sw = char.ToLowerInvariant(word[1]); continue; }
            if (sw == 'l') place = word;
            else if (sw is not ('o' or 't')) url ??= word;
            sw = '\0';
        }
        (url, place) = (FieldText(url), FieldText(place));
        if (string.IsNullOrEmpty(url)) return; // a place in the source document, which has no address here
        if (!string.IsNullOrEmpty(place)) url += "#" + place;
        // A script link (javascript:, vbscript:, data:) is dropped as the HTML reader drops it — RTF is a clipboard
        // flavour, and the link would otherwise go back out in exported and clipboard HTML (2026-09-24).
        _pendingFieldUrl = HtmlDocumentFormatter.SafeHref(url);
    }

    // SYMBOL 183 \f "Symbol" \s 10, Word's Insert Symbol: the character is here, and the result has only its format.
    private (int Code, bool Unicode, string? Font, int Size)? _symbol;

    private void SymbolField(string inst)
    {
        if (_stack.Peek().Dest is not (Dest.Normal or Dest.PageChrome)) return; // the field is in what is not read
        var words = inst.Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
        bool hex = words[1].StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (!int.TryParse(hex ? words[1].AsSpan(2) : words[1], hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out int code)) return;
        string rest = words.Length > 2 ? words[2] : "";
        string Switch(string pattern) => System.Text.RegularExpressions.Regex.Match(rest, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase) is { Success: true } m ? m.Groups[1].Value.Trim('"') : "";
        int.TryParse(Switch(@"\\s\s*(\d+)"), NumberStyles.None, CultureInfo.InvariantCulture, out int size);
        _symbol = (code, rest.Contains(@"\u", StringComparison.OrdinalIgnoreCase), Switch(@"\\f\s*(""[^""]*""|\S+)") is { Length: > 0 } font ? font : null, size);
    }

    // The first group that ends after the instruction with no text in it has the format (see FlushRun).
    private void TakeSymbol()
    {
        if (_st.Dest is not (Dest.Normal or Dest.PageChrome)) return;
        var (code, unicode, font, size) = _symbol!.Value;
        _symbol = null;
        font ??= _fontNames.GetValueOrDefault(_st.Font >= 0 ? _st.Font : _defaultFont);
        // A symbol font has its characters at U+F000 and up, which is how Word writes them as text.
        if (!unicode && code is > 32 and < 256)
            code = font is "Symbol" or "Webdings" || font?.StartsWith("Wingdings", StringComparison.Ordinal) == true ? 0xF000 + code
                : CachedEnc(1252).GetString([(byte)code])[0];
        if (code is <= 32 or > 0xFFFF || char.IsSurrogate((char)code)) return;
        if (_st.Dest == Dest.PageChrome && code is >= 0xE000 and < 0xF900) return; // it means nothing without its font
        AppendChar((char)code);
        int at = _para.Inlines.Count;
        FlushRun();
        if (_para.Inlines.Count == at || _para.Inlines[at] is not Run run) return; // hidden, or a header's
        if (font is not (null or "Default")) run.FontFamily = font;
        if (size > 0) run.FontSize = size;
    }

    // A field writes a backslash of its text as two, and "C:\docs" opened nothing in Word when it had one. This editor wrote
    // one up to 1.4.1, so an address where any stands alone is taken as it is, and so is one whose only two begin it: a
    // server's ("\\server/share"), which a field has four of. (Which is why the writer leaves "\path" its one.)
    private static string? FieldText(string? word)
    {
        if (word == null || !word.Contains('\\')) return word;
        int runs = 0, lead = 0;
        for (int i = 0; i < word.Length; i++)
        {
            int from = i;
            while (i < word.Length && word[i] == '\\') i++;
            if (i == from) continue;
            if ((i - from) % 2 != 0) return word;
            if (from == 0) lead = i;
            runs++;
        }
        return runs == 1 && lead == 2 ? word : word.Replace(@"\\", @"\");
    }

    // ---- font table ----

    private void FontTableChar(char c)
    {
        if (c == ';') { CommitFontEntry(); return; }
        if (c < 256) _ftblBytes.Add((byte)c);
        else { FlushFtblBytes(); _ftblName.Append(c); }
    }

    private void FlushFtblBytes()
    {
        if (_ftblBytes.Count == 0) return;
        var enc = _ftblIndex >= 0 && _fontCodePages.TryGetValue(_ftblIndex, out var cp) ? CachedEnc(cp) : Enc;
        _ftblName.Append(enc.GetString(_ftblBytes.ToArray()));
        _ftblBytes.Clear();
    }

    private void CommitFontEntry()
    {
        FlushFtblBytes();
        if (_ftblIndex >= 0)
        {
            string name = _ftblName.ToString().Trim();
            if (name.Length > 0) _fontNames[_ftblIndex] = RunNormalizer.Intern(name);
        }
        _ftblName.Clear();
        _ftblIndex = -1;
    }

    // Windows \fcharsetN -> code page, for the CJK/legacy sets that matter here. Null = no override.
    private static int? CharsetCodePage(int charset) => charset switch
    {
        0 => 1252,    // ANSI
        77 => 10000,  // Mac
        128 => 932,   // Shift-JIS
        129 => 949,   // Korean (HWP/Word emit this on Korean fonts)
        130 => 1361,  // Johab
        134 => 936,   // GB2312
        136 => 950,   // Big5
        161 => 1253, 162 => 1254, 163 => 1258, 177 => 1255, 178 => 1256,
        186 => 1257, 204 => 1251, 222 => 874, 238 => 1250,
        _ => null,
    };

    private Encoding CachedEnc(int codepage)
    {
        if (!_encCache.TryGetValue(codepage, out var e)) _encCache[codepage] = e = GetEncoding(codepage);
        return e;
    }

    // The encoding for pending BODY bytes: the current font's \fcharset code page when known (more
    // reliable for CJK than the document \ansicpg), else the document encoding.
    // Text that names no font is in the document's default one (\deff). Its Western code page is not taken over the
    // document's own: writers leave \fcharset0 on a default font whatever the text is.
    private Encoding RunEnc => _fontCodePages.TryGetValue(_st.Font >= 0 ? _st.Font : _defaultFont, out var cp)
        && (_st.Font >= 0 || cp != 1252) ? CachedEnc(cp) : Enc;
    private int _defaultFont = -1;

    private void CloseColorEntry()
    {
        _colors.Add(_ctHasColor
            ? Color.FromArgb(255, (byte)_ctR, (byte)_ctG, (byte)_ctB)
            : Color.FromArgb(0, 0, 0, 0)); // leading "auto" entry: zero alpha = "use the run default"
        _ctR = _ctG = _ctB = 0;
        _ctHasColor = false;
    }

    private void SetBold(bool v) { if (v != _st.Bold) FlushRun(); _st.Bold = v; }
    private void SetItalic(bool v) { if (v != _st.Italic) FlushRun(); _st.Italic = v; }
    private void SetUnderline(bool v) { if (v != _st.Underline) FlushRun(); _st.Underline = v; }
    private void SetStrike(bool v) { if (v != _st.Strike) FlushRun(); _st.Strike = v; }

    // ---- page setup: paper and margins ----

    // \paperw/\paperh in twips, and whether \landscape was seen. Held until both dimensions are known, since
    // they arrive as separate control words and either order is legal.
    private int _paperW, _paperH;
    private bool _landscape;
    private bool _sectionEnded; // past the first \sect

    private bool PageWord(string w) => _st.Dest == Dest.Normal && !(_sectionEnded && w.EndsWith("sxn", StringComparison.Ordinal));

    // Margins in twips, left/top/right/bottom, -1 until the file states one. They arrive as four separate
    // control words in any order, and a file may state only some — the rest keep the default.
    private readonly int[] _marginTwips = { -1, -1, -1, -1 };

    // Each stated margin, once the paper is known well enough to check it against. The paper may still be
    // Continuous here (margins but no size, or a size with no name here): its print fallback is A4.
    private void ApplyMargins()
    {
        double Side(int i, double fallback) => _marginTwips[i] >= 0 ? PageSetup.TwipsToMm(_marginTwips[i]) : fallback;
        var d = PageSetup.DefaultMargin;
        var m = new PageMargins(Side(0, d.Left), Side(1, d.Top), Side(2, d.Right), Side(3, d.Bottom));
        var ps = _doc.PageSetup;
        var (w, h) = PageSetup.PaperMillimetres(ps?.PageSize ?? RichEditorPageSize.Continuous,
                                                ps?.Orientation ?? RichEditorPageOrientation.Portrait);
        if (!PageSetup.IsUsableMargin(m, w, h))
        {
            // Not "keep what we had": an earlier call may have accepted these margins against the A4
            // fallback, and the paper the file went on to declare is smaller.
            if (_doc.PageSetup is { } stale) stale.Margin = PageSetup.DefaultMargin;
            return;
        }
        _doc.PageSetup ??= new PageSetup();
        _doc.PageSetup.Margin = m;
    }

    // Turns the paper dimensions back into a named page size by asking PaperDips for each candidate — the same
    // table the control lays out with, so a document written here comes back exactly. Tolerance: one pixel, which is what
    // that table is rounded to — Word's own A4, 11906 x 16838, is 7 twips from it and was no paper at all.
    private void MatchPaper()
    {
        if (_paperW <= 0 || _paperH <= 0) return;
        // As the file says it lies, else as the sides say: not every writer adds \landscape to a wide paper.
        foreach (bool landscape in new[] { _landscape, !_landscape })
        foreach (RichEditorPageSize size in Enum.GetValues<RichEditorPageSize>())
        {
            if (size == RichEditorPageSize.Continuous) continue;
            var orientation = landscape ? RichEditorPageOrientation.Landscape : RichEditorPageOrientation.Portrait;
            var (w, h) = PageSetup.PaperDips(size, orientation);
            if (Math.Abs(w * 15 - _paperW) <= 15 && Math.Abs(h * 15 - _paperH) <= 15)
            {
                _doc.PageSetup ??= new PageSetup();
                _doc.PageSetup.PageSize = size;
                _doc.PageSetup.Orientation = orientation;
                // Margins that arrived first were checked against the A4 fallback; check them against the real paper.
                if (Array.Exists(_marginTwips, t => t >= 0)) ApplyMargins();
                return;
            }
        }
    }

    // The marker is a group of its own inside the link's result: it says something of the one around it.
    private void MarkLink()
    {
        if (_stack.Count == 0) return;
        var link = _stack.Pop();
        link.LinkUnmarked = true;
        _stack.Push(link);
    }

    // ---- page chrome ({\header …} / {\footer …}) ----

    private bool _chromeIsHeader;      // which of the two the current group is
    private int _chromeDepth = -1;     // group depth that opened it, so the matching '}' is identifiable
    private bool _chromeNumbers;       // a \chpgn / page field was seen inside a footer
    private readonly StringBuilder _chromeText = new();
    private int _chromeNumberAt = -1;  // where in _chromeText a page number stood
    private int _chromeWordAt = -1;    // the same, of the last \chpgn
    private bool _chromeTextBetween;   // text of the band's own follows it

    // Word's page number: a PAGE field, where \chpgn is what this writer uses. What joins it to the number of pages ("3 of
    // 9", "3 / 9") goes with the numbers; other text is the band's, a company's name between the two included. The result
    // of either is a number for one page, and became the footer of them all (upstream round 37).
    private void PageNumberField(bool total)
    {
        if (total && _chromeNumberAt < 0) return;
        _pageField = true;
        if (total)
        {
            if (_chromeTextBetween) return; // more of it can only have come since
            int at = Math.Min(_chromeText.Length, _chromeNumberAt), letters = 0;
            for (int i = at; i < _chromeText.Length; i++) if (char.IsLetterOrDigit(_chromeText[i])) letters++;
            if (letters <= 3) _chromeText.Length = at;
            else _chromeTextBetween = true;
        }
        else
        {
            _chromeNumbers = true;
            if (_chromeNumberAt < 0) _chromeNumberAt = _chromeText.Length;
        }
    }

    private void StartPageChrome(bool header)
    {
        _chromeNumberAt = _chromeWordAt = -1;
        _chromeTextBetween = false;
        _st.InChrome = true;
        _st.Dest = Dest.PageChrome;
        _chromeIsHeader = header;
        _chromeDepth = _stack.Count;
        _chromeText.Clear();
    }

    // Takes the text the chrome group accumulated and puts it on the document's PageSetup instead of into
    // the body. The model holds ONE line per band, so a multi-paragraph header collapses to its text with
    // single spaces — lossy, and honestly so: this reader has nowhere richer to put it.
    private void FinalizePageChrome()
    {
        FlushRun(); // banks whatever the last line collected

        // Of what follows a \chpgn, only words are the band's: "- 1 -".
        if (_chromeWordAt >= 0 && _chromeWordAt < _chromeText.Length && !_chromeText.ToString(_chromeWordAt, _chromeText.Length - _chromeWordAt).Any(char.IsLetterOrDigit))
            _chromeText.Length = _chromeWordAt;
        string text = System.Text.RegularExpressions.Regex.Replace(_chromeText.ToString(), @"\s+", " ").Trim();
        _chromeText.Clear();
        _chromeDepth = -1;

        if (text.Length == 0 && !_chromeNumbers) return;
        _doc.PageSetup ??= new PageSetup();
        if (_chromeIsHeader)
        {
            if (text.Length > 0 && string.IsNullOrEmpty(_doc.PageSetup.Header)) _doc.PageSetup.Header = text;
        }
        else
        {
            if (text.Length > 0 && string.IsNullOrEmpty(_doc.PageSetup.Footer)) _doc.PageSetup.Footer = text;
            if (_chromeNumbers) _doc.PageSetup.ShowPageNumbers = true;
        }
        _chromeNumbers = false;
    }

    // True from a {\*\armkb|armkn} tag until the \tab that closes the list marker's literal text, which
    // this reader must NOT take as content (other readers render it — that is why it is written at all).
    private bool _skipMarkerText;

    // The gutter the writer folded into \li for the list level last announced by {\*\arlvl}.
    private int _pendingListGutter;

    // Also carries the exact marker style in the tag's parameter, and takes the list gutter back out of
    // the indent: the writer adds it to \li so other readers lay the item out, and \li is read here as the
    // author's own indent. Without the subtraction a list item's indent grew by the gutter on every cycle.
    private void StartMarkerText(int? code)
    {
        if (code is { } c) _para.ListMarker = RtfDocumentFormatter.MarkerFromCode(c);
        if (_pendingListGutter > 0)
        {
            _para.Indent = Math.Max(0, _para.Indent - _pendingListGutter / 15.0);
            _pendingListGutter = 0;
        }
        _skipMarkerText = true;
    }

    private void EmitUnicode(int code)
    {
        FlushBytes();
        if (code < 0) code += 65536;
        if ((_st.Dest == Dest.Normal || _st.Dest == Dest.PageChrome) && !_skipMarkerText)
        {
            if (code >= 0 && code <= 0xFFFF) _run.Append((char)code);
        }
        else if (_st.Dest == Dest.ListText && code >= 0 && code <= 0xFFFF) { FlushListTextBytes(); _listTextChars.Append((char)code); }
        else if (_st.Dest == Dest.LevelText && code >= 0 && code <= 0xFFFF) _levelText.Append((char)code);
        else if (_st.Dest == Dest.FontTable && code >= 0 && code <= 0xFFFF)
        {
            FlushFtblBytes();
            _ftblName.Append((char)code); // font names may arrive as \uN too
        }
        // A link address with non-ASCII (…/wiki/한글) is written as \uN too.
        else if (_st.Dest == Dest.FieldInst && code >= 0 && code <= 0xFFFF)
        {
            FlushFieldInstBytes();
            _fldInst.Append((char)code);
        }
        for (int k = 0; k < _st.UnicodeSkip && _i < _s.Length; k++)
        {
            // A line break is not content (the main loop ignores it), so it is not the fallback character either:
            // counted, it was skipped in place of the "?" that then went into the text. (Upstream second review.)
            while (_i < _s.Length && (_s[_i] == '\r' || _s[_i] == '\n')) _i++;
            if (_i >= _s.Length) break;
            if (_s[_i] == '\\' && _i + 1 < _s.Length && char.IsAsciiLetter(_s[_i + 1]))
            {
                // A control word is the fallback only when it stands for a character. Any other means the writer left the
                // fallback out: two characters of it were skipped, and "\u44032\par" lost the paragraph and gained "ar".
                int end = _i + 1;
                while (end < _s.Length && char.IsAsciiLetter(_s[end])) end++;
                if (_s.AsSpan(_i + 1, end - _i - 1) is not ("rquote" or "lquote" or "rdblquote" or "ldblquote" or "emdash"
                        or "endash" or "bullet" or "emspace" or "enspace" or "qmspace")) break;
                _i = end < _s.Length && _s[end] == ' ' ? end + 1 : end;
            }
            else if (_s[_i] == '\\')
                _i += (_i + 1 < _s.Length && _s[_i + 1] == '\'') ? 4 : 2;
            else if (_s[_i] == '{' || _s[_i] == '}') break;
            else _i++;
        }
    }

    // ---- building ----

    private void AppendByte(char c)
    {
        if (_st.Dest == Dest.ListText) { FlushListTextBytes(); _listTextChars.Append(c); return; }
        if (_st.Dest == Dest.LevelText) { _levelText.Append(c); return; }
        if ((_st.Dest != Dest.Normal && _st.Dest != Dest.PageChrome) || _skipMarkerText) return;
        if (c < 256) _bytes.Add((byte)c);
        else { FlushBytes(); _run.Append(c); }
    }

    // Emits a literal Unicode character produced by a control word (\rquote, \emdash, …). Pending
    // code-page bytes flush first so the character lands in document order.
    private void AppendChar(char ch)
    {
        if ((_st.Dest != Dest.Normal && _st.Dest != Dest.PageChrome) || _skipMarkerText) return;
        FlushBytes();
        _run.Append(ch);
    }

    private void FlushBytes()
    {
        if (_bytes.Count == 0) return;
        _run.Append(RunEnc.GetString(_bytes.ToArray()));
        _bytes.Clear();
    }

    private void FlushRun()
    {
        FlushBytes();
        if (_run.Length == 0) return;
        if (_st.Dest is Dest.Normal or Dest.PageChrome) _symbol = null; // the field has a result of its own
        if (_st.Hidden || _st.Deleted) { _run.Clear(); return; }
        // Page chrome banks its text instead of discarding it. This is the ONE place that has to know,
        // because FlushRun is called from everywhere — every group close, every font/bold change — and a
        // header whose text was already collected would otherwise be thrown away by the first of those.
        // A footer with a page-number field hit exactly that: the field's closing brace ran FlushRun with
        // the chrome destination still active, and the footer text vanished.
        if (_st.Dest == Dest.PageChrome)
        {
            _chromeText.Append(_run);
            _run.Clear();
            return;
        }
        if (_st.Dest != Dest.Normal) { _run.Clear(); return; }
        _para.Inlines.Add(MakeRun(_run.ToString()));
        if (_st.BodyShape) _shapeContents++;
        _run.Clear();
    }

    private Run MakeRun(string text)
    {
        var r = new Run
        {
            Text = text,
            FontWeight = _st.Bold ? FontWeightValues.Bold : FontWeightValues.Normal,
            FontStyle = _st.Italic ? FontStyle.Italic : FontStyle.Normal,
            FontSize = _st.FontSize > 0 ? _st.FontSize : 10, // pt; body default
        };
        var dec = TextDecorationFlags.None;
        if (_st.Underline && !(_st.LinkUnmarked && _st.LinkUrl != null)) dec |= TextDecorationFlags.Underline;
        if (_st.Strike) dec |= TextDecorationFlags.Strikethrough;
        r.TextDecorations = dec;
        // Text that names no font is in the document's default one. "Default" is this writer's \f0: no font of its own.
        if (_fontNames.TryGetValue(_st.Font >= 0 ? _st.Font : _defaultFont, out var fam) && fam != "Default") r.FontFamily = fam;
        r.NavigateUri = _st.LinkUrl; // non-null only inside a \fldrslt with a parsed HYPERLINK
        if (_st.Color >= 0 && _st.Color < _colors.Count)
        {
            var col = _colors[_st.Color];
            if (col.A != 0) r.Foreground = col;
        }
        r.Background = TextBackground();
        return r;
    }

    // The colour behind the text: its highlight, which Word draws over the shading, or the shading as it looks: a pattern of
    // lines or dots over a fill. Word's Character Shading button is 15 % of black over none, and came in as no colour.
    private Color? TextBackground()
    {
        Color? Known(int i) => i >= 0 && i < _colors.Count && _colors[i].A != 0 ? _colors[i] : null;
        if (Known(_st.Highlight) is { } pen) return pen;
        var fill = Known(_st.Shade);
        double part = Math.Clamp(_st.Pattern, 0, 10000) / 10000.0;
        if (part == 0) return fill;
        Color on = Known(_st.PatternColor) ?? Color.FromArgb(255, 0, 0, 0), under = fill ?? Color.FromArgb(255, 255, 255, 255); // "auto"
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * part);
        return Color.FromArgb(255, Mix(under.R, on.R), Mix(under.G, on.G), Mix(under.B, on.B));
    }

    // The paragraph read so far, finished; the next one starts with its formatting. Paragraph properties hold until \pard
    // changes them, so "\pard\qc one\par two\par" is two centred lines — each paragraph used to start from nothing, and
    // only the first was (writers that repeat \pard every time, Word and this one, never showed it).
    private Paragraph TakeParagraph()
    {
        var done = _para;
        _para = new Paragraph
        {
            TextAlignment = done.TextAlignment, Indent = done.Indent, Background = done.Background,
            LineSpacing = done.LineSpacing, LineHeight = done.LineHeight,
            MarginTop = done.MarginTop, MarginBottom = done.MarginBottom, MarginRight = done.MarginRight,
            IsQuote = done.IsQuote, HeadingLevel = done.HeadingLevel,
            ListType = done.ListType, ListMarker = done.ListMarker, ListLevel = done.ListLevel,
        };
        _taken++;
        if (_style != 0 || _tight) _styleOf[done] = (_style, _tight);
        _anyTight |= _tight;
        _listCarried = done.ListType != ListKind.None;
        _markSkipped = _listTextOld = false;
        if (_listText is { } marker) { _listText = null; ApplyListText(done, marker); } // this paragraph's own, not carried
        else if (_ls > 0 && done.ListType == ListKind.None) ApplyListTable(done);
        ApplyTabStops(done);
        return done;
    }

    private bool _markSkipped; // a paragraph's mark was deleted or hidden, and _para went on past it
    private bool _listTextOld; // _listText is the marker of the paragraph that mark ended
    private bool _listCarried; // _para's list format came from the paragraph before it
    private void ClearListFormat()
    {
        _para.ListType = ListKind.None; _para.ListMarker = ListMarkerStyle.Default; _para.ListLevel = 0;
        _listCarried = false;
    }

    // {\listtext …}: the marker Word worked out for this paragraph, and the level (\ilvlN) it is at. The group comes before
    // the \pard that sets the paragraph up, so it is applied when the paragraph ends.
    private string? _listText;
    private readonly StringBuilder _listTextChars = new();
    private readonly List<byte> _listTextBytes = new();

    // The marker's \'hh bytes. Two together may be one Korean letter ("가."): read a byte at a time they were symbols, and
    // the numbered list came in as bullets. One alone is a symbol font's (\'b7, Word's bullet) and stays the byte it is.
    private void FlushListTextBytes()
    {
        if (_listTextBytes.Count == 0) return;
        var bytes = _listTextBytes.ToArray();
        _listTextBytes.Clear();
        var enc = RunEnc.IsSingleByte ? Enc : RunEnc;
        if (bytes.Length > 1 && !enc.IsSingleByte && enc.GetString(bytes) is var s && !s.Contains('?') && !s.Contains('\uFFFD'))
            _listTextChars.Append(s);
        else
            foreach (byte b in bytes) _listTextChars.Append((char)b);
    }
    private int _listTextDepth = -1, _ilvl;

    // {\*\listtable}: each list's levels, as number format (\levelnfcN) and marker text; {\*\listoverridetable}: the list
    // each \lsN stands for.
    private readonly Dictionary<int, List<(int Format, string Text)>> _lists = new();
    private readonly Dictionary<int, int> _listOfLs = new();
    private List<(int Format, string Text)> _levels = new();
    private readonly StringBuilder _levelText = new();
    private int _levelTextDepth = -1, _ls, _overrideLs;
    private int? _overrideId;

    private void CommitOverride() { if (_overrideId is { } id && _overrideLs > 0) _listOfLs[_overrideLs] = id; }

    // The first character is the length; what follows (a stand-in for \uN, the closing semicolon) is not marker.
    private void FinalizeLevelText()
    {
        if (_levels.Count == 0 || _levelText.Length == 0) return;
        string text = _levelText.ToString(1, Math.Min(_levelText[0], _levelText.Length - 1));
        _levels[^1] = (_levels[^1].Format, text);
    }

    private void ApplyListTable(Paragraph p)
    {
        if (!_listOfLs.TryGetValue(_ls, out int id) || !_lists.TryGetValue(id, out var levels) || levels.Count == 0) return;
        var (format, text) = levels[Math.Min(_ilvl, levels.Count - 1)];
        if (format == 255 || text.Length == 0) return; // a level that shows no marker
        if (format == 23) { SetList(p, ListKind.Bullet, BulletStyle(text)); return; }
        SetList(p, ListKind.Ordered, format switch
        {
            2 => ListMarkerStyle.LowerRoman,
            3 => ListMarkerStyle.UpperAlpha,
            4 => ListMarkerStyle.LowerAlpha,
            0 when text.EndsWith(')') => ListMarkerStyle.DecimalParen,
            _ => ListMarkerStyle.Default, // 가나다, circled digits and the like: numbered, in a style this model has
        });
    }

    // By the character, or the letter that draws it in Wingdings (Word's and Hangul's bullets) or Courier New ("o").
    private static ListMarkerStyle BulletStyle(string text) => text switch
    {
        "o" or "○" or "◦" or "\u00A1" or "\uF0A1" => ListMarkerStyle.Circle,
        "\u00A7" or "\uF0A7" or "▪" or "■" or "n" or "\uF06E" => ListMarkerStyle.Square,
        "-" or "–" or "—" => ListMarkerStyle.Dash,
        _ => ListMarkerStyle.Default,
    };

    private void SetList(Paragraph p, ListKind kind, ListMarkerStyle style)
    {
        p.ListType = kind;
        p.ListMarker = style;
        p.ListLevel = _ilvl;
        // \li holds the gutter the marker hangs in, which is the list's here and not the author's indent (StartMarkerText).
        p.Indent = Math.Max(0, p.Indent - RtfDocumentFormatter.ListGutterTwips(p.ListLevel) / 15.0);
    }

    private void ApplyListText(Paragraph p, string text)
    {
        text = text.Trim();
        if (text.Length == 0) return;
        // "1." "2)" "1.1." "a)" "(iv)" "가." are numbers; anything else — a symbol, Wingdings' letters, Courier's "o" — a bullet.
        string body = text.Trim('(', ')', '[', ']', '.', ':', '-', ' ');
        bool ordered = body.Length > 0 && body.All(c => char.IsLetterOrDigit(c) || c is '.' or '-')
            && (char.IsAsciiDigit(body[0]) || (text.Length > body.Length && body.Length <= 8));
        SetList(p, ordered ? ListKind.Ordered : ListKind.Bullet, !ordered ? BulletStyle(text)
            : char.IsAsciiDigit(body[0]) ? (text.EndsWith(')') ? ListMarkerStyle.DecimalParen : ListMarkerStyle.Default)
            : body.All(c => c is 'i' or 'v' or 'x') ? ListMarkerStyle.LowerRoman
            : char.IsAsciiLetterLower(body[0]) ? ListMarkerStyle.LowerAlpha
            : char.IsAsciiLetterUpper(body[0]) ? ListMarkerStyle.UpperAlpha
            : ListMarkerStyle.Default);
    }

    private void EndParagraph()
    {
        // Inside a cell, \par is a real paragraph break — the model has held several paragraphs per cell
        // since cells became block containers, and folding them into one paragraph with newlines lost
        // that structure on every Word/HWP paste. It also made our own round trip non-idempotent: the
        // count of paragraphs in a cell changed between the first and second cycle, because only a \par
        // that happened to sit next to an \itap transition survived as a break (found by the fuzz).
        if (InCell)
        {
            FlushRun();
            // A blank line in the cell too: only a paragraph with something in it was kept.
            if (_para.Inlines.Count == 0) _para.Inlines.Add(HeadingStyle.EmptyRun(_para.HeadingLevel));
            AddToCell(TakeParagraph());
            return;
        }
        FlushRun();
        FinalizeTable();
        // RTF has no block picture: our writer emits one as `\pard <pict>\par`, so that \par TERMINATES
        // the image's own paragraph rather than starting a new one. Reading it as content added a blank
        // paragraph after every image — and another on the next cycle, and the next, so a document saved
        // and reopened a few times grew a gap under each picture. Same rule as the \par before a nested
        // table: a \par at a structural boundary is structure, not a blank line.
        //
        // A blank line the author really did put under an image still survives: the writer emits it as
        // its OWN `\pard\par`, so the first \par is consumed here and the second one lands as usual.
        bool structural = _imageOwnsNextPar && _para.Inlines.Count == 0;
        _imageOwnsNextPar = false;
        if (structural) return;

        // An empty paragraph with a bottom border is a horizontal rule (see the \brdrb case above).
        if (_paraBottomBorder && _para.Inlines.Count == 0)
        {
            _paraBottomBorder = false;
            _doc.Blocks.Add(new DividerBlock());
            TakeParagraph();
            return;
        }
        _paraBottomBorder = false;
        // A blank line holds one empty run, as the editor's own empty paragraphs do: with none, a blank line the editor
        // added and saved came back different (2026-11-08, upstream same day). In a heading it carries the heading's look.
        if (_para.Inlines.Count == 0) _para.Inlines.Add(HeadingStyle.EmptyRun(_para.HeadingLevel));
        AddToBody(TakeParagraph());
    }

    // True immediately after a block picture was added, while its terminating \par is still pending.
    private bool _imageOwnsNextPar;
    // True while the paragraph being read carries a bottom border (\brdrb) — see EndParagraph.
    private bool _paraBottomBorder;

    // ---- tables ----

    // Note for the repeated row definition our writer emits (see BuildRowDefinition): the second \trowd
    // arrives after every \cell, so it only clears _curCellx/_curCellDefs, which the repeated \cellx words
    // then refill with the identical values before \row consumes them. _curRow (the cells themselves) is
    // preserved by the ??= below, so the repeat is a no-op on the way back in.
    private void StartRow()
    {
        if (_curRow == null)
        {
            // A paragraph ends at a table, its mark deleted or not: the table is no part of it.
            if (_markSkipped && (_para.Inlines.Count > 0 || _tableRows != null)) EndParagraph();
            // Paragraphs that ended after the last row, and no cell with them: text between two tables, for all that an
            // \intbl still holds there. Before the first row they are its first cell's.
            if (_tableRows != null && _cellPending.ContainsKey(1)) FinalizeTable();
        }
        _tableRows ??= new List<List<TableCell>>();
        _curRow ??= new List<TableCell>();
        NewRowDefinition();
        _pendingCellDef = default;
        // Text already read is the first cell's: its paragraph has not ended. Thrown away, the formatted part of
        // "{\b Name}\trowd … \cell" was gone.
        if (_para.Inlines.Count == 0) TakeParagraph();
    }

    // The paragraph is a cell's: a row is open, or it says so (\intbl). A row needs no \trowd of its own, it is laid out as
    // the one before it; and one may be defined at its end only. Not opened until its first cell ends: an \intbl with none
    // is body text after all (FinalizeTable), and an open row would have taken the rest of the document in.
    private bool InCell => _curRow != null || _st.InTable;

    private void NewRowDefinition()
    {
        _curCellx = new List<int>();
        _curCellDefs = new List<CellDef>();
        _curRowLeft = _curRowHeight = 0;
        _rowDefined = false;
    }

    private void EndCell()
    {
        _tableRows ??= new List<List<TableCell>>();
        _curRow ??= new List<TableCell>(); // the text read so far is this cell's: StartRow here dropped it, and the columns
        _curRow.Add(TakeCell(2)); // whatever \itap still says: \cell ends a cell of the outermost table
    }

    private void EndRow()
    {
        if (_curRow == null) return;
        _tableRows ??= new List<List<TableCell>>();
        _tableRows.Add(_curRow);
        _curRow = null;
        if (_tableCellx == null && _curCellx.Count > 0) _tableCellx = _curCellx;
        // EVERY row's boundaries, not just the first: a horizontally merged cell is one wide \cellx, so
        // the column grid is the union of all rows' boundaries and a row's own list says which grid
        // columns each of its cells spans (see BuildTableFromGeometry).
        (_tableRowCellx ??= new List<List<int>>()).Add(_curCellx);
        (_tableRowDefs ??= new List<List<CellDef>>()).Add(_curCellDefs);
        (_tableRowLeft ??= new List<int>()).Add(_curRowLeft);
        (_tableRowHeight ??= new List<int>()).Add(_curRowHeight);
        // In scope for the next row until it has a \trowd (InCell). The same lists: a copy for each row was 1.2 GB for a
        // file of 147 KB.
        _rowDefined = true;
    }

    // \nestcell ends one cell of the nested row at the current depth. That cell may itself contain the
    // table one level deeper, which is why it goes through the same builder as a top-level cell.
    private void EndNestedCell()
    {
        int depth = Math.Max(2, _itap);
        if (!_nestRow.TryGetValue(depth, out var row)) _nestRow[depth] = row = new List<TableCell>();
        row.Add(TakeCell(depth + 1));
    }

    // \nestrow ends the nested row at the current depth. It arrives inside {\*\nesttableprops …}, which
    // is an ignorable destination, so this one is deliberately NOT gated on the destination — a reader
    // that supports nesting has to act on it there. The row's own definition is in that same group.
    private void EndNestedRow()
    {
        int depth = Math.Max(2, _itap);
        if (!_nestRow.TryGetValue(depth, out var row) || row.Count == 0) return;
        if (!_nestRows.TryGetValue(depth, out var rows)) _nestRows[depth] = rows = new List<List<TableCell>>();
        rows.Add(row);
        _nestRow.Remove(depth);
        if (!_nestDefs.TryGetValue(depth, out var defs)) _nestDefs[depth] = defs = new();
        defs.Add((_nestCellx, _nestCellDefs, _nestRowLeft, _nestRowHeight));
        _nestCellx = new();
        _nestCellDefs = new();
        _nestRowLeft = _nestRowHeight = 0;
    }

    // The table whose rows are finished at `depth`, taken out; null when there is none, or a row of it is still open.
    private TableBlock? TakeNested(int depth)
    {
        if (_nestRow.ContainsKey(depth) || !_nestRows.Remove(depth, out var rows)) return null;
        _nestDefs.Remove(depth, out var defs);
        _exactWidths.Remove(depth, out var exact);
        return WithExactWidths(exact, BuildTableFromGeometry(rows, defs?.ConvertAll(d => d.Cellx), defs?.ConvertAll(d => d.Defs), defs?.ConvertAll(d => d.Left)) ?? BuildTable(rows, null),
            defs?.ConvertAll(d => d.Height));
    }

    private readonly StringBuilder _widthText = new();
    private readonly Dictionary<int, string> _exactWidths = new(); // {\*\arcw 100.7 33.35}, by the depth of the table

    // A table whose edges, in twips, could not say its widths (a column dragged to 100.7 px). They are what the edges give to
    // a twip, and one more where the one before was rounded: a table another program has changed since is its own.
    private static TableBlock? WithExactWidths(string? exact, TableBlock? tb, List<int>? heights)
    {
        WithRowHeights(tb, heights);
        if (tb == null || exact == null) return tb;
        string[] words = exact.Split(' ');
        if (words.Length != tb.Columns) return tb;
        var widths = new double[words.Length];
        for (int c = 0; c < widths.Length; c++)
            if (!double.TryParse(words[c], NumberStyles.Float, CultureInfo.InvariantCulture, out widths[c])
                || !(widths[c] > 0 && Math.Abs(widths[c] - tb.ColumnWidths[c]) < 0.1)) return tb;
        for (int c = 0; c < widths.Length; c++) tb.ColumnWidths[c] = widths[c];
        return tb;
    }

    // A row's height is a least height in the model; "exactly" (negative) is one too, which cuts no text off.
    private static TableBlock? WithRowHeights(TableBlock? tb, List<int>? heights)
    {
        if (tb == null || heights == null || heights.TrueForAll(h => h == 0)) return tb;
        for (int r = 0; r < tb.Rows; r++) tb.RowHeights.Add(r < heights.Count ? Math.Abs(heights[r] / 15.0) : 0);
        return tb;
    }

    // A paragraph of the cell being filled at the current depth. A nested table before it is finished with, and goes in
    // ahead of it: held until the cell closed, two nested tables came out as one, after the text between them.
    // (With no paragraph: the boxes in front of the one that begins.)
    private void AddToCell(Paragraph? para)
    {
        if (!_cellPending.TryGetValue(_itap, out var pending)) _cellPending[_itap] = pending = new List<Block>();
        if (TakeNested(_itap + 1) is { } nested) pending.Add(nested);
        if (para != null) pending.Add(para);
        AddBoxes(pending);
    }

    private readonly ImportCellBudget _cellBudget = new(); // shared by the document's tables

    private static long CellsIn(List<List<TableCell>> rows)
    {
        long n = 0;
        foreach (var r in rows) n += r.Count;
        return n;
    }

    // Rows with nothing in them within the import bounds (TableBlock.ImportRows, upstream #115).
    private static List<List<TableCell>> Bounded(List<List<TableCell>> rows)
        => TableBlock.ImportRows(rows.Count, CellsIn(rows)) is var keep && keep < rows.Count ? rows.GetRange(0, keep) : rows;

    // Builds the table from the rows' \cellx GEOMETRY, which is where a horizontal merge lives: a merged
    // span is one cell whose boundary jumps several columns. The column grid is the union of every row's
    // boundaries, and a cell's colspan is the number of grid columns its boundary swallows. This reads
    // both writers' output — ours (geometric) and Word's (one \cellx per column plus \clmgf/\clmrg), the
    // latter because the flags are folded in on top: an \clmrg cell extends the one before it.
    // Returns null when the input carries no boundaries at all, so the caller can fall back.
    private TableBlock? BuildTableFromGeometry(List<List<TableCell>> rows, List<List<int>>? rowCellx,
                                               List<List<CellDef>>? defs, List<int>? lefts)
    {
        if (rowCellx == null || rows.Count == 0) return null;
        rows = Bounded(rows);

        var union = new HashSet<int>(); // List.Contains per boundary was quadratic in them
        var apart = new HashSet<(int, int)>(); // edges a row has both of, though they are as good as one
        List<int>? read = null;
        foreach (var rc in rowCellx)
        {
            if (ReferenceEquals(rc, read)) continue; // rows with no \trowd of their own share the one before
            read = rc;
            for (int i = 0; i < rc.Count; i++)
            {
                union.Add(rc[i]);
                for (int j = i + 1; j < rc.Count && j <= i + EdgeSlack && (long)rc[j] - rc[i] is > 0 and <= EdgeSlack; j++) apart.Add((rc[i], rc[j]));
            }
        }
        if (union.Count == 0) return null;
        // Where the table begins. Counted from 0, the first column of a table set in by an inch was an inch wider. Not where
        // it says, when that is not left of every column edge: the cells up to there were dropped.
        int origin = lefts is { Count: > 0 } ? Math.Max(-1440, lefts.Min()) : 0;
        if (origin >= union.Min()) origin = 0;
        union.RemoveWhere(b => b <= origin);
        if (union.Count == 0) return null;
        var grid = new List<int>(union);
        grid.Sort();
        // Two rows' edges a rounding apart are one: they made a column of a tenth of a pixel, and a vertical merge ended
        // there. CountAtOrBelow puts the edge left out at the one kept.
        int kept = 0;
        for (int i = 1; i < grid.Count; i++)
        {
            bool same = (long)grid[i] - grid[kept] <= EdgeSlack;
            for (int e = grid[kept]; same && e < grid[i]; e++) same = !apart.Contains((e, grid[i]));
            if (!same) grid[++kept] = grid[i];
        }
        grid.RemoveRange(kept + 1, grid.Count - kept - 1);
        // Per row: where each cell starts in the grid and how many columns it spans. Each begins where the one before it
        // ends: by its own edges alone, one with no edge, or with one not past the cell before, went in over that cell, and
        // its text was gone. A row of more cells than there are edges has columns of its own for them.
        int cols = grid.Count;
        var placed = new List<List<(int start, int span, TableCell cell, CellDef def)>>();
        var covered = new List<(int row, int start, TableCell cell)>(); // merged into the one before; MergeCells takes in what they hold
        for (int r = 0; r < rows.Count; r++)
        {
            var line = new List<(int start, int span, TableCell cell, CellDef def)>();
            var bounds = r < rowCellx.Count ? rowCellx[r] : new List<int>();
            var rdefs = defs != null && r < defs.Count ? defs[r] : new List<CellDef>();
            int at = 0;
            for (int i = 0; i < rows[r].Count; i++)
            {
                var def = i < rdefs.Count ? rdefs[i] : default;
                int start = at;
                at = Math.Max(start + 1, i < bounds.Count ? CountAtOrBelow(bounds[i]) : 0);
                if (def.HCont && line.Count > 0)
                {
                    line[^1] = line[^1] with { span = at - line[^1].start };
                    covered.Add((r, start, rows[r][i]));
                }
                else line.Add((start, at - start, rows[r][i], def));
            }
            cols = Math.Max(cols, at);
            placed.Add(line);
        }
        // Within the import bounds (ImportCellBudget): a run of \cellx made 1,500 columns — and every row
        // padded out to them — from a few KB (upstream round 35; measured here too). Cells past the columns kept are not placed.
        cols = _cellBudget.Columns(rows.Count, cols, CellsIn(rows));
        var tb = new TableBlock(rows.Count, cols);
        tb.Cells.Clear();
        tb.ColSpans.Clear();
        tb.RowSpans.Clear();
        for (int r = 0; r < rows.Count; r++)
        {
            var cells = new List<TableCell>(cols);
            for (int c = 0; c < cols; c++) cells.Add(new TableCell());
            foreach (var (start, _, cell, _) in placed[r]) if (start < cols) cells[start] = cell;
            tb.Cells.Add(cells);
            var cs = new List<int>(cols); var rs = new List<int>(cols);
            for (int c = 0; c < cols; c++) { cs.Add(1); rs.Add(1); }
            tb.ColSpans.Add(cs); tb.RowSpans.Add(rs);
        }
        foreach (var (r, start, cell) in covered) if (start < cols) tb.Cells[r][start] = cell;
        tb.Rows = rows.Count;
        tb.Columns = cols;
        tb.Indent = Math.Max(0, origin / 15.0); // a row begins a little left of the text in many a Word table

        tb.ColumnWidths.Clear();
        for (int c = 0; c < cols; c++)
        {
            // Positive: the grid is sorted, distinct and past the origin. A few px where two rows' edges nearly meet, which
            // was made 100 (upstream round 37).
            tb.ColumnWidths.Add(c < grid.Count ? (grid[c] - (c == 0 ? origin : grid[c - 1])) / 15.0 : 100);
        }

        // Cell properties, then the spans. Vertical merge has no geometry — it stays on the flags.
        foreach (var line in placed)
            foreach (var (start, _, cell, def) in line)
            {
                cell.VerticalAlignment = def.VAlign;
                if (def.Shading > 0 && def.Shading < _colors.Count)
                {
                    var shade = _colors[def.Shading];
                    if (shade.A != 0) cell.Background = shade;
                }
            }
        for (int r = 0; r < placed.Count; r++)
            foreach (var (start, span, _, _) in placed[r])
            {
                if (start >= cols) break;
                if (tb.IsCovered(r, start)) continue; // by the one above; a \clvmrg with none above it is a cell like any other
                int rspan = 1;
                while (r + rspan < placed.Count && GoesOn(placed[r + rspan], start, start + span)) rspan++;
                // With what the covered cells hold: Word leaves them empty, others do not, and their text was dropped, or
                // stayed where nothing shows it and no format writes it.
                int last = Math.Min(start + span, cols) - 1;
                if (last > start || rspan > 1) tb.MergeCells(r, start, r + rspan - 1, last);
            }
        return tb;

        // Whether a row goes on with the merge above it, over the grid columns [from, to). Every cell it has there must say
        // so: a merge wider than the cell below it covered that cell's neighbour as well, and its text.
        static bool GoesOn(List<(int start, int span, TableCell cell, CellDef def)> line, int from, int to)
        {
            // The cell at `from`: they stand in order, and walked from the first for each cell above, a wide table took the
            // square of its width.
            int lo = 0, hi = line.Count;
            while (lo < hi) { int mid = (lo + hi) / 2; if (line[mid].start < from) lo = mid + 1; else hi = mid; }
            if (lo == line.Count || line[lo].start != from) return false;
            for (; lo < line.Count && line[lo].start < to; lo++)
                if (!line[lo].def.VCont) return false;
            return true;
        }

        // Grid columns up to an edge.
        int CountAtOrBelow(int v)
        {
            int at = grid.BinarySearch(v);
            return at >= 0 ? at + 1 : ~at;
        }
    }

    // Twips two column edges may differ by and still be one, as far as a reader can see: a fifth of a pixel.
    private const int EdgeSlack = 3;

    // Builds a rectangular TableBlock from accumulated rows. Shared by the top-level table (FinalizeTable,
    // which then applies the merge flags) and by nested tables, whose \cellx widths live in an ignorable
    // group we don't read — those pass cellx: null and come out at the default column width.
    private TableBlock? BuildTable(List<List<TableCell>> rows, List<int>? cellx)
    {
        if (rows.Count == 0) return null;
        rows = Bounded(rows);
        int cols = 0;
        foreach (var r in rows) if (r.Count > cols) cols = r.Count;
        if (cols == 0) return null;
        cols = _cellBudget.Columns(rows.Count, cols, CellsIn(rows)); // cells past it are not placed (the `c < cols` below)

        var tb = new TableBlock(rows.Count, cols);
        tb.Cells.Clear();
        foreach (var r in rows)
        {
            var cells = new List<TableCell>(cols);
            for (int c = 0; c < cols; c++) cells.Add(c < r.Count ? r[c] : new TableCell());
            tb.Cells.Add(cells);
        }
        tb.Rows = rows.Count;
        tb.Columns = cols;
        if (cellx != null && cellx.Count > 0)
        {
            tb.ColumnWidths.Clear();
            int prev = 0;
            for (int c = 0; c < cols; c++)
            {
                int boundary = c < cellx.Count ? cellx[c] : prev + 1500;
                double wpx = (boundary - prev) / 15.0;
                tb.ColumnWidths.Add(wpx >= 16 ? wpx : 100);
                prev = boundary;
            }
        }
        tb.ColSpans.Clear();
        tb.RowSpans.Clear();
        for (int r = 0; r < rows.Count; r++)
        {
            var cs = new List<int>(cols);
            var rs = new List<int>(cols);
            for (int c = 0; c < cols; c++) { cs.Add(1); rs.Add(1); }
            tb.ColSpans.Add(cs);
            tb.RowSpans.Add(rs);
        }
        return tb;
    }

    // The cell that just ended: the paragraphs it collected, the table nested one level deeper (if any),
    // and the paragraph currently being filled — in the order they appeared.
    private TableCell TakeCell(int childDepth)
    {
        FlushRun();
        var cell = new TableCell(TakeParagraph());
        CloseNested(childDepth);
        int at = 0;
        if (_cellPending.Remove(childDepth - 1, out var pending))
            foreach (var b in pending) { b.Parent = cell; cell.Blocks.Insert(at++, b); }
        foreach (var b in _boxes ?? []) b.Parent = cell;
        AddBoxes(cell.Blocks);
        return cell;
    }

    // Puts what is open at `depth` and deeper into the cell around it, the deepest first: tables, and rows and paragraphs that
    // never came to their end (damaged input), whose text was thrown away.
    private void CloseNested(int depth)
    {
        if (_nestRow.Count == 0 && _nestRows.Count == 0 && _cellPending.Count == 0) return;
        int saved = _itap;
        for (_itap = MaxNesting; _itap >= depth; _itap--)
        {
            EndNestedRow();
            var table = TakeNested(_itap);
            _cellPending.Remove(_itap, out var loose);
            if (table == null && loose == null) continue;
            if (!_cellPending.TryGetValue(_itap - 1, out var around)) _cellPending[_itap - 1] = around = new List<Block>();
            if (table != null) around.Add(table);
            if (loose != null) around.AddRange(loose);
        }
        _itap = saved;
    }

    // Drops one trailing '\n' from a paragraph, and the run that held it if it becomes empty.
    private static void TrimOneTrailingNewline(Paragraph p)
    {
        for (int i = p.Inlines.Count - 1; i >= 0; i--)
        {
            if (p.Inlines[i] is not Run r) return;              // an object inline ends it; nothing to trim
            if (string.IsNullOrEmpty(r.Text)) continue;          // skip empties and keep looking back
            if (r.Text[^1] != '\n') return;
            r.Text = r.Text[..^1];
            if (r.Text.Length == 0) p.Inlines.RemoveAt(i);
            return;
        }
    }

    // \itap<N> switches nesting depth. Going deeper closes the text collected so far as a paragraph of
    // the cell being filled, so "text, then a nested table" keeps that order instead of the text being
    // swallowed into the nested table's first cell.
    // Tables nested deeper than this are read as this deep. \itap had no bound, and every level is one more round of the
    // renderer's recursion (upstream round 35, bounded like this since). Until the destination gating of upstream #115
    // a {\nonesttables\par} group's \par ended the nested paragraph and so cut a hostile chain short by accident.
    internal const int MaxNesting = 32;

    private void SetItap(int depth)
    {
        depth = Math.Clamp(depth, 1, MaxNesting);
        if (depth == _itap) return;
        if (depth > _itap)
        {
            FlushRun();
            // The writer MUST close this paragraph with \par before descending, or Word glues its text
            // onto the nested table's first cell — so that break is the paragraph boundary itself, not
            // content. Inside a cell \par is otherwise read as a newline, which made the separator come
            // back as text: one more '\n' before the nested table on every save/load cycle.
            TrimOneTrailingNewline(_para);
            // The paragraph belongs to the cell being filled at the CURRENT depth, not the deeper one.
            if (_para.Inlines.Count > 0) AddToCell(TakeParagraph());
        }
        _itap = depth;
    }

    private void FinalizeTable()
    {
        var rows = _tableRows;
        var cellx = _tableCellx;
        var rowCellx = _tableRowCellx;
        var defs = _tableRowDefs;
        var (lefts, heights) = (_tableRowLeft, _tableRowHeight);
        _tableRowLeft = _tableRowHeight = null;
        _tableRows = null;
        _curRow = null;
        _tableCellx = null;
        _tableRowCellx = null;
        _tableRowDefs = null;
        NewRowDefinition(); // the next table's rows are not laid out as this one's
        bool inlineMark = _nextTableInline;
        bool opensHost = _inlineTableOpensHost;
        _nextTableInline = false;
        _inlineTableOpensHost = false;
        // A top-level table is done, so nothing nested inside it can still be pending: every nested row is
        // consumed by TakeCell when the cell one level up closes. Anything left is orphaned by truncated
        // or malformed input — and left in place it was picked up by the NEXT table's first cell, which
        // made a nested table teleport into an unrelated table further down the document.
        CloseNested(2);
        _cellPending.Remove(1, out var open); // what a cell that never ended holds: text, wherever it was to stand
        _nestRow.Clear();
        _nestRows.Clear();
        _nestDefs.Clear();
        _cellPending.Clear();
        _exactWidths.Remove(1, out var exact);
        _exactWidths.Clear();
        _itap = 1;
        if (rows == null || WithExactWidths(exact, BuildTableFromGeometry(rows, rowCellx, defs, lefts) ?? BuildTable(rows, cellx), heights) is not { } tb)
        {
            foreach (var b in open ?? []) _doc.Blocks.Add(b);
            return;
        }

        // Marked as an inline table by our own writer ({\*\arinline}): put it back on the preceding
        // paragraph's line and continue that paragraph, so "text, table, more text" is one line again
        // instead of three blocks. The host paragraph was closed by the \par the writer emits before it.
        if (inlineMark && open == null && (opensHost || (_doc.Blocks.Count > 0 && _doc.Blocks[^1] is Paragraph)))
        {
            // When the table OPENED its host, the paragraph being read is that host reopened (the writer states its
            // properties again after the table): the table goes in ahead of what it has collected. A fresh one lost the
            // alignment of a line holding only a table.
            if (opensHost)
            {
                _para.Inlines.Insert(0, new InlineTable { Table = tb, Parent = _para });
                return;
            }
            // Else reuse the paragraph the writer closed just before the table.
            var host = (Paragraph)_doc.Blocks[^1];
            _doc.Blocks.RemoveAt(_doc.Blocks.Count - 1);
            var it = new InlineTable { Table = tb, Parent = host };
            host.Inlines.Add(it);
            // Whatever the current paragraph has collected is the text that followed the table.
            foreach (var inl in _para.Inlines)
            {
                inl.Parent = host;
                host.Inlines.Add(inl);
            }
            _para.Inlines.Clear(); // at once: each taken out of the front moved all the rest
            _para = host; // the caller adds it back
            return;
        }
        _doc.Blocks.Add(tb);
        foreach (var b in open ?? []) _doc.Blocks.Add(b);
    }

    // ---- images ----

    // Places the accumulated \pict bytes: small (<64px) inline, larger as its own block. Twips ??px is
    // /15. Natural size (when \picwgoal/\pichgoal absent) is read from the encoded header (no GPU decode).
    private void FinalizePict()
    {
        int kind = _nextPictKind; _nextPictKind = 0; // taken before any early return, so a dropped picture's marker is not the next one's
        byte[]? bytes = _pict.Length is >= 4 and <= DocumentPackage.MaxPictureBytes ? _pict.ToArray() : null;
        _pict = new System.IO.MemoryStream(); // not kept: a photo's worth of buffer
        if (bytes == null) return;

        // \dibitmap carries a header-less DIB — prepend a BITMAPFILEHEADER so it decodes as BMP.
        if (_pictMime == "dib") { bytes = WrapDibAsBmp(bytes); if (bytes == null) return; _pictMime = "image/bmp"; }
        // No recognized blip keyword (\pngblip/\jpegblip): sniff the bytes — some writers omit or use
        // other words but still embed a decodable image. Genuinely unsupported formats (WMF/EMF) fail
        // the sniff and are dropped here (the paste path then prefers the HTML flavor's images).
        else if (_pictMime == null)
        {
            var (sw, sh) = ImageInfo.GetPixelSize(bytes);
            if (sw <= 0 || sh <= 0) return;
            _pictMime = ImageMime.Detect(bytes);
        }

        double w = _pictWTwips > 0 ? _pictWTwips / 15.0 : 0;
        double h = _pictHTwips > 0 ? _pictHTwips / 15.0 : 0;
        if (w <= 0 || h <= 0)
        {
            var (nw, nh) = ImageInfo.GetPixelSize(bytes);
            if (nw <= 0 || nh <= 0) return; // not a decodable/known PNG/JPEG after all
            w = nw; h = nh;
        }
        w *= _pictScaleX / 100.0; h *= _pictScaleY / 100.0;
        if (_pictInShape)
        {
            double rw = ((double)_shapeRect[2] - _shapeRect[0]) / 15, rh = ((double)_shapeRect[3] - _shapeRect[1]) / 15;
            if (rw > 0 && rh > 0) (w, h) = (rw, rh);
        }
        if (_st.BodyShape) _shapeContents++;
        string mime = ImageMime.Detect(bytes);

        bool inlinePic = kind == 1 || (kind != 2 && w < 64 && h < 64);
        if (inlinePic)
        {
            var img = new InlineImage { Width = w, Height = h };
            img.SetImageData(bytes, mime);
            _para.Inlines.Add(img);
        }
        else if (InCell)
        {
            // Inside a table row the document body is the wrong destination: _para is the CELL's
            // paragraph (EndParagraph suppresses flushing while a row is open), so emitting a block here
            // made the picture escape its cell and land in the body, out of document order. Keep it in
            // the cell as an inline image at the same size.
            var cellImg = new InlineImage { Width = w, Height = h };
            cellImg.SetImageData(bytes, mime);
            _para.Inlines.Add(cellImg);
        }
        else
        {
            // A table is not appended to the document until FinalizeTable runs, and until then it is
            // only pending rows — so a picture that follows `\row` would be added FIRST and end up
            // ahead of the table it came after. Every other block append goes through EndParagraph,
            // which finalizes; this one has to do the same.
            FinalizeTable();
            if (_para.Inlines.Count > 0) AddToBody(TakeParagraph());
            var ib = new ImageBlock { Width = w, Height = h };
            ib.SetImageData(bytes, mime);
            _doc.Blocks.Add(ib);
            _imageOwnsNextPar = true;
        }
    }

    // Prepends the 14-byte BITMAPFILEHEADER a raw DIB lacks (offset = header + palette), so WIC/our
    // sniffing see a standard BMP. Returns null when the blob doesn't start with a known info header.
    private static byte[]? WrapDibAsBmp(byte[] dib)
    {
        if (dib.Length < 40) return null;
        int hdr = BitConverter.ToInt32(dib, 0);
        if (hdr != 40 && hdr != 108 && hdr != 124) return null; // BITMAPINFO/V4/V5 header sizes
        int bitCount = BitConverter.ToUInt16(dib, 14);
        if (bitCount is not (1 or 4 or 8 or 16 or 24 or 32)) return null;
        int compression = BitConverter.ToInt32(dib, 16);
        // A palette count past what the bit depth allows overflowed the offset (upstream #116).
        uint clrUsed = BitConverter.ToUInt32(dib, 32);
        long palette = 0;
        if (bitCount <= 8)
        {
            long maxColors = 1L << bitCount;
            if (clrUsed > maxColors) return null;
            palette = (clrUsed > 0 ? clrUsed : maxColors) * 4L;
        }
        long masks = hdr == 40 && compression == 3 ? 12L : 0L; // BI_BITFIELDS masks follow a plain header
        long offset = 14L + hdr + masks + palette;
        if (offset < 14 || offset > 14L + dib.Length) return null;
        var bmp = new byte[14 + dib.Length];
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BitConverter.GetBytes(bmp.Length).CopyTo(bmp, 2);
        BitConverter.GetBytes((int)offset).CopyTo(bmp, 10);
        dib.CopyTo(bmp, 14);
        return bmp;
    }

    // The hex of a picture, up to whatever ends it, straight into bytes: gathered as text first, a 10 MB photo was 90 MB
    // before it was a picture. Bounded like every other picture source (upstream #117).
    private void ReadPictHex()
    {
        // Through a buffer and in locals: asked of the stream for every byte, its length and its write were a third of
        // the time a photo took. One byte past the bound is kept, as before: that is how FinalizePict tells it was passed.
        long room = DocumentPackage.MaxPictureBytes + 1 - _pict.Length;
        Span<byte> buffer = stackalloc byte[1024];
        ReadOnlySpan<char> s = _s;
        int held = 0, i = _i, nibble = _pictNibble;
        for (; i < s.Length; i++)
        {
            char c = s[i];
            if (c is '{' or '}' or '\\') break;
            int digit = char.IsAsciiHexDigit(c) ? (c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10) : -1;
            if (digit < 0) continue;
            if (nibble < 0) { nibble = digit; continue; }
            if (room > 0)
            {
                room--;
                buffer[held++] = (byte)((nibble << 4) | digit);
                if (held == buffer.Length) { _pict.Write(buffer); held = 0; }
            }
            nibble = -1;
        }
        (_i, _pictNibble) = (i, nibble);
        if (held > 0) _pict.Write(buffer.Slice(0, held));
    }

    // \binN: a picture's bytes are its data; any others are passed over.
    private void SkipBinary(int count)
    {
        int end = (int)Math.Min(_s.Length, (long)_i + count);
        if (_st.Dest == Dest.Pict)
            for (int i = _i; i < end && _pict.Length <= DocumentPackage.MaxPictureBytes; i++) _pict.WriteByte((byte)_s[i]);
        _i = end;
    }

    private static Encoding GetEncoding(int codepage)
    {
        try { return Encoding.GetEncoding(codepage); }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); return Encoding.Latin1; }
    }
}

// Serializes a FlowDocument to RTF ??the inverse of RtfParser, covering the same subset.
internal sealed class RtfWriter
{
    private readonly StringBuilder _body = new();
    private readonly List<string> _fonts = new() { "" };  // \f0 = default
    private readonly List<Color> _colors = new();          // \colortbl entry 0 is "auto"; these are 1-based
    private readonly Dictionary<string, int> _fontIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<uint, int> _colorIndex = new();

    public string Build(FlowDocument doc)
    {
        // Per-ListLevel ordered counters, mirroring the editor's rendering (RichEditor.OrderedStartFor).
        var ordCounters = new List<int>();
        // Pictures are written as hex — 2 chars per byte — and dominate the output. Sized up front, the body
        // is one allocation of that payload instead of a chain of doubling re-allocations (measured
        // 2026-09-16, CopyAllocationProbeTests: one 10 MB picture allocated 160 MB writing RTF).
        long hexChars = 4096;
        foreach (var bytes in BlockWalk.PictureBytes(doc.Blocks)) hexChars += bytes.Length * 2L + 128;
        _body.EnsureCapacity((int)Math.Min(hexChars, int.MaxValue / 2));
        Block? above = null;
        foreach (var block in doc.Blocks)
        {
            // Rows after rows are one table to every reader: a line keeps two tables apart.
            if (block is TableBlock && above is TableBlock) _body.Append(@"\pard\par").Append('\n');
            WriteBlock(block, NextOrdered(block, ordCounters));
            above = block;
        }

        var sb = new StringBuilder();
        // \uc1: each \uN Unicode escape is followed by exactly one fallback character (the '?' WriteEscaped
        // emits). It is the default, but readers that saw a different \ucN earlier in their session have
        // been known to carry it over — stating it removes the ambiguity for a two-byte cost.
        sb.Append(@"{\rtf1\ansi\ansicpg1252\uc1\deff0");
        sb.Append(@"{\fonttbl");
        for (int i = 0; i < _fonts.Count; i++)
            // A ';' ends a font table entry and RTF has no escape for one inside a name: "A;B" came out as the font
            // "A" followed by stray text (upstream round 35; measured here too). It goes.
            sb.Append($@"{{\f{i}\fnil").Append(FontName(_fonts[i].Length == 0 ? "Default" : _fonts[i].Replace(";", ""))).Append(";}");
        sb.Append('}');
        sb.Append(@"{\colortbl;");
        foreach (var c in _colors) sb.Append($@"\red{c.R}\green{c.G}\blue{c.B};");
        sb.Append('}').Append('\n');
        if (doc.DefaultTabStop > 0 && double.IsFinite(doc.DefaultTabStop)) sb.Append($@"\deftab{Twips(doc.DefaultTabStop)}").Append('\n');
        // The header/footer destinations belong to the document area, BEFORE the body — Word puts them
        // right after the tables. Nothing wrote them before, so a document with a header exported to Word
        // or HWP simply lost it, while the model and .flow carried it correctly (the same one-sided gap
        // this round found for paragraph fills).
        WritePageChrome(sb, doc.PageSetup);
        // The header is small and the body holds the pictures: build the result straight from both, rather
        // than appending the body into the header's builder (a whole copy) and then calling ToString (another).
        return string.Create(sb.Length + _body.Length + 1, (sb, _body), static (dest, parts) =>
        {
            parts.sb.CopyTo(0, dest, parts.sb.Length);
            int at = parts.sb.Length;
            foreach (var chunk in parts._body.GetChunks())
            {
                chunk.Span.CopyTo(dest[at..]);
                at += chunk.Length;
            }
            dest[at] = '}';
        });
    }

    // The number an ordered item writes (0 for anything else), advancing `counters` — the rule of
    // RichEditor.OrderedStartFor: an ordered item steps its level and starts the deeper ones over, a bullet
    // starts its level and the deeper ones over, a block that is not a list item starts the list over.
    private static int NextOrdered(Block block, List<int> counters)
    {
        if (block is not Paragraph { IsListItem: true } p) { counters.Clear(); return 0; }
        int lvl = Math.Clamp(p.ListLevel, 0, 16);
        if (counters.Count > lvl + 1) counters.RemoveRange(lvl + 1, counters.Count - lvl - 1);
        while (counters.Count <= lvl) counters.Add(0);
        if (p.ListType != ListKind.Ordered) { counters[lvl] = 0; return 0; }
        return ++counters[lvl];
    }

    private void WriteBlock(Block block, int ordered)
    {
        switch (block)
        {
            case Paragraph p: WriteParagraph(p, ordered); break;
            case TableBlock tb: WriteTable(tb); break;
            case ImageBlock ib when PictBytes(ib.RawBytes, ib.MimeType, ib.Image) is { } pic:
                _body.Append(@"\pard ");
                WritePict(pic.bytes, pic.mime, ib.Width, ib.Height, inline: false);
                _body.Append(@"\par").Append('\n');
                break;
            case DividerBlock:
                _body.Append(@"\pard\brdrb\brdrs\brdrw10\brsp20 \par").Append('\n');
                break;
        }
    }

    // {\header …} / {\footer …} — the page chrome the editor draws in the margin bands. Written into the
    // document area before the body, which is where Word puts them and where readers look.
    //
    // The footer carries the page number when the document asks for it, at a RIGHT TAB STOP on the content
    // edge — that is how the editor draws it (footer text left, "3 / 12" right), and without the explicit
    // stop the number would land on whatever default tab the reader happens to have. The width comes from
    // the same page-geometry table the control lays out with, so the two cannot disagree.
    private void WritePageChrome(StringBuilder sb, PageSetup? ps)
    {
        if (ps == null) return;
        bool hasHeader = !string.IsNullOrEmpty(ps.Header);
        bool hasFooter = !string.IsNullOrEmpty(ps.Footer) || ps.ShowPageNumbers;

        // Paper size and margins (ported from upstream, 2026-09-24): without them a document set to A4 arrived on
        // whatever paper the reader defaults to (Letter in a US install). Continuous has no paper to state.
        if (ps.PageSize != RichEditorPageSize.Continuous)
        {
            var (pw, ph) = PageSetup.PaperDips(ps.PageSize, ps.Orientation);
            sb.Append($@"\paperw{(int)Math.Round(pw * 15)}\paperh{(int)Math.Round(ph * 15)}");
            // Margins are millimetres; RTF wants twips (1440 per inch).
            sb.Append($@"\margl{PageSetup.MmToTwips(ps.Margin.Left)}\margr{PageSetup.MmToTwips(ps.Margin.Right)}");
            sb.Append($@"\margt{PageSetup.MmToTwips(ps.Margin.Top)}\margb{PageSetup.MmToTwips(ps.Margin.Bottom)}");
            if (ps.Orientation == RichEditorPageOrientation.Landscape) sb.Append(@"\landscape");
            // The same numbers again at SECTION level: Word reads the document-level ones, HWP only these.
            sb.Append($@"\sectd\pgwsxn{(int)Math.Round(pw * 15)}\pghsxn{(int)Math.Round(ph * 15)}");
            sb.Append($@"\marglsxn{PageSetup.MmToTwips(ps.Margin.Left)}\margrsxn{PageSetup.MmToTwips(ps.Margin.Right)}");
            sb.Append($@"\margtsxn{PageSetup.MmToTwips(ps.Margin.Top)}\margbsxn{PageSetup.MmToTwips(ps.Margin.Bottom)}");
            if (ps.Orientation == RichEditorPageOrientation.Landscape) sb.Append(@"\lndscpsxn");
            sb.Append('\n');
        }

        if (!hasHeader && !hasFooter) return;

        // The writer emits into _body; borrow it so WriteEscaped can be reused, then move the result.
        int mark = _body.Length;

        if (hasHeader)
        {
            _body.Append(@"{\header\pard\plain\ql ");
            WriteEscaped(ps.Header!);
            _body.Append(@"\par}").Append('\n');
        }
        if (hasFooter)
        {
            var (w, _) = PageSetup.PaperDips(ps.PageSize, ps.Orientation);
            int contentTwips = (int)Math.Round(w * 15) - PageSetup.MmToTwips(ps.Margin.Left) - PageSetup.MmToTwips(ps.Margin.Right);
            _body.Append(@"{\footer\pard\plain\ql");
            if (ps.ShowPageNumbers) _body.Append(@"\tqr\tx").Append(contentTwips);
            _body.Append(' ');
            if (!string.IsNullOrEmpty(ps.Footer)) WriteEscaped(ps.Footer!);
            if (ps.ShowPageNumbers)
            {
                // \chpgn is the current page; the total needs a field, which is what Word writes. Both are
                // read back by this parser as "the document wanted page numbers" rather than as text.
                _body.Append(@"\tab \chpgn / {\field{\*\fldinst NUMPAGES}{\fldrslt }}");
            }
            _body.Append(@"\par}").Append('\n');
        }

        sb.Append(_body, mark, _body.Length - mark);
        _body.Length = mark;
    }

    // "\pard" + this paragraph's own properties. Factored out because a paragraph that hosts an inline
    // table is emitted as several RTF paragraphs (see WriteParagraph) and each one must restate them.
    private void WriteParagraphProps(Paragraph p, int from = 0)
    {
        _body.Append(@"\pard");
        WriteParagraphPropsBody(p, from: from); // ends with the delimiter space for the last control word
    }

    // The properties themselves, without the \pard. Split out because a CELL paragraph opens with
    // `\pard\intbl\itapN` and used to follow it with a hardcoded `\ql` — so a centred, indented or
    // custom-spaced paragraph inside a table cell exported as none of that, while the same paragraph at
    // the top level exported correctly. Not a limitation of RTF: the top-level path has always written
    // these, and the cell path simply never called it. (Reported from a Word/HWP paste: "문단 정렬이
    // 들어오지 않음". The attribute matrix had recorded the loss and mis-filed it as a format limit,
    // because it only compared RTF against RTF and both cells looked equally lossy.)
    private void WriteParagraphPropsBody(Paragraph p, bool inCell = false, int from = 0)
    {
        // ALWAYS emit the alignment, including \ql for left. In the spec \pard resets alignment to left,
        // but HWP treats \pard as "back to the current defaults" and keeps a previously seen \qr — so a
        // single right-aligned paragraph turned every following one right-aligned on paste. Being explicit
        // costs 3 bytes per paragraph and removes the reader-dependent behaviour entirely.
        switch (p.TextAlignment)
        {
            case TextAlignment.Center: _body.Append(@"\qc"); break;
            case TextAlignment.Right: _body.Append(@"\qr"); break;
            case TextAlignment.Justify: _body.Append(@"\qj"); break;
            default: _body.Append(@"\ql"); break;
        }
        // A list item needs a real hanging indent, not just a marker followed by \tab. Without one the tab
        // lands on the reader's next DEFAULT tab stop — in HWP that is far to the right, so the text was
        // thrown across the line while the marker sat alone at the margin (reported from a paste).
        // \fi-360 hangs the marker, \li puts the text at the gutter, \tx pins the tab there. This is what
        // Word writes for its own lists.
        //
        // The gutter is added INTO \li, and our reader reads \li as the author's indent — so the marker
        // tag carries the level and the reader subtracts the gutter back out (see StartMarkerText).
        int indentTwips = Twips(p.Indent), textStart = indentTwips;
        if (p.IsListItem)
        {
            int gutter = RtfDocumentFormatter.ListGutterTwips(p.ListLevel);
            textStart += gutter;
            _body.Append($@"\fi-360\li{textStart}\tx{gutter}");
        }
        else _body.Append($@"\li{indentTwips}");
        // From the margin, where the model's are from the text start.
        foreach (var t in p.TabStops)
        {
            _body.Append(t.Alignment switch
            {
                TabAlignment.Center => @"\tqc", TabAlignment.Right => @"\tqr", TabAlignment.Decimal => @"\tqdec", _ => ""
            });
            _body.Append(t.Leader switch
            {
                TabLeader.Dot => @"\tldot", TabLeader.Hyphen => @"\tlhyph", TabLeader.Underline => @"\tlul", _ => ""
            });
            _body.Append($@"\tx{textStart + Twips(t.Position)}");
        }
        // Right margin and the spacing before and after (1.5.0). Stated when they are 0 as well, as Word does and for the
        // reason the alignment is: the paragraph before had them, and a reader may keep them over the \pard.
        _body.Append($@"\ri{Twips(p.MarginRight)}\sb{Twips(p.MarginTop)}\sa{Twips(p.MarginBottom)}");
        // Word lists it as a heading. The look is on the runs, as in the editor.
        if (HeadingStyle.IsHeading(p.HeadingLevel)) _body.Append($@"\outlinelevel{p.HeadingLevel - 1}");
        // A quote's bar (3 px wide, 10 px left of the text) is a left border: Word draws one there too, outside the
        // indent. In a cell it has the cell's own margin to stand in (\trgaph), as in the editor: farther out Word shows
        // none. That it is a quote, and not a border, only {\*\arquote} says; see the end of this method.
        if (p.IsQuote) _body.Append($@"\brdrl\brdrs\brdrw45\brsp{(inCell ? 40 : 105)}\brdrcf{ColorIndex(QuoteBar)}");
        // Paragraph shading, through the colour table like every other colour. Nothing wrote it before, so
        // a paragraph fill set in the editor reached no RTF consumer at all (reported from Word and HWP
        // pastes) — while the HTML flavour carried it correctly, which is what made the gap one-sided.
        // blackIsDefault: false for the same reason cell shading passes it — a black fill is a choice, and
        // index 0 means "no shading" here.
        int paraShade = ColorIndex(p.Background, blackIsDefault: false);
        if (paraShade > 0) _body.Append($@"\cbpat{paraShade}");
        // Line spacing (see the parser's \sl/\slmult cases): proportional = \slmult1, absolute = negative
        // twips ("exactly") with \slmult0. LineSpacing is HWP's ratio of the font size while \slmult is
        // Word's multiple of the natural line (≈1.2 × the size), so N = ratio × 240 / 1.2 = ratio × 200.
        //
        // The unset case is stated EXPLICITLY as the HWP default 160% (\sl320), then tagged as "this was
        // the default". Writing nothing means "use the reader's default" — Word's is single — so the text
        // would arrive tighter than the editor drew it.
        //
        // The tag keeps a round trip from turning unset into an explicit 1.6, so the paragraph keeps
        // following the default. Other readers ignore the ignorable group and just get 160%.
        bool defaulted = false;
        if (!double.IsNaN(p.LineSpacing) && p.LineSpacing > 0)
            _body.Append($@"\sl{(int)Math.Round(p.LineSpacing * 200)}\slmult1");
        else if (!double.IsNaN(p.LineHeight) && p.LineHeight > 0)
            _body.Append($@"\sl-{(int)Math.Round(p.LineHeight * 15)}\slmult0");
        else
        {
            _body.Append(@"\sl320\slmult1");
            defaulted = true;
        }
        PlanSpacing(p, from, defaulted);
        // The delimiter for the last CONTROL WORD goes here, before the tag. A space after a group's `}`
        // is not a delimiter — it is content, and it showed up as a leading space in the paragraph the
        // first time this tag was appended before it.
        _body.Append(' ');
        if (defaulted && _spaced == null) _body.Append(@"{\*\arsl}");
        if (p.IsQuote) _body.Append(@"{\*\arquote}");
    }

    // Hangul puts its own percent of the font size in \slmult1, where Word means a multiple of the font's line, and reads it so:
    // our 160 % (320) was 133 % there. Both can be told. What is given in a group ends with it, by the specification and in
    // Word; Hangul keeps it for the paragraph, if it is on text that follows text outside any group. So the first run goes
    // out without its group and Hangul's number goes into the last one's; a paragraph of one run is cut before its last
    // character. (Measured, Hangul 2024 and Word 16, 2026-12-25.) An empty paragraph has nothing to put it on.
    private Run? _bare, _spaced; // the run that goes out without a group, and the one with Hangul's spacing; may be the same
    private int _hangulSl, _wordSl;
    private bool _unset;         // the paragraph's spacing is the default: {\*\arsl} follows, after the last \sl there is

    // `from`: the first inline of what is being written, a table on the line having ended the paragraph for RTF.
    private void PlanSpacing(Paragraph p, int from, bool defaulted)
    {
        (_bare, _spaced, _unset) = (null, null, defaulted);
        if (!defaulted && !(p.LineSpacing > 0)) return;
        _hangulSl = (int)Math.Round((defaulted ? 1.6 : p.LineSpacing) * 240);
        _wordSl = (int)Math.Round(p.LineSpacing * 200);
        for (int i = from; i < p.Inlines.Count && p.Inlines[i] is not InlineTable; i++)
            if (p.Inlines[i] is Run { Text.Length: > 0 } r)
            {
                if (LinkOf(r) == null && BareLength(r.Text!, all: true) > 0) _bare ??= r;
                _spaced = r;
            }
        if (from == 0 && p.ListType != ListKind.None) _bare = null; // the marker is text outside a group
        else if (_bare == null || (_bare == _spaced && BareLength(_bare.Text!, all: false) == 0)) _bare = _spaced = null;
    }

    // How much of a run goes out without a group: all of it, or all but its last character. No line break at the end of
    // that: after one Hangul starts over, and there is no text before the group.
    private static int BareLength(string text, bool all)
    {
        int i = text.Length;
        if (!all)
        {
            i--;
            while (i > 0 && text[i] <= ' ') i--;
            if (i > 0 && char.IsLowSurrogate(text[i])) i--;
        }
        while (i > 0 && text[i - 1] is ('\n' or '\r')) i--;
        return i;
    }

    private static string? LinkOf(Run r) => string.IsNullOrEmpty(r.NavigateUri) ? null : HtmlDocumentFormatter.SafeHref(r.NavigateUri);

    private static readonly Color QuoteBar = Color.FromArgb(255, 192, 192, 192); // the editor's (QuoteBarColor)

    // A length in twips, rounded: cut off, some sizes lost a twip at every save (WritePict). RTF has none below 0, and a
    // host's model need not hold a number. The bound leaves room for what is added to it.
    private static int Twips(double px) => double.IsNaN(px) ? 0 : (int)Math.Round(Math.Clamp(px * 15, 0, int.MaxValue / 4));

    // A list item's marker, in the legacy RTF list representation Word itself writes: the literal
    // fallback text inside {\pntext …}, plus a {\*\pn …} definition of the list.
    //
    // It used to be written as BARE TEXT followed by \tab, and that injected the glyph into the document's
    // content on the way back in — a bulleted item reopened as the plain text "•\t항목", list gone, bullet
    // now part of what the user typed. Save as .rtf and reopen and every list item had grown a "•<tab>"
    // prefix. No round-trip fuzz could see it, because the result is PERFECTLY IDEMPOTENT: cycle 2 reads
    // back exactly what cycle 1 produced, and the marker is only written for a paragraph that still has a
    // ListType — which this one no longer has. (Found by a human pasting into HWP and noticing a stray ■.)
    //
    // Both groups are ones our reader already drops: `pntext` is in its skip list, and `{\*\pn}` is an
    // ignorable destination. So the fallback text stays available to other readers and stays out of our
    // content, which is exactly the split the bare form could not express.
    private void WriteListMarker(Paragraph p, int ordered)
    {
        // `{\*\armkb<code>}` / `{\*\armkn<code>}` — ours, ignorable, so every other reader skips it. It
        // says: the text that follows, up to and including the next \tab, is the MARKER, not content —
        // and the code carries the exact style (b = bullet, n = numbered), which is more than any standard
        // construct expresses.
        //
        // Why not the standard `{\pntext …}{\*\pn …}` pair (which this did emit for one commit): HWP skips
        // BOTH of them, so the markers vanished from HWP entirely — measured from a real paste. Word does
        // honour `{\*\pn}` and made real lists from it, but a bullet that disappears in one of the two
        // targets is worse than a bullet that is literal text in both. The literal text is what every
        // reader can render; the tag is what keeps it out of OUR content. (Reading `{\*\pn}` is still
        // wired up, because WORD writes it and that gives an incoming Word list its ListType.)
        string marker = ListMarkers.Text(p.ListType, p.ListMarker, ordered);
        // The nesting level, ahead of the marker tag: it tells the reader how much gutter the \li above
        // included so it can be taken back out, and it restores ListLevel, which RTF otherwise loses.
        // \plain: the marker stands outside any group, and Hangul drew the shading of an earlier paragraph behind it.
        _body.Append(@"\plain{\*\arlvl").Append(Math.Clamp(p.ListLevel, 0, 8)).Append('}');
        _body.Append(p.ListType == ListKind.Bullet ? @"{\*\armkb" : @"{\*\armkn")
             .Append(RtfDocumentFormatter.MarkerCode(p.ListMarker)).Append('}');
        WriteEscaped(marker);
        _body.Append(@"\tab ");
    }


    private void WriteParagraph(Paragraph p, int ordered)
    {
        WriteParagraphProps(p);

        // Whether anything has been written into the paragraph currently open. Only a paragraph with
        // content needs closing with \par before a table interrupts it; without this an inline table that
        // is the FIRST thing in its host paragraph — the ordinary "글자처럼 취급" shape, where the table is
        // all the paragraph holds — emitted a \par against an empty paragraph and Word/HWP showed a blank
        // line above the table. (The empty paragraph AFTER a table is different: RTF requires one.)
        bool wrote = false;

        if (p.ListType != ListKind.None)
        {
            WriteListMarker(p, ordered);
            wrote = true;
        }

        for (int i = 0; i < p.Inlines.Count; i++)
        {
            var inline = p.Inlines[i];
            if (inline is Run r && !string.IsNullOrEmpty(r.Text)) { WriteRun(r); wrote = true; }
            else if (inline is InlineImage img && PictBytes(img.RawBytes, img.MimeType, img.Image) is { } ipic)
            { WritePict(ipic.bytes, ipic.mime, img.Width, img.Height, inline: true); wrote = true; }
            else if (inline is InlineTable itbl)
            {
                // An INLINE table ("treat as character") lives in the paragraph's text flow, but RTF has
                // no inline grid: the only way to keep it a TABLE is to close this paragraph, emit real
                // rows, and reopen the paragraph for whatever follows — which is exactly what Word does
                // for a table between two runs of text. Flattening it to tab-separated text (the first
                // attempt) kept the words but lost the grid, which reads as "the table disappeared".
                // A trailing empty paragraph is deliberate: RTF requires a paragraph after a table.
                bool opensHost = !wrote; // nothing preceded it, so no \par closes a host paragraph below
                if (wrote) _body.Append(@"\par").Append('\n');
                // Ours, and deliberately an ignorable destination: {\*\...} groups are skipped by
                // definition, so every other reader still sees exactly the block-level table it saw
                // before. Our own reader takes the marker and puts the table back on the text line, so
                // RTF joins .flow/JSON/HTML in round-tripping an inline table through our save/load.
                // The parameter says whether the table OPENS its host paragraph: without it the reader
                // cannot tell that shape from "text, table, more text" and reattaches the table to the
                // PREVIOUS paragraph, swallowing it.
                _body.Append(opensHost ? @"{\*\arinline1}" : @"{\*\arinline0}");
                WriteTable(itbl.Table);   // ends with \pard\plain
                WriteParagraphProps(p, i + 1);
                wrote = false;            // the reopened paragraph starts empty again
                continue;
            }
        }
        _body.Append(@"\par").Append('\n');
    }

    // A heading's bold and size are on its runs (HeadingStyle), so a run is written as it is. This used to add
    // \b to every heading run and the heading size to unsized ones, mirroring the renderer that forced them —
    // which would now re-bold heading text the user un-bolded.
    private void WriteRun(Run r)
    {
        // Hyperlink as a real field: {\field{\*\fldinst{HYPERLINK "url"}}{\fldrslt {...}}} — Word/HWP
        // then keep the target address (the bare \ul form only looked like a link).
        // A script link does not leave, whatever put it in the document — the HTML writer's rule — and a quote would end the
        // field's address early (Word reads what follows as switches; this reader cut the address there). 2026-11-08.
        string? href = LinkOf(r);
        bool link = href != null;
        string text = r.Text!;
        if (r == _bare) // see PlanSpacing
        {
            int cut = BareLength(text, all: r != _spaced);
            WriteFormat(r, link);
            WriteEscaped(text[..cut]);
            _body.Append(@"\plain"); // what comes next is a group or a control word
            if (cut == text.Length) return;
            text = text[cut..];
        }
        if (link)
            _body.Append(@"{\field{\*\fldinst{HYPERLINK """).Append(EscapeText(FieldAddress(href!))).Append("\"}}{\\fldrslt ");
        // The \ul below is the link's look (other readers show a link by it), not the run's own: marked, for this reader alone.
        if (link && !r.TextDecorations.HasFlag(TextDecorationFlags.Underline)) _body.Append(@"{\*\arnoul}");
        _body.Append('{');
        if (r == _spaced) _body.Append(@"\sl").Append(_hangulSl).Append(@"\slmult1");
        WriteFormat(r, link);
        WriteEscaped(text);
        _body.Append('}');
        if (link) _body.Append("}}");
        if (r != _spaced) return;
        // This editor up to 1.4.1 takes the last there is for the paragraph's, whatever group it is in, one to skip as well: the
        // paragraph's own once more, in a group that everything else skips. (A plain one Hangul reads before a \cell.)
        if (_unset) _body.Append(@"{\*\arsl}");
        else _body.Append(@"{\*\arpsl\sl").Append(_wordSl).Append(@"\slmult1}");
    }

    // A backslash is two in a field; one that is the address's only one and its first stays one (RtfParser.FieldText).
    private static string FieldAddress(string href)
        => href.Replace("\"", "%22") is var s && s.LastIndexOf('\\') > 0 ? s.Replace(@"\", @"\\") : s;

    private void WriteFormat(Run r, bool link)
    {
        if (r.FontWeight.IsBold()) _body.Append(@"\b");
        if (r.FontStyle != FontStyle.Normal) _body.Append(@"\i"); // oblique too: RTF has one slant
        if (r.TextDecorations.HasFlag(TextDecorationFlags.Underline) || link) _body.Append(@"\ul");
        if (r.TextDecorations.HasFlag(TextDecorationFlags.Strikethrough)) _body.Append(@"\strike");
        int f = FontIndex(r.FontFamily);
        if (f > 0) _body.Append($@"\f{f}");
        double size = r.FontSize <= 0 ? 10 : r.FontSize; // pt; body default
        _body.Append($@"\fs{(int)Math.Round(size * 2)}"); // \fs is half-points
        int c = ColorIndex(r.Foreground);
        if (c > 0) _body.Append($@"\cf{c}");
        int hb = ColorIndex(r.Background, blackIsDefault: false);
        if (hb > 0) _body.Append(IsWordHighlight(_colors[hb - 1]) ? $@"\highlight{hb}" : $@"\chshdng0\chcbpat{hb}");
        _body.Append(' ');
    }

    // Word has sixteen highlight colours and draws \highlight in the nearest: orange was yellow there, a light grey white. Any
    // other colour is shading, which Word and Hangul draw as it is and Hangul writes itself (measured 2026-12-25). The sixteen
    // stay a highlight: Word's pen takes it off again, and it is all that RichEdit (WordPad) and this editor up to 1.4.1 read.
    private static bool IsWordHighlight(Color c)
    {
        static bool Of(Color c, byte on) => (c.R == 0 || c.R == on) && (c.G == 0 || c.G == on) && (c.B == 0 || c.B == on);
        return Of(c, 255) || Of(c, 128) || (c.R == 192 && c.G == 192 && c.B == 192);
    }

    // depth 1 = a top-level table (\cell/\row); deeper = a table inside a cell, written as Word does with
    // \itapN + \nestcell/\nestrow so it comes back as a real nested table instead of flattened text.
    private void WriteTable(TableBlock tb, int depth = 1)
    {
        var anchors = Anchors(tb);
        var edges = ColumnEdges(tb);
        for (int row = 0; row < tb.Rows; row++)
        {
            // The row definition (\trowd + every \cellx) is emitted TWICE at the top level: once before
            // the cell text and once again immediately before \row. The spec allows the single form, but
            // Word writes the repeated form and strict readers — HWP among them — need the definition
            // still in scope at \row. Without the repeat HWP dropped the row structure entirely and
            // pasted the cells as plain lines (the "표가 사라져" report).
            string rowDef = BuildRowDefinition(tb, row, anchors, edges);

            if (depth == 1) _body.Append(@"\pard").Append(rowDef);
            for (int col = 0; col < tb.Columns; col++)
            {
                var (ar, ac) = anchors[row, col];
                var (cs, _) = tb.SpanOf(ar, ac);
                // One cell per horizontal span — the row definition emits one \cellx for it, and the two
                // must agree or the reader loses the row. (Vertically covered slots still get their own
                // cell; only the horizontal run collapses.)
                if (col != ac + cs - 1) continue;

                // \itapN = nesting depth; modern readers use it to tell table paragraphs from body text.
                _body.Append(@"\pard\intbl\itap").Append(depth);
                if (row == 0 && ac == 0) WriteExactWidths(tb, edges); // in the cell: Hangul minds what stands around a \trowd
                // Only the merge anchor carries content; a vertically covered slot emits an empty cell.
                if (ar == row) WriteCellContent(tb.Cells[row][ac], depth);
                _body.Append(depth == 1 ? @"\cell" : @"\nestcell");
            }
            if (depth == 1)
                _body.Append(rowDef).Append(@"\row").Append('\n');
            else
                // \nesttableprops is ignorable, so a reader that doesn't do nested tables still sees the
                // cell text rather than a corrupt document. \nonesttables is the same fallback for very
                // old readers — our own parser skips it so its \par doesn't land in the parent cell.
                _body.Append(@"{\*\nesttableprops").Append(rowDef).Append(@"\nestrow}{\nonesttables\par}").Append('\n');
        }
        // \plain too: reset the character formatting the last cell left in scope, so body text after the
        // table doesn't inherit it.
        if (depth == 1) _body.Append(@"\pard\plain").Append('\n');
    }

    // Everything a cell can hold: several paragraphs (separated by \par), block images, dividers, and
    // tables — nested ones and the inline tables living in a cell paragraph, both written one \itap
    // deeper. It ends at this cell's own depth, in its last paragraph: a \pard before \cell took that one's properties.
    private void WriteCellContent(TableCell cell, int depth)
    {
        bool first = true;

        // A nested table leaves \itap at ITS depth and consumes the paragraph properties. Anything this
        // cell writes afterwards has to re-open the cell's own level first, or Word books that text into
        // the deeper table and drops it (a paragraph after a nested table vanished entirely).
        // `resume` is the paragraph whose remaining inlines continue after the nested table: \pard threw
        // its properties away, so they have to be restated or the tail of the paragraph loses the
        // alignment/indent/spacing that its head had. Null when a whole block (not a paragraph) follows,
        // because the next paragraph states its own.
        void ReopenCell(Paragraph? resume = null, int from = 0)
        {
            _body.Append(@"\pard\intbl\itap").Append(depth);
            if (resume != null) WriteParagraphPropsBody(resume, inCell: true, from); // ends with its own delimiter space
            // A fresh paragraph is now open at this cell's level, so the next block writes straight into
            // it rather than prefixing another \par (which would leave a blank line).
            first = true;
        }
        // Terminate whatever this cell has written so far before descending into a nested table. Without
        // it the preceding paragraph's text is not closed and Word glues it onto the first nested cell.
        // Right after another table too (nothing in the paragraph, and it is not the cell's first): rows after rows are one
        // table to every reader (see Build), and two on one line of the cell came back as one (1.5.0).
        bool hadTable = false;
        void WriteNested(TableBlock table)
        {
            if (!first || hadTable) _body.Append(@"\par ");
            WriteTable(table, depth + 1);
            hadTable = true;
        }
        // A block after the cell's first: the paragraph before it ends and its properties with it. Without \pard a list
        // item's hanging indent or a shading carried into the next paragraph of the cell (upstream #116); the one a table
        // left open (ReopenCell) has the properties of the line the table was on, and nothing in it to end.
        void NextBlock()
        {
            if (!first) _body.Append(@"\par ");
            if (!first || hadTable)
            {
                _body.Append(@"\pard\intbl");
                if (depth > 1) _body.Append(@"\itap").Append(depth);
            }
            first = false;
        }
        // A picture or divider: its line does not take that paragraph's alignment or list along.
        void NextLine()
        {
            bool opens = !first || hadTable;
            NextBlock();
            if (opens) _body.Append(' ');
        }

        var ordCounters = new List<int>(); // a cell counts on its own, as the render does
        foreach (var blk in cell.Blocks)
        {
            int ordered = NextOrdered(blk, ordCounters);
            if (blk is Paragraph cpara)
            {
                NextBlock();
                // This paragraph's OWN alignment / indent / line spacing. The cell prelude opens with
                // `\pard\intbl\itapN` and used to hardcode `\ql`, so every cell paragraph exported as
                // left-aligned, un-indented and single-spaced no matter what it was — while the identical
                // paragraph at the top level exported correctly. These are paragraph properties in scope
                // until the next \par or \pard, so stating them here is all that was missing.
                WriteParagraphPropsBody(cpara, inCell: true); // ends with its own delimiter space
                if (cpara.ListType != ListKind.None) WriteListMarker(cpara, ordered);
                for (int i = 0; i < cpara.Inlines.Count; i++)
                {
                    var inline = cpara.Inlines[i];
                    if (inline is InlineTable it)
                    {
                        WriteNested(it.Table);
                        ReopenCell(cpara, i + 1); // the rest of this paragraph belongs to THIS cell, not the inner table
                        continue;
                    }
                    if (inline is Run r && !string.IsNullOrEmpty(r.Text)) WriteRun(r);
                    else if (inline is InlineImage cii && PictBytes(cii.RawBytes, cii.MimeType, cii.Image) is { } cipic)
                        WritePict(cipic.bytes, cipic.mime, cii.Width, cii.Height, inline: true);
                    else continue;
                    // Written after a table on the line as well: the next paragraph of the cell was joined to it (1.5.0).
                    first = false;
                }
            }
            else if (blk is TableBlock nested)
            {
                WriteNested(nested);
                ReopenCell();
            }
            else if (blk is ImageBlock cib && PictBytes(cib.RawBytes, cib.MimeType, cib.Image) is { } cbpic)
            {
                NextLine();
                WritePict(cbpic.bytes, cbpic.mime, cib.Width, cib.Height, inline: false);
            }
            else if (blk is DividerBlock)
            {
                NextLine(); // no per-cell rule in this subset; the break keeps blocks separated
            }
        }
    }

    // Where each column ends, in twips: rounded from the running sum, so a column dragged to 100.7px is not cut to 100, and no
    // column is nothing wide (two \cellx at one place are one edge to a reader, and the cell between them is gone).
    private static int[] ColumnEdges(TableBlock tb)
    {
        var edges = new int[tb.Columns];
        double sum = 0;
        for (int col = 0; col < tb.Columns; col++)
        {
            sum += Width(tb, col);
            int edge = (int)Math.Round(Math.Min(sum * 15, int.MaxValue / 2));
            edges[col] = Math.Max(edge, (col == 0 ? 0 : edges[col - 1]) + 1);
        }
        return edges;
    }

    private static double Width(TableBlock tb, int col) => col < tb.ColumnWidths.Count ? tb.ColumnWidths[col] : 100;

    // The widths themselves, when the edges do not say them, for this reader alone.
    private void WriteExactWidths(TableBlock tb, int[] edges)
    {
        bool same = true;
        for (int c = 0; c < tb.Columns; c++) same &= (edges[c] - (c == 0 ? 0 : edges[c - 1])) / 15.0 == Width(tb, c);
        if (same) return;
        _body.Append(@"{\*\arcw");
        for (int c = 0; c < tb.Columns; c++) _body.Append(' ').Append(Width(tb, c).ToString("R", CultureInfo.InvariantCulture));
        _body.Append('}');
    }

    // "\trowd" + the per-cell properties and \cellx boundaries for one row. Built as a string because
    // WriteTable emits it both before the cells and again before \row (see there). Not static: cell
    // shading has to register its colour in the document's colour table (ColorIndex).
    private string BuildRowDefinition(TableBlock tb, int row, (int r, int c)[,] anchors, int[] edges)
    {
        var d = new StringBuilder();
        // \trgaph = half the gap between cell text and border; \trleft = row origin. Word always writes
        // both, and readers that default them differently otherwise lay the row out at the wrong offset.
        // The origin is the table's indent, and the \cellx below count from the margin, not from it.
        int left = Twips(tb.Indent), height = row < tb.RowHeights.Count ? Twips(tb.RowHeights[row]) : 0;
        d.Append(@"\trowd\trgaph108");
        if (height > 0) d.Append(@"\trrh").Append(height); // at least so high, as the model means it
        d.Append(@"\trleft").Append(left);
        // Pin the row's width and turn AUTOFIT OFF. Without this Word stretches a pasted table to the full
        // text column — reported from a real paste — because its default on paste is to fit the window,
        // and the \cellx positions alone do not say "this width is intentional". \trftsWidth3 = the width
        // that follows is absolute twips; \trwWidth is the row's total.
        d.Append(@"\trautofit0\trftsWidth3\trwWidth").Append(tb.Columns > 0 ? edges[^1] : 0);
        for (int col = 0; col < tb.Columns; col++)
        {
            var (ar, ac) = anchors[row, col];
            var (cs, rs) = tb.SpanOf(ar, ac);

            // HORIZONTAL merge is expressed geometrically: the merged span is ONE cell whose \cellx sits
            // at the far edge, so covered columns contribute width but no \cellx of their own. This is the
            // base RTF table model; Word also accepts the flag form (one \cellx per column with
            // \clmgf/\clmrg), but HWP does not — it dissolved the merge and showed the covered columns as
            // separate empty cells. Word reads the geometric form correctly too, so one form serves both.
            // (Writer rule, re-learned: the target is real readers, not the spec.)
            // Emit at the LAST column of the horizontal span, so \cellx is the merged cell's right edge
            // and it has swallowed every covered column's width.
            if (col != ac + cs - 1) continue;

            // VERTICAL merge has no geometric encoding — every row still has a cell in this column — so it
            // keeps the flag form, which HWP does honour.
            if (rs > 1) d.Append(row == ar ? @"\clvmgf" : @"\clvmrg");
            switch (tb.Cells[ar][ac].VerticalAlignment)
            {
                case CellVerticalAlignment.Center: d.Append(@"\clvertalc"); break;
                case CellVerticalAlignment.Bottom: d.Append(@"\clvertalb"); break;
            }
            // Cell shading uses the colour table, like text colour. Without it the cell background set
            // in the editor (right-click ▸ 셀 배경색) was dropped by every RTF consumer — including our
            // own reader, so it didn't even survive our save/load.
            // blackIsDefault: false — a black cell background is a real choice, not "unset" (same reason
            // highlights pass it; index 0 means "no shading" here).
            int bg = ColorIndex(tb.Cells[ar][ac].Background, blackIsDefault: false);
            if (bg > 0) d.Append($@"\clcbpat{bg}");
            // Per-cell borders (single line, ~0.5pt) on all four sides — must precede this cell's
            // \cellx. Without them HWP/Word render the table with no visible lines (transparent grid).
            if (tb.HasBorders)
                d.Append(@"\clbrdrt\brdrs\brdrw10\clbrdrl\brdrs\brdrw10\clbrdrb\brdrs\brdrw10\clbrdrr\brdrs\brdrw10");
            d.Append($@"\cellx{left + edges[col]}");
        }
        return d.ToString();
    }

    // TableBlock.AnchorOf for every position at once. It looks for the anchor through the merged area, and asked for each
    // position of one merge of 90 x 500 it took three seconds.
    private static (int r, int c)[,] Anchors(TableBlock tb)
    {
        var at = new (int r, int c)[tb.Rows, tb.Columns];
        for (int r = 0; r < tb.Rows; r++)
            for (int c = 0; c < tb.Columns; c++) at[r, c] = (r, c);
        foreach (var (r, c, _) in tb.LogicalCells())
        {
            var (cs, rs) = tb.SpanOf(r, c);
            for (int y = r; y < Math.Min(tb.Rows, r + rs); y++)
                for (int x = c; x < Math.Min(tb.Columns, c + cs); x++)
                    if (tb.IsCovered(y, x)) at[y, x] = (r, c);
        }
        return at;
    }

    // {\*\shppict{\pict ...}} ??the modern wrapper our parser un-skips; bytes go out as hex, size in twips.
    // The bytes to write for an image element. RawBytes are the source of truth; an image that was set
    // as a decoded bitmap instead (the `Image` setter clears RawBytes by design) is PNG-encoded — the
    // same fallback DocumentSerializer.PoolImage and HtmlDocumentFormatter.ImgTag have always applied.
    // RTF was the one writer missing it, so such a picture vanished from .rtf saves AND from every
    // clipboard copy, since the RTF flavour is the one Word and HWP prefer.
    private static (byte[] bytes, string? mime)? PictBytes(byte[]? rawBytes, string? mime, Microsoft.Graphics.Canvas.CanvasBitmap? bmp)
    {
        if (rawBytes != null) return (rawBytes, mime);
        var encoded = ImageEncoder.ToPngBytes(bmp);
        return encoded == null ? null : (encoded, "image/png");
    }

    private void WritePict(byte[] bytes, string? mime, double w, double h, bool inline)
    {
        // Ours: which the picture was (see the reader's "arpicinl"): it otherwise goes by size.
        _body.Append(inline ? @"{\*\arpicinl}" : @"{\*\arpicblk}");
        _body.Append(@"{\*\shppict{\pict");
        _body.Append(mime != null && mime.Contains("jpeg", StringComparison.OrdinalIgnoreCase) ? @"\jpegblip" : @"\pngblip");
        // Natural pixel size (\picw/\pich) alongside the display goals: some consumers (HWP notably)
        // ignore or misplace a \pict that only carries goals.
        var (nw, nh) = ImageInfo.GetPixelSize(bytes);
        if (nw > 0 && nh > 0) _body.Append($@"\picw{(int)nw}\pich{(int)nh}");
        // Rounded: cut off, a picture could lose a twip at every save (499 / 15 * 15 is 498.99… for some sizes).
        if (w > 0) _body.Append($@"\picwgoal{Math.Max(1, (int)Math.Round(w * 15))}");
        if (h > 0) _body.Append($@"\pichgoal{Math.Max(1, (int)Math.Round(h * 15))}");
        _body.Append(' ');
        // This runs on EVERY copy that contains an image (SetClipboardFromSelection writes RTF). A per-byte
        // ToString("x2") loop once allocated a string per byte; one ToHexStringLower after it still made a
        // string of the whole payload before appending it.
        AppendHexLower(_body, bytes);
        _body.Append("}}");
    }

    // Hex straight into the builder, a slice at a time: no string of the whole payload is ever made.
    private static void AppendHexLower(StringBuilder sb, ReadOnlySpan<byte> data)
    {
        const int SliceBytes = 32 * 1024;
        char[] chars = System.Buffers.ArrayPool<char>.Shared.Rent(SliceBytes * 2);
        try
        {
            while (!data.IsEmpty)
            {
                var slice = data[..Math.Min(SliceBytes, data.Length)];
                Convert.TryToHexStringLower(slice, chars, out int written);
                sb.Append(chars, 0, written);
                data = data[slice.Length..];
            }
        }
        finally { System.Buffers.ArrayPool<char>.Shared.Return(chars); }
    }

    private int FontIndex(string? family)
    {
        if (string.IsNullOrEmpty(family)) return 0;
        if (_fontIndex.TryGetValue(family, out var i)) return i;
        i = _fonts.Count;
        _fonts.Add(family);
        _fontIndex[family] = i;
        return i;
    }

    private int ColorIndex(Color? c, bool blackIsDefault = true)
    {
        if (c is not { } col) return 0;
        // RTF colours have no alpha: a translucent one goes as it looks on white. (Dropped, a faint grey was a black fill.)
        if (col.A == 0 && !blackIsDefault) return 0; // a clear fill is none
        if (col.A is > 0 and < 255)
        {
            byte OnWhite(byte v) => (byte)Math.Round(255 + (v - 255) * (col.A / 255.0));
            col = Color.FromArgb(255, OnWhite(col.R), OnWhite(col.G), OnWhite(col.B));
        }
        // Black is the default text colour ??no \cf needed (matches the model default where a null
        // foreground also renders black). Highlights pass blackIsDefault: false — index 0 means
        // "no highlight" there, so a black highlight must get a real colour-table entry.
        if (blackIsDefault && col.R == 0 && col.G == 0 && col.B == 0) return 0;
        uint key = ((uint)col.R << 16) | ((uint)col.G << 8) | col.B;
        if (_colorIndex.TryGetValue(key, out var i)) return i;
        _colors.Add(col);
        i = _colors.Count; // 1-based: \colortbl entry 0 is the auto colour
        _colorIndex[key] = i;
        return i;
    }

    // A font's name in its table entry. Word and the Rich Edit control know no \uN there ("맑은 고딕" was "맑? 고?", and its
    // text in some other font), but read a name in the bytes of the entry's character set, which for these is the Korean one.
    // A name that has no bytes in it stays in \uN.
    private static string FontName(string name)
    {
        if (Ascii.IsValid(name)) return " " + EscapeText(name);
        try
        {
            var sb = new StringBuilder(@"\fcharset129 ");
            foreach (char ch in name)
                if (ch < 128) sb.Append(EscapeText(ch.ToString()));
                else foreach (byte b in Korean.GetBytes(ch.ToString())) sb.Append(@"\'").Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return sb.ToString();
        }
        catch (EncoderFallbackException) { return " " + EscapeText(name); }
    }

    private static readonly Encoding Korean = CodePagesEncodingProvider.Instance.GetEncoding(949, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;

    private void WriteEscaped(string text) => _body.Append(EscapeText(text));

    private static string EscapeText(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char ch in text)
        {
            if (ch == '\\' || ch == '{' || ch == '}') sb.Append('\\').Append(ch);
            else if (ch == '\n') sb.Append(@"\line ");
            else if (ch == '\r') { /* skip */ }
            else if (ch < 128) sb.Append(ch);
            else { int code = ch > 0x7FFF ? ch - 0x10000 : ch; sb.Append(@"\u").Append(code.ToString(CultureInfo.InvariantCulture)).Append('?'); }
        }
        return sb.ToString();
    }
}
