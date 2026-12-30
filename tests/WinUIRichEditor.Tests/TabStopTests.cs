using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Paragraph tab stops (upstream issue #132): the model, JSON and RTF, the same as upstream's TabStopTests. The
/// control does not lay text out by them; what an edit must not do is lose them.</summary>
[Collection(UiTests.Collection)]
public class TabStopTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;

    private static Paragraph P(string text, params TabStop[] stops) => new() { TabStops = stops, Inlines = { new Run { Text = text } } };
    private static TabStop L(double x) => new(x);
    private static TabStop R(double x) => new(x, TabAlignment.Right);
    private static TabStop C(double x) => new(x, TabAlignment.Center);
    private static TabStop D(double x) => new(x, TabAlignment.Decimal);
    private static string Text(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));

    private static FlowDocument Doc(params Block[] blocks)
    {
        var d = new FlowDocument();
        foreach (var b in blocks) { b.Parent = d; d.Blocks.Add(b); }
        return d;
    }

    // ---- the model ----------------------------------------------------------

    [Fact]
    public void Stops_AreKeptInOrder_EachPositionOnce_NoneThatCannotBe()
    {
        var p = new Paragraph { TabStops = new[] { R(300), L(100), C(100), L(-1), L(double.NaN), L(double.PositiveInfinity), L(0) } };
        Assert.Equal(new[] { L(0), L(100), R(300) }, p.TabStops);
    }

    [Fact]
    public void AParagraph_KeepsNoMoreStopsThanWord()
    {
        var p = new Paragraph { TabStops = Enumerable.Range(1, 1000).Select(i => L(i)).ToArray() };
        Assert.Equal(64, p.TabStops.Count);
        Assert.Equal(64, p.TabStops[^1].Position);
    }

    [Fact]
    public void TheListGiven_IsCopied()
    {
        var list = new List<TabStop> { L(100) };
        var p = new Paragraph { TabStops = list };
        list.Add(L(200));
        Assert.Equal(new[] { L(100) }, p.TabStops);
    }

    [Fact]
    public void EveryKindOfCopy_HasTheStops()
    {
        var p = P("a\tb", L(100), R(300));
        var d = Doc(p);
        d.DefaultTabStop = 60;
        var onto = P("x", C(5));
        onto.CopyFormatFrom(p);
        foreach (var copy in new[] { p.CloneFormat(), (Paragraph)p.Clone(), onto, (Paragraph)d.Clone().Blocks[0] })
            Assert.Equal(new[] { L(100), R(300) }, copy.TabStops);
        Assert.Equal(60, d.Clone().DefaultTabStop);
    }

    private static RichEditor Editor(FlowDocument d, Paragraph p, int from, int to)
    {
        var ed = new RichEditor { Document = d };
        typeof(RichEditor).GetField("_selStart", NP)!.SetValue(ed, new TextPointer(p, from));
        foreach (var f in new[] { "_caret", "_selEnd" }) typeof(RichEditor).GetField(f, NP)!.SetValue(ed, new TextPointer(p, to));
        return ed;
    }

    [Fact]
    public void Enter_AndUndo_KeepTheStops() => UiThread.Run(() =>
    {
        var p = P("a\tb", L(100), R(300));
        var d = Doc(p);
        d.DefaultTabStop = 60;
        var ed = Editor(d, p, 3, 3);
        typeof(RichEditor).GetMethod("InsertParagraphBreak", NP)!.Invoke(ed, [false]);
        var after = ed.Document!.Blocks.OfType<Paragraph>().ToList();
        Assert.Equal(2, after.Count);
        Assert.All(after, q => Assert.Equal(new[] { L(100), R(300) }, q.TabStops));
        ed.Undo();
        Assert.Equal(new[] { L(100), R(300) }, Assert.IsType<Paragraph>(Assert.Single(ed.Document.Blocks)).TabStops);
        Assert.Equal(60, ed.Document.DefaultTabStop);
    });

    // What a copy puts on the clipboard, for this editor, as HTML and as RTF: it had its own list of a paragraph's format.
    [Fact]
    public void ASelection_IsCopiedWithTheStops() => UiThread.Run(() =>
    {
        Paragraph p = P("a\tb", L(100), R(300)), q = P("c\td", D(50));
        var ed = Editor(Doc(p, q), p, 0, 3);
        FlowDocument Copy(TextPointer a, TextPointer b)
            => (FlowDocument)typeof(RichEditor).GetMethod("BuildSelectionDocument", NP)!.Invoke(ed, [new TextRange(a, b)])!;
        Assert.Equal(new[] { L(100), R(300) }, Assert.IsType<Paragraph>(Assert.Single(Copy(new(p, 0), new(p, 3)).Blocks)).TabStops);
        var both = Copy(new(p, 1), new(q, 2));
        Assert.Equal(new[] { new[] { L(100), R(300) }, new[] { D(50) } }, both.Blocks.Cast<Paragraph>().Select(x => x.TabStops.ToArray()));
    });

    // ---- JSON ---------------------------------------------------------------

    private static JsonElement FirstBlock(FlowDocument d) => JsonDocument.Parse(DocumentSerializer.Serialize(d)).RootElement.GetProperty("Blocks")[0];
    private static Paragraph Read(string tabStops)
        => (Paragraph)DocumentSerializer.Deserialize("""{"Version":"1.0","Blocks":[{"Inlines":[],"TabStops":""" + tabStops + "}]}").Blocks[0];

    [Fact]
    public void Json_WritesWhatIsNotTheDefault()
    {
        var d = Doc(P("a", L(96), new TabStop(240.5, TabAlignment.Right, TabLeader.Dot), D(300)));
        d.DefaultTabStop = 72;
        Assert.Equal("""[{"Position":96},{"Position":240.5,"Align":"Right","Leader":"Dot"},{"Position":300,"Align":"Decimal"}]""",
            FirstBlock(d).GetProperty("TabStops").GetRawText());
        var back = DocumentSerializer.Deserialize(DocumentSerializer.Serialize(d));
        Assert.Equal(((Paragraph)d.Blocks[0]).TabStops, ((Paragraph)back.Blocks[0]).TabStops);
        Assert.Equal(72, back.DefaultTabStop);
    }

    [Fact]
    public void Json_OfADocumentWithoutStops_IsWhatItWas()
    {
        string json = DocumentSerializer.Serialize(Doc(P("a")));
        Assert.DoesNotContain("Tab", json);
        var back = DocumentSerializer.Deserialize(json);
        Assert.Empty(((Paragraph)back.Blocks[0]).TabStops);
        Assert.True(double.IsNaN(back.DefaultTabStop));
    }

    [Theory]
    [InlineData("""[null,{"Position":200},{"Position":-5},{"Position":100,"Align":"Start","Leader":"Wave"},{"Position":100,"Align":"Right"},{}]""", "0 100 200")]
    [InlineData("[]", "")]
    [InlineData("null", "")]
    public void Json_StopsThatMakeNoSense_AreLeftOutOrRead_AsPlainOnes(string json, string positions)
        => Assert.Equal(positions.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => L(double.Parse(x))), Read(json).TabStops);

    [Theory]
    [InlineData("0")]
    [InlineData("-48")]
    public void Json_ADefaultStopThatIsNoDistance_IsNone(string value)
        => Assert.True(double.IsNaN(DocumentSerializer.Deserialize("""{"Version":"1.0","Blocks":[],"DefaultTabStop":""" + value + "}").DefaultTabStop));

    [Theory] // a host's; a JSON number cannot say it, so writing one threw
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    public void ADefaultStopThatIsNoDistance_IsNotWritten(double value)
    {
        var d = Doc(P("a"));
        d.DefaultTabStop = value;
        Assert.DoesNotContain("DefaultTabStop", DocumentSerializer.Serialize(d));
        Assert.DoesNotContain(@"\deftab", RtfDocumentFormatter.Write(d));
    }

    [Fact]
    public void APackage_KeepsThem()
    {
        var d = Doc(P("a", R(96)));
        d.DefaultTabStop = 72;
        var ms = new MemoryStream();
        DocumentPackage.Save(d, ms);
        ms.Position = 0;
        var back = DocumentPackage.Load(ms);
        Assert.Equal(new[] { R(96) }, ((Paragraph)back.Blocks[0]).TabStops);
        Assert.Equal(72, back.DefaultTabStop);
    }

    // ---- RTF ----------------------------------------------------------------

    private static FlowDocument Rtf(string body) => RtfDocumentFormatter.Parse(@"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}}" + body + "}");
    private static Paragraph[] Paragraphs(FlowDocument d) => d.Blocks.OfType<Paragraph>().ToArray();

    [Fact]
    public void Rtf_StopsOfEveryKind()
    {
        var p = Paragraphs(Rtf(@"\deftab720\pard\tqr\tldot\tx9000\tx1500\tqc\tlhyph\tx3000\tqdec\tlul\tx4500\tlmdot\tx6000\tlth\tx7500 a\par"))[0];
        Assert.Equal(new[] { L(100), new TabStop(200, TabAlignment.Center, TabLeader.Hyphen), new TabStop(300, TabAlignment.Decimal, TabLeader.Underline),
            new TabStop(400, TabAlignment.Left, TabLeader.Dot), new TabStop(500, TabAlignment.Left, TabLeader.Underline),
            new TabStop(600, TabAlignment.Right, TabLeader.Dot) }, p.TabStops);
        Assert.Equal(48, Rtf(@"\deftab720 a").DefaultTabStop);
    }

    // \tx counts from the margin; the model, like the text it is for, from where the paragraph's text starts. What lies left
    // of that no tab can reach.
    [Theory]
    [InlineData(@"\li600\tx300\tx600\tx1500")]
    [InlineData(@"\tx300\tx600\tx1500\li600")]
    public void Rtf_AnIndentedParagraph_HasItsStopsFromTheText(string format)
        => Assert.Equal(new[] { L(0), L(60) }, Paragraphs(Rtf(@"\pard" + format + @" a\par"))[0].TabStops);

    [Fact]
    public void Rtf_StopsHoldUntilPard_AndEndWithTheirGroup()
    {
        var p = Paragraphs(Rtf(@"\pard\tx1500 a\par b\par{\pard\tx3000 c\par}d\par\pard\tqr\pard\tx750 e\par\pard f\par"));
        Assert.Equal(new[] { "a", "b", "c", "d", "e", "f" }, p.Select(Text));
        Assert.Equal(new TabStop?[] { L(100), L(100), L(200), L(100), L(50), null }, p.Select(x => x.TabStops.Count == 0 ? (TabStop?)null : x.TabStops.Single()));
    }

    // A file may end inside its last paragraph while that is still in the group that gave it its stops (files WPTools wrote,
    // AvaloniaRichEditor#132): the braces that close the file are not the end of the paragraph's format. Word takes them for it and
    // shows that line without its stops, its alignment and its indent (Word 16, 2026-12-30).
    [Fact]
    public void Rtf_TheLastParagraph_ClosedOnlyByTheFilesBraces_KeepsItsStops()
    {
        static string Read(string rtf) => string.Join(" | ", Paragraphs(RtfDocumentFormatter.Parse(rtf)).Select(p =>
            $"{Text(p).Replace('\t', '>')} {p.TextAlignment} {p.Indent} [{string.Join(",", p.TabStops.Select(s => s.Position))}]"));
        Assert.Equal("a>b Left 0 [96] | c>d Left 0 [96]", Read(@"{\rtf1\ansi{\pard\tx1440 a\tab b\par c\tab d}}"));
        Assert.Equal("a>b Center 48 [48] | c>d Center 48 [48]", Read("{\\rtf1\\ansi{{\\pard\\qc\\li720\\tx1440 a\\tab b\\par {\\b c\\tab d}}\r\n}\r\n}\r\n\0"));
        Assert.Equal("x Right 0 [192] | a Center 0 [96] | c Center 0 [96]", Read(@"{\rtf1\ansi\pard\qr\tx2880 x\par{\pard\qc\tx1440 a\par c}}"));
        Assert.Equal("a Center 0 [96] | c Center 0 [96]", Read(@"{\rtf1\ansi{\pard\qc\tx1440 a\par c}")); // cut short
        // Controls: a mark, text or a group after the paragraph's own group is where its format ended, as in Word.
        Assert.Equal("a Center 0 [96] | c Left 0 []", Read(@"{\rtf1\ansi{\pard\qc\tx1440 a\par c}\par}"));
        Assert.Equal("a Center 0 [96] | c e Left 0 []", Read(@"{\rtf1\ansi{\pard\qc\tx1440 a\par c} e}"));
        Assert.Equal("a Center 0 [96] | c e Left 0 []", Read(@"{\rtf1\ansi{\pard\qc\tx1440 a\par c}{ e}}"));
        Assert.Equal("A Center 0 [96] | B Left 0 []", Read(@"{\rtf1\ansi\pard{\pard\qc\tx1440 A\par}B}"));
    }

    [Fact]
    public void Rtf_InACell_AndNotFromAHeader()
    {
        var d = Rtf(@"{\header\pard\tqr\tldot\tx3000 h\par}\trowd\cellx4000\pard\intbl\tx1500 a\par b\cell\row\pard c\par");
        var cell = d.Blocks.OfType<TableBlock>().Single().Cells[0][0];
        Assert.All(cell.Blocks.OfType<Paragraph>(), p => Assert.Equal(new[] { L(100) }, p.TabStops));
        Assert.All(Paragraphs(d), p => Assert.Empty(p.TabStops));
    }

    // Where the text starts can change while the stops stay, and the other way round.
    [Fact]
    public void Rtf_AnIndentThatChanges_MovesTheStopsWithIt()
    {
        static double[] At(string body) => Paragraphs(Rtf(body)).Select(p => p.TabStops.Single().Position).ToArray();
        Assert.Equal(new[] { 100.0, 60 }, At(@"\pard\tx1500 a\par\li600 b\par"));
        Assert.Equal(new[] { 60.0, 100 }, At(@"\pard\li600\tx1500 a\par\pard\tx1500 b\par"));
        Assert.Equal(new[] { 80.0, 60, 80 }, At(@"\pard\li300\tx1500 a\par{\li600 b\par}c\par"));
        // A list item's own \li holds the marker's gutter too, so the indent can stay while the \li it came from changes:
        // the group that opens after it must not take the last one's.
        Assert.Equal(new[] { 180.0, 180 }, At(@"\pard{\*\arlvl0}\li1020\tx3000{\*\armkb0}\tab {}\li300 {y\par}z\par"));
    }

    [Fact]
    public void Rtf_AHeadersStops_AreNotTheBodys()
        => Assert.Equal(new[] { L(100) }, Paragraphs(Rtf(@"{\header\tqr\tx3000\tqr\tldot h\par}\tx1500 a\par"))[0].TabStops);

    // Each stop read makes a new list; past what a paragraph keeps there is nothing to make one for.
    [Fact]
    public void Rtf_StopsPastTheLast_CostNothing()
    {
        string rtf = @"{\rtf1\pard" + string.Concat(Enumerable.Range(1, 5000).Select(i => $@"\tx{i}")) + @" a\par}";
        RtfDocumentFormatter.Parse(rtf);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(64, Paragraphs(RtfDocumentFormatter.Parse(rtf))[0].TabStops.Count);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 1, 5_000_000);
    }

    // The tab after a list's marker has a stop of its own in the file, ours and Word's: nobody gave the item one.
    [Theory]
    [InlineData(ListKind.Bullet, 0)]
    [InlineData(ListKind.Ordered, 3)]
    public void Rtf_AListItem_ComesBackWithTheStopsItHad(ListKind kind, int level)
    {
        foreach (TabStop[] stops in new TabStop[][] { [], [L(100), R(300)] })
        {
            var p = P("a\tb", stops);
            (p.ListType, p.ListLevel, p.Indent) = (kind, level, 20);
            var back = Paragraphs(RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(Doc(p))))[0];
            Assert.Equal(stops, back.TabStops);
            Assert.Equal((kind, level, 20, "a\tb"), (back.ListType, back.ListLevel, back.Indent, Text(back)));
        }
    }

    [Fact]
    public void Rtf_AWordListItem_HasNoStop()
    {
        var p = Paragraphs(Rtf(@"{\listtext\pard\plain\f0 1.\tab}\pard\fi-360\li720\tx720\ls1 one\par"))[0];
        Assert.Equal(ListKind.Ordered, p.ListType);
        Assert.Empty(p.TabStops);
    }

    [Fact]
    public void Rtf_RoundTrip_IsTheSame_AndStaysTheSame()
    {
        var p = P("a\tb\tc", L(0), new TabStop(33.4, TabAlignment.Decimal, TabLeader.Underline), new TabStop(100, TabAlignment.Left, TabLeader.Hyphen),
            new TabStop(250, TabAlignment.Right, TabLeader.Dot), C(400));
        p.Indent = 40;
        var d = Doc(p, P("plain"));
        d.DefaultTabStop = 60;
        string rtf = RtfDocumentFormatter.Write(d);
        var back = RtfDocumentFormatter.Parse(rtf);
        Assert.Equal(p.TabStops, Paragraphs(back)[0].TabStops);
        Assert.Empty(Paragraphs(back)[1].TabStops);
        Assert.Equal(60, back.DefaultTabStop);
        Assert.Equal(rtf, RtfDocumentFormatter.Write(back));
    }

    [Fact]
    public void Rtf_OfADocumentWithoutStops_SaysNothingAboutThem()
    {
        string rtf = RtfDocumentFormatter.Write(Doc(P("a\tb")));
        Assert.DoesNotContain(@"\tx", rtf);
        Assert.DoesNotContain(@"\deftab", rtf);
    }

    // Many stops, and many paragraphs that have them: one array for all of them, and no more than a paragraph keeps.
    [Fact]
    public void Rtf_ParagraphsWithTheSameStops_ShareThem()
    {
        var p = Paragraphs(Rtf(@"\pard" + string.Concat(Enumerable.Range(1, 200).Select(i => $@"\tx{i * 15}")) + string.Concat(Enumerable.Repeat(@" a\par", 5))));
        Assert.Equal(5, p.Length);
        Assert.Equal(64, p[0].TabStops.Count);
        Assert.All(p, x => Assert.Same(p[0].TabStops, x.TabStops));
    }
}
