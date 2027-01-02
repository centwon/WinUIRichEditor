using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Windows.System;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;
using TabAlignment = WinUIRichEditor.Documents.TabAlignment;
using TabLeader = WinUIRichEditor.Documents.TabLeader;

namespace WinUIRichEditor.Tests;

/// <summary>Where the tabs of a paragraph with tab stops go (RichEditor.TabStops.cs): the rules one by one, whole lines against
/// Word's, and any text. As AvaloniaRichEditor's TabStopTests and TabStopRenderTests.</summary>
[Collection(UiTests.Collection)]
public class TabStopLayoutTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static Paragraph P(string text, params TabStop[] stops) => new() { TabStops = stops, Inlines = { new Run { Text = text, FontSize = 10 } } };
    private static TabStop L(double at) => new(at);
    private static TabStop R(double at) => new(at, TabAlignment.Right);
    private static TabStop C(double at) => new(at, TabAlignment.Center);
    private static string Text(Paragraph p) => string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : "\uFFFC"));

    private static RichEditor Editor(Paragraph p, string font = Mono, double defaultStop = double.NaN)
        => new() { DefaultFontFamily = font, Document = new FlowDocument { DefaultTabStop = defaultStop, Blocks = { p } } };

    private static CanvasTextLayout Lay(Paragraph p, double width, string font = Mono, double defaultStop = double.NaN)
        => Editor(p, font, defaultStop).BuildTextLayout(p, width);

    private static double Left(CanvasTextLayout l, int i) => l.GetCharacterRegions(i, 1)[0].LayoutBounds.X;
    private static double Right(CanvasTextLayout l, int i) => l.GetCharacterRegions(i, 1)[0].LayoutBounds.Right;

    // The line of every character, by where its box is.
    private static int[] Lines(CanvasTextLayout l, string text)
    {
        var tops = Enumerable.Range(0, text.Length).Select(i => Math.Round(l.GetCharacterRegions(i, 1)[0].LayoutBounds.Y, 1)).ToArray();
        var all = tops.Distinct().Order().ToList();
        return tops.Select(y => all.IndexOf(y)).ToArray();
    }

    // "line:x" of every character that is no tab, space or line break; x in characters of the font, in which all are as wide.
    private const string Mono = "Consolas";
    private static double W => 10 * 4 / 3.0 * 0.5498;

    private static string Places(CanvasTextLayout l, Paragraph p)
    {
        string text = Text(p);
        var lines = Lines(l, text);
        return string.Join(" ", Enumerable.Range(0, text.Length).Where(i => !char.IsWhiteSpace(text[i]))
            .Select(i => $"{lines[i]}:{Math.Round(Left(l, i) / W, 1).ToString(CultureInfo.InvariantCulture)}"));
    }

    private static void AssertPlaces(string expected, Paragraph p, double width, double defaultStop = double.NaN)
        => UiThread.Run(() => Assert.Equal(expected, Places(Lay(p, width * W, defaultStop: defaultStop * W), p)));

    private static TabStop At(double characters, TabAlignment alignment = TabAlignment.Left, TabLeader leader = TabLeader.None) => new(characters * W, alignment, leader);

    [Fact]
    public void TheFont_IsAsWideAsTheTestsThink() => AssertPlaces("0:0 0:1 0:2 1:0", P("abc\nd"), 50);

    [Theory]
    [InlineData("a\tb", "0:0 0:10")]
    [InlineData("aaaaaaaaaaa\tb", "0:0 0:1 0:2 0:3 0:4 0:5 0:6 0:7 0:8 0:9 0:10 0:20")] // past the first stop
    [InlineData("a\tb\tc", "0:0 0:10 0:20")]
    [InlineData("a\tb\nc\td", "0:0 0:10 1:0 1:10")]
    [InlineData("\t\ta", "0:20")]
    public void ALeftStop_IsWhereTheTextStarts(string text, string expected) => AssertPlaces(expected, P(text, At(10), At(20)), 50);

    [Theory]
    [InlineData(TabAlignment.Right, "a\tbbb", "0:0 0:27 0:28 0:29")]
    [InlineData(TabAlignment.Center, "a\tbb", "0:0 0:29 0:30")]
    [InlineData(TabAlignment.Decimal, "a\t1.5", "0:0 0:29 0:30 0:31")]
    [InlineData(TabAlignment.Decimal, "a\t1,5", "0:0 0:27 0:28 0:29")] // a thousands separator is part of the number
    [InlineData(TabAlignment.Decimal, "a\t(2) k", "0:0 0:28 0:29 0:30 0:32")]
    [InlineData(TabAlignment.Decimal, "a\tbb", "0:0 0:28 0:29")]
    [InlineData(TabAlignment.Decimal, "a\t.5", "0:0 0:30 0:31")]
    [InlineData(TabAlignment.Right, "a\tbbb\nc", "0:0 0:27 0:28 0:29 1:0")] // the line break is not part of what is aligned
    [InlineData(TabAlignment.Right, "a\tbbb  \nc", "0:0 0:27 0:28 0:29 1:0")] // nor the spaces in front of it
    public void OtherStops_AlignTheTextAfterTheTab(TabAlignment alignment, string text, string expected) => Invariant(()
        => AssertPlaces(expected, P(text, At(30, alignment)), 50));

    // A decimal stop goes by the system's decimal point, on the thread that lays out.
    private static void Invariant(Action test)
    {
        CultureInfo? before = null;
        UiThread.Run(() => { before = CultureInfo.CurrentCulture; CultureInfo.CurrentCulture = CultureInfo.InvariantCulture; });
        try { test(); }
        finally { UiThread.Run(() => CultureInfo.CurrentCulture = before!); }
    }

    [Theory]
    [InlineData(6)] // it would lie over what is before the tab
    [InlineData(8)]
    public void ARightStop_NeverPushesTextOverTheTextBefore(double stop)
        => AssertPlaces("0:0 0:1 0:2 0:3 0:4 0:5 0:6 0:7", P("aaa\tbbbbb", At(stop, TabAlignment.Right)), 50);

    [Fact]
    public void AStopPastTheLine_IsAtItsEnd() => AssertPlaces("0:0 0:48 0:49", P("a\tbb", At(53, TabAlignment.Right)), 50);

    [Fact]
    public void PastTheLastStop_TheDefaultOnesCount_FromTheColumnsEdge() => UiThread.Run(() =>
    {
        double X(Paragraph p, double defaultStop = double.NaN) => Math.Round(Left(Lay(p, 500, defaultStop: defaultStop), 4), 1);
        Assert.Equal(144, X(P("a\tb\tc", L(100))));
        Assert.Equal(120, X(P("a\tb\tc", L(100)), 60));
        var indented = P("a\tb\tc", L(100));
        indented.Indent = 30; // 48, 96, 144, 192 on the page are 18, 66, 114, 162 here
        Assert.Equal(114, X(indented));
    });

    // A word that does not fit after its tab takes the tab along to the next line, to the first stop there, and is not cut; what
    // is before the tab stays.
    [Fact]
    public void AWordThatDoesNotFit_GoesToTheFirstStopOfTheNextLine()
    {
        AssertPlaces("0:10 0:11 1:10 1:11 1:12 1:13 1:14", P("          aa\tbbbbb", At(10), At(46)), 50);
        AssertPlaces("0:0 0:10 0:12 1:10 1:11 1:12 1:13", P("a\tb c\tdddd", At(10), At(47)), 50);
    }

    [Fact]
    public void AWordWiderThanItsPlaceOnAnyLine_IsCut_AsWordDoes() => AssertPlaces("0:0 1:6 1:7 1:8 1:9 2:0", P("a\tbbbbb", At(6)), 10.2);

    [Fact] // Word leaves a line with nothing but the tab here
    public void WithNoRoomAfterTheTab_TheTextStartsTheNextLine_AndNoLineIsBlank() => AssertPlaces("0:0 1:0 1:1", P("a\tbb", At(56)), 50);

    private const string Hebrew = "\u05E2\u05D1\u05E8\u05D9\u05EA";

    [Theory] // the order across a tab is the text's, in a word of each direction its own
    [InlineData("abc\t" + Hebrew + "\td", 4, 5)]
    [InlineData(Hebrew + "\t" + Hebrew, 6, 5)]
    [InlineData(Hebrew + "\t123", 6, 0)]
    public void TextBehindATab_KeepsItsDirection(string text, int from, int rightToLeft) => UiThread.Run(() =>
    {
        var l = Lay(P(text, L(100), L(200)), 500, "Segoe UI");
        var x = Enumerable.Range(from, 3).Select(i => Left(l, i)).ToArray();
        Assert.Equal(rightToLeft > 0 ? x.OrderDescending() : x.Order(), x);
        Assert.Equal(100, rightToLeft > 0 ? Left(l, from + rightToLeft - 1) : x[0], 1);
        Assert.Equal(0, text[0] == 'a' ? Left(l, 0) : Left(l, 4), 1);
    });

    [Theory] // laid out as if left-aligned; then the line moves as one
    [InlineData(TextAlignment.Center)]
    [InlineData(TextAlignment.Right)]
    public void AnAlignedParagraph_KeepsItsColumns(TextAlignment alignment)
    {
        var p = P("a\tb", At(30));
        p.TextAlignment = alignment;
        double start = (50 - 31) / (alignment == TextAlignment.Center ? 2.0 : 1);
        AssertPlaces(FormattableString.Invariant($"0:{start} 0:{start + 30}"), p, 50);
    }

    [Fact] // it is a line's width, not white space at its end: a leader would stick out
    public void ATabAtTheEndOfACentredLine_CountsAsWidth()
    {
        var p = P("a\t", At(30, leader: TabLeader.Underline));
        p.TextAlignment = TextAlignment.Center;
        AssertPlaces("0:10", p, 50);
    }

    [Fact]
    public void AJustifiedLine_StretchesOnlyAfterItsLastTab() => UiThread.Run(() =>
    {
        var p = P("a a\tb b bbbbb\nc c c c ccccccc c", At(10));
        p.TextAlignment = TextAlignment.Justify;
        var l = Lay(p, 15.5 * W);
        string[] places = Places(l, p).Split(' ');
        Assert.Equal(["0:0", "0:2", "0:10"], places[..3]);
        Assert.Equal("0:14.5", places[3]); // "b b": the second one at the line's end
        Assert.Equal(["1:0", "1:1", "1:2", "1:3", "1:4", "2:0"], places[4..10]); // the last line of its kind, then one without a tab
        Assert.Equal(14.5, double.Parse(places[19][2..], CultureInfo.InvariantCulture), 0.2);
    });

    [Theory] // even where a line may not break, as behind a currency sign
    [InlineData("\t$100", "0:10 1:0 1:1 1:2")]
    [InlineData("\tabcdef", "0:10 1:0 1:1 1:2 1:3 1:4")]
    public void AWordTooLongForTheRestOfTheTabsLine_IsCutThere(string text, string expected) => AssertPlaces(expected, P(text, At(10)), 11.5);

    [Fact] // it ends there because the tab went on, not because it is full
    public void AJustifiedLineInFrontOfATabThatMoved_IsNotStretched()
    {
        var p = P("a b c ccc\tddddd e", At(8), At(13));
        p.TextAlignment = TextAlignment.Justify;
        AssertPlaces("0:0 0:2 0:4 0:6 0:7 0:8 1:8 1:9 1:10 1:11 1:12 1:14", p, 15.5);
    }

    // Its other lines are as full as those of any justified paragraph, in Korean too, which has gaps between letters.
    [Theory]
    [InlineData("aa aa aa bbbbb cc dd ddddd ee ee ee eee ff gg hhh iii")]
    [InlineData("한글로 된 글은 어디에서 줄이 바뀌는지 본다 그리고 또 본다 끝까지 간다")]
    [InlineData("日本語。「かな」です日本語。「かな」です日本語。「かな」です")]
    public void AJustifiedParagraph_WithATabSomewhere_FillsItsLines(string text) => UiThread.Run(() =>
    {
        const double width = 160.3;
        var with = P("a\n" + text + "\nb\tc", L(50));
        var without = P("a\n" + text + "\nb c");
        with.TextAlignment = without.TextAlignment = TextAlignment.Justify;
        var (l, plain) = (Lay(with, width, "Malgun Gothic"), Lay(without, width, "Malgun Gothic"));
        string all = Text(with);
        var lines = Lines(l, all);
        Assert.Equal(Lines(plain, Text(without))[..^3], lines[..^3]);
        int filled = 0;
        for (int line = lines[2]; line < lines[text.Length + 1]; line++, filled++)
            Assert.Equal(width, Enumerable.Range(0, all.Length).Where(i => lines[i] == line && !char.IsWhiteSpace(all[i])).Max(i => Right(l, i)), 0.5);
        Assert.True(filled >= 2, $"{filled}");
    });

    [Theory] // the paragraphs of every document until now
    [InlineData("a\tb c\td")]
    [InlineData("\t\t")]
    [InlineData("a b c")]
    public void WithoutAStopThatCanBeReached_NothingChanges(string text) => UiThread.Run(() =>
    {
        using var fmt = new CanvasTextFormat { FontFamily = Mono, FontSize = (float)(10 * 4 / 3.0), WordWrapping = CanvasWordWrapping.Wrap };
        using var plain = new CanvasTextLayout(CanvasDevice.GetSharedDevice(), text, fmt, 200, 0);
        foreach (TabStop[] stops in new TabStop[][] { [], [L(0)] })
        {
            var l = Lay(P(text, stops), 200);
            for (int i = 0; i < text.Length; i++) Assert.Equal(Right(plain, i), Right(l, i), 3);
        }
    });

    [Fact]
    public void AStopOrDefaultStopChanged_IsLaidOutAnew() => UiThread.Run(() =>
    {
        var p = P("a\tb\tc", L(100));
        var ed = Editor(p);
        double X(int i) => Math.Round(Left(ed.BuildTextLayout(p, 500), i), 1);
        Assert.Equal((100, 144), (X(2), X(4)));
        p.TabStops = new[] { L(200) };
        Assert.Equal((200, 240), (X(2), X(4)));
        ed.Document!.DefaultTabStop = 90;
        Assert.Equal((200, 270), (X(2), X(4)));
        p.TabStops = new[] { R(200) };
        Assert.Equal(200 - W, X(2), 0.1);
    });

    // ---- against Word ---------------------------------------------------------

    // Fixtures/word-tab-stops.txt: paragraphs set in Word 16 (compatibility mode 15, Arial 10 pt, default stops 709 twips) and
    // read back from its PDF. "column width;stops;alignment;text (| = tab, ^ = line break);line:character:x …", an entry for
    // every piece of text Word placed. Lines on which Word does something this editor does not do for any paragraph are not in
    // it: it squeezes the spaces of a justified line to get one more word in, and leaves the space at the end of a
    // right-aligned one out of its width.
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // as under AOT
    public void Lines_BreakAndStand_WhereWordHasThem(bool fromRegions)
    {
        var wrong = new List<string>();
        int rows = 0;
        Invariant(() => UiThread.Run(() => FromRegions(fromRegions, () =>
        {
            foreach (string row in File.ReadLines(Fixture()))
            {
                var f = row.Split(';');
                string text = f[3].Replace('|', '\t').Replace('^', '\n');
                var p = P(text, f[1].Split(',').Select(Stop).ToArray());
                p.TextAlignment = f[2] switch { "c" => TextAlignment.Center, "r" => TextAlignment.Right, "j" => TextAlignment.Justify, _ => TextAlignment.Left };
                var l = Lay(p, double.Parse(f[0], CultureInfo.InvariantCulture), "Arial", 709 / 15.0);
                var lines = Lines(l, text);
                var shown = lines.Where((_, i) => !char.IsWhiteSpace(text[i])).Distinct().Order().ToList(); // Word's blank ones left no trace
                foreach (string piece in f[4].Split(' '))
                {
                    var at = piece.Split(':').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                    int line = shown.IndexOf(lines[(int)at[1]]);
                    double x = Left(l, (int)at[1]);
                    if (line != (int)at[0] || Math.Abs(x - at[2]) > 3.6) { wrong.Add($"{row}\n   character {at[1]}: line {line} at {x:0.0}"); break; }
                }
                rows++;
            }
        })));
        Assert.True(rows > 400);
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {rows}:\n" + string.Join("\n", wrong.Take(10)));
    }

    private static TabStop Stop(string s) => char.IsLetter(s[^1])
        ? new TabStop(double.Parse(s[..^1], CultureInfo.InvariantCulture),
            s[^1] switch { 'R' => TabAlignment.Right, 'C' => TabAlignment.Center, 'D' => TabAlignment.Decimal, _ => TabAlignment.Left })
        : new TabStop(double.Parse(s, CultureInfo.InvariantCulture));

    private static string Fixture()
    {
        for (string? dir = AppContext.BaseDirectory; dir != null; dir = Path.GetDirectoryName(dir))
            if (Path.Combine(dir, "tests", "WinUIRichEditor.Tests", "Fixtures", "word-tab-stops.txt") is var file && File.Exists(file)) return file;
        throw new FileNotFoundException("word-tab-stops.txt");
    }

    // The line metrics as they are made up under AOT, which cannot read Win2D's (RichEditor.LineMetrics.cs).
    private static void FromRegions(bool on, Action test)
    {
        var flag = typeof(RichEditor).GetField("_lineMetricsUnsupported", NP)!;
        var was = flag.GetValue(null);
        flag.SetValue(null, on);
        try { test(); }
        finally { flag.SetValue(null, was); }
    }

    // ---- any text ----------------------------------------------------------------

    // Nothing is lost or sticks out, and every tab of a left-aligned line with left stops ends at one of them, a default one, or
    // the line's end.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhateverTheText_EveryTabEndsAtAStop(bool fromRegions) => UiThread.Run(() => FromRegions(fromRegions, () =>
    {
        string[] words = ["Name", "한글로", "글은어디에서", "a", "International", "1,234.56", "(125)", "well-known", "supercalifragilisticexpialidocious", "e\u0301te\u0301", "\U0001F600", "日本語。", "abc-한글", "http://x.y/z?q=1", "「한글」",
            "\u0E2A\u0E27\u0E31\u0E2A\u0E14\u0E35\u0E04\u0E23\u0E31\u0E1A\u0E1C\u0E21", "\u0915\u094D\u0937\u0924\u094D\u0930\u093F\u092F", "a\u200Bb", "$100%", Hebrew];
        int tabs = 0, corrected = 0;
        var wrong = new List<string>();
        const int moved = 2060; // where a line that starts elsewhere than planned has a tab that then goes to another stop
        foreach (int seed in Enumerable.Range(fromRegions ? 1000 : 0, fromRegions ? 300 : 1000).Append(moved))
        {
            var r = new Random(seed);
            bool plain = seed % 2 == 0 || seed == moved; // what the last check is for
            var p = new Paragraph
            {
                Indent = r.Next(3) * 13,
                TextAlignment = plain ? TextAlignment.Left : new[] { TextAlignment.Center, TextAlignment.Right, TextAlignment.Justify }[r.Next(3)],
                TabStops = Enumerable.Range(0, r.Next(1, 5)).Select(_ => new TabStop(r.Next(1, 60) * 10, plain ? TabAlignment.Left : (TabAlignment)r.Next(4), (TabLeader)r.Next(4))).ToArray(),
            };
            string all = "";
            for (int n = r.Next(1, 6); n > 0; n--)
            {
                string text = string.Concat(Enumerable.Range(0, r.Next(1, 12)).Select(_ => r.Next(8) switch
                    { 0 or 1 => "\t", 2 => r.Next(3) == 0 ? "\n" : "  ", 3 => " ", _ => words[r.Next(words.Length - (plain ? 1 : 0))] + (r.Next(3) > 0 ? " " : "") }));
                p.Inlines.Add(new Run { Text = text, FontSize = r.Next(4) == 0 ? r.Next(6, 30) : 10, FontWeight = r.Next(3) == 0 ? FontWeights.Bold : FontWeights.Normal });
                all += text;
                if (r.Next(6) == 0) { p.Inlines.Add(new InlineImage { Width = r.Next(5, 30), Height = 20 }); all += '\uFFFC'; }
            }
            double width = r.Next(60, 700);
            RichEditor.LastTabRounds = 0;
            var l = Lay(p, width, "Segoe UI");
            if (RichEditor.LastTabRounds > 0) corrected++;
            string where = $"seed {seed} (width {width}, stops {string.Join(",", p.TabStops.Select(t => t.Position))}): {all.Replace('\t', '|').Replace('\n', '^')}";
            void Check(bool right, string what) { if (!right) wrong.Add($"{what} — {where}"); }
            for (int i = 0; i < all.Length; i++)
            {
                if (char.IsWhiteSpace(all[i]) && all[i] != '\t') continue;
                double from = Left(l, i), to = Right(l, i);
                if (from < -0.1 || to > width + 0.1) { Check(false, $"{i} at {from:0.00}..{to:0.00} sticks out"); break; }
                if (!plain || all[i] != '\t') continue;
                tabs++;
                double grid = (to + p.Indent) / 48;
                Check(to >= from - 0.01 && (to - from < 0.02 || to > width - 0.1 || p.TabStops.Any(t => Math.Abs(t.Position - to) < 0.02)
                                            || Math.Abs(grid - Math.Round(grid)) < 0.001), $"the tab at {i}: {from:0.00}..{to:0.00}");
            }
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} wrong, {corrected} corrected:\n" + string.Join("\n", wrong.Take(12)));
        Assert.True(tabs > 400, $"{tabs}");
        Assert.True(corrected > 0, "no line was broken elsewhere than planned");
    }));

    // ---- drawing -----------------------------------------------------------------

    // For every column of pixels of the paragraph as it is drawn, whether there is anything in it.
    private static bool[] Ink(Paragraph p, int width) => Rows(p, width).Select(rows => rows.Count > 0).ToArray();

    private static List<int>[] Rows(Paragraph p, int width, double left = 0) => Rows(p, width, left, c => c is { G: < 200 } or { B: < 200 });

    private static List<int>[] Rows(Paragraph p, int width, double left, Func<Windows.UI.Color, bool> counts, (double, double)? page = null)
    {
        List<int>[] ink = [];
        UiThread.Run(() =>
        {
            var ed = Editor(p, "Segoe UI");
            typeof(RichEditor).GetField("_drawBottom", NP)!.SetValue(ed, 1000.0);
            typeof(RichEditor).GetField("_drawTop", NP)!.SetValue(ed, -1000.0);
            if (page is var (from, to)) typeof(RichEditor).GetField("_page", NP)!.SetValue(ed, (from, to, to));
            var l = ed.BuildTextLayout(p, width);
            int h = (int)l.LayoutBounds.Height + 6;
            using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), width, h, 96);
            using (var ds = rt.CreateDrawingSession())
            {
                ds.Clear(Colors.White);
                typeof(RichEditor).GetMethod("DrawParagraphContent", NP)!.Invoke(ed, [ds, p, l, left, 0.0, (double)width, (double)h, 0.0, 1, true]);
            }
            var px = rt.GetPixelColors();
            ink = Enumerable.Range(0, width).Select(x => Enumerable.Range(0, h).Where(y => counts(px[y * width + x])).ToList()).ToArray();
        });
        return ink;
    }

    private static TabStop Leading(TabLeader leader, double at = 300, TabAlignment alignment = TabAlignment.Left) => new(at, alignment, leader);

    [Theory]
    [InlineData(TabLeader.None, 0, 0)]
    [InlineData(TabLeader.Dot, 0.2, 0.95)]
    [InlineData(TabLeader.Hyphen, 0.3, 0.98)]
    [InlineData(TabLeader.Underline, 1, 1)] // without a gap, from the text to the stop
    public void ALeader_FillsTheTab(TabLeader leader, double from, double to)
    {
        var p = P("A\tB", Leading(leader));
        double start = 0;
        UiThread.Run(() => start = Left(Lay(p, 500, "Segoe UI"), 1));
        var tab = Ink(p, 500)[(int)(start + 1)..299];
        double part = tab.Count(x => x) / (double)tab.Length;
        Assert.True(part >= from && part <= to, $"{part}");
    }

    [Theory] // on the line the letters stand on, whatever the line spacing, and in a line a picture makes higher
    [InlineData(double.NaN, 0, false)]
    [InlineData(1.0, 0, false)]
    [InlineData(3.0, 0, false)]
    [InlineData(double.NaN, 60, false)]
    [InlineData(double.NaN, 0, true)]
    [InlineData(3.0, 0, true)]
    [InlineData(double.NaN, 60, true)]
    public void TheDots_StandOnTheLineOfTheText(double spacing, double picture, bool fromRegions)
    {
        var p = P("A\t.", Leading(TabLeader.Dot));
        p.LineSpacing = spacing;
        if (picture > 0) p.Inlines.Add(new InlineImage { Width = 10, Height = picture });
        List<int>[] rows = [];
        UiThread.Run(() => typeof(RichEditor).GetField("_lineMetricsUnsupported", NP)!.SetValue(null, fromRegions));
        try { rows = Rows(p, 500); }
        finally { UiThread.Run(() => typeof(RichEditor).GetField("_lineMetricsUnsupported", NP)!.SetValue(null, false)); }
        int letter = rows[300..305].Where(r => r.Count > 0).Max(r => r.Max()), dots = rows[100..290].Where(r => r.Count > 0).Max(r => r.Max());
        Assert.InRange(dots, letter - 1, letter + 1);
    }

    [Fact]
    public void ALeader_HasTheColourOfItsRun()
    {
        var p = P("A\tB", Leading(TabLeader.Dot));
        ((Run)p.Inlines[0]).Foreground = Colors.Red;
        Assert.Contains(Rows(p, 500, 0, c => c is { R: > 200, G: < 150, B: < 150 })[50..290], rows => rows.Count > 0);
    }

    [Fact] // a paragraph that goes on over two pages: each has the leaders of its own lines
    public void ALeader_IsDrawnOnThePageOfItsLineOnly()
    {
        var p = P("A\tB\nC\tD", Leading(TabLeader.Dot));
        double line = 0;
        UiThread.Run(() => line = Lay(p, 500, "Segoe UI").LayoutBounds.Height / 2);
        int[] Lines((double, double)? page) => Rows(p, 500, 0, c => c.G < 200, page)[50..290].SelectMany(r => r).Select(y => (int)(y / line)).Distinct().Order().ToArray();
        Assert.Equal([0, 1], Lines(null));
        Assert.Equal([0], Lines((0, line)));
        Assert.Equal([1], Lines((line, line * 2)));
    }

    // And so does a list's marker: under AOT it was at the top of the line.
    [Theory]
    [InlineData(1.6)]
    [InlineData(3.0)]
    public void AListMarker_StandsOnTheLineOfTheText_UnderAotToo(double spacing)
    {
        var p = P("text");
        (p.ListType, p.LineSpacing) = (ListKind.Ordered, spacing);
        List<int>[] Marker(bool fromRegions)
        {
            UiThread.Run(() => typeof(RichEditor).GetField("_lineMetricsUnsupported", NP)!.SetValue(null, fromRegions));
            try { return Rows(p, 100, left: 40)[..38]; }
            finally { UiThread.Run(() => typeof(RichEditor).GetField("_lineMetricsUnsupported", NP)!.SetValue(null, false)); }
        }
        var (native, regions) = (Marker(false), Marker(true));
        Assert.Contains(native, r => r.Count > 0);
        Assert.Equal(native, regions);
        p.Inlines.Add(new InlineImage { Width = 10, Height = 200 }); // no baseline to be had there; it was at the top then, and is
        Assert.Contains(Marker(true), r => r.Count > 0);
    }

    [Fact] // as in a table of contents
    public void TheDotsOfLinesBelowEachOther_AreToo()
    {
        bool[] Dots(string text) => Ink(P(text, Leading(TabLeader.Dot, alignment: TabAlignment.Right)), 500)[150..270];
        Assert.Equal(Dots("One\t7"), Dots("A longer title\t123"));
        Assert.Contains(true, Dots("One\t7"));
    }

    [Theory] // the tab is part of the run it is typed in
    [InlineData("underline")]
    [InlineData("highlight")]
    public void ATab_IsDrawnInItsRunsFormat(string format)
    {
        var p = P("A\tB", L(300));
        var run = (Run)p.Inlines[0];
        if (format == "underline") run.TextDecorations = TextDecorationFlags.Underline; else run.Background = Colors.Yellow;
        Assert.DoesNotContain(false, Ink(p, 500)[2..305]);
    }

    // ---- editing -----------------------------------------------------------------

    private static object? Call(RichEditor ed, string name, params object?[] args)
        => typeof(RichEditor).GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(ed, args);

    private static void Select(RichEditor ed, Paragraph p, int from, int to)
    {
        foreach (var (field, at) in new[] { ("_selStart", from), ("_selEnd", to), ("_caret", to) })
            typeof(RichEditor).GetField(field, NP)!.SetValue(ed, new TextPointer(p, at));
        typeof(RichEditor).GetField("_desiredCaretX", NP)!.SetValue(ed, 0.0); // the last test's would stay
    }

    private static TextPointer Caret(RichEditor ed) => (TextPointer)typeof(RichEditor).GetField("_caret", NP)!.GetValue(ed)!;
    private static bool Press(RichEditor ed, VirtualKey key, bool shift = false) => ed.HandleKeyDown(key, shift, false, false);

    [Fact]
    public void TheTabKey_TypesATabWhereThereAreStops_AndShiftTabTakesItBack() => UiThread.Run(() =>
    {
        var p = P("ab", L(100));
        var ed = Editor(p);
        Select(ed, p, 1, 1);
        Assert.True(Press(ed, VirtualKey.Tab));
        Assert.Equal(("a\tb", 2), (Text(p), Caret(ed).Offset));
        Press(ed, VirtualKey.Tab, shift: true);
        Assert.Equal(("ab", 1), (Text(p), Caret(ed).Offset));
        ed.Undo();
        Assert.Equal("a\tb", Text((Paragraph)ed.Document!.Blocks[0]));
        ed.Undo();
        Assert.Equal("ab", Text((Paragraph)ed.Document!.Blocks[0]));

        var without = P("ab");
        ed.Document = new FlowDocument { Blocks = { without } };
        Select(ed, without, 1, 1);
        Press(ed, VirtualKey.Tab);
        Assert.Equal("a    b", Text(without));
    });

    [Fact]
    public void TheTabKey_LinksTheAddressBeforeIt_AsASpaceDoes() => UiThread.Run(() =>
    {
        var p = P("https://example.com", L(100));
        var ed = Editor(p);
        Select(ed, p, 19, 19);
        Press(ed, VirtualKey.Tab);
        Assert.Equal("https://example.com\t", Text(p));
        Assert.Equal("https://example.com", ((Run)p.Inlines[0]).NavigateUri?.TrimEnd('/'));
        Assert.Null(((Run)p.Inlines[^1]).NavigateUri);
    });

    [Fact]
    public void ACaretStep_IsATab_AndAClickInItGoesToTheNearerSide() => UiThread.Run(() =>
    {
        var p = P("a\tb", new TabStop(300, TabAlignment.Left, TabLeader.Dot));
        var ed = Editor(p);
        var l = ed.BuildTextLayout(p, 500);
        double[] at = [0, W, 300, 300 + W];
        for (int i = 0; i < 4; i++) Assert.Equal(at[i], l.GetCaretPosition(Math.Min(i, 2), i == 3).X, 0.1);
        int Click(double x) => (int)Call(ed, "HitOffset", l, p, x, 5.0)!;
        Assert.Equal((1, 1, 2, 2), (Click(20), Click(150), Click(165), Click(299)));
        var box = Assert.Single(l.GetCharacterRegions(1, 1)).LayoutBounds;
        Assert.Equal(W, box.Left, 0.1);
        Assert.Equal(300, box.Right, 0.1);
    });

    // "ddd" goes to the next line together with its tab: the first line ends with no character that would end it.
    [Fact]
    public void ALineThatEndsInFrontOfATab_IsWalkedLikeAnyOther()
    {
        RichEditor ed = null!;
        Paragraph p = null!;
        UiThread.Run(() => ed = Editor(P("")));
        UiThread.Host(ed);
        UiThread.Run(() =>
        {
            p = (Paragraph)ed.Document!.Blocks[0];
            double width = (double)Call(ed, "ParagraphWrapWidth", p)!;
            p = P("a\tb c\tddd", L(100), L(width - 15));
            ed.Document = new FlowDocument { Blocks = { p } };
            var l = ed.BuildTextLayout(p, width);
            Assert.Equal([0, 0, 0, 0, 0, 1, 1, 1, 1], Lines(l, Text(p)));
            (int, bool) At() => (Caret(ed).Offset, Caret(ed).AtLineEnd);
            Select(ed, p, 2, 2);
            Call(ed, "UpdateDesiredX");
            Press(ed, VirtualKey.Down);
            Assert.Equal((6, false), At());
            Press(ed, VirtualKey.Home);
            Assert.Equal((5, false), At());
            Press(ed, VirtualKey.Up);
            Press(ed, VirtualKey.End);
            Assert.Equal((5, true), At());
            Press(ed, VirtualKey.Home);
            Assert.Equal((0, false), At());
            int Click(double x, int line) => (int)Call(ed, "HitOffset", l, p, x, 5 + line * l.LayoutBounds.Height / 2)!;
            Assert.Equal((5, 5, 6), (Click(400, 0), Click(30, 1), Click(95, 1)));
        });
    }

    [Fact]
    public void WhatIsAfterATab_IsFoundWhereItIsDrawn_InACellToo() => UiThread.Run(() =>
    {
        var table = new TableBlock(1, 1);
        var p = P("a\tb", L(80));
        table.Cells[0][0].Blocks.Clear();
        table.Cells[0][0].Blocks.Add(p);
        var ed = new RichEditor { DefaultFontFamily = Mono, Document = new FlowDocument { Blocks = { table } } };
        var l = ed.BuildTextLayout(p, 300);
        Assert.Equal(80, Left(l, 2), 0.1);
    });

    [Fact]
    public void AStopChangedInACellOfAnInlineTable_ChangesWhatItsParagraphIsKnownBy() => UiThread.Run(() =>
    {
        var table = new TableBlock(1, 1);
        var p = P("a\tb", L(80));
        table.Cells[0][0].Blocks.Clear();
        table.Cells[0][0].Blocks.Add(p);
        var host = new Paragraph { Inlines = { new InlineTable { Table = table } } };
        var ed = new RichEditor { Document = new FlowDocument { Blocks = { host } } };
        long Sig() => (long)Call(ed, "ParagraphSig", host)!;
        long first = Sig();
        p.TabStops = new[] { L(90) };
        long second = Sig();
        ed.Document!.DefaultTabStop = 60;
        Assert.Equal(3, new[] { first, second, Sig() }.Distinct().Count());
    });
}
