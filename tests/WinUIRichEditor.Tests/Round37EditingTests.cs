using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using Windows.System;
using Windows.UI.Text;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Upstream's round 37 (2026-12-23) editing defects, measured here with its tests: moving, selecting, typing and
/// formatting. The ones marked "Control" hold the behaviour around a fix.</summary>
[Collection(UiTests.Collection)]
public class Round37EditingTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { PageSize = RichEditorPageSize.Continuous, Width = 800, Height = 600 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static void Hosted(FlowDocument doc, Action<RichEditor> body)
    {
        var ed = Shared.Value;
        UiThread.Run(() => { ed.IsReadOnly = false; ed.Document = doc; ed.UpdateLayout(); T.GetMethod("RelayoutToViewport", NP)!.Invoke(ed, null); body(ed); });
    }

    private static TextPointer Get(RichEditor ed, string f) => (TextPointer)T.GetField(f, NP)!.GetValue(ed)!;
    private static void Set(RichEditor ed, string f, object v) => T.GetField(f, NP)!.SetValue(ed, v);
    private static TextPointer Caret(RichEditor ed) => Get(ed, "_caret");
    private static void Select(RichEditor ed, Paragraph a, int ao, Paragraph b, int bo)
    {
        Set(ed, "_selStart", new TextPointer(a, ao));
        Set(ed, "_selEnd", new TextPointer(b, bo));
        Set(ed, "_caret", new TextPointer(b, bo));
        Set(ed, "_desiredCaretX", 10.0);
    }
    private static void At(RichEditor ed, Paragraph p, int o) => Select(ed, p, o, p, o);
    private static bool Press(RichEditor ed, VirtualKey k, bool shift = false, bool ctrl = false, bool alt = false) => ed.HandleKeyDown(k, shift, ctrl, alt);

    private static string Text(Paragraph p) => string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : "#"));
    private static string Shape(FlowDocument d) => string.Join("|", d.Blocks.Select(b => b is Paragraph p ? Text(p) : b.GetType().Name));
    private static Paragraph P(string text, double size = 10) => new() { Inlines = { new Run { Text = text, FontSize = size } } };
    private static FlowDocument Doc(params Block[] blocks) { var d = new FlowDocument(); foreach (var b in blocks) d.Blocks.Add(b); return d; }
    private static TableBlock Table(int rows, int cols)
    {
        var t = new TableBlock(rows, cols);
        for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) ((Run)t.Cells[r][c].Para.Inlines[0]).Text = $"c{r}{c}";
        return t;
    }

    // ---- moving ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("margin"), InlineData("large text"), InlineData("inline picture"), InlineData("large text in a cell")]
    public void UpAndDown_LeaveATallLine(string place)
    {
        Paragraph above = P("up"), below = P("low");
        var tall = place switch
        {
            "large text" or "large text in a cell" => new Paragraph { LineSpacing = 3, Inlines = { new Run { Text = "tl", FontSize = 30 } } },
            "inline picture" => new Paragraph { Inlines = { new Run { Text = "a" }, new InlineImage { Width = 60, Height = 60 }, new Run { Text = "b" } } },
            _ => new Paragraph { MarginTop = 60, Inlines = { new Run { Text = "tall" } } },
        };
        FlowDocument doc;
        if (place == "large text in a cell")
        {
            var t = new TableBlock(1, 1);
            t.Cells[0][0].Blocks.Clear();
            foreach (var p in new[] { above, tall, below }) t.Cells[0][0].Blocks.Add(p);
            doc = Doc(P("first"), t, P("last"));
        }
        else doc = Doc(above, tall, below);
        Hosted(doc, ed =>
        {
            At(ed, tall, 1); Press(ed, VirtualKey.Up); Assert.Same(above, Caret(ed).Paragraph);
            At(ed, above, 1); Press(ed, VirtualKey.Down); Assert.Same(tall, Caret(ed).Paragraph);
            At(ed, tall, 1); Press(ed, VirtualKey.Down); Assert.Same(below, Caret(ed).Paragraph);
        });
    }

    [Theory]
    [InlineData("table")]
    [InlineData("picture")]
    public void ShiftUpAndDown_GoPastATableOrPicture(string what)
    {
        Paragraph above = P("above"), below = P("below");
        Block mid = what == "table" ? Table(2, 2) : new ImageBlock { Width = 200, Height = 150 };
        mid.MarginTop = mid.MarginBottom = 30;
        Hosted(Doc(above, mid, below), ed =>
        {
            At(ed, above, 1);
            for (int i = 0; i < 3; i++) Press(ed, VirtualKey.Down, shift: true);
            Assert.Same(below, Get(ed, "_selEnd").Paragraph);
            Assert.Same(above, Get(ed, "_selStart").Paragraph);
            At(ed, below, 1);
            for (int i = 0; i < 3; i++) Press(ed, VirtualKey.Up, shift: true);
            Assert.Same(above, Get(ed, "_selEnd").Paragraph);
        });
    }

    [Theory]
    [InlineData("hello ", 6)]
    [InlineData("hello  \nnext", 7)]
    [InlineData("hello\nnext", 5)]
    public void End_GoesPastTheSpacesTheLineEndsWith(string text, int end)
    {
        var p = P(text);
        Hosted(Doc(p), ed => { At(ed, p, 1); Press(ed, VirtualKey.End); Assert.Equal(end, Caret(ed).Offset); });
    }

    // Control: the space a wrap leaves at the end of a line stays out, or the caret would show on the next one.
    [Fact]
    public void End_OnAWrappedLine_StaysOnIt()
    {
        var p = P(string.Join(" ", Enumerable.Repeat("word", 80)));
        Hosted(Doc(p), ed =>
        {
            At(ed, p, 1); Press(ed, VirtualKey.End);
            Assert.InRange(Caret(ed).Offset, 20, 300);
            Assert.Equal(' ', Text(p)[Caret(ed).Offset]);
        });
    }

    [Theory]
    [InlineData(VirtualKey.Right, 6, 12, 12)]
    [InlineData(VirtualKey.Right, 12, 6, 12)]
    [InlineData(VirtualKey.Left, 6, 12, 6)]
    [InlineData(VirtualKey.Left, 12, 6, 6)]
    public void AnArrow_GoesToTheEndOfTheSelection(VirtualKey key, int from, int to, int expected)
    {
        var p = P("abcdefghijklmnopqrstuvwxyz");
        Hosted(Doc(p), ed =>
        {
            Select(ed, p, from, p, to); Press(ed, key);
            Assert.Equal(expected, Caret(ed).Offset);
            Assert.False(ed.HasSelection);
        });
    }

    [Fact]
    public void TheCaret_AfterAPictureThatFillsItsLine_IsAtTheNextLinesStart()
    {
        var p = new Paragraph { Inlines = { new InlineImage { Width = 760, Height = 20 }, new Run { Text = "next line of text", FontSize = 10 } } };
        Hosted(Doc(p), ed =>
        {
            (double x, double y) Point(int o)
            {
                var g = T.GetMethod("CaretToDocPoint", NP)!.Invoke(ed, new object[] { new TextPointer(p, o) })!;
                return ((double)g.GetType().GetField("Item1")!.GetValue(g)!, (double)g.GetType().GetField("Item2")!.GetValue(g)!);
            }
            var after = Point(1); var one = Point(2);
            Assert.True(one.y > 10, $"the text did not wrap below the picture: {one}");
            Assert.True(Math.Abs(after.y - one.y) < 1 && after.x < one.x, $"caret at {after}, one character on it is at {one}");
        });
    }

    // ---- keys and buttons -----------------------------------------------------------------------------------

    // A read-only editor marked every key as handled: a dialog's Cancel never saw Esc.
    [Theory]
    [InlineData(VirtualKey.Escape, false), InlineData(VirtualKey.F1, false), InlineData(VirtualKey.P, true), InlineData(VirtualKey.Tab, false), InlineData(VirtualKey.Enter, false)]
    public void AReadOnlyEditor_LeavesTheHostItsKeys(VirtualKey key, bool ctrl)
    {
        var p = P("text");
        Hosted(Doc(p), ed =>
        {
            At(ed, p, 1);
            ed.IsReadOnly = true;
            try { Assert.False(Press(ed, key, ctrl: ctrl)); Assert.True(Press(ed, VirtualKey.Right)); }
            finally { ed.IsReadOnly = false; }
        });
    }

    // ---- formatting -----------------------------------------------------------------------------------------

    [Fact]
    public void AFormatOnSeveralParagraphs_TakesTheBlankLinesToo()
    {
        Paragraph a = P("one"), blank = P(""), b = P("two");
        Hosted(Doc(a, blank, b), ed =>
        {
            Select(ed, a, 0, b, 3);
            ed.SetFontSize(24);
            Assert.All(new[] { a, blank, b }, p => Assert.Equal(24, ((Run)Assert.Single(p.Inlines)).FontSize));
        });
        var c = P(""); var d = P("");
        Hosted(Doc(c, d), ed =>
        {
            Select(ed, c, 0, d, 0);
            ed.SetFontSize(24);
            Assert.Equal(24, ((Run)c.Inlines[0]).FontSize);
            Assert.True(ed.CanUndo);
        });
    }

    [Fact]
    public void LargerAndSmaller_StepEachSizeFromItsOwn()
    {
        var p = new Paragraph { Inlines = { new Run { Text = "big", FontSize = 20 }, new Run { Text = "small", FontSize = 10 }, new Run { Text = "huge", FontSize = 120 }, new Run { Text = "tiny", FontSize = 6 } } };
        Hosted(Doc(p), ed =>
        {
            Select(ed, p, 0, p, 16);
            double[] Sizes() => p.Inlines.OfType<Run>().Select(r => r.FontSize).ToArray();
            ed.IncreaseFontSize();
            Assert.Equal(new double[] { 24, 10.5, 120, 8 }, Sizes());
            ed.DecreaseFontSize();
            Assert.Equal(new double[] { 20, 10, 96, 8 }, Sizes());
        });
    }

    [Fact]
    public void Bold_PastAnInlineTable_TurnsOffAgain()
    {
        var a = new Paragraph { Inlines = { new Run { Text = "a", FontSize = 10 }, new InlineTable { Table = new TableBlock(1, 1) }, new Run { Text = "tail", FontSize = 10 } } };
        ((Run)((InlineTable)a.Inlines[1]).Table.Cells[0][0].Para.Inlines[0]).Text = "cell";
        var b = P("next");
        Hosted(Doc(a, b), ed =>
        {
            Select(ed, a, 2, b, 4);
            bool W(Paragraph p) => ((Run)p.Inlines[^1]).FontWeight.Weight >= 600;
            ed.ToggleBold();
            Assert.Equal((true, true), (W(a), W(b)));
            ed.ToggleBold();
            Assert.Equal((false, false), (W(a), W(b)));
        });
    }

    [Fact]
    public void ShiftEnter_KeepsAFormatPickedButNotTypedYet()
    {
        var p = P("text ");
        Hosted(Doc(p), ed =>
        {
            At(ed, p, 5);
            ed.ToggleBold();
            Press(ed, VirtualKey.Enter, shift: true);
            ed.HandleCharacter('x');
            var last = ((Paragraph)ed.Document!.Blocks[0]).Inlines.OfType<Run>().Last();
            Assert.EndsWith("x", last.Text);
            Assert.Equal(700, last.FontWeight.Weight);
        });
    }

    [Theory]
    [InlineData("one")]
    [InlineData("one\ntwo")]
    public void AFormatJustTurnedOn_IsThePastedTextsToo(string text)
    {
        var p = P("");
        Hosted(Doc(p), ed =>
        {
            At(ed, p, 0);
            ed.ToggleBold();
            T.GetMethod("InsertPlainTextBlock", NP)!.Invoke(ed, T.GetMethod("InsertPlainTextBlock", NP)!.GetParameters().Select((q, i) => i == 0 ? text : q.DefaultValue).ToArray());
            var runs = ed.Document!.Blocks.OfType<Paragraph>().SelectMany(q => q.Inlines.OfType<Run>()).Where(r => r.Text!.Length > 0).ToList();
            Assert.Equal(text.Split('\n').Length, runs.Count);
            Assert.All(runs, r => Assert.Equal(700, r.FontWeight.Weight));
        });
    }

    // ---- tables ---------------------------------------------------------------------------------------------

    private static MenuFlyoutItemBase Find(IEnumerable<MenuFlyoutItemBase> items, string key)
        => items.First(m => (m is MenuFlyoutItem i ? i.Text : m is MenuFlyoutSubItem s ? s.Text : null) == RichEditorLocalization.GetString(key));
    private static void Click(MenuFlyoutItemBase item)
        => ((Microsoft.UI.Xaml.Automation.Provider.IInvokeProvider)new Microsoft.UI.Xaml.Automation.Peers.MenuFlyoutItemAutomationPeer((MenuFlyoutItem)item)).Invoke();

    [Fact]
    public void TheMenusVerticalAlignment_GoesOnEverySelectedCell()
    {
        var t = Table(3, 2);
        Hosted(Doc(P("first"), t, P("last")), ed =>
        {
            Select(ed, t.Cells[0][0].Para, 0, t.Cells[1][1].Para, 1);
            var menu = ed.BuildBlockTableMenu(t, 0, 0);
            var sub = (MenuFlyoutSubItem)Find(menu.Items, "CellVerticalAlign");
            Click(Find(sub.Items, "VAlignCenter"));
            Assert.Equal(new[] { true, true, true, true, false, false }, t.Cells.SelectMany(r => r).Select(c => c.VerticalAlignment == CellVerticalAlignment.Center));
        });
    }

    [Theory]
    [InlineData(0), InlineData(1), InlineData(2), InlineData(3)]
    public void AfterARowOrColumnCommand_DeleteIsForTheCell(int command)
    {
        var t = new TableBlock(3, 3);
        Hosted(Doc(P(""), t, P("")), ed =>
        {
            Set(ed, "_selectedBlock", t);
            Assert.True(command switch { 0 => ed.InsertTableRow(t, 1), 1 => ed.InsertTableColumn(t, 1), 2 => ed.DeleteTableRow(t, 1), _ => ed.DeleteTableColumn(t, 1) });
            Press(ed, VirtualKey.Delete);
            Assert.Contains(t, ed.Document!.Blocks);
        });
    }

    // ---- the document and its host --------------------------------------------------------------------------

    [Theory]
    [InlineData(0.0), InlineData(-3.0), InlineData(double.NaN)]
    public void ADefaultFontSizeThatIsNone_IsTheUsualOne(double size)
        => Hosted(Doc(new Paragraph { Inlines = { new Run { Text = "a", FontSize = 0 } } }), ed =>
        {
            try
            {
                ed.DefaultFontSize = size;
                T.GetMethod("RelayoutToViewport", NP)!.Invoke(ed, null);
                Assert.Equal(10, ed.DefaultFontSize);
                ed.DefaultFontSize = 14;
                Assert.Equal(14, ed.DefaultFontSize);
            }
            finally { ed.DefaultFontSize = 10; }
        });

    [Fact]
    public void TheFindCounter_CountsWhatNextFinds()
        => Hosted(Doc(P("aaaa b aa")), ed =>
        {
            ed.SetFindHighlight("aa", true);
            At(ed, (Paragraph)ed.Document!.Blocks[0], 0);
            var seen = new List<(int, int)>();
            for (int i = 0; i < 3; i++) { Assert.True(ed.FindNext("aa", true)); seen.Add(ed.GetFindMatchPosition()); }
            ed.SetFindHighlight(null, true);
            Assert.Equal(new[] { (1, 3), (2, 3), (3, 3) }, seen);
        });

    [Fact]
    public void DuringAnUndo_DocumentChanged_SeesTheCaretInTheDocument()
        => Hosted(Doc(P("hello"), P("second")), ed =>
        {
            At(ed, (Paragraph)ed.Document!.Blocks[1], 3);
            ed.InsertText("X");
            bool? inside = null; int offset = -1;
            void Look(object? s, EventArgs e) { inside = ReferenceEquals(Caret(ed).Paragraph, ed.Document!.Blocks[1]); offset = Caret(ed).Offset; }
            ed.DocumentChanged += Look;
            try
            {
                ed.Undo();
                Assert.Equal((true, 3), (inside, offset));
                ed.Redo();
                Assert.Equal((true, 4), (inside, offset));
            }
            finally { ed.DocumentChanged -= Look; }
        });

    [Fact]
    public void DuringAnUndo_AHandlersDocument_IsANewOne()
        => Hosted(Doc(P("hello"), P("second")), ed =>
        {
            At(ed, (Paragraph)ed.Document!.Blocks[1], 6);
            ed.InsertText("X");
            var other = Doc(P("a"));
            void Open(object? s, EventArgs e) { if (!ReferenceEquals(ed.Document, other)) ed.Document = other; }
            ed.DocumentChanged += Open;
            try { ed.Undo(); } finally { ed.DocumentChanged -= Open; }
            Assert.Same(other, ed.Document);
            Assert.Same(other.Blocks[0], Caret(ed).Paragraph);
            Assert.Equal(0, Caret(ed).Offset);
            Assert.False(ed.CanUndo || ed.CanRedo);
        });

    [Fact]
    public void AHostsLineBreaks_AreTheModels()
        => Hosted(Doc(P("ab\r\ncd")), ed =>
        {
            Assert.Equal("ab\ncd", Shape(ed.Document!));
            ed.Document!.Blocks.Add(P("e\rf"));
            ed.NotifyDocumentChanged();
            Assert.Equal("ab\ncd|e\nf", Shape(ed.Document));
        });

    // An undo of something scrolled away from left the view where it was, and so did a redo: nothing seemed to happen.
    // The view goes to the place, as it does for typing (and as upstream's does).
    // Where the view is gets looked at again before each step (ViewAt). This test passed with no scroll in the undo at
    // all: a scroll that an earlier test of this editor had left on its way landed after the one asked for here, and the
    // view was back at the top before the step. Run alone it was red (2026-12-26).
    [Fact]
    public void AnUndoOrRedoFarAway_BringsItsPlaceIntoView()
    {
        var doc = Doc(Enumerable.Range(0, 300).Select(i => (Block)P("line " + i)).ToArray());
        Hosted(doc, ed =>
        {
            At(ed, (Paragraph)doc.Blocks[2], 1);
            ed.InsertText("X");
        });
        var editor = Shared.Value;
        var scroll = UiThread.Run(() => (ScrollViewer)T.GetField("_scroll", NP)!.GetValue(editor)!);
        UiThread.RunAsync(async () =>
        {
            foreach (string step in new[] { "undo", "redo" })
            {
                await ViewAt(editor, scroll, 4000);
                if (step == "undo") editor.Undo(); else editor.Redo();
                for (int i = 0; i < 60 && scroll.VerticalOffset >= 200; i++) await Task.Delay(50); // the caret's own scroll is animated
                Assert.True(scroll.VerticalOffset < 200, $"{step}: still at {scroll.VerticalOffset}");
                Assert.Equal(2, editor.Document!.Blocks.IndexOf(Caret(editor).Paragraph!));
            }
        });
    }

    // Control: a step whose place is on screen moves nothing, to the top or anywhere else.
    [Fact]
    public void AnUndoOrRedoOnScreen_LeavesTheViewWhereItIs()
    {
        var doc = Doc(Enumerable.Range(0, 300).Select(i => (Block)P("line " + i)).ToArray());
        Hosted(doc, ed =>
        {
            At(ed, (Paragraph)doc.Blocks[200], 1); // some 300 below the top of a view at 4000, which shows 600
            ed.InsertText("X");
        });
        var editor = Shared.Value;
        var scroll = UiThread.Run(() => (ScrollViewer)T.GetField("_scroll", NP)!.GetValue(editor)!);
        UiThread.RunAsync(async () =>
        {
            foreach (string step in new[] { "undo", "redo" })
            {
                await ViewAt(editor, scroll, 4000);
                if (step == "undo") editor.Undo(); else editor.Redo();
                await Settle(editor);
                await Task.Delay(600);
                Assert.True(Math.Abs(scroll.VerticalOffset - 4000) <= 1, $"{step}: moved to {scroll.VerticalOffset}");
                Assert.Equal(200, editor.Document!.Blocks.IndexOf(Caret(editor).Paragraph!));
            }
        });
    }

    private static async Task Settle(RichEditor ed)
    {
        for (int i = 0; i < 5; i++) { ed.UpdateLayout(); await Task.Delay(30); }
    }

    // The view at y, and still there once whatever was on its way has landed.
    private static async Task ViewAt(RichEditor ed, ScrollViewer scroll, double y)
    {
        for (int i = 0; i < 8; i++)
        {
            await Settle(ed);
            if (Math.Abs(scroll.VerticalOffset - y) > 1) { scroll.ChangeView(null, y, null, true); continue; }
            await Task.Delay(150);
            if (Math.Abs(scroll.VerticalOffset - y) <= 1) return;
        }
        Assert.Fail($"setup: the view would not stay at {y}: it is at {scroll.VerticalOffset}");
    }

    // ---- pictures, links ------------------------------------------------------------------------------------

    [Fact]
    public void ChangingHowAPictureStands_KeepsItsAltText()
    {
        var img = new ImageBlock { Width = 20, Height = 20, AltText = "a cat" };
        img.SetImageData(ControlImageDecodeTests.SolidBmp(4, 4, 200, 60, 30), "image/bmp");
        Hosted(Doc(P("a"), img, P("b")), ed =>
        {
            ed.ConvertImageBlockToInline(img);
            var host = ed.Document!.Blocks.OfType<Paragraph>().First(p => p.Inlines.OfType<InlineImage>().Any());
            var inline = host.Inlines.OfType<InlineImage>().Single();
            Assert.Equal("a cat", inline.AltText);
            ed.ConvertInlineImageToBlock(host, inline);
            Assert.Equal("a cat", ed.Document.Blocks.OfType<ImageBlock>().Single().AltText);
        });
    }

    [Fact]
    public void Finding_LetsGoOfASelectedPicture()
    {
        var img = new ImageBlock { Width = 20, Height = 20 };
        Hosted(Doc(P("find me"), img, P("b")), ed =>
        {
            Set(ed, "_selectedBlock", img);
            Assert.True(ed.FindNext("me", true));
            Press(ed, VirtualKey.Delete);
            Assert.Equal("find |ImageBlock|b", Shape(ed.Document!));
        });
    }
}
