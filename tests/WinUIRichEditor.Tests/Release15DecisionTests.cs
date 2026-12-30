using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Windows.Foundation;
using Windows.System;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>What was decided for 1.5.0 after the audit of 2026-12-25: composed text is typed text to Undo, the older clipboard
/// keys, commands while a picture is held selected, and the paragraph a selection only ends in front of.</summary>
[Collection(UiTests.Collection)]
public class Release15DecisionTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { PageSize = RichEditorPageSize.Continuous, Width = 800, Height = 600 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static void Hosted(FlowDocument doc, Action<RichEditor> body)
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            ed.IsReadOnly = false;
            ed.Document = doc;
            ed.UpdateLayout();
            Call(ed, "RelayoutToViewport");
            using (var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 800, 1000, 96))
            using (var ds = rt.CreateDrawingSession()) Call(ed, "DrawDocument", ds, new Rect(0, 0, 800, 1000));
            try { body(ed); }
            finally { ed.EndComposition(); ed.IsReadOnly = false; }
        });
    }

    private static object? Call(RichEditor ed, string name, params object?[] args)
    {
        try { return T.GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(ed, args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }
    private static object? Field(RichEditor ed, string f) => T.GetField(f, NP)!.GetValue(ed);
    private static void Set(RichEditor ed, string f, object? v) => T.GetField(f, NP)!.SetValue(ed, v);
    private static void Select(RichEditor ed, Paragraph a, int ao, Paragraph b, int bo)
    {
        Set(ed, "_selStart", new TextPointer(a, ao));
        Set(ed, "_selEnd", new TextPointer(b, bo));
        Set(ed, "_caret", new TextPointer(b, bo));
        Set(ed, "_desiredCaretX", 10.0);
        Set(ed, "_coalesceKey", null);
    }
    private static void At(RichEditor ed, Paragraph p, int o) => Select(ed, p, o, p, o);
    private static bool Press(RichEditor ed, VirtualKey k, bool shift = false, bool ctrl = false, bool alt = false) => ed.HandleKeyDown(k, shift, ctrl, alt);
    private static Paragraph P(string text) => new() { Inlines = { new Run { Text = text } } };
    private static FlowDocument Doc(params Block[] blocks) { var d = new FlowDocument(); foreach (var b in blocks) d.Blocks.Add(b); return d; }
    private static string Text(Paragraph p) => string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : "#"));
    private static string Shape(RichEditor ed) => string.Join("|", ed.Document!.Blocks.Select(b => b is Paragraph p ? Text(p) : b.GetType().Name));
    private static bool Bold(Paragraph p) => p.Inlines.OfType<Run>().Any(r => r.FontWeight.Weight >= 600);
    private static ImageBlock Picture(double size = 100) { var i = new ImageBlock { Width = size, Height = size }; i.SetImageData(Convert.FromBase64String(Png), "image/png"); return i; }
    private static InlineImage Icon() { var i = new InlineImage { Width = 16, Height = 16 }; i.SetImageData(Convert.FromBase64String(Png), "image/png"); return i; }

    // One Hangul syllable the way the IME sends it: the composition begins, is written again with every key, and ends.
    private static void Compose(RichEditor ed, params string[] steps)
    {
        ed.BeginComposition();
        int at = ((TextPointer)Field(ed, "_caret")!).Offset, len = 0;
        foreach (var s in steps) { Assert.True(ed.ComposeText(at, at + len, s, at + s.Length)); len = s.Length; }
        ed.EndComposition();
    }
    private static void Type(RichEditor ed, string text) { foreach (char c in text) Call(ed, "TypeText", c.ToString()); }

    // ---- composed text and Undo ------------------------------------------------------------------------------

    [Fact]
    public void HangulTypedInOnePlace_IsOneUndoStep()
    {
        var p = P("");
        Hosted(Doc(p), ed =>
        {
            At(ed, p, 0);
            Compose(ed, "ㅇ", "아", "안"); Compose(ed, "ㄴ", "녀", "녕"); Type(ed, " "); Compose(ed, "ㅎ", "하"); Type(ed, "ab");
            Assert.Equal("안녕 하ab", Shape(ed));
            ed.Undo(); Assert.Equal("", Shape(ed));
            ed.Redo(); Assert.Equal("안녕 하ab", Shape(ed));
        });
    }

    [Fact]
    public void HangulAfterTheCaretMoved_IsAStepOfItsOwn()
    {
        var p = P("");
        Hosted(Doc(p), ed =>
        {
            At(ed, p, 0);
            Compose(ed, "ㄱ", "가"); Press(ed, VirtualKey.Left); Press(ed, VirtualKey.Right); Compose(ed, "ㄴ", "나");
            ed.Undo(); Assert.Equal("가", Shape(ed));
            ed.Undo(); Assert.Equal("", Shape(ed));
        });
    }

    // The touch keyboard moves the caret through the input service. Told of the place it is at already, nothing has moved.
    [Fact]
    public void TheTouchKeyboardMovingTheCaret_EndsTheRun()
    {
        var p = P("");
        Hosted(Doc(p), ed =>
        {
            At(ed, p, 0);
            Compose(ed, "ㄱ", "가"); Assert.True(ed.SelectFromIme(1, 1)); Compose(ed, "나");
            Assert.True(ed.SelectFromIme(0, 0)); Compose(ed, "다");
            Assert.Equal("다가나", Shape(ed));
            ed.Undo(); Assert.Equal("가나", Shape(ed));
            ed.Undo(); Assert.Equal("", Shape(ed));
        });
    }

    // Over a selection the run begins anew, with the deletion in it: in one paragraph and over two.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HangulOverASelection_UndoesToTheSelectedText(bool twoParagraphs)
    {
        Paragraph a = P("one"), b = P("two");
        Hosted(Doc(a, b), ed =>
        {
            At(ed, a, 3); Type(ed, "x");
            Set(ed, "_selStart", new TextPointer(a, 1)); // as Ctrl+A does: no caret move to end the run
            if (twoParagraphs) { Set(ed, "_selEnd", new TextPointer(b, 2)); Set(ed, "_caret", new TextPointer(b, 2)); }
            ed.BeginComposition();
            if (twoParagraphs) { Assert.True(ed.ComposeText(2, 2, "ㄱ", 3)); Assert.True(ed.ComposeText(2, 3, "가", 3)); }
            else { Assert.True(ed.ComposeText(1, 4, "ㄱ", 2)); Assert.True(ed.ComposeText(1, 2, "가", 2)); }
            ed.EndComposition();
            Assert.Equal(twoParagraphs ? "o가o" : "o가|two", Shape(ed));
            ed.Undo(); Assert.Equal("onex|two", Shape(ed));
            ed.Undo(); Assert.Equal("one|two", Shape(ed));
        });
    }

    // Control: what is not typing still ends the run.
    [Fact]
    public void ABackspaceAndEnter_AreStepsOfTheirOwn()
    {
        var p = P("");
        Hosted(Doc(p), ed =>
        {
            At(ed, p, 0);
            Compose(ed, "가"); Press(ed, VirtualKey.Back); Compose(ed, "나"); Press(ed, VirtualKey.Enter); Compose(ed, "다");
            Assert.Equal("나|다", Shape(ed));
            foreach (var s in new[] { "나|", "나", "", "가", "" }) { ed.Undo(); Assert.Equal(s, Shape(ed)); }
        });
    }

    // ---- the keys --------------------------------------------------------------------------------------------

    [Fact]
    public void ShiftDelete_Cuts()
    {
        var p = P("one two");
        Hosted(Doc(p), ed =>
        {
            Set(ed, "_internalClipboardText", null);
            Select(ed, p, 0, p, 4);
            Assert.True(Press(ed, VirtualKey.Delete, shift: true));
            Assert.Equal("two", Shape(ed));
            Assert.Equal("one ", Field(ed, "_internalClipboardText"));
            // Control: with nothing selected it deletes ahead, as it did, and copies nothing.
            Assert.True(Press(ed, VirtualKey.Delete, shift: true));
            Assert.Equal("wo", Shape(ed));
            Assert.Equal("one ", Field(ed, "_internalClipboardText"));
        });
        Settle();
    }

    [Fact]
    public void ShiftDelete_CutsAHeldTable()
    {
        var t = new TableBlock(1, 1);
        ((Run)t.Cells[0][0].Para.Inlines[0]).Text = "cell";
        Hosted(Doc(P("a"), t, P("b")), ed =>
        {
            Set(ed, "_internalClipboardText", null);
            At(ed, (Paragraph)ed.Document!.Blocks[0], 0);
            Set(ed, "_selectedBlock", t);
            Assert.True(Press(ed, VirtualKey.Delete, shift: true));
            Assert.DoesNotContain("TableBlock", Shape(ed));
            Assert.Contains("cell", (string?)Field(ed, "_internalClipboardText"));
        });
        Settle();
    }

    [Fact]
    public void CtrlInsert_Copies_AndShiftInsert_Pastes()
    {
        var p = P("one two");
        Hosted(Doc(p), ed =>
        {
            Set(ed, "_internalClipboardText", null);
            Select(ed, p, 0, p, 3);
            Assert.True(Press(ed, VirtualKey.Insert, ctrl: true));
            Assert.Equal("one two", Shape(ed));
            Assert.Equal("one", Field(ed, "_internalClipboardText"));
            ed.IsReadOnly = true;
            Assert.False(Press(ed, VirtualKey.Insert, shift: true)); // a host's to use
            Assert.True(Press(ed, VirtualKey.Insert, ctrl: true));
        });
        Settle();
        Assert.True(RichEditorShortcuts.TryMatch(false, true, false, VirtualKey.Insert, out var id));
        Assert.Equal(RichEditorShortcutId.Paste, id);
        Assert.Equal("Ctrl+V", RichEditorShortcuts.Display(RichEditorShortcutId.Paste));
    }

    // The clipboard write started by the key goes on after it (Clipboard.SetContent retries while another program holds it).
    private static void Settle() => UiThread.RunAsync(async () => await System.Threading.Tasks.Task.Delay(150));

    [Fact]
    public void CtrlTab_PutsATabInACell()
    {
        var t = new TableBlock(1, 2);
        var body = P("body");
        Hosted(Doc(t, body), ed =>
        {
            var cell = t.Cells[0][0].Para;
            At(ed, cell, 0); Type(ed, "a");
            Assert.True(Press(ed, VirtualKey.Tab, ctrl: true));
            Type(ed, "b");
            Assert.Equal("a\tb", Text(cell));
            Assert.Same(cell, ((TextPointer)Field(ed, "_caret")!).Paragraph);
            ed.Undo(); Assert.Equal("", Text(ed.Document!.Blocks.OfType<TableBlock>().Single().Cells[0][0].Para)); // typed with the rest

            // Control: Tab still goes on to the next cell.
            t = ed.Document!.Blocks.OfType<TableBlock>().Single();
            At(ed, t.Cells[0][0].Para, 0); Press(ed, VirtualKey.Tab);
            Assert.Same(t.Cells[0][1].Para, ((TextPointer)Field(ed, "_caret")!).Paragraph);
        });
    }

    // ---- with a picture held selected ------------------------------------------------------------------------

    private static readonly (string Name, Action<RichEditor> Run)[] TextCommands =
    {
        ("bold", e => e.ToggleBold()), ("size", e => e.SetFontSize(30)), ("larger", e => e.IncreaseFontSize()), ("colour", e => e.SetForeground(Microsoft.UI.Colors.Red)),
        ("highlight", e => e.SetHighlight(Microsoft.UI.Colors.Yellow)), ("font", e => e.SetRunFontFamily("Arial")), ("clear", e => e.ClearFormatting()), ("link", e => e.SetHyperlink("https://e.x/")),
    };
    private static readonly (string Name, Action<RichEditor> Run)[] ParagraphCommands =
    {
        ("align", e => e.SetTextAlignment(TextAlignment.Center)), ("heading", e => e.SetHeading(1)), ("spacing", e => e.SetLineSpacing(2)), ("height", e => e.SetLineHeight(50)),
        ("quote", e => e.ToggleQuote()), ("indent", e => e.Indent(20)), ("bullet", e => e.ToggleBullet()), ("numbers", e => e.ToggleNumbering()),
        ("style", e => e.SetListStyle(ListMarkerStyle.DecimalParen)), ("no list", e => e.RemoveList()),
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithABlockHeldSelected_NoCommandChangesTextElsewhere(bool table)
    {
        Block held = table ? new TableBlock(1, 1) : Picture();
        var p = new Paragraph { ListType = ListKind.Bullet, Inlines = { new Run { Text = "word", FontStyle = Windows.UI.Text.FontStyle.Italic } } };
        Hosted(Doc(p, held, P("")), ed =>
        {
            foreach (var (name, run) in TextCommands.Concat(ParagraphCommands))
            {
                At(ed, p, 2);
                Set(ed, "_selectedBlock", held);
                string before = DocumentSerializer.Serialize(ed.Document!);
                bool undo = ed.CanUndo;
                run(ed);
                Assert.True(before == DocumentSerializer.Serialize(ed.Document!), name);
                Assert.True(undo == ed.CanUndo, name + " left an undo step");
                Assert.True(ReferenceEquals(held, Field(ed, "_selectedBlock")), name + " let go of it");
                Assert.Null(Field(ed, "_pendingCaretStyles"));
            }
        });
    }

    [Fact]
    public void WithAnInlinePictureHeldSelected_AParagraphCommandIsForItsParagraph()
    {
        foreach (var (name, run) in ParagraphCommands)
        {
            var img = Icon();
            Paragraph caret = P("elsewhere"), host = new() { Inlines = { new Run { Text = "a" }, img } };
            if (name == "no list") { caret.ListType = ListKind.Bullet; host.ListType = ListKind.Bullet; }
            Hosted(Doc(caret, host), ed =>
            {
                At(ed, caret, 2);
                Set(ed, "_selectedInline", ((Paragraph, InlineImage)?)(host, img));
                string elsewhere = DocumentSerializer.Serialize(Doc((Paragraph)caret.Clone())), here = DocumentSerializer.Serialize(Doc((Paragraph)host.Clone()));
                run(ed);
                Assert.True(elsewhere == DocumentSerializer.Serialize(Doc((Paragraph)caret.Clone())), name);
                Assert.True(here != DocumentSerializer.Serialize(Doc((Paragraph)host.Clone())), name + " did nothing");
            });
        }
    }

    // The key used to let go of the picture first, and then went to the text at the caret all the same.
    [Fact]
    public void AFormattingKey_KeepsThePictureSelected()
    {
        var pic = Picture();
        var p = P("word");
        Hosted(Doc(p, pic, P("")), ed =>
        {
            At(ed, p, 2); Set(ed, "_selectedBlock", pic);
            Assert.True(Press(ed, VirtualKey.B, ctrl: true));
            Assert.True(Press(ed, VirtualKey.E, ctrl: true));
            Assert.False(Bold(p)); Assert.Equal(TextAlignment.Left, p.TextAlignment);
            Assert.Same(pic, Field(ed, "_selectedBlock"));
            // Control: let go of, the same key is for the text again.
            Press(ed, VirtualKey.Down); At(ed, p, 2); Press(ed, VirtualKey.B, ctrl: true);
            Assert.True(Bold(p));
        });
    }

    [Fact]
    public void WhatTheToolbarShows_IsThePicturesParagraph()
    {
        var img = Icon();
        Paragraph caret = P("elsewhere"), host = new() { TextAlignment = TextAlignment.Right, Inlines = { img } };
        Hosted(Doc(caret, host), ed =>
        {
            At(ed, caret, 2);
            Assert.Equal(TextAlignment.Left, ed.GetCaretFormat().Align);
            Set(ed, "_selectedInline", ((Paragraph, InlineImage)?)(host, img));
            Assert.Equal(TextAlignment.Right, ed.GetCaretFormat().Align);
        });
    }

    // The box or button the command came from shows it before the editor hears of it: the toolbar has to be told.
    [Fact]
    public void ACommandThePictureTakesNothingOf_PutsTheToolbarBack()
    {
        foreach (var (name, run) in TextCommands.Concat(ParagraphCommands))
        {
            var pic = Picture();
            var p = P("word");
            Hosted(Doc(p, pic, P("")), ed =>
            {
                At(ed, p, 2); Set(ed, "_selectedBlock", pic);
                int told = 0;
                void Told(object? s, EventArgs e) => told++;
                ed.StatusChanged += Told;
                try { run(ed); } finally { ed.StatusChanged -= Told; }
                Assert.True(told > 0, name);
            });
        }
    }

    // Let go of first, the picture left the link key to the word at the caret.
    [Fact]
    public void TheLinkKey_IsNotForTheTextElsewhere()
    {
        var pic = Picture();
        var p = P("word");
        Hosted(Doc(p, pic, P("")), ed =>
        {
            At(ed, p, 2); Set(ed, "_selectedBlock", pic);
            Assert.True(Press(ed, VirtualKey.K, ctrl: true));
            Assert.Same(pic, Field(ed, "_selectedBlock"));
        });
    }

    // The row was drawn at its old height, over the one below: only the tables the caret is in were measured again.
    [Fact]
    public void ACellsPictureLine_MadeTaller_MakesItsRowTaller()
    {
        var img = Icon();
        Paragraph caret = P("elsewhere"), host = new() { Inlines = { new Run { Text = "a" }, img } };
        var table = new TableBlock(1, 1);
        table.Cells[0][0].Blocks.Clear(); table.Cells[0][0].Blocks.Add(host);
        var below = P("below");
        Hosted(Doc(caret, table, below), ed =>
        {
            double Bottom() => (((double X, double Y, double Height, double LineTop, double LineBottom)?)Call(ed, "CaretToDocPoint", new TextPointer(below, 1)))!.Value.LineTop;
            At(ed, caret, 2);
            double before = Bottom();
            Set(ed, "_selectedInline", ((Paragraph, InlineImage)?)(host, img));
            ed.SetLineSpacing(4);
            Assert.True(Bottom() > before + 10, $"{before} -> {Bottom()}");
        });
    }

    // ---- a paragraph the selection only ends in front of -----------------------------------------------------

    [Fact]
    public void ShiftDownFromALinesStart_IsOneParagraph()
    {
        foreach (var (name, run) in ParagraphCommands)
        {
            Paragraph a = P("one"), b = P("two");
            if (name == "no list") a.ListType = b.ListType = ListKind.Bullet;
            Hosted(Doc(a, b), ed =>
            {
                At(ed, a, 0);
                Press(ed, VirtualKey.Down, shift: true);
                Assert.Equal((b, 0), (((TextPointer)Field(ed, "_caret")!).Paragraph!, ((TextPointer)Field(ed, "_caret")!).Offset));
                string first = DocumentSerializer.Serialize(Doc((Paragraph)a.Clone())), second = DocumentSerializer.Serialize(Doc((Paragraph)b.Clone()));
                run(ed);
                Assert.True(first != DocumentSerializer.Serialize(Doc((Paragraph)a.Clone())), name + " did nothing");
                Assert.True(second == DocumentSerializer.Serialize(Doc((Paragraph)b.Clone())), name);
            });
        }
    }

    // What the toolbar shows after it is what the command did.
    [Fact]
    public void TheToolbar_ShowsTheParagraphThatIsSelected()
    {
        Paragraph a = P("one"), b = P("two");
        Hosted(Doc(a, b), ed =>
        {
            Select(ed, a, 0, b, 0);
            ed.SetTextAlignment(TextAlignment.Center);
            Assert.Equal(TextAlignment.Center, ed.GetCaretFormat().Align);
            Assert.Equal((TextAlignment.Center, TextAlignment.Left), (a.TextAlignment, b.TextAlignment));
        });
    }

    // Selected backwards too, and Tab still steps the paragraph in: it is not text to type over.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tab_OverAWholeParagraph_StepsItIn(bool backwards)
    {
        Paragraph a = P("one"), b = P("two");
        Hosted(Doc(a, b), ed =>
        {
            if (backwards) Select(ed, b, 0, a, 0); else Select(ed, a, 0, b, 0);
            Press(ed, VirtualKey.Tab);
            Assert.Equal("one|two", Shape(ed));
            Assert.True(a.Indent > 0); Assert.Equal(0, b.Indent);
        });
    }

    // Control: one letter into it, the document's blank last line, and a selection from a line's end are all of them.
    // The blank last line of a cell, or a table's empty last cell, that Select All ends at: left out, "centre" left it where it was.
    [Fact]
    public void SelectAllInATable_TakesItsBlankLastLine()
    {
        foreach (int presses in new[] { 1, 2 })
        {
            Paragraph a = P("text"), blank = P("");
            var table = new TableBlock(1, 2);
            if (presses == 1) { table.Cells[0][0].Blocks.Clear(); table.Cells[0][0].Blocks.Add(a); table.Cells[0][0].Blocks.Add(blank); }
            else { table.Cells[0][0].Blocks.Clear(); table.Cells[0][0].Blocks.Add(a); table.Cells[0][1].Blocks.Clear(); table.Cells[0][1].Blocks.Add(blank); }
            Hosted(Doc(P("above"), table, P("below")), ed =>
            {
                At(ed, a, 0);
                for (int i = 0; i < presses; i++) ed.SelectAll();
                ed.SetTextAlignment(TextAlignment.Center);
                Assert.Equal((TextAlignment.Center, TextAlignment.Center), (a.TextAlignment, blank.TextAlignment));
                Assert.All(ed.Document!.Blocks.OfType<Paragraph>(), p => Assert.Equal(TextAlignment.Left, p.TextAlignment));
            });
        }
    }

    [Fact]
    public void AParagraphTheSelectionIsIn_IsStillOneOfThem()
    {
        Paragraph a = P("one"), b = P("two"), blank = P("");
        Hosted(Doc(a, b, blank), ed =>
        {
            Select(ed, a, 3, b, 1); ed.SetTextAlignment(TextAlignment.Center);
            Assert.Equal((TextAlignment.Center, TextAlignment.Center), (a.TextAlignment, b.TextAlignment));
            Select(ed, a, 0, blank, 0); ed.SetTextAlignment(TextAlignment.Right);
            Assert.All(new[] { a, b, blank }, p => Assert.Equal(TextAlignment.Right, p.TextAlignment));
        });
    }
    // ---- the space no line ends at (RTF \~) ------------------------------------------------------------------

    private static FlowDocument Rtf(string body) => RtfDocumentFormatter.Parse(@"{\rtf1\ansi " + body + "}");
    private static FlowDocument Again(FlowDocument d) => RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(d));
    private static string Lines(FlowDocument d) => string.Join("|", BlockWalk.Paragraphs(d.Blocks).Select(Text));

    [Fact]
    public void AFixedSpaceInRtf_StaysOne()
    {
        var doc = Rtf(@"\pard 10\~000 \u160?a\'a0b\par");
        Assert.Equal("10\u00A0000 \u00A0a\u00A0b", Lines(doc));
        Assert.Equal(Lines(doc), Lines(Again(Again(doc))));
        Assert.Equal("a\u00A0b", Rtf(@"{\header a\~b\par}\pard x\par").PageSetup!.Header!.Replace(' ', '\u00A0'));
        // In a list's marker it is no text of the item.
        var item = (Paragraph)Rtf(@"{\listtext 1.\~}\pard\ls1 one\par").Blocks[0];
        Assert.Equal((ListKind.Ordered, "one"), (item.ListType, Text(item)));
        Assert.Equal("one", Lines(Rtf(@"\pard {\*\armkn5}1.\~\tab one\par")));
    }

    [Fact]
    public void Find_TakesAFixedSpaceForASpace()
    {
        Paragraph a = P("10\u00A0000 won"), b = P("10 000 won");
        Hosted(Doc(a, b), ed =>
        {
            At(ed, a, 0);
            Assert.True(ed.FindNext("0 0", false)); Assert.Same(a, ((TextPointer)Field(ed, "_selStart")!).Paragraph);
            Assert.Equal((1, 2), ed.GetFindMatchPosition());
            Assert.True(ed.FindNext("0 0", false)); Assert.Same(b, ((TextPointer)Field(ed, "_selStart")!).Paragraph);
            Assert.True(ed.FindPrev("0 0", true)); Assert.Same(a, ((TextPointer)Field(ed, "_selStart")!).Paragraph);
            // One copied from the text finds both as well.
            Assert.True(ed.FindNext("0\u00A00", false)); Assert.Same(b, ((TextPointer)Field(ed, "_selStart")!).Paragraph);
            Assert.True(ed.FindNext("0\u00A00", false)); // wraps
            Assert.Equal((1, 2), ed.GetFindMatchPosition());
            Assert.True(ed.ReplaceNext("0 0", "0-0", false));
            Assert.Equal("10-000 won|10 000 won", Shape(ed));
            ed.Undo();
            Assert.Equal(2, ed.ReplaceAll("10 000", "10 000", false)); // the plain one already reads so; the fixed one does not
            Assert.Equal("10 000 won|10 000 won", Shape(ed));
            ed.Undo();
            Assert.Equal("10\u00A0000 won|10 000 won", Shape(ed));
            Assert.Equal(2, ed.ReplaceAll("0\u00A00", "0.0", false));
            Assert.Equal("10.000 won|10.000 won", Shape(ed));
        });
    }

    // The tint on every match, too: what Next goes to and the counter counts is what is marked.
    [Fact]
    public void TheTint_IsOnAFixedSpaceToo()
    {
        Hosted(Doc(P("10\u00A0000"), P("other")), ed =>
        {
            int Tinted(string? query)
            {
                ed.SetFindHighlight(query, false);
                using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 400, 200, 96);
                using (var ds = rt.CreateDrawingSession()) { ds.Clear(Microsoft.UI.Colors.White); Call(ed, "DrawDocument", ds, new Rect(0, 0, 400, 200)); }
                return rt.GetPixelColors().Count(c => c.R > 200 && c.B < c.R - 40);
            }
            Assert.Equal(0, Tinted("nowhere")); // Control
            Assert.True(Tinted("0 0") > 20);
            Assert.Equal(Tinted("0 0"), Tinted("0\u00A00"));
            ed.ClearFindHighlight();
        });
    }

    // ---- what RTF did not carry ------------------------------------------------------------------------------

    private static string Format(Paragraph p)
        => FormattableString.Invariant($"{Text(p)} h{p.HeadingLevel} q{(p.IsQuote ? 1 : 0)} t{p.MarginTop} b{p.MarginBottom} r{p.MarginRight} i{p.Indent} {p.ListType} {p.TextAlignment}");
    private static string Formats(FlowDocument d) => string.Join("\n", BlockWalk.Paragraphs(d.Blocks).Select(Format));

    [Fact]
    public void Rtf_KeepsMarginsQuotesAndHeadings()
    {
        var t = new TableBlock(1, 2);
        t.Cells[0][0].Blocks.Clear();
        foreach (var p in new[]
        {
            new Paragraph { IsQuote = true, MarginTop = 7, MarginBottom = 2, MarginRight = 5, Inlines = { new Run { Text = "in a cell" } } },
            new Paragraph { HeadingLevel = 3, Inlines = { new Run { Text = "heading in it" } } }, P("plain in it"),
        }) { p.Parent = t.Cells[0][0]; t.Cells[0][0].Blocks.Add(p); }
        ((Run)t.Cells[0][1].Para.Inlines[0]).Text = "next";
        var doc = Doc(
            new Paragraph { HeadingLevel = 1, MarginTop = 24, MarginBottom = 12.4, Inlines = { new Run { Text = "heading" } } },
            P("plain"),
            new Paragraph { IsQuote = true, MarginRight = 30, Indent = 40, Inlines = { new Run { Text = "quote" } } },
            new Paragraph { IsQuote = true, HeadingLevel = 6, ListType = ListKind.Bullet, ListLevel = 1, Indent = 20, Inlines = { new Run { Text = "all of it" } } },
            P("plain again"), t, P("last"));
        var once = Again(doc);
        Assert.Equal(Formats(doc), Formats(once));
        Assert.Equal(Formats(doc), Formats(Again(once)));
    }

    // In a cell a table on a line of text is a table of its own in the file. What stands after it on the line ran together
    // with the cell's next paragraph, and two on one line were one table (found by RandomDocuments_KeepWhatRtfCarries).
    [Fact]
    public void Rtf_ACellsTextAfterAnInlineTable_IsNotTheNextParagraphs()
    {
        static InlineTable Inner(string text) { var i = new TableBlock(1, 1); ((Run)i.Cells[0][0].Para.Inlines[0]).Text = text; return new InlineTable { Table = i }; }
        var t = new TableBlock(1, 1);
        var line = t.Cells[0][0].Para;
        line.Inlines.Clear();
        foreach (var i in new Inline[] { Inner("x"), Inner("y"), new Run { Text = "after" } }) line.Inlines.Add(i);
        t.Cells[0][0].Blocks.Add(P("next"));
        t.Cells[0][0].Blocks.Add(new Paragraph { Inlines = { Inner("z") } });
        t.Cells[0][0].Blocks.Add(new TableBlock(1, 1));
        t.Cells[0][0].Blocks.Add(P("last"));
        var doc = Doc(t);
        for (int i = 0; i < 2; i++)
        {
            doc = Again(doc);
            var blocks = doc.Blocks.OfType<TableBlock>().Single().Cells[0][0].Blocks;
            Assert.Equal(4, blocks.OfType<TableBlock>().Count());
            Assert.Equal("after,next,last", string.Join(",", blocks.OfType<Paragraph>().Select(Text).Where(s => s.Length > 0)));
        }
    }

    // The line a table ends keeps its properties to itself: the cell's next paragraph is in the same RTF paragraph.
    [Fact]
    public void Rtf_AfterALineATableEnds_TheCellsNextParagraphHasItsOwnFormat()
    {
        var t = new TableBlock(1, 1);
        var line = new Paragraph { HeadingLevel = 2, IsQuote = true, ListType = ListKind.Bullet, Background = Microsoft.UI.Colors.Yellow, Inlines = { new Run { Text = "a" } } };
        line.Inlines.Add(new InlineTable { Table = new TableBlock(1, 1) });
        t.Cells[0][0].Blocks.Clear();
        t.Cells[0][0].Blocks.Add(line);
        t.Cells[0][0].Blocks.Add(P("next"));
        var cell = Again(Doc(t)).Blocks.OfType<TableBlock>().Single().Cells[0][0];
        var next = cell.Blocks.OfType<Paragraph>().Single(p => Text(p) == "next");
        Assert.Equal("next h0 q0 t0 b0 r0 i0 None Left", Format(next));
        Assert.Null(next.Background);
    }

    // A quote in a cell stands its bar in the cell's margin: farther out Word shows none.
    [Fact]
    public void Rtf_AQuotesBar_IsInsideItsCell()
    {
        var t = new TableBlock(1, 1);
        t.Cells[0][0].Para.IsQuote = true;
        string rtf = RtfDocumentFormatter.Write(Doc(new Paragraph { IsQuote = true, Inlines = { new Run { Text = "q" } } }, t));
        Assert.Contains(@"\brdrw45\brsp105\brdrcf", rtf);
        Assert.Contains(@"\brdrw45\brsp40\brdrcf", rtf);
        Assert.Contains(@"\red192\green192\blue192;", rtf);
    }

    // An inline table splits its paragraph in the file; its properties are the whole paragraph's when it is put back.
    [Fact]
    public void Rtf_KeepsThemRoundAnInlineTable()
    {
        var host = new Paragraph { IsQuote = true, HeadingLevel = 2, MarginTop = 9, MarginBottom = 3, MarginRight = 6, Inlines = { new Run { Text = "a" } } };
        host.Inlines.Add(new InlineTable { Table = new TableBlock(1, 1), Parent = host });
        host.Inlines.Add(new Run { Text = "b" });
        var doc = Doc(host, P("after"));
        Assert.Equal(Formats(doc), Formats(Again(doc)));
        Assert.Equal(Formats(doc), Formats(Again(Again(doc))));
    }

    [Fact]
    public void Rtf_KeepsRowHeightsAndTheTablesIndent()
    {
        var inner = new TableBlock(2, 1) { Indent = 12, RowHeights = { 0, 44 } };
        var t = new TableBlock(3, 2) { Indent = 40, RowHeights = { 60, 0, 33.4 }, ColumnWidths = { [0] = 150, [1] = 90 } };
        inner.Parent = t.Cells[1][1];
        t.Cells[1][1].Blocks.Add(inner);
        t.SetSpan(0, 0, 2, 1); t.SetSpan(1, 0, 1, 2);
        var doc = Doc(t, P(""), new TableBlock(1, 1));
        for (int i = 0; i < 2; i++)
        {
            doc = Again(doc);
            var tables = doc.Blocks.OfType<TableBlock>().ToList();
            Assert.Equal((40.0, "150,90"), (tables[0].Indent, string.Join(",", tables[0].ColumnWidths)));
            Assert.Equal(new[] { 60, 0, 33.4 }, tables[0].RowHeights);
            Assert.Equal((2, 2), (tables[0].ColSpans[0][0], tables[0].RowSpans[1][0]));
            var nested = tables[0].Cells[1][1].Blocks.OfType<TableBlock>().Single();
            Assert.Equal((12.0, "0,44"), (nested.Indent, string.Join(",", nested.RowHeights)));
            Assert.Equal((0.0, 0), (tables[1].Indent, tables[1].RowHeights.Count)); // Control: what has neither gains neither
        }
    }

    // As Word writes them: said once and holding until \pard, a heading by its outline level, a row that begins left of the
    // text, "exactly" as a negative height, and a border that is no quote.
    [Fact]
    public void Rtf_ReadsWordsOwn()
    {
        var doc = Rtf(@"{\stylesheet{\ql\sa160 Normal;}{\s1\outlinelevel0 heading 1;}}"
            + @"\pard\plain \s1\ql \li0\ri0\sb240\sa0\outlinelevel0 {\fs32 Title\par}\pard\plain \ql\sa160 one\par two\par"
            + @"\pard \brdrl\brdrs\brdrw15\brsp80 \ri-720\sb-20 bordered\par \pard\outlinelevel9 body\par \pard\outlinelevel7 deep\par"
            + @"\trowd\trgaph108\trrh-600\trleft-108\cellx2000\pard\intbl a\cell\row \pard\intbl b\cell\row \trowd\trleft-108\cellx2000\pard\intbl c\cell\row \pard end\par");
        Assert.Equal(@"Title h1 q0 t16 b0 r0 i0 None Left
one h0 q0 t0 b10.666666666666666 r0 i0 None Left
two h0 q0 t0 b10.666666666666666 r0 i0 None Left
bordered h0 q0 t0 b0 r0 i0 None Left
body h0 q0 t0 b0 r0 i0 None Left
deep h0 q0 t0 b0 r0 i0 None Left".ReplaceLineEndings("\n"), string.Join("\n", doc.Blocks.OfType<Paragraph>().Take(6).Select(Format)));
        var t = doc.Blocks.OfType<TableBlock>().Single();
        Assert.Equal((0.0, "40,40,0"), (t.Indent, string.Join(",", t.RowHeights))); // the second row has no \trowd: laid out as the first
        Assert.Equal(16, doc.Blocks.OfType<Paragraph>().First().Inlines.OfType<Run>().Single().FontSize);
    }

    // Word gives a paragraph's formatting up with the group it was given in (asked of Word itself, 2026-12-25). It held on
    // until \pard: the text after a heading in a group of its own was a heading.
    [Fact]
    public void Rtf_AGroupsParagraphFormat_EndsWithIt()
    {
        Assert.Equal(@"Title h1 q0 t16 b0 r0 i0 None Center
Body h0 q0 t0 b0 r0 i0 None Left".ReplaceLineEndings("\n"), Formats(Rtf(@"{\pard\qc\outlinelevel0\sb240 Title\par}Body\par")));
        Assert.Equal(@"one h0 q0 t0 b8 r0 i0 None Center
two h0 q0 t0 b0 r0 i0 None Right
three h0 q0 t0 b8 r0 i0 None Center".ReplaceLineEndings("\n"), Formats(Rtf(@"\pard\qc\sa120 one\par{\pard\qr two\par}three\par")));
        Assert.Equal(@"item h0 q0 t0 b0 r0 i0 Bullet Left
Body h0 q0 t0 b0 r0 i0 None Left".ReplaceLineEndings("\n"), Formats(Rtf(@"{\pard{\*\pn\pnlvlblt{\pntxtb\'b7}}item\par}Body\par")));
        // Control: a group with no paragraph's end in it leaves the paragraph what it said, and so does one it only runs through.
        Assert.Equal("one two h0 q0 t0 b0 r0 i0 None Center", Formats(Rtf(@"\pard{\qc one} two\par")));
        Assert.Equal(@"one h0 q0 t8 b0 r0 i0 None Center
two h0 q0 t8 b0 r0 i0 None Center".ReplaceLineEndings("\n"), Formats(Rtf(@"\pard\qc\sb120 {\b one\par two}\par")));
    }

    // Word's "List Paragraph": every item has the space after it, and the words that take it away between two of them.
    // Read without those, a list pasted from Word stood apart, and was saved so.
    [Fact]
    public void Rtf_WordsListItems_StandCloseTogether()
    {
        const string Item = @"\pard\plain \ltrpar\s30\ql \fi-440\li1160\ri0\sa160\nowidctlpar\wrapdefault\faauto\ls2\adjustright\rin0\lin1160\itap0\contextualspace ";
        const string Body = @"\pard\plain \ltrpar\ql \li0\ri0\sa160 ";
        string Gaps(string body) => string.Join(" ", BlockWalk.Paragraphs(Rtf(body).Blocks).Select(p => FormattableString.Invariant($"{Text(p)}:{p.MarginTop:0.#}/{p.MarginBottom:0.#}")));
        Assert.Equal("n:0/10.7 1:0/0 2:0/0 3:0/10.7 after:0/10.7", Gaps($@"{Body}n\par {Item}1\par 2\par {Item}3\par {Body}after\par"));
        // Of one style only, and only the side that says so.
        Assert.Equal("a:0/10.7 b:0/10.7", Gaps(@"\pard\s30\sa160\contextualspace a\par \pard\s31\sa160\contextualspace b\par"));
        Assert.Equal("a:0/10.7 b:0/10.7", Gaps(@"\pard\sa160 a\par \pard\sb80\sa160\contextualspace b\par"));
        Assert.Equal("a:0/10.7 b:5.3/10.7", Gaps(@"\pard\sa160 a\par \pard\sb80\sa160\contextualspace0 b\par"));
        // In a cell too, and not across a table.
        Assert.Equal("1:0/0 2:0/10.7 3:0/10.7", Gaps($@"\trowd\cellx3000{Item}\intbl 1\par 2\cell\row {Item}3\par"));
    }

    // A header's or a skipped group's are not the body's.
    [Fact]
    public void Rtf_AHeadersMargins_AreNotTheBodys()
    {
        var doc = Rtf(@"\pard {\header\pard\ri300\sb300\sa300\outlinelevel0{\*\arquote} top\par}one{\*\foo\ri300\sb300\sa300\outlinelevel0} two\par");
        Assert.Equal("one two h0 q0 t0 b0 r0 i0 None Left", Formats(doc));
    }

    // A file or a clipboard fragment may end inside its last paragraph: the document's own group closing is not the end of
    // that paragraph's format.
    [Fact]
    public void Rtf_TheLastParagraphWithoutItsMark_KeepsItsFormat()
    {
        var last = (Paragraph)RtfDocumentFormatter.Parse(@"{\rtf1\ansi\pard\ql A\par\pard\qc\li720\sb300\outlinelevel0 B}").Blocks[^1];
        Assert.Equal(("B", TextAlignment.Center, 48.0, 20.0, 1), (Text(last), last.TextAlignment, last.Indent, last.MarginTop, last.HeadingLevel));
        // Its own group's is: what goes on after it is as it was before.
        var own = (Paragraph)RtfDocumentFormatter.Parse(@"{\rtf1\ansi\pard{\pard\qc A\par}B}").Blocks[^1];
        Assert.Equal(("B", false), (Text(own), own.TextAlignment == TextAlignment.Center));
    }

    // A note is read by itself: its last paragraph took the format of the body's where the note's group closed.
    [Fact]
    public void Rtf_ANotesFormat_IsItsOwn()
    {
        var doc = Rtf(@"\pard one\par\pard\qc\sb300 two{\footnote\pard\qr\sa120 note} more\par");
        Assert.Equal("one h0 q0 t0 b0 r0 i0 None Left\ntwo more h0 q0 t20 b0 r0 i0 None Center\nnote h0 q0 t0 b8 r0 i0 None Right", Formats(doc));
    }

    [Fact]
    public void FocusDocumentEnd_LetsGoOfWhatIsHeld()
    {
        var pic = Picture();
        Paragraph p = P("one"), end = P("end");
        Hosted(Doc(p, pic, end), ed =>
        {
            At(ed, p, 0); Set(ed, "_selectedBlock", pic);
            ed.FocusDocumentEnd();
            ed.SetTextAlignment(TextAlignment.Center);
            Assert.Equal(TextAlignment.Center, end.TextAlignment);
            // By key too.
            foreach (var key in new[] { VirtualKey.End, VirtualKey.Home, VirtualKey.Left, VirtualKey.Right })
            {
                At(ed, p, 1); Set(ed, "_selectedBlock", pic);
                Press(ed, key, shift: true, ctrl: true);
                Assert.True(Field(ed, "_selectedBlock") == null, key + " held on to it");
            }
        });
    }

    // Opened in the editor, a heading looks as the file says: the text its author un-bolded was made bold again.
    [Fact]
    public void AHeadingFromRtf_IsNotMadeOver()
    {
        var doc = Doc(new Paragraph { HeadingLevel = 1, Inlines = { new Run { Text = "thin", FontSize = 10 } } }, new Paragraph { HeadingLevel = 2, Inlines = { HeadingStyle.EmptyRun(2) } });
        doc.HeadingFormatsApplied = true;
        Hosted(Again(doc), ed =>
        {
            var p = (Paragraph)ed.Document!.Blocks[0];
            Assert.Equal((1, 10.0, false), (p.HeadingLevel, ((Run)p.Inlines[0]).FontSize, Bold(p)));
            var blank = (Paragraph)ed.Document.Blocks[1];
            Assert.Equal((2, 16.0, true), (blank.HeadingLevel, ((Run)blank.Inlines[0]).FontSize, Bold(blank))); // what is typed there is a heading's
        });
    }

    // A host's model need not hold a number, nor a sensible one.
    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-50.0)]
    [InlineData(1e300)]
    public void Rtf_WritesNoLengthThatIsNone(double v)
    {
        var t = new TableBlock(1, 1) { Indent = v, RowHeights = { v } };
        var doc = Doc(new Paragraph { MarginTop = v, MarginBottom = v, MarginRight = v, Indent = v, Inlines = { new Run { Text = "x" } } }, t, P("end"));
        string rtf = RtfDocumentFormatter.Write(doc);
        Assert.DoesNotContain("-2147483648", rtf); Assert.DoesNotContain("NaN", rtf);
        var back = RtfDocumentFormatter.Parse(rtf);
        var p = (Paragraph)back.Blocks[0];
        Assert.All(new[] { p.MarginTop, p.MarginBottom, p.MarginRight, p.Indent, back.Blocks.OfType<TableBlock>().Single().Indent }, x => Assert.True(v > 0 ? x > 1e6 : x == 0));
        Assert.Equal("x|end", string.Join("|", back.Blocks.OfType<Paragraph>().Select(Text)));
        Assert.Equal(100, back.Blocks.OfType<TableBlock>().Single().ColumnWidths[0]);
    }
}
