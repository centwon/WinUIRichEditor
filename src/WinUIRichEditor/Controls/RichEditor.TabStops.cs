using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI.Xaml;
using Windows.Foundation;
using WinUIRichEditor.Documents;

namespace WinUIRichEditor.Controls;

// The tabs of a paragraph with tab stops, as AvaloniaRichEditor places them (its issue #132). The rules are Word's, measured
// there (Word 16, its current layout mode):
//
// - A tab goes to the first stop right of it, or past the last one to the next default stop. A stop past the line's end
//   counts as one AT its end. (Common: "\tqr\tx" at the page's right margin, and a line here is a little narrower.)
// - When the first word after the tab does not fit there, the tab and the word go to a new line, and the tab to the first
//   stop of THAT line. What stood before the tab stays where it was. At the start of a line there is no better place: the
//   word is cut, as any word wider than its line.
// - Center, Right and Decimal move the text that stays on the tab's line, never over what is before the tab nor past the
//   line's end.
// - A paragraph that is centred or right-aligned is laid out like a left-aligned one, and each line moves as a whole.
//
// A tab is one character of the layout, an inline object as wide as it was worked out to be: caret, selection, underline and
// highlight need to know nothing about it. An object over a tab character is not as wide as it says, though: DirectWrite takes
// it to the next of its own tab stops (measured 2027-01-02). So the layout has another character there (TabMark).
public partial class RichEditor
{
    // A unit separator: the one character besides the tab itself that ends a run of Hebrew or Arabic as a tab does (bidi
    // class S). With an object character the words of such a line changed places across the tab.
    private const char TabMark = '\u001F';

    // One tab of a paragraph being laid out.
    private sealed class TabPlace
    {
        public int At;                // the paragraph's offset
        public double Size;           // of the font it is typed in
        public int LineStart;         // where the line it is on starts
        public double X, Width;       // from that line's start
        public TabLeader Leader;
        public bool NewLine, NewLineAfter; // a line ends in front of it; behind it
    }

    // A tab stop past x on a line: where it is, and how text lines up there. Place is NaN when there is none.
    private readonly record struct NextTab(double Place, TabAlignment Alignment, TabLeader Leader);

    private const double DefaultTabInterval = 48;

    // Whether any stop can be reached. The one a hanging indent has at the text start cannot: such a paragraph's tabs are as
    // wide as they are without stops.
    private static bool HasTabStops(Paragraph p) => p.TabStops.Count > 0 && p.TabStops[^1].Position > 0;

    // The default stops count from the column's edge, this far left of the text start.
    private static double DefaultStopsStart(Paragraph p) => ParaLeft(p) - 10;

    // The layout's text of a paragraph, and its tabs when they go to tab stops.
    private List<TabPlace>? TabsOf(Paragraph p, ref string text)
    {
        if (!HasTabStops(p) || !text.Contains('\t')) return null;
        var tabs = new List<TabPlace>();
        int off = 0;
        foreach (var inline in p.Inlines)
        {
            if (inline is Run { Text: { } t } r)
                for (int i = t.IndexOf('\t'); i >= 0; i = t.IndexOf('\t', i + 1))
                    tabs.Add(new TabPlace { At = off + i, Size = PtToPx(DrawnRunSize(r, DefaultFontSize)) });
            off += InlineLen(inline);
        }
        text = text.Replace('\t', TabMark);
        return tabs;
    }

    // `words`: the paragraph once more, every word of it on a line of its own.
    private void PlaceTabs(CanvasTextLayout layout, CanvasTextLayout words, List<TabPlace> tabs, Paragraph p, string text, double maxWidth)
    {
        if (p.TextAlignment == TextAlignment.Justify) layout.HorizontalAlignment = CanvasHorizontalAlignment.Left; // TabPlan.Justify
        foreach (var tab in tabs) words.SetInlineObject(tab.At, 1, new SpacerInlineObject(new Size(0, 1), CanvasLineBreakCondition.MustBreak, CanvasLineBreakCondition.MustBreak));
        var plan = new TabPlan(words, tabs, p, text, maxWidth, Document?.DefaultTabStop ?? double.NaN);
        // The plan breaks lines where DirectWrite does, so its first answer stands. It is still DirectWrite that breaks them:
        // where they differ, its line starts are taken and the rest is planned from there. Each round settles a tab more.
        for (int round = 0; ; round++)
        {
            plan.Solve();
            // Kept to the word behind it, unless a line ends there. No higher than any letter of its size.
            foreach (var tab in tabs)
                layout.SetInlineObject(tab.At, 1, new SpacerInlineObject(new Size(tab.Width, LayoutDip(tab.Size)),
                    tab.NewLine ? CanvasLineBreakCondition.MustBreak : CanvasLineBreakCondition.Neutral,
                    tab.NewLineAfter ? CanvasLineBreakCondition.MustBreak : CanvasLineBreakCondition.CannotBreak, BaselineFraction));
            if (round == TabPlan.MaxRounds || !plan.Correct(layout)) break;
        }
        if (p.TextAlignment == TextAlignment.Justify) plan.Justify(layout);
        LastTabRounds = plan.Rounds;
    }

    [ThreadStatic] internal static int LastTabRounds; // test hook: how often the last plan had to be corrected

    // Works out where each tab of a paragraph goes, from the widths of its words measured once.
    private sealed class TabPlan
    {
        internal const int MaxRounds = 8;
        internal int Rounds;

        private readonly CanvasTextLayout _words;
        private readonly List<TabPlace> _tabs;
        private readonly Paragraph _p;
        private readonly string _text;
        private readonly double _maxWidth, _limit, _interval, _gridStart;
        // A word is what a line can end behind, with the spaces that follow it. A tab is one.
        private readonly List<int> _starts = new();   // and where the last one ends
        private readonly List<double> _before = new(); // the width of all text before each, tabs not counted
        private readonly Dictionary<int, int> _knownStart = new(); // tab -> its line's start, where DirectWrite had it elsewhere

        // The line being filled: where it starts, and the x it would put offset 0 at (x of i = Before(i) - _origin).
        private int _lineStart;
        private double _origin;

        internal TabPlan(CanvasTextLayout words, List<TabPlace> tabs, Paragraph p, string text, double maxWidth, double defaultInterval)
        {
            (_words, _tabs, _p, _text, _maxWidth) = (words, tabs, p, text, maxWidth);
            _limit = maxWidth - 0.05; // text placed to END at the line's end must not be a rounding error too wide for it
            _interval = defaultInterval > 0 && double.IsFinite(defaultInterval) ? defaultInterval : DefaultTabInterval;
            _gridStart = DefaultStopsStart(p);
            double y = double.NegativeInfinity, before = 0;
            foreach (var r in words.GetCharacterRegions(0, text.Length)) // by lines, and parts of one that run in two directions
            {
                if (r.LayoutBounds.Y > y + 0.001)
                {
                    y = r.LayoutBounds.Y;
                    _starts.Add(r.CharacterIndex);
                    _before.Add(before);
                }
                before += r.LayoutBounds.Width;
            }
            _starts.Add(text.Length);
            _before.Add(before);
        }

        private int WordAt(int offset)
        {
            int i = _starts.BinarySearch(offset);
            return i >= 0 ? i : ~i - 1;
        }

        private double Before(int offset)
        {
            int w = WordAt(offset);
            double x = _before[w];
            if (offset > _starts[w])
                foreach (var r in _words.GetCharacterRegions(_starts[w], offset - _starts[w])) x += r.LayoutBounds.Width;
            return x;
        }

        private double X(int offset) => Before(offset) - _origin;

        private void NewLine(int at) => (_lineStart, _origin) = (at, Before(at));

        private static bool IsLineBreak(char c) => c is '\n' or '\r' or '\v' or '\f' or '\u0085' or '\u2028' or '\u2029';

        // Where a word ends without the spaces behind it, `to` being where the piece of text it is in does.
        private int EndOf(int word, int to)
        {
            int end = Math.Min(_starts[word + 1], to);
            while (end > _starts[word] && char.IsWhiteSpace(_text[end - 1])) end--;
            return end;
        }

        internal void Solve()
        {
            foreach (var tab in _tabs) tab.NewLine = tab.NewLineAfter = false;
            int k = 0;
            for (int start = 0; start < _text.Length && k < _tabs.Count;)
            {
                int end = start;
                while (end < _text.Length && !IsLineBreak(_text[end])) end++;
                if (_tabs[k].At < end)
                {
                    NewLine(start);
                    Flow(start, _tabs[k].At);
                    for (; k < _tabs.Count && _tabs[k].At < end; k++)
                    {
                        int next = k + 1 < _tabs.Count ? Math.Min(_tabs[k + 1].At, end) : end;
                        if (_knownStart.TryGetValue(k, out int known)) StartLineAt(known, k);
                        Place(_tabs[k], next);
                    }
                }
                start = end + 1;
            }
        }

        // The line of tab k starts at `start`; the tabs between the two are placed.
        private void StartLineAt(int start, int k)
        {
            NewLine(start);
            for (int j = k - 1; j >= 0 && _tabs[j].At >= start; j--) _origin -= _tabs[j].Width;
        }

        private void Place(TabPlace tab, int end)
        {
            int from = tab.At + 1;
            double at = Before(from), chunk = from < end ? Before(EndOf(WordAt(from), end)) - at : 0; // the first word
            double x = X(tab.At);
            var stop = Next(x);
            bool Fits() => (stop.Alignment == TabAlignment.Left ? stop.Place : x) + chunk <= _limit; // false for no stop
            if (!Fits() && _lineStart < tab.At && FitsOnNewLine(from, end))
            {
                tab.NewLine = true;
                NewLine(tab.At);
                x = 0;
                stop = Next(0);
            }

            double right; // where the tab ends
            if (double.IsNaN(stop.Place)) right = x;
            else if (stop.Alignment == TabAlignment.Left) right = stop.Place;
            else
            {
                // The text up to the next tab, or as much of it as stays on this line, without the spaces it ends in.
                int stays = end;
                while (stays > from && char.IsWhiteSpace(_text[stays - 1])) stays--;
                if (x + Before(stays) - at > _limit)
                {
                    stays = from;
                    for (int w = WordAt(from); w + 1 < _starts.Count && _starts[w] < end && EndOf(w, end) is var e && x + Before(e) - at <= _limit; w++) stays = e;
                }
                double width = Before(stays) - at;
                double atStop = stop.Alignment switch
                {
                    TabAlignment.Center => width / 2,
                    TabAlignment.Decimal => Before(DecimalPoint(from, stays)) - at,
                    _ => width,
                };
                right = Math.Clamp(stop.Place - atStop, x, Math.Max(x, _limit - width));
            }
            (tab.LineStart, tab.X, tab.Width, tab.Leader) = (_lineStart, x, right - x, stop.Leader);
            _origin -= tab.Width;

            // The tab stays, but nothing fits after it: the text starts the next line.
            if (from < end && _lineStart < tab.At && right + FirstCharacter(from, end) > _limit)
            {
                tab.NewLineAfter = true;
                NewLine(from);
            }
            Flow(from, end);
        }

        private double FirstCharacter(int from, int end) => Before(Math.Min(end, NextCharacter(from))) - Before(from);

        private int NextCharacter(int at) => at + StringInfo.GetNextTextElementLength(_text.AsSpan(at));

        // Whether moving a tab to a new line gets at least something of its text onto it. Where the first stop is at the very
        // end of the line, the tab would stand alone there.
        private bool FitsOnNewLine(int from, int end)
        {
            var stop = Next(0);
            return stop.Alignment != TabAlignment.Left || from == end || stop.Place + FirstCharacter(from, end) <= _limit;
        }

        private NextTab Next(double x)
        {
            const double here = 0.01; // a tab that starts at a stop goes to the one after it
            foreach (var t in _p.TabStops)
                if (Math.Min(t.Position, _limit) is var place && place > x + here) return new NextTab(place, t.Alignment, t.Leader);
            double grid = (Math.Floor((x + _gridStart + here) / _interval) + 1) * _interval - _gridStart;
            return new NextTab(grid <= _limit ? grid : double.NaN, TabAlignment.Left, TabLeader.None);
        }

        // The offset at the stop of a decimal tab: the first decimal point, or the end of a number before it ("1,234|.50",
        // "(125|) kg", "12| ea", "|.5").
        private int DecimalPoint(int from, int end)
        {
            var format = CultureInfo.CurrentCulture.NumberFormat;
            bool Is(string sign, int at) => sign.Length > 0 && string.CompareOrdinal(_text, at, sign, 0, sign.Length) == 0;
            int i = from;
            while (i < end && !char.IsAsciiDigit(_text[i]) && !Is(format.NumberDecimalSeparator, i)) i++;
            while (i < end && (char.IsAsciiDigit(_text[i])
                               || Is(format.NumberGroupSeparator, i) && i + 1 < end && char.IsAsciiDigit(_text[i + 1]))) i++;
            return i;
        }

        // Fills lines with the text from..to (no tab in it), as DirectWrite does: a line ends at the last break that fits, or
        // in the middle of a word that has a line to itself.
        private void Flow(int from, int to)
        {
            if (from >= to || X(to) <= _maxWidth) return;
            int wrap = -1;
            for (int w = WordAt(from); w + 1 < _starts.Count && _starts[w] < to; w++)
            {
                int next = Math.Min(_starts[w + 1], to);
                if (X(next) > _maxWidth)
                    for (int end = EndOf(w, to); X(end) > _maxWidth; wrap = -1)
                    {
                        if (wrap > _lineStart) { NewLine(wrap); continue; }
                        int cut = Math.Max(_starts[w], _lineStart);
                        for (int more; cut < end && X(more = NextCharacter(cut)) <= _maxWidth;) cut = more;
                        NewLine(Math.Max(cut, NextCharacter(_lineStart)));
                    }
                wrap = next;
            }
        }

        // Whether the layout has a tab on another line than planned. Everything up to the first such tab is as planned, so where
        // its line really starts is known for good.
        internal bool Correct(CanvasTextLayout layout)
        {
            var lines = LineMetricsOf(layout, _text.Length);
            int l = 0, start = 0;
            for (int k = 0; k < _tabs.Count; k++)
            {
                while (l + 1 < lines.Length && start + lines[l].CharacterCount <= _tabs[k].At) start += lines[l++].CharacterCount;
                if (start == _tabs[k].LineStart || _knownStart.TryGetValue(k, out int known) && known == start) continue;
                _knownStart[k] = start;
                Rounds++;
                return true;
            }
            return false;
        }

        // Justifies the layout, which was made left-aligned: DirectWrite widens every gap of a line, and that moves what stands
        // at a tab stop. Here it is the gaps after the line's last tab.
        internal void Justify(CanvasTextLayout layout)
        {
            int k = 0, next = 0;
            foreach (var line in LineMetricsOf(layout, _text.Length))
            {
                int start = next, from = start, end = start + line.CharacterCount;
                next = end;
                bool last = end >= _text.Length || end > start && IsLineBreak(_text[end - 1]);
                double width = 0;
                for (; k < _tabs.Count && _tabs[k].At < end; k++)
                {
                    from = _tabs[k].At + 1;
                    width += _tabs[k].Width;
                }
                if (last || k < _tabs.Count && _tabs[k].At == end && _tabs[k].NewLine) continue; // ends before the tab, not at its full width
                while (end > from && char.IsWhiteSpace(_text[end - 1])) end--;
                width += Before(end) - Before(start);
                // The space gets wider, or the letter before a break without any where it is one written without spaces.
                var gaps = new List<int>();
                for (int w = WordAt(from); w + 1 < _starts.Count && _starts[w + 1] < end; w++)
                    if (EndOf(w, _starts[w + 1]) is var e && (e < _starts[w + 1] || _text[e - 1] >= '\u1100')) gaps.Add(e < _starts[w + 1] ? e : e - 1);
                double by = (_maxWidth - 0.1 - width) / gaps.Count; // not a rounding error too wide
                if (gaps.Count > 0 && by > 0) foreach (int gap in gaps) layout.SetCharacterSpacing(gap, 1, 0, (float)by, 0);
            }
        }
    }

    private static Run? RunAt(Paragraph p, int offset)
    {
        foreach (var inline in p.Inlines)
            if ((offset -= InlineLen(inline)) < 0) return inline as Run;
        return null;
    }

    // What fills the tabs of a paragraph that has been drawn.
    private void DrawTabLeaders(CanvasDrawingSession ds, Paragraph p, CanvasTextLayout layout, double px, double oy)
    {
        if (!_layoutCache.TryGetValue(p, out var entry) || !ReferenceEquals(entry.Layout, layout) || entry.Leaders is not { } leaders) return;
        try
        {
            foreach (var tab in leaders)
            {
                if (layout.GetCharacterRegions(tab.At, 1) is not [var region, ..] || RunAt(p, tab.At) is not { } run) continue;
                var box = region.LayoutBounds;
                if (!ItemOnPage(oy + box.Y, oy + box.Bottom)) continue;
                char mark = tab.Leader switch { TabLeader.Dot => '.', TabLeader.Hyphen => '-', _ => '_' };
                string family = string.IsNullOrEmpty(run.FontFamily) ? DefaultFontFamily : run.FontFamily!;
                double size = DrawnRunSize(run, DefaultFontSize);
                CanvasTextLayout Marks(int n) => GetMarkerLayout(new string(mark, n), family, size, run.FontWeight);
                double step = Marks(1).GetCharacterRegions(0, 1) is [var one, ..] ? one.LayoutBounds.Width : 0;
                if (step < 0.5 || box.Width < step) continue;
                // The top of its object is as far above the baseline as the object says.
                double y = oy + layout.GetCaretPosition(tab.At, false).Y + (float)(LayoutDip(tab.Size) * BaselineFraction) - MarkerBaseline(size);
                var color = DrawnForeground(run) ?? EffectiveTextColor;
                void Draw(int n, double x) { if (n > 0) ds.DrawTextLayout(Marks(n), (float)(px + x), (float)y, color); }
                if (tab.Leader == TabLeader.Underline)
                {
                    // Up to the very end: the last one lies over the one before it.
                    Draw((int)(box.Width / step), box.X);
                    Draw(1, box.Right - step);
                }
                else
                {
                    // Counted from the line's start, so the dots of lines below each other are too.
                    double first = Math.Ceiling(tab.X / step) * step - tab.X;
                    Draw((int)((box.Width - first) / step), box.X + first);
                }
            }
        }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
    }
}
