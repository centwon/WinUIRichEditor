using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Automation.Text;
using Windows.System;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>A character as one sees it is often several in the text: an emoji of a family, a flag, a skin tone, an accent of its
/// own, a syllable of jamo. The keys stopped inside it, and Backspace took it apart.</summary>
[Collection(UiTests.Collection)]
public class CharacterClusterTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private const string Family = "\U0001F469\u200D\U0001F469\u200D\U0001F467", Korea = "\U0001F1F0\U0001F1F7", States = "\U0001F1FA\U0001F1F8",
        Thumb = "\U0001F44D\U0001F3FD", Heart = "\u2764\uFE0F", Key1 = "1\uFE0F\u20E3", Accent = "e\u0301", TwoAccents = "a\u0308\u0304",
        Han = "\u1112\u1161\u11AB", Hindi = "\u0928\u093F", England = "\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F";

    private static readonly string[] Pieces =
        { "a", Family, Family, "b", Korea, States, Korea, " ", Thumb, Heart, Key1, "\t", Accent, "t", TwoAccents, Accent, "\n", Han, Han, "\uD55C", Hindi, England, "." };

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { PageSize = RichEditorPageSize.Continuous, Width = 700, Height = 500 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static void With(Paragraph p, Action<RichEditor> body)
    {
        var ed = Shared.Value; // not on the UI thread: it waits for it
        UiThread.Run(() => { ed.Document = new FlowDocument { Blocks = { p } }; body(ed); });
    }

    private static Paragraph P(string text) => new() { Inlines = { new Run { Text = text } } };
    private static string Text(RichEditor ed) => string.Concat(((Paragraph)ed.Document!.Blocks[0]).Inlines.Select(i => i is Run r ? r.Text : "\uFFFC"));
    private static int Caret(RichEditor ed) => ((TextPointer)typeof(RichEditor).GetField("_caret", NP)!.GetValue(ed)!).Offset;
    private static void At(RichEditor ed, Paragraph p, int offset)
    {
        foreach (string f in new[] { "_selStart", "_selEnd", "_caret" }) typeof(RichEditor).GetField(f, NP)!.SetValue(ed, new TextPointer(p, offset));
    }
    private static void Key(RichEditor ed, VirtualKey key, bool shift = false) => Assert.True(ed.HandleKeyDown(key, shift, false, false));

    private static List<int> Places(IEnumerable<string> pieces)
    {
        var at = new List<int> { 0 };
        foreach (var s in pieces) at.Add(at[^1] + s.Length);
        return at;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheArrows_StopOnlyBetweenCharacters(bool shift)
    {
        var places = Places(Pieces);
        var p = P(string.Concat(Pieces));
        With(p, ed =>
        {
            At(ed, p, 0);
            foreach (int at in places.Skip(1)) { Key(ed, VirtualKey.Right, shift); Assert.Equal(at, Caret(ed)); }
            foreach (int at in Enumerable.Reverse(places).Skip(1)) { Key(ed, VirtualKey.Left, shift); Assert.Equal(at, Caret(ed)); }
        });
    }

    [Theory]
    [InlineData(VirtualKey.Back)]
    [InlineData(VirtualKey.Delete)]
    public void OneKey_DeletesOneCharacter_AndUndoPutsThemBack(VirtualKey key)
    {
        var all = string.Concat(Pieces);
        var p = P(all);
        With(p, ed =>
        {
            At(ed, p, key == VirtualKey.Back ? all.Length : 0);
            var left = Pieces.ToList();
            while (left.Count > 0)
            {
                left.RemoveAt(key == VirtualKey.Back ? left.Count - 1 : 0);
                Key(ed, key);
                Assert.Equal(string.Concat(left), Text(ed));
            }
            ed.Undo();
            Assert.Equal(all, Text(ed));
        });
    }

    // Typed one after another as the emoji panel sends them, a code unit at a time, and one between two others.
    [Fact]
    public void Typing_BetweenCharacters_LeavesThemWhole()
    {
        var p = P("");
        With(p, ed =>
        {
            void Type(string s) { foreach (char c in s) Assert.True(ed.HandleCharacter(c)); }
            At(ed, p, 0);
            foreach (var s in Pieces.Where(s => s is not ("\t" or "\n"))) Type(s);
            Key(ed, VirtualKey.Back); // "."
            Key(ed, VirtualKey.Left);
            Type(Family);
            Key(ed, VirtualKey.Left);
            Type("x");
            var kept = string.Concat(Pieces.Where(s => s is not ("\t" or "\n" or ".")));
            Assert.Equal(kept[..^England.Length] + "x" + Family + England, Text(ed));
            Key(ed, VirtualKey.Delete);
            Key(ed, VirtualKey.Back);
            Assert.Equal(kept, Text(ed));
        });
    }

    // A picture in the line is a character of its own, whatever joins the ones on its two sides.
    [Fact]
    public void APictureBetweenTwoHalves_IsOneCharacter()
    {
        var pic = new InlineImage { Width = 20, Height = 20 };
        pic.SetImageData(Png, "image/png");
        var p = new Paragraph { Inlines = { new Run { Text = "\U0001F469\u200D" }, pic, new Run { Text = "\u200D\U0001F467\u0301" } } };
        With(p, ed =>
        {
            At(ed, p, 0);
            foreach (int at in new[] { 3, 4, 5, 8 }) { Key(ed, VirtualKey.Right); Assert.Equal(at, Caret(ed)); }
            foreach (int at in new[] { 5, 4, 3, 0 }) { Key(ed, VirtualKey.Left); Assert.Equal(at, Caret(ed)); }
            At(ed, p, 4);
            Key(ed, VirtualKey.Back);
            Assert.Equal("\U0001F469\u200D\u200D\U0001F467\u0301", Text(ed));
        });
    }

    // Nor one with a sign that joins whatever comes after it (the Arabic number sign).
    [Fact]
    public void APictureAfterASignThatJoins_IsOneCharacter()
    {
        var pic = new InlineImage { Width = 20, Height = 20 };
        pic.SetImageData(Png, "image/png");
        var p = new Paragraph { Inlines = { new Run { Text = "a\u0600" }, pic, new Run { Text = "b" } } };
        With(p, ed =>
        {
            At(ed, p, 1);
            foreach (int at in new[] { 2, 3 }) { Key(ed, VirtualKey.Right); Assert.Equal(at, Caret(ed)); }
            foreach (int at in new[] { 2, 1 }) { Key(ed, VirtualKey.Left); Assert.Equal(at, Caret(ed)); }
            Key(ed, VirtualKey.Delete);
            Assert.Equal("a\uFFFCb", Text(ed));
        });
    }

    // Two runs in one character, as another program may write them.
    [Fact]
    public void ACharacterInTwoFormats_IsStillOne()
    {
        var p = new Paragraph { Inlines = { new Run { Text = "xe" }, new Run { Text = "\u0301y", FontWeight = FontWeights.Bold } } };
        With(p, ed =>
        {
            At(ed, p, 3);
            Key(ed, VirtualKey.Left);
            Assert.Equal(1, Caret(ed));
            Key(ed, VirtualKey.Delete);
            Assert.Equal("xy", Text(ed));
        });
    }

    // What a double click takes, and what Bold does with only a caret: of a word with accents of its own, a part.
    [Theory]
    [InlineData("\u0928\u093F\u0932 x", 1, "\u0928\u093F\u0932")]
    [InlineData("a " + Accent + "t" + Accent + " x", 3, Accent + "t" + Accent)]
    [InlineData("a " + Accent + "t" + Accent + " x", 7, Accent + "t" + Accent)] // at its end
    [InlineData("a \U00020BB7\u91CE x", 4, "\U00020BB7\u91CE")]
    [InlineData("a word_1 x", 4, "word_1")] // control
    [InlineData("a " + Family + " x", 2, "")] // control: no word
    [InlineData("a, x", 2, "")] // control
    public void AWord_IsWholeCharacters(string text, int at, string word)
    {
        var (start, end) = ((int, int))typeof(RichEditor).GetMethod("WordBoundsAt", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { text, at })!;
        Assert.Equal(word, text[start..end]);
        var p = P(text);
        With(p, ed =>
        {
            At(ed, p, at);
            ed.ToggleBold();
            Assert.Equal(word, string.Concat(((Paragraph)ed.Document!.Blocks[0]).Inlines.OfType<Run>().Where(r => r.FontWeight.Weight > 500).Select(r => r.Text)));
        });
    }

    // A screen reader reads the character at the caret, and moves by the same ones.
    [Fact]
    public void AScreenReader_ReadsTheSameCharacters()
    {
        var pieces = Pieces.Where(s => s != "\n").ToArray();
        var p = P(string.Concat(pieces));
        With(p, ed =>
        {
            var text = (ITextProvider)FrameworkElementAutomationPeer.CreatePeerForElement(ed).GetPattern(PatternInterface.Text);
            var range = text.DocumentRange;
            range.MoveEndpointByRange(TextPatternRangeEndpoint.End, range, TextPatternRangeEndpoint.Start);
            var read = new List<string>();
            foreach (var _ in pieces) { range.ExpandToEnclosingUnit(TextUnit.Character); read.Add(range.GetText(-1)); range.Move(TextUnit.Character, 1); }
            Assert.Equal(pieces, read);
            // From a place inside one, where a host may put the caret: the one it is in, and the one before that.
            At(ed, p, 3);
            range = text.GetSelection()[0];
            range.ExpandToEnclosingUnit(TextUnit.Character);
            Assert.Equal(Family, range.GetText(-1));
            range = text.GetSelection()[0];
            Assert.Equal(-1, range.Move(TextUnit.Character, -1));
            Assert.Equal("a", range.GetText(-1));
        });
    }

    // Back from any place is where going forward from the start came from, whatever is put together.
    [Fact]
    public void Back_IsTheReverseOfForward()
    {
        var parts = Pieces.Concat(new[] { "\u200D", "\u0301", "\uFE0F", "\U0001F3FD", "\U0001F1F0", "\u1100", "\u1161", "\u094D", "\u0915", "\u0600", "^", "\uFF9E", "\uD83D", "\uFFFC" }).ToArray();
        var random = new Random(38);
        for (int round = 0; round < 20_000; round++)
        {
            var text = string.Concat(Enumerable.Range(0, random.Next(1, 14)).Select(_ => parts[random.Next(parts.Length)]));
            var starts = StringInfo.ParseCombiningCharacters(text).Union(text.Select((c, i) => (c, i)).Where(x => x.c == '\uFFFC').SelectMany(x => new[] { x.i, x.i + 1 }))
                .Where(i => i < text.Length).Order().ToArray(); // an object is one on its own
            for (int i = 0; i < starts.Length; i++)
            {
                int end = i + 1 < starts.Length ? starts[i + 1] : text.Length;
                string where = $"{starts[i]}..{end} of {string.Join(" ", text.Select(c => ((int)c).ToString("X4")))}";
                Assert.True(end == RichEditor.StepOffset(text, starts[i], forward: true), "forward " + where);
                // From inside it too: a host may put the caret there.
                for (int at = starts[i] + 1; at <= end; at++) Assert.True(starts[i] == RichEditor.StepOffset(text, at, forward: false), $"back from {at}: {where}");
            }
        }
    }

    // A key costs no more far into a paragraph than near its start, but for a row of flags, which is counted from its start.
    [Fact]
    public void TheEndOfALongParagraph_IsReachedAsFast()
    {
        foreach (var unit in new[] { "\uAC00", "\U0001F600", Accent, Thumb, Hindi, "word " })
        {
            var text = string.Concat(Enumerable.Repeat(unit, 100_000 / unit.Length));
            int at = text.Length;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (at > 0) at = RichEditor.StepOffset(text, at, forward: false);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"{unit}: {clock.Elapsed}");
        }
        foreach (var row in new[] { string.Concat(Enumerable.Repeat("\U0001F469\u200D", 30_000)), "a" + new string('\u0301', 100_000), string.Concat(Enumerable.Repeat(Korea, 25_000)) })
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            RichEditor.StepOffset(row, row.Length, forward: false);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"{row[..2]}: {clock.Elapsed}");
        }
    }
}
