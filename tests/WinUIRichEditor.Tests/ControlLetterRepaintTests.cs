using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>A typed letter repaints its own paragraph, and the screen looks as if all of it had been repainted. Where that
/// is not certain, all of it is.</summary>
[Collection(UiTests.Collection)]
public class ControlLetterRepaintTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private const int W = 820, H = 620;
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { PageSize = RichEditorPageSize.Continuous, Width = 800, Height = 600 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static object? Call(object o, string name, params object?[] args)
    {
        try { return o.GetType().GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(o, args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }
    private static object? Field(object o, string f) => o.GetType().GetField(f, NP)!.GetValue(o);
    private static void Set(object o, string f, object? v) => o.GetType().GetField(f, NP)!.SetValue(o, v);
    private static void Caret(RichEditor ed, Paragraph p, int at, int? from = null)
    {
        foreach (var f in new[] { "_caret", "_selStart", "_selEnd" }) Set(ed, f, new TextPointer(p, at));
        if (from is { } a) Set(ed, "_selStart", new TextPointer(p, a));
    }

    private static Paragraph P(string text, double size = 10) { var p = new Paragraph(); p.Inlines.Add(new Run { Text = text, FontSize = size }); return p; }
    private static Paragraph Item(string text) { var p = P(text); p.ListType = ListKind.Ordered; return p; }
    private static TableBlock Table(int rows, int columns, string text = "cell")
    {
        var t = new TableBlock(rows, columns);
        foreach (var (_, _, cell) in t.LogicalCells()) { cell.Blocks.Clear(); cell.Blocks.Add(P(text)); }
        return t;
    }

    // ---- what the screen shows --------------------------------------------
    // The screen as a bitmap: `all` draws it anew, `part` draws a region over what is there, as the two kinds of pass do.
    private sealed class Screen(RichEditor ed, double scale = 1) : IDisposable
    {
        private readonly CanvasRenderTarget _rt = new(CanvasDevice.GetSharedDevice(), W, H, (float)(96 * scale));
        public void Dispose() => _rt.Dispose();
        public byte[] Pixels => _rt.GetPixelBytes();

        public void All()
        {
            Draw(new Rect(0, 0, W, H));
            // What the end of a pass over the whole view notes (OnRegionsInvalidated).
            Set(ed, "_wholeDrawnAt", Field(ed, "_layoutsDropped"));
            Call(ed, "RepaintsDrawn");
        }

        // False when the whole view was asked for, or nothing.
        public bool Part()
        {
            if (ed.WholeAsked || ed.StripAsked is not { } strip) return false;
            Draw(RichEditor.WholePixels(strip, scale, W, H)!.Value);
            Call(ed, "RepaintsDrawn");
            return true;
        }

        private void Draw(Rect region)
        {
            using var ds = _rt.CreateDrawingSession();
            using var only = ds.CreateLayer(1f, region);
            ds.FillRectangle(region, Microsoft.UI.Colors.White);
            RichEditor.UseExactPixelOrigin(ds, ed.Zoom);
            Call(ed, "DrawDocument", ds, region);
        }
    }

    private static string? Difference(byte[] a, byte[] b, double scale = 1)
    {
        int n = 0, x0 = int.MaxValue, y0 = int.MaxValue, x1 = 0, y1 = 0, w = (int)(W * scale);
        for (int o = 0; o < a.Length; o += 4)
        {
            if (a[o] == b[o] && a[o + 1] == b[o + 1] && a[o + 2] == b[o + 2] && a[o + 3] == b[o + 3]) continue;
            int x = o / 4 % w, y = o / 4 / w;
            n++; x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y);
        }
        return n == 0 ? null : $"{n} pixels, {x0},{y0} to {x1},{y1}";
    }

    private static void Open(RichEditor ed, FlowDocument doc, double zoom = 1)
    {
        ed.PageSize = RichEditorPageSize.Continuous;
        ed.ViewMode = RichEditorViewMode.Continuous;
        ed.Document = doc;
        ed.Zoom = zoom;
        ed.UpdateLayout(); // the canvas has the size it was given
        Set(ed, "_hasFocus", true); Set(ed, "_caretOn", true); Set(ed, "_caretDrawnAt", null);
        ((DispatcherTimer)Field(ed, "_blink")!).Stop();
    }

    // Does it with the document on the screen, and says whether the paragraph alone was repainted. The screen must be as
    // if all of it was.
    private static bool OnlyTheParagraph(RichEditor ed, Action edit, double scale = 1)
    {
        using Screen screen = new(ed, scale), whole = new(ed, scale);
        screen.All();
        edit();
        ed.UpdateLayout(); // the canvas takes a new size in the next layout pass
        bool part = screen.Part();
        whole.All();
        if (part) Assert.Null(Difference(screen.Pixels, whole.Pixels, scale));
        return part;
    }

    // On the shared editor, drawn once: nothing can be added to a canvas that never was.
    private static void Run(Action<RichEditor> body)
    {
        var ed = Shared.Value;
        UiThread.Run(() => Open(ed, new FlowDocument { Blocks = { P("first") } }));
        UiThread.WaitForDraw(ed);
        UiThread.Run(() => { try { body(ed); } finally { Reset(ed); } });
    }

    private static void Reset(RichEditor ed)
    {
        Set(ed, "_hasFocus", false);
        ed.ClearFindHighlight();
        ed.Zoom = 1;
        ed.ViewMode = RichEditorViewMode.Continuous;
        ed.PageSize = RichEditorPageSize.Continuous;
    }

    private static FlowDocument Around(Paragraph p)
    {
        var d = new FlowDocument();
        d.Blocks.AddRange(new Block[] { P("above the paragraph ygj"), P("next to it ygj"), p, P("below it ÄÖ"), Table(2, 3), P("at the end") });
        return d;
    }

    // ---- where the paragraph is enough ------------------------------------
    [Theory]
    [InlineData(1.0, 1.0)]
    [InlineData(0.8, 1.0)]
    [InlineData(1.25, 1.0)]
    [InlineData(1.37, 1.0)]
    [InlineData(1.0, 1.25)]
    [InlineData(1.0, 1.5)]
    [InlineData(1.37, 1.75)]
    public void Letters_RepaintTheirParagraph(double zoom, double scale) => Run(ed =>
    {
        var p = P("the paragraph typed in");
        Open(ed, Around(p), zoom);
        Caret(ed, p, 4);
        Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter('g'), scale));
        Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter('한'), scale));
        Assert.True(OnlyTheParagraph(ed, () => { ed.HandleCharacter('x'); ed.HandleCharacter('y'); }, scale)); // two before the next frame
        Assert.True(OnlyTheParagraph(ed, () => Call(ed, "Backspace"), scale));
        Assert.True(OnlyTheParagraph(ed, () => Call(ed, "DeleteForward"), scale));
    });

    public static TheoryData<string> Looks => ["spacing", "background", "quote", "heading", "numbered", "bullet", "centred", "justified", "italic", "coloured", "link", "two sizes", "first", "last", "empty"];

    [Theory]
    [MemberData(nameof(Looks))]
    public void WhateverTheParagraphLooksLike(string look) => Run(ed =>
    {
        var p = P("some www.example.com text to type in, once more and once more");
        var run = (Run)p.Inlines[0];
        var doc = Around(p);
        switch (look)
        {
            case "spacing": p.LineSpacing = 2.5; break;
            case "background": p.Background = Windows.UI.Color.FromArgb(255, 200, 230, 255); break;
            case "quote": p.IsQuote = true; p.Indent = 30; break;
            case "heading": p.HeadingLevel = 2; run.FontSize = 20; run.FontWeight = Microsoft.UI.Text.FontWeights.Bold; break;
            case "numbered": p.ListType = ListKind.Ordered; break;
            case "bullet": p.ListType = ListKind.Bullet; break;
            case "centred": p.TextAlignment = Microsoft.UI.Xaml.TextAlignment.Center; break;
            case "justified": p.TextAlignment = Microsoft.UI.Xaml.TextAlignment.Justify; break;
            case "italic": run.FontStyle = Windows.UI.Text.FontStyle.Italic; break;
            case "coloured": run.Background = Windows.UI.Color.FromArgb(255, 255, 240, 0); run.TextDecorations = TextDecorationFlags.Underline | TextDecorationFlags.Strikethrough; break;
            case "link": run.NavigateUri = "https://example.com"; break;
            case "two sizes": p.Inlines.Add(new Run { Text = " larger", FontSize = 30 }); break;
            case "first": doc = new FlowDocument { Blocks = { p, P("below") } }; break;
            case "last": doc = new FlowDocument { Blocks = { P("above"), p } }; break;
            case "empty": run.Text = ""; break;
        }
        Open(ed, doc);
        Caret(ed, p, run.Text!.Length);
        foreach (char c in "g ") Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter(c)));
        Call(ed, "MoveCaretLeft", false);
        OnlyTheParagraph(ed, () => { });
        Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter('j')));
        Assert.True(OnlyTheParagraph(ed, () => Call(ed, "Backspace")));
    });

    // The word typed out is found in its own paragraph, and the others keep their marks.
    [Fact]
    public void WithFindMarks() => Run(ed =>
    {
        var p = P("a cel here");
        Open(ed, Around(p));
        ed.SetFindHighlight("cell", false);
        Caret(ed, p, 5);
        Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter('l')));
        Assert.True(OnlyTheParagraph(ed, () => Call(ed, "Backspace")));
    });

    // The letters of a syllable, the line under it while it is put together, and the line gone when it is done.
    [Fact]
    public void WhileASyllableIsPutTogether() => Run(ed =>
    {
        var p = P("한글 입력 ");
        Open(ed, Around(p));
        Caret(ed, p, 6);
        ed.BeginComposition();
        int length = 0;
        foreach (string s in new[] { "ㅎ", "하", "한" })
        {
            Assert.True(OnlyTheParagraph(ed, () => ed.ComposeText(6, 6 + length, s, 7)));
            length = 1;
            Assert.True(OnlyTheParagraph(ed, () => ed.UnderlineComposition(6, 7)));
        }
        Assert.NotNull(Field(ed, "_composRange"));
        Assert.True(OnlyTheParagraph(ed, ed.EndComposition));
        Assert.Null(Field(ed, "_composRange"));
    });

    // ---- where it is not --------------------------------------------------
    [Fact]
    public void ALineMore_RepaintsAll() => Run(ed =>
    {
        string text = string.Join(" ", Enumerable.Repeat("words", 32));
        var p = P(text);
        Open(ed, Around(p));
        Caret(ed, p, text.Length);
        int part = 0, all = 0;
        for (int i = 0; i < 40; i++) if (OnlyTheParagraph(ed, () => ed.HandleCharacter('w'))) part++; else all++;
        Assert.True(part > 20 && all is 1 or 2, $"{part} {all}");
    });

    // The canvas is still as high as it was, until the next layout pass, and the strip may be past its end.
    [Fact]
    public void BeforeTheCanvasHasItsNewSize_RepaintsAll() => Run(ed =>
    {
        var p = P("the paragraph typed in");
        Open(ed, Around(p));
        Caret(ed, p, 4);
        using var screen = new Screen(ed);
        screen.All();
        ed.InsertText("\n");
        screen.All();
        ed.HandleCharacter('g');
        Assert.Null(ed.StripAsked);
        screen.All();
        ed.UpdateLayout();
        ed.HandleCharacter('g');
        Assert.NotNull(ed.StripAsked);
    });

    // On the last, empty line the caret has the size of a run with nothing in it, which the line does not go by: it stands
    // out of the paragraph.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithTheCaretOutOfItsLines_RepaintsAll(bool leaves) => Run(ed =>
    {
        var p = P("abc\n");
        p.Inlines.Add(new Run { Text = "", FontSize = 60, Parent = p });
        Open(ed, Around(p));
        Caret(ed, p, leaves ? 4 : 1);
        if (!leaves) Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter('g')));
        Assert.False(OnlyTheParagraph(ed, () => { Caret(ed, p, leaves ? 1 : 5); ed.EndComposition(); }));
    });

    // A list item is one number for each of its lines. With two of them made one and a long line wrapped it is as high as it
    // was, and every number below it is another.
    [Fact]
    public void ANumberLess_RepaintsAll() => Run(ed =>
    {
        string longOne = string.Join(" ", Enumerable.Repeat("words", 34));
        var p = Item(longOne + "\n" + longOne);
        var doc = new FlowDocument(); doc.Blocks.AddRange(new Block[] { Item("one"), p, Item("next"), Item("last") });
        Open(ed, doc);
        double Height() => ((List<(Block, double, double, int)>)Call(ed, "EnsureBlockLayout", Field(ed, "_layoutWidth"))!)[1].Item3;
        double before = Height();
        Caret(ed, p, longOne.Length);
        Assert.False(OnlyTheParagraph(ed, () => Call(ed, "DeleteForward")));
        Assert.Equal(before, Height()); // Control: the same height
        Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter(' ')));
    });

    // Most of the view is no less to draw than all of it.
    [Fact]
    public void InAParagraphThatFillsTheView_RepaintsAll() => Run(ed =>
    {
        var p = P(string.Join("\n", Enumerable.Range(0, 20)));
        Open(ed, Around(p));
        Caret(ed, p, 4);
        Assert.False(OnlyTheParagraph(ed, () => ed.HandleCharacter('g')));
    });

    // Over a selection: this one begins in another paragraph, and was lit there.
    [Fact]
    public void OverASelection_RepaintsAll() => Run(ed =>
    {
        var p = P("the paragraph typed in");
        Open(ed, Around(p));
        Caret(ed, p, 8, from: 4);
        Assert.False(OnlyTheParagraph(ed, () => ed.HandleCharacter('g')));
        Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter('g')));
        Caret(ed, p, 2);
        Set(ed, "_selStart", new TextPointer((Paragraph)ed.Document!.Blocks[1], 3));
        Assert.False(OnlyTheParagraph(ed, () => ed.HandleCharacter('g')));
    });

    // The frame of a picture selected elsewhere goes with the letter.
    [Fact]
    public void WithAPictureSelected_RepaintsAll() => Run(ed =>
    {
        var p = P("the paragraph typed in");
        var doc = Around(p);
        var pic = new ImageBlock { Width = 60, Height = 40 };
        doc.Blocks.Add(pic);
        Open(ed, doc);
        Caret(ed, p, 4);
        Set(ed, "_selectedBlock", pic);
        Assert.False(OnlyTheParagraph(ed, () => ed.InsertText("g")));
        Assert.False(ed.HasBlockSelection); // Control: it is let go of
    });

    [Fact]
    public void InACell_RepaintsAll() => Run(ed =>
    {
        var doc = Around(P("text"));
        Open(ed, doc);
        Caret(ed, (Paragraph)((TableBlock)doc.Blocks[4]).Cells[0][1].Blocks[0], 2);
        Assert.False(OnlyTheParagraph(ed, () => ed.HandleCharacter('g')));
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // without the keyboard, as an app inserts text: no caret drawn whose place gives it away
    public void InPageView_RepaintsAll(bool focus) => Run(ed =>
    {
        var p = P("the paragraph typed in");
        Open(ed, Around(p));
        ed.PageSize = RichEditorPageSize.A5;
        ed.ViewMode = RichEditorViewMode.Page;
        ed.UpdateLayout();
        Caret(ed, p, 4);
        Set(ed, "_hasFocus", focus);
        Assert.False(OnlyTheParagraph(ed, () => ed.HandleCharacter('g')));
        ed.ViewMode = RichEditorViewMode.Continuous;
        ed.UpdateLayout();
        OnlyTheParagraph(ed, () => { });
        Set(ed, "_caretDrawnAt", null);
        Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter('g'))); // Control: the same in continuous view
    });

    // Past 16 million DIPs the canvas stays as high as it is, whatever a paragraph grows by.
    [Fact]
    public void ALineMore_OnTheHighestCanvas_RepaintsAll() => Run(ed =>
    {
        var p = P("the paragraph typed in");
        var doc = Around(p);
        doc.Blocks[^1].MarginTop = 20_000_000;
        Open(ed, doc);
        Caret(ed, p, 4);
        Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter('g')));
        Assert.False(OnlyTheParagraph(ed, () => ed.InsertText("\n")));
    });

    // Layouts dropped since the last whole pass: how far the text they drew reaches is not known.
    [Fact]
    public void WithLayoutsDroppedSince_RepaintsAll() => Run(ed =>
    {
        var p = P("the paragraph typed in");
        Open(ed, Around(p));
        Caret(ed, p, 4);
        void Drop() { Call(ed, "EvictLayouts"); Call(ed, "CaretToDocPoint", new TextPointer(p, 4)); }
        Assert.False(OnlyTheParagraph(ed, () => { Drop(); ed.HandleCharacter('g'); }));
        Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter('g')));
    });

    // Marks piled up on a letter, over the paragraph above, go with the letter: they are not in the new text.
    [Fact]
    public void TakingOutTextOutOfItsLines_RepaintsAll() => Run(ed =>
    {
        string pile = "a" + string.Concat(Enumerable.Repeat("\u0301\u0323", 14));
        var p = P(pile + " the paragraph typed in");
        Open(ed, Around(p));
        Caret(ed, p, pile.Length);
        Assert.False(OnlyTheParagraph(ed, () => { Call(ed, "Backspace"); if (p.Inlines.OfType<Run>().First().Text!.Contains('\u0301')) Assert.Fail("it is still there"); }));
        Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter('g')));
    });

    // Text that reaches out of its lines, in the paragraph itself, next to it, in a cell: a strip would cut it.
    [Theory]
    [InlineData("itself")]
    [InlineData("above")]
    [InlineData("below")]
    [InlineData("in a cell")]
    [InlineData("tight")]
    [InlineData("tight, underlined")]
    [InlineData("marker")]
    public void WithTextOutOfItsLines_RepaintsAll(string where) => Run(ed =>
    {
        string pile = "a" + string.Concat(Enumerable.Repeat("\u0301\u0323", 14)) + " ";
        var p = P("the paragraph typed in");
        var doc = Around(p);
        Open(ed, doc);
        Caret(ed, p, 4);
        Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter('g'))); // Control: without it
        switch (where)
        {
            case "itself": p.Inlines.Insert(0, new Run { Text = pile, Parent = p }); break;
            case "above": doc.Blocks[1] = P(pile); break;
            case "below": doc.Blocks[3] = P(pile); break;
            case "in a cell": ((TableBlock)doc.Blocks[4]).Cells[0][0].Blocks[0] = P(pile); break;
            case "tight": ((Paragraph)doc.Blocks[1]).LineSpacing = 0.5; break;
            case "tight, underlined": // no letter of it goes below the line, and the line under it does
                doc.Blocks[1] = new Paragraph { LineSpacing = 0.85, Inlines = { new Run { Text = "nnn nnn", FontSize = 40, TextDecorations = TextDecorationFlags.Underline } } };
                break;
            default:
                var q = (Paragraph)doc.Blocks[3];
                q.ListType = ListKind.Ordered; q.Inlines.Insert(0, new Run { Text = "", FontSize = 60, Parent = q });
                break;
        }
        ed.NotifyDocumentChanged();
        ed.UpdateLayout();
        Caret(ed, p, 4);
        OnlyTheParagraph(ed, () => { });
        Assert.False(OnlyTheParagraph(ed, () => ed.HandleCharacter('g')));
    });

    // A picture in the line moves with the letters before it, and so does the place it is taken hold of.
    [Fact]
    public void WithAPictureInItsOwnLine_RepaintsAll() => Run(ed =>
    {
        var (p, next) = (P("before "), P("the next paragraph"));
        var pic = new InlineImage { Width = 20, Height = 12, Parent = p }; pic.SetImageData(Png, "image/png");
        p.Inlines.Add(pic); p.Inlines.Add(new Run { Text = " after", FontSize = 10, Parent = p });
        var doc = Around(p);
        doc.Blocks.Insert(3, next);
        next.Inlines.Add(new Run { Text = "!", FontSize = 10 });
        Open(ed, doc);
        Caret(ed, p, 2);
        Assert.False(OnlyTheParagraph(ed, () => ed.HandleCharacter('w')));
        Caret(ed, next, 2);
        OnlyTheParagraph(ed, () => { });
        Assert.True(OnlyTheParagraph(ed, () => ed.HandleCharacter('w'))); // Control: and next to one it is not
    });

    // ---- what the last drawing left behind --------------------------------
    // A table drags by the boundaries its last drawing noted. Nothing draws it again after a letter above it.
    [Fact]
    public void ATableBelowTheLetter_StillDragsByItsEdges() => Run(ed =>
    {
        var p = P("the paragraph typed in");
        var doc = Around(p);
        Open(ed, doc);
        Caret(ed, p, 4);
        int Noted() => ((System.Collections.ICollection)Field(ed, "_columnBoundaries")!).Count + ((System.Collections.ICollection)Field(ed, "_tableRects")!).Count;
        using var screen = new Screen(ed);
        screen.All();
        int before = Noted();
        Assert.True(before > 1, $"{before}");
        ed.HandleCharacter('g');
        Assert.True(screen.Part());
        Assert.Equal(before, Noted());

        ed.InsertText("\n"); // Control: and where everything moved they are dropped
        Assert.Equal(0, Noted());
    });

    // ---- in a window ------------------------------------------------------
    private static int Passed(RichEditor ed, Action act)
    {
        UiThread.RunAsync(async () =>
        {
            int passes = ed.DrawPasses;
            act();
            for (int i = 0; i < 400 && ed.DrawPasses == passes; i++) await Task.Delay(10);
            Assert.True(ed.DrawPasses > passes, "no draw pass");
        });
        return UiThread.Run(() => (int)ed.LastDrawArea);
    }

    // Drawn, and nothing more to draw.
    private static void Settle(RichEditor ed)
    {
        UiThread.WaitForDraw(ed);
        UiThread.RunAsync(async () =>
        {
            for (int seen = -1, i = 0; seen != ed.DrawPasses && i < 50; i++) { seen = ed.DrawPasses; await Task.Delay(120); }
        });
    }

    // The cells stay shaped: the paragraph's pass draws none of them, and past 384 they counted as left behind by scrolling.
    [Fact]
    public void ALetter_DrawsItsParagraphOnly_AndKeepsWhatIsInView()
    {
        var ed = Shared.Value;
        var p = UiThread.Run(() =>
        {
            var q = P("the paragraph typed in");
            var d = new FlowDocument(); d.Blocks.Add(q); d.Blocks.Add(Table(20, 30, ""));
            Open(ed, d); Caret(ed, q, 4);
            return q;
        });
        try
        {
            Settle(ed);
            int whole = Passed(ed, () => Call(ed, "InvalidateCanvas"));
            int kept = UiThread.Run(() => ed.LayoutCacheCount);
            Assert.True(kept > 384, $"{kept}"); // Control: more than are kept of what is out of view
            int builds = UiThread.Run(() => ed.LayoutBuilds);

            int area = Passed(ed, () => { ed.HandleCharacter('g'); ((DispatcherTimer)Field(ed, "_blink")!).Stop(); });
            Assert.InRange(area, 1, whole / 8);
            Passed(ed, () => Call(ed, "InvalidateCaret"));
            Passed(ed, () => Call(ed, "InvalidateCanvas"));
            Assert.Equal(builds + 1, UiThread.Run(() => ed.LayoutBuilds)); // the paragraph's own
        }
        finally { UiThread.Run(() => Reset(ed)); }
    }

    // A region outside the canvas takes the process down. Written in while it is out of the window, sized, hidden and shown.
    [Fact]
    public void WrittenInWhereverItIs_ItHolds()
    {
        var (ed, root) = UiThread.Run(() =>
        {
            var e = new RichEditor { Width = 300, Height = 200, Document = Around(P("typed in")) };
            return (e, new Grid { Children = { e } });
        });
        UiThread.Host(root);
        UiThread.WaitForDraw(ed);
        UiThread.RunAsync(async () =>
        {
            var p = (Paragraph)ed.Document!.Blocks[2];
            void Type() { for (int i = 0; i < 3; i++) { Caret(ed, p, 2); ed.InsertText("g"); Call(ed, "Backspace"); } ed.InsertText("g"); }
            Type();
            await Task.Delay(50);
            root.Children.Remove(ed); Type(); await Task.Delay(50); Type();
            root.Children.Add(ed); Type(); await Task.Delay(100); Type();
            ed.Visibility = Visibility.Collapsed; Type(); await Task.Delay(50); Type();
            ed.Visibility = Visibility.Visible; Type(); await Task.Delay(50); Type();
            foreach (double w in new[] { 120.0, 500, 60, 300 }) { ed.Width = w; Type(); await Task.Delay(30); Type(); }
            foreach (double z in new[] { 0.5, 2.0, 1.0 }) { ed.Zoom = z; Type(); await Task.Delay(30); Type(); }
            p = P("short"); ed.Document = new FlowDocument { Blocks = { p } }; Type(); await Task.Delay(50); Type();
            await Task.Delay(200);
            int passes = ed.DrawPasses;
            Set(ed, "_caretDrawnAt", null);
            Type();
            for (int i = 0; i < 200 && ed.DrawPasses == passes; i++) await Task.Delay(10);
            Assert.True(ed.DrawPasses > passes);
            root.Visibility = Visibility.Collapsed;
        });
    }

    // ---- at random --------------------------------------------------------
    private static readonly int SeedCount = int.TryParse(Environment.GetEnvironmentVariable("RICHEDITOR_REPAINT_SEEDS"), out int s) && s > 0 ? s : 12;

    private static readonly int FirstSeed = int.TryParse(Environment.GetEnvironmentVariable("RICHEDITOR_REPAINT_FROM"), out int f) ? f : 0;

    [Fact]
    public void WhateverWasDoneBefore_TheScreenIsAsIfAllWasRepainted()
    {
        int parts = 0;
        for (int seed = FirstSeed; seed < FirstSeed + SeedCount; seed++) { int at = seed; Run(ed => parts += AtRandom(ed, at)); }
        Assert.True(parts > SeedCount * 8, $"{parts}"); // Control: there were strips to compare
    }

    private static int AtRandom(RichEditor ed, int seed)
    {
        var apply = typeof(ControlCommandFuzzTests).GetMethod("ApplyRandomCommand", BindingFlags.NonPublic | BindingFlags.Static)!;
        var seedDoc = typeof(ControlCommandFuzzTests).GetMethod("SeedDocument", BindingFlags.NonPublic | BindingFlags.Static)!;
        ed.LaunchOverride = _ => Task.CompletedTask;
        int parts = 0;
        try
        {
            var rng = new Random(seed);
            Open(ed, (FlowDocument)seedDoc.Invoke(null, [rng])!, new[] { 1, 1, 1.25, 0.8 }[rng.Next(4)]);
            using Screen screen = new(ed), whole = new(ed);
            for (int i = 0; i < 80; i++)
            {
                screen.All();
                string op = rng.Next(3) == 0 ? (string)apply.Invoke(null, [ed, rng])! : Write(ed, rng);
                Set(ed, "_caretOn", true);
                ed.UpdateLayout();
                if (!screen.Part()) continue;
                whole.All();
                parts++;
                string? off = Difference(screen.Pixels, whole.Pixels);
                Assert.True(off is null, $"seed {seed} step {i} {op}: {off}");
            }
        }
        finally { ed.LaunchOverride = null; ed.DefaultFontSize = 10; }
        return parts;
    }

    private static string Write(RichEditor ed, Random rng)
    {
        switch (rng.Next(9))
        {
            case 0: Call(ed, "Backspace"); return "backspace";
            case 1: Call(ed, "DeleteForward"); return "delete";
            case 2: ed.InsertText("g\nj"); return "two lines";
            case 3:
                int at = ((TextPointer)Field(ed, "_caret")!).Offset;
                ed.ComposeText(at, at, "한", at + 1); ed.UnderlineComposition(at, at + 1);
                return "compose";
            case 4: ed.EndComposition(); return "composed";
            case 5: Call(ed, rng.Next(2) == 0 ? "MoveCaretLeft" : "MoveCaretRight", false); ed.HandleCharacter('j'); return "moved and typed";
            default: ed.HandleCharacter("gÄ한 j"[rng.Next(5)]); return "letter";
        }
    }
}
