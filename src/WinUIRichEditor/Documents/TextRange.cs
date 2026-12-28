using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace WinUIRichEditor.Documents;

/// <summary>A logical range between two <see cref="TextPointer"/> positions in a <see cref="FlowDocument"/>.
/// Supports text extraction, deletion, and property (formatting) application across paragraph boundaries.</summary>
public class TextRange
{
    private TextPointer _start;
    private TextPointer _end;

    /// <summary>The start (earlier) position of the range.</summary>
    public TextPointer Start => _start;
    /// <summary>The end (later) position of the range.</summary>
    public TextPointer End => _end;

    /// <summary>Creates a range from two positions (order does not matter; the earlier becomes <see cref="Start"/>).</summary>
    public TextRange(TextPointer position1, TextPointer position2)
    {
        ArgumentNullException.ThrowIfNull(position1);
        ArgumentNullException.ThrowIfNull(position2);
        if (position1.CompareTo(position2) <= 0)
        {
            _start = position1;
            _end = position2;
        }
        else
        {
            _start = position2;
            _end = position1;
        }
    }

    /// <summary><see langword="true"/> when Start and End are at the same position (nothing selected).</summary>
    public bool IsEmpty => _start.CompareTo(_end) == 0;

    // ---- what the range covers ----------------------------------------------------------------------------------
    // Every operation below goes by one rule (PositionOrder.Span): a paragraph's covered part is the offsets between
    // the endpoints in POSITION order, where an inline table's cells sit inside their host at the table's place.
    // Each operation used to walk the paragraph list from the start's to the end's with its own trimming at the two
    // ends; three of those trimmings were fixed one path at a time (round 35, 2026-10-15, 2026-10-17), and a
    // selection from after an inline table back into it was still read inside out — one Shift+Left and Delete
    // emptied every other cell of the table (pre-publish audit, 2026-10-18).

    internal readonly record struct CoveredPart(Paragraph Paragraph, int From, int To, bool InsideCoveredObject);

    // The paragraphs the range touches, in document order, each with the part it covers (From < To), plus the start
    // and end paragraphs even where they cover nothing (a copied paragraph break). InsideCoveredObject marks a
    // paragraph in an inline table that a covered part of its host takes whole: that table is one object to delete
    // or copy, not a range of cells.
    internal List<CoveredPart> Covered() => Covered(out _);

    // `index`: the covered paragraphs' place in the document order, for PositionOrder.Compare (null where the range
    // has no document to order in) — so the position sort below need not walk the document per comparison.
    private List<CoveredPart> Covered(out Func<Paragraph, int>? index)
    {
        index = null;
        var result = new List<CoveredPart>();
        var sp = _start.Paragraph;
        var ep = _end.Paragraph;
        if (sp == null || ep == null) return result;
        var doc = GetFlowDocument(sp);
        if (doc == null)
        {
            if (ReferenceEquals(sp, ep)) result.Add(new CoveredPart(sp, _start.Offset, Math.Max(_start.Offset, _end.Offset), false));
            return result;
        }

        var startTop = TopLevelBlockOf(doc, sp);
        var endTop = TopLevelBlockOf(doc, ep);
        int si = startTop != null ? doc.Blocks.IndexOf(startTop) : -1;
        int ei = endTop != null ? doc.Blocks.IndexOf(endTop) : -1;
        if (si < 0 || ei < si) return result;

        // Only the top-level blocks from the start's to the end's can hold a covered paragraph.
        var order = new Dictionary<Paragraph, int>();
        var paras = new List<Paragraph>();
        for (int b = si; b <= ei; b++)
            foreach (var p in BlockWalk.Paragraphs(new[] { doc.Blocks[b] })) { order[p] = order.Count; paras.Add(p); }
        int Index(Paragraph p) => order.TryGetValue(p, out int i) ? i : -1;
        index = Index;

        var spans = new Dictionary<Paragraph, (int From, int To)>();
        foreach (var p in paras)
        {
            var span = PositionOrder.Span(p, GetParagraphLength(p), _start, _end, Index);
            // Every paragraph with a position in the range, an EMPTY one included: it covers no character but is a line
            // of the selection — dropped, a blank line between two selected paragraphs vanished from the copied text
            // (the AOT sweep's read-back came back one line short, 2026-10-18).
            if (span.From >= 0)
                spans[p] = (span.From, Math.Max(span.From, span.To));
        }
        (int, int) SpanOf(Paragraph h) => spans.TryGetValue(h, out var s) ? s : (0, 0);
        foreach (var p in paras)
            if (spans.TryGetValue(p, out var s))
                result.Add(new CoveredPart(p, s.From, s.To, PositionOrder.InsideCoveredObject(p, SpanOf)));
        return result;
    }

    // The covered parts in POSITION order (an inline table's cells where the table is), for what is read in
    // sequence: the text and the copied runs.
    private List<CoveredPart> CoveredInPositionOrder(bool skipCoveredObjects)
    {
        var parts = Covered(out var index);
        if (skipCoveredObjects) parts.RemoveAll(c => c.InsideCoveredObject);
        // By the order Covered already built (upstream 2026-11-01): TextPointer.CompareTo walks the document on every
        // call, and the sort makes n·log n of them.
        parts.Sort((a, b) => ReferenceEquals(a.Paragraph, b.Paragraph) ? 0
            : index != null ? PositionOrder.Compare(a.Paragraph, a.From, b.Paragraph, b.From, index)
            : new TextPointer(a.Paragraph, a.From).CompareTo(new TextPointer(b.Paragraph, b.From)));
        return parts;
    }

    private static bool HasInlineTable(Paragraph p)
    {
        foreach (var i in p.Inlines) if (i is InlineTable) return true;
        return false;
    }

    // One paragraph with no inline table in it: the range is that paragraph's [start, end) and nothing else.
    private bool IsSimple => ReferenceEquals(_start.Paragraph, _end.Paragraph) && _start.Paragraph is { } p && !HasInlineTable(p);

    /// <summary>Deletes all content covered by this range (across paragraph boundaries).
    /// After deletion, <see cref="Start"/> and <see cref="End"/> both point to the same position.</summary>
    public void Delete()
    {
        if (IsEmpty) return;
        var sp = _start.Paragraph;
        var ep = _end.Paragraph;
        if (sp == null || ep == null) return;

        if (IsSimple)
        {
            DeleteInParagraph(sp, _start.Offset, _end.Offset);
            _end = new TextPointer(sp, _start.Offset);
            return;
        }

        var parts = Covered(); // before anything moves
        var doc = GetFlowDocument(sp);
        if (doc == null)
        {
            // A paragraph in no document (a host's own, before it is added): only a range inside it has a part.
            foreach (var c in parts) DeleteInParagraph(c.Paragraph, c.From, c.To);
            _end = new TextPointer(sp, _start.Offset);
            return;
        }

        // Both ends in ONE block list — the document's top level, or a single table cell: the blocks strictly between
        // them (a spanned image, table or divider too) go, and the two halves join below. The test used to be "is it a
        // top-level block?", which read two paragraphs of the SAME cell as crossing the grid: they never joined, and
        // what lay between them stayed (upstream has the same rule).
        var siblings = SharedContainer(sp, ep);
        if (siblings != null)
        {
            for (int i = siblings.IndexOf(ep) - 1, first = siblings.IndexOf(sp); i > first; i--) siblings.RemoveAt(i);
        }
        else
        {
            // The range crosses a cell boundary. Merging would move text across the grid (the end cell's remainder used
            // to land in the start cell), so the structure stays: the whole top-level blocks between the two ends'
            // top-level blocks go, and the covered paragraphs that remain are cleared below.
            var startTop = TopLevelBlockOf(doc, sp);
            var endTop = TopLevelBlockOf(doc, ep);
            int si = startTop != null ? doc.Blocks.IndexOf(startTop) : -1;
            int ei = endTop != null ? doc.Blocks.IndexOf(endTop) : -1;
            if (si >= 0 && ei > si)
                for (int i = ei - 1; i > si; i--) doc.Blocks.RemoveAt(i);
        }

        // Each paragraph's own part. The offsets are each paragraph's own, so the order does not matter, and a host
        // whose part takes an inline table removes the table with its cells, whatever was deleted in them first.
        foreach (var c in parts) DeleteInParagraph(c.Paragraph, c.From, c.To);

        if (siblings != null) MergeParagraphs(sp, ep, siblings);

        _end = new TextPointer(sp, _start.Offset);
    }

    // True when Delete would change nothing: the range covers no character, takes no block between its ends and
    // joins no two paragraphs. Follows Delete's own cases.
    internal bool DeletesNothing()
    {
        if (IsEmpty) return true;
        var sp = _start.Paragraph;
        var ep = _end.Paragraph;
        if (sp == null || ep == null) return true;
        if (IsSimple) return false; // a non-empty range of one paragraph covers a character
        var doc = GetFlowDocument(sp);
        if (doc != null)
        {
            if (SharedContainer(sp, ep) != null) return false; // they join
            var startTop = TopLevelBlockOf(doc, sp);
            var endTop = TopLevelBlockOf(doc, ep);
            int si = startTop != null ? doc.Blocks.IndexOf(startTop) : -1;
            int ei = endTop != null ? doc.Blocks.IndexOf(endTop) : -1;
            if (si >= 0 && ei > si + 1) return false; // whole blocks between the two
        }
        foreach (var c in Covered()) if (c.From < c.To) return false;
        return true;
    }

    /// <summary>Returns the plain text content of this range (paragraphs joined with newlines;
    /// inline image placeholders are dropped).</summary>
    public string GetText()
    {
        if (IsEmpty) return "";
        var sp = _start.Paragraph;
        var ep = _end.Paragraph;
        if (sp == null || ep == null) return "";

        if (IsSimple)
        {
            return GetParagraphText(sp, _start.Offset, _end.Offset);
        }

        var parts = CoveredInPositionOrder(skipCoveredObjects: false);
        var sb = new StringBuilder();
        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append(GetParagraphText(parts[i].Paragraph, parts[i].From, parts[i].To));
        }
        return sb.ToString();
    }

    /// <summary>Returns cloned <see cref="Run"/>s covering the range with formatting preserved.
    /// Paragraph breaks are represented as <see cref="Run"/>s with <c>Text = "\n"</c>.</summary>
    public List<Run> GetRichRuns()
    {
        var result = new List<Run>();
        if (IsEmpty) return result;
        var sp = _start.Paragraph;
        var ep = _end.Paragraph;
        if (sp == null || ep == null) return result;

        if (IsSimple)
        {
            result.AddRange(GetParagraphRuns(sp, _start.Offset, _end.Offset));
            return result;
        }

        bool first = true;
        foreach (var c in CoveredInPositionOrder(skipCoveredObjects: false))
        {
            if (!first) result.Add(new Run { Text = "\n" });
            first = false;
            result.AddRange(GetParagraphRuns(c.Paragraph, c.From, c.To));
        }
        return result;
    }

    private List<Run> GetParagraphRuns(Paragraph p, int startOffset, int endOffset)
    {
        var result = new List<Run>();
        int idx = 0;
        foreach (var inline in p.Inlines)
        {
            int len = InlineLen(inline);
            if (inline is Run run)
            {
                int rs = Math.Max(startOffset, idx);
                int re = Math.Min(endOffset, idx + len);
                if (re > rs)
                {
                    var clone = (Run)run.Clone();
                    clone.Text = run.Text!.Substring(rs - idx, re - rs);
                    result.Add(clone);
                }
            }
            idx += len; // inline images advance the offset but aren't captured in run-based copy
        }
        return result;
    }

    /// <summary>Like <see cref="GetRichRuns"/> but also captures atomic object inlines
    /// (<see cref="InlineImage"/>, <see cref="InlineTable"/>), so an in-app copy/paste preserves them
    /// (the run-only version drops them). Paragraph breaks are <see cref="Run"/>s with <c>Text = "\n"</c>.</summary>
    public List<Inline> GetRichInlines()
    {
        var result = new List<Inline>();
        if (IsEmpty) return result;
        var sp = _start.Paragraph;
        var ep = _end.Paragraph;
        if (sp == null || ep == null) return result;

        if (IsSimple)
        {
            result.AddRange(GetParagraphInlines(sp, _start.Offset, _end.Offset));
            return result;
        }

        // An inline table the range takes whole comes as one object (GetParagraphInlines clones it), not cell by cell.
        bool first = true;
        foreach (var c in CoveredInPositionOrder(skipCoveredObjects: true))
        {
            if (!first) result.Add(new Run { Text = "\n" });
            first = false;
            result.AddRange(GetParagraphInlines(c.Paragraph, c.From, c.To));
        }
        return result;
    }

    private List<Inline> GetParagraphInlines(Paragraph p, int startOffset, int endOffset)
    {
        var result = new List<Inline>();
        int idx = 0;
        foreach (var inline in p.Inlines)
        {
            int len = InlineLen(inline);
            int segStart = idx, segEnd = idx + len;
            idx = segEnd;
            if (len == 0 || segEnd <= startOffset || segStart >= endOffset) continue;
            if (inline is Run run)
            {
                int rs = Math.Max(startOffset, segStart) - segStart;
                int re = Math.Min(endOffset, segEnd) - segStart;
                if (re > rs) { var c = (Run)run.Clone(); c.Text = run.Text!.Substring(rs, re - rs); result.Add(c); }
            }
            else if (inline is not Run && segStart >= startOffset && segEnd <= endOffset)
            {
                // Atomic object inline (image, table): capture it whole when fully inside the range.
                result.Add((Inline)inline.Clone());
            }
        }
        return result;
    }

    /// <summary>Applies <paramref name="styleAction"/> to every <see cref="Run"/> within the range,
    /// splitting runs at boundaries as needed.</summary>
    public void ApplyPropertyValue(Action<Run> styleAction)
    {
        if (IsEmpty) return;
        var sp = _start.Paragraph;
        var ep = _end.Paragraph;
        if (sp == null || ep == null) return;

        if (IsSimple)
        {
            ApplyStyleToParagraph(sp, _start.Offset, _end.Offset, styleAction);
            return;
        }
        // Every covered paragraph, the cells of an inline table the range takes whole included: their text is selected.
        // A blank line among them has no character to style, but what is typed there takes the format of its empty run:
        // left out, "bold" on three lines with a blank one between them wrote plain text in the blank one.
        foreach (var c in Covered())
            if (GetParagraphLength(c.Paragraph) > 0) ApplyStyleToParagraph(c.Paragraph, c.From, c.To, styleAction);
            else if (!OnlyReached(c.Paragraph)) foreach (var r in c.Paragraph.Inlines.OfType<Run>()) StyleEmptyRun(r, styleAction);
    }

    // The blank line a selection of the lines above it ends at the start of (Home, Shift+Down): no more selected than a line
    // of text there would be. Not the last of the document or of a cell, which Select All ends at, nor after another blank
    // line, when there is nothing else the command could be for.
    private bool OnlyReached(Paragraph blank)
        => ReferenceEquals(blank, _end.Paragraph) && _start.Paragraph is { } first && GetParagraphLength(first) > 0
           && !(blank.Parent is FlowDocument doc && ReferenceEquals(doc.Blocks[^1], blank))
           && !(blank.Parent is TableCell cell && ReferenceEquals(cell.Blocks[^1], blank));

    // The paragraph the range only ends at the start of: for a command on paragraphs, not one of them. A blank one by the
    // rule above.
    internal bool OnlyEndsBefore(Paragraph p)
        => _end.Offset == 0 && ReferenceEquals(p, _end.Paragraph) && !ReferenceEquals(p, _start.Paragraph)
           && (GetParagraphLength(p) > 0 || OnlyReached(p));

    // True when styleAction would change the format of a run this range covers. Asked before the undo checkpoint,
    // so a command that changes nothing ("no highlight" on text with none) records nothing. The action runs on a
    // copy of each run — whole, since a piece of a run has the run's format.
    internal bool WouldChange(Action<Run> styleAction)
    {
        if (IsEmpty || _start.Paragraph is not { } sp || _end.Paragraph == null) return false;
        var parts = IsSimple ? new List<CoveredPart> { new(sp, _start.Offset, _end.Offset, false) } : Covered();
        foreach (var c in parts)
        {
            if (c.From >= c.To && (GetParagraphLength(c.Paragraph) > 0 || OnlyReached(c.Paragraph))) continue; // as ApplyPropertyValue
            int at = 0;
            foreach (var inline in c.Paragraph.Inlines)
            {
                int len = InlineLen(inline);
                bool covered = len > 0 ? at < c.To && at + len > c.From : at >= c.From && at <= c.To;
                if (covered && inline is Run r && WouldChange(r, styleAction)) return true;
                at += len;
            }
        }
        return false;
    }

    internal static bool WouldChange(Run r, Action<Run> styleAction)
    {
        var copy = (Run)r.Clone();
        copy.Parent = r.Parent; // an action may ask the run's paragraph (Clear Formatting: its heading level)
        if (string.IsNullOrEmpty(r.Text)) StyleEmptyRun(copy, styleAction); else styleAction(copy);
        return !RunFormatEquals(r, copy);
    }

    // The format of a blank line, which what is typed there takes. Not a link: there is no text for one to be on, and the
    // link dialog showed an address on an empty line that it could not take off.
    internal static void StyleEmptyRun(Run r, Action<Run> styleAction)
    {
        string? link = r.NavigateUri;
        styleAction(r);
        if (r.NavigateUri != null) r.NavigateUri = link;
    }

    private string GetParagraphText(Paragraph p, int startOffset, int endOffset)
    {
        var sb = new StringBuilder();
        foreach (var inline in p.Inlines)
        {
            if (inline is Run r && r.Text != null) sb.Append(r.Text);
            else if (inline is not Run) sb.Append(ObjChar);
        }
        string fullText = sb.ToString();

        if (startOffset < 0) startOffset = 0;
        if (startOffset >= fullText.Length) return "";
        int len = Math.Min(endOffset - startOffset, fullText.Length - startOffset);
        if (len <= 0) return "";
        // Drop image placeholders from copied plain text.
        return fullText.Substring(startOffset, len).Replace(ObjChar.ToString(), "");
    }

    private void DeleteInParagraph(Paragraph p, int startOffset, int endOffset)
    {
        if (startOffset >= endOffset) return;

        SplitRunAtOffset(p, endOffset);
        SplitRunAtOffset(p, startOffset);

        int currentLeft = 0;
        var toRemove = new List<Inline>();
        foreach (var inline in p.Inlines)
        {
            int len = InlineLen(inline);
            if (len > 0 && currentLeft >= startOffset && currentLeft + len <= endOffset)
            {
                toRemove.Add(inline); // removes runs and inline images that fall inside the range
            }
            currentLeft += len;
        }
        foreach (var item in toRemove) p.Inlines.Remove(item);
        // Deleting ALL of a paragraph's text keeps the character format it had (Word's paragraph mark): the
        // first deleted run stays behind, empty, so the next character typed takes its format. Every caller
        // used to refill the emptied paragraph with a plain new Run — so an IME composition in a bold 26pt
        // paragraph, which replaces its composed text on every update, dropped to plain 10pt on the second
        // keystroke, and Backspacing a bold line to empty then typing wrote plain text (issue #92).
        if (!p.Inlines.OfType<Run>().Any() && toRemove.OfType<Run>().FirstOrDefault() is { } keep)
        {
            keep.Text = "";
            keep.NavigateUri = null; // the link went with its text
            p.Inlines.Insert(0, keep);
        }
        CoalesceRuns(p); // removing a run can leave its former neighbours adjacent with equal formatting
    }

    // The link of the zero-length run a text move plants at its drop point, to find that point again after the moved
    // text is deleted (RichEditor.PerformTextDrop). A merge keeps this run, unlike any other empty one.
    internal const string PositionMarkerUri = "winuirich:drop-marker";

    // Joins `source` into `target`, both in `container`, and drops it from that list.
    private static void MergeParagraphs(Paragraph target, Paragraph source, IList<Block> container)
    {
        // Nothing of the first is left (its whole line was selected, or it was blank): what remains is the second, whose
        // format it keeps, as when a blank line above is Backspaced away. A heading became plain text. Two that both keep
        // text take the first one's.
        if (target.Inlines.Sum(InlineLen) == 0 && source.Inlines.Sum(InlineLen) > 0)
        {
            target.CopyFormatFrom(source);
            target.Inlines.Clear();
        }
        bool targetHasAnyInline = target.Inlines.Count > 0;
        foreach (var inline in source.Inlines)
        {
            // An emptied second paragraph keeps a zero-length format run (the first run a delete empties stays, like
            // Word's paragraph mark). Carried onto a target that already has inlines it became a dead run there, and
            // took over the target's format once the target was emptied in turn (upstream #115/#117).
            // The drop marker is empty too, and is the only record of where a move lands: skipped with the rest, a
            // selection dropped further on in its own last paragraph was deleted and never put back.
            if (targetHasAnyInline && inline is Run er && string.IsNullOrEmpty(er.Text)
                && er.NavigateUri != PositionMarkerUri) continue;
            inline.Parent = target;
            target.Inlines.Add(inline);
        }
        source.Inlines.Clear();

        container.Remove(source);
        CoalesceRuns(target); // the boundary runs may now be adjacent with identical formatting
    }

    // The block list that directly holds both paragraphs, `first` before `second`: the document's top level or one
    // table cell, at any depth. Null for one paragraph, for two in different lists, and for the wrong order.
    private static IList<Block>? SharedContainer(Paragraph first, Paragraph second)
    {
        if (ReferenceEquals(first, second) || !ReferenceEquals(first.Parent, second.Parent)) return null;
        IList<Block>? list = first.Parent switch
        {
            FlowDocument d => d.Blocks,
            TableCell tc => tc.Blocks,
            _ => null
        };
        return list != null && list.IndexOf(first) is var i and >= 0 && list.IndexOf(second) > i ? list : null;
    }

    // Merges adjacent <see cref="Run"/>s that share all formatting into one, so an edit (paragraph
    // merge, mid-paragraph delete) doesn't leave the run list fragmented. Text and logical offsets are
    // unchanged — only the run count shrinks — so caret/selection positions stay valid. Inline images
    // act as boundaries (never merged). Shared by the editor's manual merge paths too.
    internal static void CoalesceRuns(Paragraph p)
    {
        for (int i = 0; i < p.Inlines.Count - 1; i++)
        {
            if (p.Inlines[i] is not Run a) continue;
            // All the identical neighbours at once. Joined one by one, the text so far was copied for each of them: a
            // paragraph of 5,000 <br> lines allocated 3.9 GB on load (measured 2026-12-25).
            int end = i + 1;
            while (end < p.Inlines.Count && p.Inlines[end] is Run b && RunFormatEquals(a, b)) end++;
            if (end == i + 1) continue;
            var text = new StringBuilder();
            for (int k = i; k < end; k++) text.Append(((Run)p.Inlines[k]).Text);
            a.Text = text.ToString();
            p.Inlines.RemoveRange(i + 1, end - i - 1);
        }
    }

    // FontWeight is a WinRT struct (Windows.UI.Text.FontWeight) with no == operator, so compare its
    // numeric Weight. Foreground/Background are nullable Color and TextDecorations a flags enum, both
    // value-equatable — no brush/decoration helpers needed (unlike the Avalonia original).
    private static bool RunFormatEquals(Run a, Run b)
        => a.FontWeight.Weight == b.FontWeight.Weight
        && a.FontStyle == b.FontStyle
        && a.FontSize.Equals(b.FontSize)
        && a.FontFamily == b.FontFamily
        && a.NavigateUri == b.NavigateUri
        && a.Foreground.Equals(b.Foreground)
        && a.Background.Equals(b.Background)
        && a.TextDecorations == b.TextDecorations
        && string.Equals(a.Tag, b.Tag, StringComparison.Ordinal);

    // The top-level Block in the document that contains the given paragraph: the paragraph itself if it
    // is a top-level block, otherwise the block it lives under at ANY depth.
    private Block? TopLevelBlockOf(FlowDocument doc, Paragraph p)
    {
        // Up the parent chain: the walk below reads the contents of every block before the paragraph's own, so each
        // paragraph command near the end of a long document cost as much as the document. The walk is for a model
        // whose parents are not wired yet.
        for (object? e = p; e is TextElement te; e = te.Parent)
            if (ReferenceEquals(te.Parent, doc) && te is Block top && doc.Blocks.Contains(top)) return top;
        foreach (var block in doc.Blocks)
            if (BlockHolds(block, p)) return block;
        return null;
    }

    // Whether `b` contains paragraph `p` anywhere beneath it: b itself, a table cell's blocks at any
    // nesting depth, or an inline table hanging off a paragraph's inlines. It used to look exactly one
    // level deep (a TOP-LEVEL table's cells), so a paragraph in a nested or inline table read as "not in
    // this document": TopLevelBlockOf returned null, which made Delete() skip removing the top-level
    // blocks a selection spanned.
    // Membership must agree with BlockWalk.Paragraphs on order and on which cells count, so it comes from
    // the same walk. (This was a third copy of the recursion, and the roadmap's note that "these workers
    // may have more copies" was written after one of them was found a level short.)
    private static bool BlockHolds(Block b, Paragraph p) => BlockWalk.Holds(b, p);

    private FlowDocument? GetFlowDocument(TextElement element)
    {
        object? current = element;
        while (current != null)
        {
            if (current is FlowDocument doc) return doc;
            if (current is TextElement te) current = te.Parent;
            else break;
        }
        return null;
    }

    private void ApplyStyleToParagraph(Paragraph p, int startOffset, int endOffset, Action<Run> styleAction)
    {
        if (startOffset >= endOffset) return;

        SplitRunAtOffset(p, endOffset);
        SplitRunAtOffset(p, startOffset);

        int currentIndex = 0;
        foreach (var inline in p.Inlines)
        {
            int len = InlineLen(inline);
            if (inline is Run run && currentIndex >= startOffset && currentIndex + len <= endOffset)
            {
                styleAction(run);
            }
            currentIndex += len;
        }
        CoalesceRuns(p); // toggling a style back off can make the split runs match their neighbours again
    }

    private void SplitRunAtOffset(Paragraph p, int offset)
    {
        if (offset <= 0) return;

        int currentIndex = 0;
        for (int i = 0; i < p.Inlines.Count; i++)
        {
            int len = InlineLen(p.Inlines[i]);
            if (p.Inlines[i] is Run run)
            {
                int runLen = len;
                if (offset > currentIndex && offset < currentIndex + runLen)
                {
                    int localSplit = offset - currentIndex;

                    string text1 = run.Text!.Substring(0, localSplit);
                    string text2 = run.Text!.Substring(localSplit);

                    run.Text = text1;

                    // Clone() copies every formatting field (a hand-rolled copy once dropped
                    // FontFamily/Background, losing them on the split tail).
                    var newRun = (Run)run.Clone();
                    newRun.Text = text2;
                    newRun.Parent = p;

                    p.Inlines.Insert(i + 1, newRun);
                    return;
                }
            }
            currentIndex += len;
        }
    }

    // An atomic object inline (image, table) counts as a single character position (U+FFFC), matching
    // the editor's logical offset model so split/delete/style ranges stay aligned with the rendered layout.
    private const char ObjChar = '￼';
    private static int InlineLen(Inline i) => i is Run r ? (r.Text?.Length ?? 0) : 1;

    private int GetParagraphLength(Paragraph p)
    {
        int len = 0;
        foreach (var inline in p.Inlines) len += InlineLen(inline);
        return len;
    }
}
