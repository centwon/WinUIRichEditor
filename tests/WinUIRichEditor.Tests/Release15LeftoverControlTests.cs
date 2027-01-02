using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
using Windows.System;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>What the audit of 2026-12-25 had left open before 1.5.0, controls half. Every test here failed on the code before
/// it, except the ones marked "control".</summary>
[Collection(UiTests.Collection)]
public class Release15LeftoverControlTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { PageSize = RichEditorPageSize.Continuous, Width = 700, Height = 500 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static void Hosted(FlowDocument doc, Action<RichEditor> body, bool paged = false)
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            ed.PageSize = paged ? RichEditorPageSize.A5 : RichEditorPageSize.Continuous;
            ed.ViewMode = paged ? RichEditorViewMode.Page : RichEditorViewMode.Continuous;
            try { ed.Document = doc; ed.MarkSaved(); ed.UpdateLayout(); Call(ed, "RelayoutToViewport"); body(ed); }
            finally { if (Field<bool>(ed, "_composing")) ed.EndComposition(); ed.ViewMode = RichEditorViewMode.Continuous; ed.PageSize = RichEditorPageSize.Continuous; }
        });
    }

    private static object? Call(object o, string name, params object?[] args)
    {
        try { return o.GetType().GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(o, args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }
    private static T Field<T>(object o, string f) => (T)o.GetType().GetField(f, NP)!.GetValue(o)!;
    private static void Set(object o, string f, object? v) => o.GetType().GetField(f, NP)!.SetValue(o, v);
    private static void Select(RichEditor ed, Paragraph a, int from, Paragraph b, int to)
    {
        Set(ed, "_selStart", new TextPointer(a, from));
        Set(ed, "_selEnd", new TextPointer(b, to));
        Set(ed, "_caret", new TextPointer(b, to));
    }
    private static TextPointer Caret(RichEditor ed) => Field<TextPointer>(ed, "_caret");

    private static InlineImage Picture() { var i = new InlineImage { Width = 20, Height = 20 }; i.SetImageData(Png, "image/png"); return i; }
    private static InlineTable InlineTable() => new() { Table = new TableBlock(1, 1) };
    private static Paragraph P(params object[] content)
    {
        var p = new Paragraph();
        foreach (var x in content) p.Inlines.Add(x is string s ? new Run { Text = s, FontSize = 10 } : (Inline)x);
        return p;
    }
    private static FlowDocument Doc(params Block[] blocks) { var d = new FlowDocument(); foreach (var b in blocks) d.Blocks.Add(b); return d; }
    private static string Shape(Paragraph p) => string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : i is InlineTable ? "[table]" : "[picture]"));
    private static string Shape(RichEditor ed) => string.Join("|", ed.Document!.Blocks.Select(b => b is Paragraph p ? Shape(p) : b.GetType().Name));

    // ---- a copy made by dragging text (Ctrl) is an insert: the flags hold for it ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TextCopiedByDragging_BringsNothingTheEditorDoesNotAllow(bool twoParagraphs)
    {
        Paragraph a = P("ab", Picture(), "cd", InlineTable(), "ef"), b = P("second"), z = P("zz");
        Hosted(Doc(a, b, z), ed =>
        {
            ed.AllowImages = ed.AllowTables = false;
            try
            {
                Select(ed, a, 0, twoParagraphs ? b : a, twoParagraphs ? 3 : 8);
                Call(ed, "PerformTextDrop", new TextPointer(z, 1), true);
                Assert.Equal("ab[picture]cd[table]ef", Shape(a));
                string after = string.Join("|", ed.Document!.Blocks.Skip(2).Select(x => Shape((Paragraph)x)));
                Assert.StartsWith("zabcd", after);
                Assert.DoesNotContain("[", after);
                ed.Undo();
                Assert.Equal("ab[picture]cd[table]ef|second|zz", Shape(ed));
            }
            finally { ed.AllowImages = ed.AllowTables = true; }
        });
    }

    [Fact]
    public void APictureCopiedByDragging_WhereNoneIsAllowed_IsNoEdit()
    {
        Paragraph a = P("ab", Picture(), "cd"), z = P("zz");
        Hosted(Doc(a, z), ed =>
        {
            ed.AllowImages = false;
            try
            {
                Select(ed, a, 2, a, 3);
                Call(ed, "PerformTextDrop", new TextPointer(z, 1), true);
                Assert.Equal("ab[picture]cd|zz", Shape(ed));
                Assert.False(ed.CanUndo || ed.IsModified);
            }
            finally { ed.AllowImages = true; }
        });
    }

    // control: moving what is there already brings nothing in.
    [Fact]
    public void ContentMovedByDragging_KeepsWhatItHas()
    {
        Paragraph a = P("ab", Picture(), "cd", InlineTable(), "ef"), z = P("zz");
        Hosted(Doc(a, z), ed =>
        {
            ed.AllowImages = ed.AllowTables = false;
            try
            {
                Select(ed, a, 1, a, 7);
                Call(ed, "PerformTextDrop", new TextPointer(z, 1), false);
                Assert.Equal("af|zb[picture]cd[table]ez", Shape(ed));
            }
            finally { ed.AllowImages = ed.AllowTables = true; }
        });
    }

    // ---- HTML that holds nothing ----

    [Theory]
    [InlineData("<p></p>")]
    [InlineData("<!-- x --><div> </div>")]
    [InlineData("<script>x</script>")]
    [InlineData("<p><br></p>")] // one line, joined to the caret's
    public void InsertingHtmlThatHoldsNothing_IsNotAnEdit(string html) => Hosted(Doc(P("a")), ed =>
    {
        ed.FocusDocumentEnd();
        string before = ed.ToJson();
        ed.InsertHtml(html);
        Assert.Equal(before, ed.ToJson());
        Assert.False(ed.CanUndo || ed.IsModified, $"undo {ed.CanUndo}, modified {ed.IsModified}");
    });

    [Theory] // control: a line somebody made
    [InlineData("<p>x</p>")]
    [InlineData("<p><br></p><p><br></p>")]
    [InlineData("<hr>")]
    public void InsertingHtmlThatHoldsSomething_IsOne(string html) => Hosted(Doc(P("a")), ed =>
    {
        ed.FocusDocumentEnd();
        ed.InsertHtml(html);
        Assert.True(ed.CanUndo && ed.IsModified);
    });

    // ---- text that comes with no key pressed (the emoji panel) ----

    [Theory]
    [InlineData("input service")]
    [InlineData("text")] // the host puts these in
    [InlineData("html")]
    public void TextPutInWithAPictureSelected_LetsGoOfThePicture(string how)
    {
        var p = P("ab", Picture(), "cd");
        Hosted(Doc(p), ed =>
        {
            Select(ed, p, 2, p, 2);
            Set(ed, "_selectedInline", (p, (InlineImage)p.Inlines[1]));
            Assert.True(ed.HasBlockSelection);
            if (how == "text") ed.InsertText("x");
            else if (how == "html") ed.InsertHtml("x");
            else Assert.True(ed.ComposeText(2, 2, "x", 3));
            Assert.False(ed.HasBlockSelection);
            ed.HandleKeyDown(VirtualKey.Back, false, false, false);
            Assert.Equal("ab[picture]cd", Shape(p));
        });
    }

    // ---- pictures dropped together ----

    [Fact]
    public void PicturesDroppedTogether_AreOneUndoStep() => Hosted(Doc(P("aa bb"), P("yy zz")), ed =>
    {
        string before = Shape(ed);
        ed.InsertDroppedPictures(new[] { Png, Png, Png });
        Assert.Equal(3, ed.GetImageCount());
        ed.Undo();
        Assert.Equal(before, Shape(ed));
        Assert.False(ed.CanUndo);
        ed.Redo();
        Assert.Equal(3, ed.GetImageCount());
    });

    // A host that saves at TextChanged is told of every one, and is not told that it is saved while pictures are still going in.
    [Fact]
    public void PicturesDroppedTogether_AreEachTold() => Hosted(Doc(P("aa bb")), ed =>
    {
        var told = new List<int>();
        void Save(object? s, EventArgs e) { told.Add(ed.GetImageCount()); ed.MarkSaved(); }
        ed.TextChanged += Save;
        int stamp = ed.EditStamp;
        try { ed.InsertDroppedPictures(new[] { Png, Png, Png }); } finally { ed.TextChanged -= Save; }
        Assert.Equal(3, told[^1]);
        Assert.False(ed.IsModified);
        Assert.Equal(3, ed.EditStamp - stamp);
    });

    // The host opens another document when it is told of the first: what goes into that one can be undone there.
    [Fact]
    public void PicturesDroppedWhileTheHostOpensAnother_CanBeUndoneThere() => Hosted(Doc(P("aa bb")), ed =>
    {
        var other = Doc(P("other"));
        void Open(object? s, EventArgs e) { ed.TextChanged -= Open; ed.Document = other; }
        ed.TextChanged += Open;
        ed.InsertDroppedPictures(new[] { Png, Png, Png });
        Assert.Equal(2, ed.GetImageCount());
        Assert.True(ed.CanUndo);
        ed.Undo();
        Assert.Equal(0, ed.GetImageCount());
    });

    // ---- the find bar ----

    // (Not in a window: the test application has no theme for the bar's own controls. Where the focus goes was checked in
    // the running demo.)
    private static void WithBar(Action<RichEditorView> body) => UiThread.Run(() =>
    {
        var view = new RichEditorView { Document = Doc(P("aa bb aa"), P("cc aa")) };
        view.ShowFindBar(false);
        Field<TextBox>(view.FindBar, "_findBox").Text = "aa";
        view.Editor.SetFindHighlight("aa", false); // what the box asks for a turn later, when it says that its text changed
        body(view);
    });
    private static string Counter(RichEditorView v) => Field<TextBlock>(v.FindBar, "_matchLabel").Text;
    private static Visibility Bar(RichEditorView v) => Field<Border>(v.FindBar, "_findBarHost").Visibility;

    [Fact]
    public void TheFindBarsCounter_FollowsTheEditor() => WithBar(view =>
    {
        Assert.True(view.FindBar.FindBoxKey(VirtualKey.Enter, false));
        Assert.Equal("1/3", Counter(view));
        Assert.True(view.Editor.HandleKeyDown(VirtualKey.F3, false, false, false));
        Assert.Equal("2/3", Counter(view));
        view.Editor.SelectAll();
        Assert.Equal("3", Counter(view));
        Assert.True(view.FindBar.FindBoxKey(VirtualKey.Escape, false)); // control: a bar that is closed counts nothing
        view.Editor.HandleKeyDown(VirtualKey.F3, false, false, false);
        Assert.Equal("3", Counter(view));
    });

    // It keeps what it found while the text stands; every way the text changes has to reach it.
    [Fact]
    public void TheFindBarsCounter_FollowsEveryChange() => WithBar(view =>
    {
        var ed = view.Editor;
        Assert.True(view.FindBar.FindBoxKey(VirtualKey.Enter, false));
        Assert.Equal("1/3", Counter(view));
        ed.HandleKeyDown(VirtualKey.Right, false, false, false);
        Assert.Equal("3", Counter(view));
        ed.InsertText("aa");
        Assert.Equal("4", Counter(view));
        ed.InsertText("aa"); // the same typing run: no step of its own
        Assert.Equal("5", Counter(view));
        ed.Undo();
        Assert.NotEqual("5", Counter(view));
        ed.Document = Doc(P("aa"));
        Assert.Equal("1", Counter(view));
        ((Run)((Paragraph)ed.Document!.Blocks[0]).Inlines[0]).Text = "aa aa";
        Assert.Equal((0, 2), ed.GetFindMatchPosition()); // asked by a host, it looks
        ed.NotifyDocumentChanged();
        Assert.Equal("2", Counter(view));
        ed.SetFindHighlight("a", false);
        Assert.Equal((0, 4), ed.FindMatchPosition());
        ed.InsertText("A");
        Assert.Equal((0, 5), ed.FindMatchPosition());
        ed.SetFindHighlight("a", true);
        Assert.Equal((0, 4), ed.FindMatchPosition());
        ed.ReplaceAll("a", "b", false);
        Assert.Equal((0, 0), ed.FindMatchPosition());
    });

    [Theory]
    [InlineData(false)] // control
    [InlineData(true)]
    public void AFindBarThatIsTurnedOff_Closes(bool theBar) => WithBar(view =>
    {
        Assert.Equal(Visibility.Visible, Bar(view));
        Assert.Equal("aa", view.Editor.FindHighlightQuery);
        if (theBar) view.ShowBuiltInFindBar = false; else view.Editor.AllowFindReplace = false;
        Assert.Equal(Visibility.Collapsed, Bar(view));
        Assert.Null(view.Editor.FindHighlightQuery);
        view.ShowBuiltInFindBar = view.Editor.AllowFindReplace = true;
        Assert.Equal(Visibility.Collapsed, Bar(view));
        view.ShowFindBar(false);
        Assert.Equal(Visibility.Visible, Bar(view));
    });

    // ---- the toolbar ----

    [Fact]
    public void ANewDefaultFont_ReachesTheToolbar()
    {
        var p = new Paragraph { Inlines = { new Run { Text = "a", FontSize = 0 } } }; // no size of its own
        Hosted(Doc(p), ed =>
        {
            string family = ed.DefaultFontFamily;
            var tb = new RichEditorToolbar { Target = ed, ToolbarLevel = ToolbarLevel.Maximum };
            string Box() { var c = Field<ComboBox>(tb, "_size"); return (c.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? c.PlaceholderText; }
            try
            {
                Assert.Equal("10 pt", Box());
                ed.DefaultFontSize = 18;
                Assert.Equal("18 pt", Box());
                ed.DefaultFontFamily = "Consolas";
                Assert.Equal("Consolas", (Field<ComboBox>(tb, "_font").SelectedItem as ComboBoxItem)?.Content);
            }
            finally { ed.DefaultFontSize = 10; ed.DefaultFontFamily = family; tb.Target = null; }
        });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference NeverShown(RichEditor ed) => new(new RichEditorToolbar { Target = ed });

    // The collector takes its time over XAML objects and leaves some of a batch, so what is asked is that not every one stays:
    // with the editor, or a handler of the strip's own, holding on to it, every one did.
    [Fact]
    public void AToolbarNeverShown_IsLetGoOf() => UiThread.RunAsync(async () =>
    {
        var ed = new RichEditor { Document = Doc(P("a")) };
        var toolbars = new List<WeakReference>();
        for (int round = 0; round < 6 && toolbars.TrueForAll(t => t.IsAlive); round++)
        {
            for (int i = 0; i < 6; i++) toolbars.Add(NeverShown(ed));
            await Task.Delay(50);
            await Task.Run(() => { GC.Collect(); GC.WaitForPendingFinalizers(); }); // (not here: a finalizer may need this thread)
        }
        Assert.Contains(toolbars, t => !t.IsAlive);
        GC.KeepAlive(ed);
    });

    // control: the one in use hears of everything it did.
    [Fact]
    public void AToolbar_StillFollowsItsEditor() => Hosted(Doc(P("a")), ed =>
    {
        var tb = new RichEditorToolbar { Target = ed, ToolbarLevel = ToolbarLevel.Maximum };
        try
        {
            var bold = Field<ToggleButton>(tb, "_bold");
            Assert.False(bold.IsChecked);
            ed.SelectAll(); ed.ToggleBold();
            Assert.True(bold.IsChecked);
            var strip = tb.Content;
            ed.FontFamilyChoices = new[] { "Arial" };
            Assert.NotSame(strip, tb.Content);
            var other = new RichEditor { Document = Doc(P("b")) };
            tb.Target = other;
            strip = tb.Content;
            ed.FontFamilyChoices = Array.Empty<string>();
            Assert.Same(strip, tb.Content); // no longer the one it was for
            other.FontFamilyChoices = new[] { "Arial" };
            Assert.NotSame(strip, tb.Content);
        }
        finally { ed.FontFamilyChoices = Array.Empty<string>(); tb.Target = null; }
    });

    // ---- the picture limit ----

    [Fact]
    public void ARaisedPictureLimit_IsWarnedOfWhenPassedAgain() => Hosted(Doc(P("a")), ed =>
    {
        int warned = 0;
        EventHandler h = (_, _) => warned++;
        ed.RecommendedImageLimitExceeded += h;
        int limit = ed.MaxRecommendedImages;
        try
        {
            ed.MaxRecommendedImages = 1;
            ed.InsertImageBytes(Png);
            Assert.Equal(0, warned);
            ed.InsertImageBytes(Png);
            Assert.Equal(1, warned);
            ed.InsertImageBytes(Png); // control: once a crossing
            Assert.Equal(1, warned);
            ed.MaxRecommendedImages = 3;
            Assert.Equal(1, warned);
            ed.InsertImageBytes(Png);
            Assert.Equal(2, warned);
        }
        finally { ed.RecommendedImageLimitExceeded -= h; ed.MaxRecommendedImages = limit; }
    });

    // ---- found upstream, not here (each of these passed as it was) ----

    // F5 on a merged cell selects that one cell: there is nothing to merge it with.
    [Fact]
    public void MergingACellThatIsMergedAlready_IsNotOffered()
    {
        var tb = new TableBlock(2, 2);
        tb.MergeCells(0, 0, 1, 1);
        Hosted(Doc(P("p"), tb, P("z")), ed =>
        {
            var cell = tb.Cells[0][0].Para;
            Select(ed, cell, 0, cell, 0);
            Assert.True(ed.HandleKeyDown(VirtualKey.F5, false, false, false));
            Assert.NotNull(Call(ed, "CellBlockSelection"));
            var merge = ed.BuildTableSubmenu(tb, 0, 0).Items.OfType<MenuFlyoutItem>().Single(i => i.Text == RichEditorLocalization.GetString("MergeCells"));
            Assert.False(merge.IsEnabled);
            string before = ed.ToJson();
            Call(ed, "TableMergeSelected", tb);
            Assert.Equal((before, false), (ed.ToJson(), ed.CanUndo));
        });
    }

    // Below a cell several pages tall, and in it, every ↓ and PageDown goes on.
    [Theory]
    [InlineData(VirtualKey.Down)]
    [InlineData(VirtualKey.PageDown)]
    public void PastACellTallerThanAPage_TheKeysGoOn(VirtualKey key)
    {
        var tb = new TableBlock(1, 1);
        tb.Cells[0][0].Blocks.Clear();
        for (int i = 0; i < 120; i++) tb.Cells[0][0].Blocks.Add(P($"cell {i}"));
        var below = Enumerable.Range(0, 60).Select(i => (Block)P($"below {i}")).ToArray();
        Hosted(Doc([P("above"), tb, .. below]), ed =>
        {
            Assert.True(ed.GetPrintPageCount() >= 4, $"setup: {ed.GetPrintPageCount()} pages");
            ed.HandleKeyDown(VirtualKey.Home, false, true, false);
            int presses = 0;
            for (; presses < 400; presses++)
            {
                var was = Caret(ed);
                ed.HandleKeyDown(key, false, false, false);
                if (ReferenceEquals(Caret(ed).Paragraph, was.Paragraph) && Caret(ed).Offset == was.Offset) break;
            }
            Assert.Equal(("below 59", true), (Shape(Caret(ed).Paragraph!), presses > 4));
            Assert.InRange(presses, 4, 200);
        }, paged: true);
    }

    // What an input method is still composing is in the text, so the line it wraps onto is on the next page at once.
    [Fact]
    public void TextBeingComposedPastTheEndOfAPage_IsOnTheNextOne()
    {
        var last = P("");
        var doc = Doc([.. Enumerable.Range(0, 200).Select(i => (Block)P($"line {i}"))]);
        Hosted(doc, ed =>
        {
            // The last line that is on the first page.
            double Y(Paragraph p) { Select(ed, p, 0, p, 0); return ViewY(ed); }
            var lines = doc.Blocks.OfType<Paragraph>().ToList();
            int i = 1;
            while (Y(lines[i]) - Y(lines[i - 1]) < 40) i++;
            var p = lines[i - 1];
            double step = Y(lines[i - 1]) - Y(lines[i - 2]), next = Y(lines[i]);
            int len = ((Run)p.Inlines[0]).Text!.Length;
            Select(ed, p, len, p, len);
            ed.BeginComposition();
            string text = "";
            while (text.Length < 200 && ViewY(ed) < next - 1)
            {
                Assert.True(ViewY(ed) < next - 40 - step / 2, "setup"); // on the first page yet
                int was = text.Length;
                text += "가나다라 ";
                Assert.True(ed.ComposeText(len, len + was, text, len + text.Length));
                Assert.True(ViewY(ed) <= next - 40 - step / 2 || ViewY(ed) >= next - 1, $"at {ViewY(ed)} between the pages, the next begins at {next}");
            }
            Assert.InRange(text.Length, 10, 199);
        }, paged: true);
    }

    private static double ViewY(RichEditor ed)
    {
        dynamic at = Call(ed, "CaretToDocPoint", Caret(ed))!;
        var cp = (ITuple)at;
        return ((Point)Call(ed, "DocToView", new Point((double)cp[0]!, (double)cp[1]!))!).Y;
    }
}
