using System;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Microsoft.Graphics.Canvas;
using Microsoft.UI;
using Windows.Foundation;
using Windows.System;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;
using Color = Windows.UI.Color;

namespace WinUIRichEditor.Tests;

/// <summary>Defects the upstream audit of 2026-12-23 listed that were here too.</summary>
[Collection(UiTests.Collection)]
public class Audit20261223FixesTests
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    private static object? Call(object o, string name, params object?[] args)
    {
        var m = o.GetType().GetMethods(Any).First(x => x.Name == name && x.GetParameters().Length == args.Length);
        try { return m.Invoke(o, args); }
        catch (TargetInvocationException t) when (t.InnerException != null) { ExceptionDispatchInfo.Capture(t.InnerException).Throw(); throw; }
    }
    private static void Set(object o, string f, object? v) => o.GetType().GetField(f, Any)!.SetValue(o, v);
    private static TextPointer Caret(RichEditor ed) => (TextPointer)typeof(RichEditor).GetField("_caret", Any)!.GetValue(ed)!;
    private static Paragraph P(string t) => new() { Inlines = { new Run { Text = t, FontSize = 10 } } };
    private static string T(Paragraph? p) => string.Concat(p!.Inlines.Select(i => i is Run r ? r.Text : "\uFFFC"));
    private static string Text(RichEditor ed) => string.Join("|", ed.Document!.Blocks.OfType<Paragraph>().Select(T));
    private static FlowDocument Doc(params Block[] blocks) { var d = new FlowDocument(); d.Blocks.AddRange(blocks); return d; }
    private static void Type(RichEditor ed, string s) { foreach (var c in s) ed.HandleCharacter(c); }
    private static void Select(RichEditor ed, Paragraph a, int ao, Paragraph b, int bo)
    {
        Set(ed, "_selStart", new TextPointer(a, ao)); Set(ed, "_selEnd", new TextPointer(b, bo)); Set(ed, "_caret", new TextPointer(b, bo));
    }
    private static ImageBlock Picture(double w, double h)
    {
        var i = new ImageBlock { Width = w, Height = h };
        i.SetImageData(ControlImageDecodeTests.SolidBmp(8, 8, 200, 40, 40), "image/bmp");
        return i;
    }

    private static RichEditor? _shared;
    private static RichEditor Hosted()
    {
        if (_shared != null) return _shared;
        var e = UiThread.Run(() => new RichEditor { PageSize = RichEditorPageSize.Continuous });
        UiThread.Host(e);
        return _shared = e;
    }
    private static void Draw(RichEditor ed)
    {
        Call(ed, "RelayoutToViewport");
        using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 1400, 3000, 96);
        using var ds = rt.CreateDrawingSession();
        Call(ed, "DrawDocument", ds, new Rect(0, 0, 1400, 3000));
    }

    // ---- typing after the history was cleared ----

    [Theory]
    [InlineData("document")]
    [InlineData("read-only")]
    public void Typing_AfterTheHistoryWasCleared_CanBeUndone(string how) => UiThread.Run(() =>
    {
        var ed = new RichEditor { Document = Doc(P("")) };
        Type(ed, "abc");
        if (how == "document") ed.Document = Doc(P("new"));
        else { ed.IsReadOnly = true; ed.IsReadOnly = false; }
        string before = Text(ed);
        Type(ed, "xyz");
        Assert.NotEqual(before, Text(ed));
        Assert.True(ed.CanUndo);
        ed.Undo();
        Assert.Equal(before, Text(ed));
    });

    // ---- an editor the host gives no document ----

    [Fact]
    public void ANewEditor_StartsWithAnEmptyDocument_AndTakesTyping() => UiThread.Run(() =>
    {
        var ed = new RichEditor();
        Assert.NotNull(ed.Document);
        Assert.False(ed.IsModified);
        Assert.False(ed.CanUndo);
        Type(ed, "ab");
        Assert.Equal("ab", Text(ed));
        Assert.True(ed.IsModified);
        ed.Undo();
        Assert.Equal("", Text(ed));
    });

    // ---- up and down inside a cell ----

    private static (Paragraph above, Paragraph below) CellWith(RichEditor ed, Block? between, Action<Paragraph>? style = null, bool last = true)
    {
        var above = P("above"); var below = P("below");
        style?.Invoke(above); style?.Invoke(below);
        var tb = new TableBlock(2, 1); tb.ColumnWidths[0] = 300;
        var cell = tb.Cells[0][0];
        cell.Blocks.Clear();
        cell.Blocks.Add(above);
        if (between != null) cell.Blocks.Add(between);
        cell.Blocks.Add(below);
        if (!last) cell.Blocks.Add(P("last paragraph"));
        tb.Cells[1][0].Blocks.Clear();
        tb.Cells[1][0].Blocks.Add(P("next row"));
        ed.LoadDocument(Doc(P("top"), tb, P("end")));
        Draw(ed);
        return (above, below);
    }

    [Theory]
    [InlineData("picture", true)]
    [InlineData("picture", false)]
    [InlineData("small picture", true)]
    [InlineData("small picture", false)]
    [InlineData("divider", true)]
    [InlineData("divider", false)]
    [InlineData("margins", true)]
    [InlineData("margins", false)]
    [InlineData("line gap", true)]
    [InlineData("line gap", false)]
    public void UpAndDownInACell_StepToTheNextParagraph_KeepingTheColumn(string between, bool down)
    {
        var ed = Hosted();
        UiThread.Run(() =>
        {
            Block? block = between switch { "picture" => Picture(200, 300), "small picture" => Picture(30, 20), "divider" => new DividerBlock(), _ => null };
            var (above, below) = CellWith(ed, block, p =>
            {
                if (between == "margins") p.MarginTop = p.MarginBottom = 60;
                if (between == "line gap") { ((Run)p.Inlines[0]).FontSize = 30; p.LineSpacing = 3; }
            }, last: false);
            var (from, to) = down ? (above, below) : (below, above);
            Select(ed, from, 2, from, 2);
            Call(ed, "UpdateDesiredX");
            ed.HandleKeyDown(down ? VirtualKey.Down : VirtualKey.Up, false, false, false);
            Assert.Equal(T(to), T(Caret(ed).Paragraph));
            Assert.InRange(Caret(ed).Offset, 1, 3);
        });
    }

    [Fact]
    public void DownThroughACell_VisitsEveryLine_ThenLeavesIt()
    {
        var ed = Hosted();
        UiThread.Run(() =>
        {
            var (above, _) = CellWith(ed, Picture(200, 300), p => ((Run)p.Inlines[0]).Text += "\nline two");
            Select(ed, above, 2, above, 2);
            Call(ed, "UpdateDesiredX");
            var seen = new System.Collections.Generic.List<string>();
            for (int i = 0; i < 4; i++)
            {
                ed.HandleKeyDown(VirtualKey.Down, false, false, false);
                seen.Add(T(Caret(ed).Paragraph)[..5] + (Caret(ed).Offset > 5 ? "/2" : ""));
            }
            Assert.Equal(["above/2", "below", "below/2", "next "], seen);
        });
    }

    // ---- the row pointed at, through a nested table ----

    [Fact]
    public void DeleteRow_OnATableNestedInTheSelectedBlock_DeletesTheRowPointedAt()
    {
        var ed = Hosted();
        UiThread.Run(() =>
        {
            static TableBlock Make(string n, int rows)
            {
                var t = new TableBlock(rows, 2);
                for (int i = 0; i < rows; i++)
                    for (int j = 0; j < 2; j++) { t.Cells[i][j].Blocks.Clear(); t.Cells[i][j].Blocks.Add(P($"{n}{i}{j}")); }
                return t;
            }
            var outer = Make("o", 4);
            var inner = Make("i", 5);
            outer.Cells[2][0].Blocks.Add(inner);
            outer.Cells[2][0].Blocks.Add(P("tail"));
            ed.LoadDocument(Doc(P("top"), outer, P("end")));
            Draw(ed);
            Select(ed, (Paragraph)outer.Cells[1][0].Blocks[0], 0, (Paragraph)outer.Cells[2][1].Blocks[0], 1);
            var at = Call(ed, "CaretToDocPoint", new TextPointer((Paragraph)inner.Cells[4][0].Blocks[0], 1))!;
            double F(string n) => (double)at.GetType().GetField(n)!.GetValue(at)!;
            var cell = ((int r, int c))Call(ed, "PointerCell", new Point(F("Item1"), F("Item2") + F("Item3") / 2), outer)!;
            Assert.Equal((2, 0), cell);
        });
    }

    // ---- replace ----

    [Theory]
    [InlineData(true, "text")]
    [InlineData(false, "text")]
    [InlineData(true, "a longer one")]
    [InlineData(false, "x")]
    public void Replace_KeepsTheFormatOfTheMatch(bool all, string with) => UiThread.Run(() =>
    {
        var p = P("plain ");
        p.Inlines.Add(new Run { Text = "wo", FontWeight = new() { Weight = 700 }, NavigateUri = "https://e.com/", FontSize = 20 });
        p.Inlines.Add(new Run { Text = "rd", FontSize = 14 });
        p.Inlines.Add(new Run { Text = " end", FontSize = 10 });
        var ed = new RichEditor { Document = Doc(p) };
        if (all) Assert.Equal(1, ed.ReplaceAll("word", with, true));
        else { ed.ReplaceNext("word", with, true); ed.ReplaceNext("word", with, true); }

        var para = (Paragraph)ed.Document!.Blocks[0];
        Assert.Equal($"plain {with} end", T(para));
        var run = Assert.Single(para.Inlines.OfType<Run>(), r => r.Text == with);
        Assert.Equal((700, 20.0, "https://e.com/"), (run.FontWeight.Weight, run.FontSize, run.NavigateUri));
        ed.Undo();
        Assert.Equal("plain word end", Text(ed));
    });

    // ---- RTF ----

    [Theory]
    [InlineData(@"a{\v hidden}b", "ab")]
    [InlineData(@"a\v hidden\v0 b", "ab")]
    [InlineData(@"a\v hidden\plain b", "ab")]
    [InlineData(@"a{\v \u54620?\'41\tab}b", "ab")]
    [InlineData(@"a{\deleted gone}b", "ab")]
    [InlineData(@"a{\xe {\v index}}b{\xe entry}c", "abc")]
    [InlineData(@"a{\tc contents}b{\tcn none}c", "abc")]
    public void RtfTextWordDoesNotShow_StaysOut(string body, string text)
        => UiThread.Run(() => Assert.Equal(text, T(RtfDocumentFormatter.Parse(@"{\rtf1\ansi " + body + @"\par}").Blocks.OfType<Paragraph>().First())));

    [Fact]
    public void RtfCharacterShading_IsAHighlight() => UiThread.Run(() =>
    {
        var d = RtfDocumentFormatter.Parse(@"{\rtf1\ansi{\colortbl;\red255\green200\blue100;\red255\green255\blue0;}{\chshdng0\chcbpat1 a}{\highlight2\chcbpat1 b}\plain c\par}");
        var runs = ((Paragraph)d.Blocks[0]).Inlines.OfType<Run>().ToDictionary(r => r.Text!, r => r.Background);
        Assert.Equal(Color.FromArgb(255, 255, 200, 100), runs["a"]);
        Assert.Equal(Colors.Yellow, runs["b"]);
        Assert.Null(runs["c"]);
    });

    [Fact]
    public void RtfTranslucentColours_GoAsTheyLookOnWhite() => UiThread.Run(() =>
    {
        var p = new Paragraph { Background = Color.FromArgb(0, 0, 0, 0) };
        p.Inlines.Add(new Run { Text = "a", Background = Color.FromArgb(51, 0, 0, 0) });
        p.Inlines.Add(new Run { Text = "b", Background = Color.FromArgb(0, 0, 0, 0) });
        p.Inlines.Add(new Run { Text = "c", Foreground = Color.FromArgb(128, 255, 0, 0) });
        var back = (Paragraph)RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(Doc(p))).Blocks[0];
        var runs = back.Inlines.OfType<Run>().ToDictionary(r => r.Text!);
        Assert.Null(back.Background);
        Assert.Equal(Color.FromArgb(255, 204, 204, 204), runs["a"].Background);
        Assert.Null(runs["b"].Background);
        Assert.Equal(Color.FromArgb(255, 255, 127, 127), runs["c"].Foreground);
    });

    // ---- pictures on a page ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APictureInPageView_FitsThePage(bool inCell)
    {
        var ed = Hosted();
        UiThread.Run(() =>
        {
            try
            {
                var p = P("a");
                Block first = p;
                if (inCell) { var tb = new TableBlock(1, 1); tb.Cells[0][0].Blocks.Clear(); tb.Cells[0][0].Blocks.Add(p); first = tb; }
                ed.LoadDocument(Doc(first));
                ed.ViewMode = RichEditorViewMode.Page; ed.PageSize = RichEditorPageSize.A4; ed.PageOrientation = RichEditorPageOrientation.Landscape;
                Call(ed, "RelayoutToViewport");
                Select(ed, p, 1, p, 1);
                ed.InsertImageBlock(ControlImageDecodeTests.SolidBmp(1500, 2000, 9, 9, 9), "image/bmp");
                var blocks = inCell ? ((TableBlock)ed.Document!.Blocks.First(b => b is TableBlock)).Cells[0][0].Blocks : ed.Document!.Blocks;
                var pic = blocks.OfType<ImageBlock>().Single();
                double page = (double)typeof(RichEditor).GetProperty("PaperContentHeight", Any)!.GetValue(ed)!;
                Assert.InRange(pic.Height, page * 0.9, inCell ? page - 10 : page);
                Assert.Equal(0.75, pic.Width / pic.Height, 3);

                pic.Width = 30; pic.Height = 40;
                Call(ed, "ResetBlockImageNatural", pic);
                Assert.InRange(pic.Height, page * 0.9, inCell ? page - 10 : page);
            }
            finally
            {
                ed.PageOrientation = RichEditorPageOrientation.Portrait; ed.PageSize = RichEditorPageSize.Continuous; ed.ViewMode = RichEditorViewMode.Continuous;
            }
        });
    }

    [Fact]
    public void APictureInContinuousView_IsCappedByWidthOnly()
    {
        var ed = Hosted();
        UiThread.Run(() =>
        {
            var p = P("a");
            ed.LoadDocument(Doc(p));
            Select(ed, p, 1, p, 1);
            ed.InsertImageBlock(ControlImageDecodeTests.SolidBmp(100, 3000, 9, 9, 9), "image/bmp");
            Assert.Equal((100, 3000), (ed.Document!.Blocks.OfType<ImageBlock>().Single().Width, ed.Document.Blocks.OfType<ImageBlock>().Single().Height));
        });
    }
}
