using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Editor-level changes compared from upstream AvaloniaRichEditor #115–#119 (2026-12-15/16): the host API of
/// issue #114 (public <c>SelectAll</c>/<c>DeleteSelection</c>, <c>SetRunTag</c>, <c>HyperlinkClicked</c>) under the
/// same names, and the defects the audits found that this control shared — a slow async load overwriting a newer one,
/// undo and redo each charged their own budget, ReplaceAll restarting from the top per match, a read-only switch that
/// left a drag armed. Each test fails without its change.</summary>
[Collection(UiTests.Collection)]
public class ControlUpstream115To119Tests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);
    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static object? Call(object target, string name, params object?[] args)
    {
        try { return target.GetType().GetMethod(name, NP)!.Invoke(target, args); }
        catch (TargetInvocationException tie) when (tie.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
            throw;
        }
    }
    private static object? Field(object target, string name) => target.GetType().GetField(name, NP)!.GetValue(target);
    private static void SetField(object target, string name, object? value) => target.GetType().GetField(name, NP)!.SetValue(target, value);

    private static Paragraph P(params Inline[] inlines) { var p = new Paragraph(); foreach (var i in inlines) p.Inlines.Add(i); return p; }
    private static Paragraph P(string text) => P(new Run { Text = text });

    // Loaded through JSON, as a host would: parents are wired and the caret is placed.
    private static RichEditor Editor(params Block[] blocks)
    {
        var doc = new FlowDocument();
        foreach (var b in blocks) doc.Blocks.Add(b);
        var ed = new RichEditor();
        ed.LoadJson(DocumentSerializer.Serialize(doc));
        return ed;
    }

    // A 1×1 grid (a new TableBlock starts as 2×2).
    private static TableBlock OneCell(Paragraph content)
    {
        var tb = new TableBlock { Rows = 1, Columns = 1 };
        tb.Cells.Clear();
        tb.ColumnWidths.Clear();
        var cell = new TableCell();
        cell.Blocks.Clear(); // a new cell starts with an empty paragraph
        cell.Blocks.Add(content);
        tb.Cells.Add(new List<TableCell> { cell });
        tb.ColumnWidths.Add(80);
        return tb;
    }

    private static List<Paragraph> Paras(RichEditor ed) => ed.Document!.Blocks.OfType<Paragraph>().ToList();
    private static string Text(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));

    private static void Select(RichEditor ed, Paragraph p, int from, int to)
    {
        SetField(ed, "_selStart", new TextPointer(p, from));
        SetField(ed, "_selEnd", new TextPointer(p, to));
        SetField(ed, "_caret", new TextPointer(p, to));
    }

    // ---- #115 (issue #114): SelectAll / DeleteSelection public ----

    [Fact]
    public void DeleteSelection_DeletesAsOneUndoStep_AndDoesNothingReadOnlyOrWithoutASelection() => UiThread.Run(() =>
    {
        var ed = Editor(P("hello world"));
        ed.DeleteSelection(); // nothing selected: no undo step, no modification
        Assert.False(ed.CanUndo);
        Assert.False(ed.IsModified);

        var p = Paras(ed)[0];
        Select(ed, p, 0, 6);
        ed.IsReadOnly = true;
        ed.DeleteSelection();
        Assert.Equal("hello world", ed.GetPlainText());
        ed.IsReadOnly = false;

        Select(ed, p, 0, 6);
        ed.DeleteSelection();
        Assert.Equal("world", ed.GetPlainText());
        Assert.False(ed.HasSelection);
        ed.Undo();
        Assert.Equal("hello world", ed.GetPlainText());
    });

    [Fact]
    public void DeleteSelection_RemovesASelectedPicture() => UiThread.Run(() =>
    {
        var img = new ImageBlock { Width = 10, Height = 10 };
        img.SetImageData(TinyPng, "image/png");
        var ed = Editor(P("a"), img, P("b"));
        var block = ed.Document!.Blocks.OfType<ImageBlock>().Single();
        SetField(ed, "_selectedBlock", block);
        Assert.True(ed.HasBlockSelection);
        ed.DeleteSelection();
        Assert.Empty(ed.Document!.Blocks.OfType<ImageBlock>());
        ed.Undo();
        Assert.Single(ed.Document!.Blocks.OfType<ImageBlock>());
    });

    [Fact]
    public void SelectAll_ClearsAnObjectSelection_AndEndsAtTheDocumentEnd_PastALastLineInlineTable() => UiThread.Run(() =>
    {
        var grid = OneCell(P("cell"));
        var ed = Editor(P("first"), P(new Run { Text = "a" }, new InlineTable { Table = grid }, new Run { Text = "z" }));
        var host = Paras(ed)[^1];
        SetField(ed, "_selectedInline", null);
        SetField(ed, "_selectedBlock", host);

        ed.SelectAll();

        Assert.False(ed.HasBlockSelection);
        var end = (TextPointer)Field(ed, "_selEnd")!;
        // AllParagraphs lists the inline table's cell AFTER its host paragraph: the selection ended in the cell.
        Assert.Same(host, end.Paragraph);
        Assert.Equal(3, end.Offset); // "a", the table's U+FFFC, "z"
    });

    // ---- #119: SetRunTag tags the selection; the tag is host data, kept by an in-app edit ----

    [Fact]
    public void SetRunTag_TagsTheSelectedText_AndClearsWithNull() => UiThread.Run(() =>
    {
        var ed = Editor(P("hello world"));
        var p = Paras(ed)[0];
        Select(ed, p, 0, 5);
        ed.SetRunTag("entry:1");
        var runs = Paras(ed)[0].Inlines.OfType<Run>().ToList();
        Assert.Equal("hello", runs.Single(r => r.Tag == "entry:1").Text);
        Assert.Contains(runs, r => r.Tag == null && r.Text == " world");
        // Not written: a JSON round trip drops it (see Upstream115To119FormatTests).
        Assert.DoesNotContain("entry:1", ed.ToJson());

        Select(ed, Paras(ed)[0], 0, 5);
        ed.SetRunTag(null);
        Assert.All(Paras(ed)[0].Inlines.OfType<Run>(), r => Assert.Null(r.Tag));
    });

    // ---- #115: HyperlinkClicked — a host takes the activation over, and any scheme becomes activatable ----

    [Fact]
    public void HyperlinkClicked_HandledStopsTheLaunch_AndASubscriberMakesNonWebLinksActivatable() => UiThread.RunAsync(async () =>
    {
        var ed = Editor(P("x"));
        var launched = new List<string>();
        ed.LaunchOverride = u => { launched.Add(u.ToString()); return System.Threading.Tasks.Task.CompletedTask; };

        Assert.False(ed.CanActivateLink("entry:Foo")); // no subscriber: only http(s) launches
        Assert.True(ed.CanActivateLink("https://example.com/"));

        var seen = new List<string>();
        bool handle = true;
        ed.HyperlinkClicked += (_, e) => { seen.Add(e.Uri); e.Handled = handle; };
        Assert.True(ed.CanActivateLink("entry:Foo"));

        await ed.ActivateLinkAsync("entry:Foo");
        await ed.ActivateLinkAsync("https://example.com/");
        Assert.Equal(new[] { "entry:Foo", "https://example.com/" }, seen);
        Assert.Empty(launched);

        handle = false; // not handled: the editor opens it as before — but only a web link
        await ed.ActivateLinkAsync("https://example.com/");
        await ed.ActivateLinkAsync("entry:Foo");
        Assert.Equal(new[] { "https://example.com/" }, launched);
    });

    // ---- #116: an async load that finishes after a newer load leaves the newer document alone ----

    [Fact]
    public void LoadJsonAsync_FinishingAfterANewerLoad_DoesNotReplaceIt() => UiThread.RunAsync(async () =>
    {
        var ed = Editor(P("start"));
        var older = new FlowDocument();
        older.Blocks.Add(P("older"));
        var pending = ed.LoadJsonAsync(DocumentSerializer.Serialize(older));
        ed.LoadHtml("<p>newer</p>"); // synchronous, while the older load is still parsing
        await pending;
        Assert.Equal("newer", ed.GetPlainText().Trim());

        // And between two async loads, the later call wins whatever order they finish in.
        var a = ed.LoadJsonAsync(DocumentSerializer.Serialize(older));
        var b = ed.LoadHtmlAsync("<p>latest</p>");
        await System.Threading.Tasks.Task.WhenAll(a, b);
        Assert.Equal("latest", ed.GetPlainText().Trim());
    });

    // ---- #116: undo and redo share one budget ----

    [Fact]
    public void UndoBudget_ChargesTheOtherStack_SoUndoAndRedoTogetherStayWithinIt()
    {
        const int pic = 150 * 1024;
        var undo = new UndoManager(1000 * 1024);
        var undoStack = (Stack<UndoState>)Field(undo, "_undoStack")!;
        var redoStack = (Stack<UndoState>)Field(undo, "_redoStack")!;
        UndoState State(byte[] img) => new(new FlowDocument(), 0, 0, 0, new[] { img });
        for (int i = 0; i < 5; i++) undoStack.Push(State(new byte[pic])); // 750 KB of pictures only history holds
        for (int i = 0; i < 5; i++) redoStack.Push(State(new byte[pic])); // and 750 KB more

        var doc = new FlowDocument();
        var p = P("x");
        doc.Blocks.Add(p);
        p.Parent = doc;
        Assert.NotNull(undo.Redo(doc, new TextPointer(p, 0)));

        // Measured alone the undo stack (6 states, 750 KB) fit; with the redo stack's 600 KB charged first it does not.
        Assert.Equal(4, redoStack.Count);
        Assert.True(undoStack.Count < 6, $"undo kept {undoStack.Count} states: the redo stack was not charged");
        Assert.True(undoStack.Count >= 3); // never below the minimum
    }

    // ---- #115: ReplaceAll in one pass per paragraph ----

    [Fact]
    public void ReplaceAll_ReplacesEveryMatch_InOneUndoStep_CaretAfterTheLast() => UiThread.Run(() =>
    {
        var cellTable = OneCell(P("cXc"));
        var ed = Editor(P("aXaXa"), P("XX"), cellTable, P("none"));
        int n = ed.ReplaceAll("x", "y\r\nz", matchCase: false);
        Assert.Equal(5, n);
        var paras = Paras(ed);
        Assert.Equal("ay\nzay\nza", Text(paras[0]));
        Assert.Equal("y\nzy\nz", Text(paras[1]));
        var cell = ed.Document!.Blocks.OfType<TableBlock>().Single().Cells[0][0].Blocks.OfType<Paragraph>().Single();
        Assert.Equal("cy\nzc", Text(cell));
        var caret = (TextPointer)Field(ed, "_caret")!;
        Assert.Same(cell, caret.Paragraph);
        Assert.Equal(4, caret.Offset);

        ed.Undo();
        Assert.Equal("aXaXa", Text(Paras(ed)[0]));
        Assert.Equal("cXc", Text(ed.Document!.Blocks.OfType<TableBlock>().Single().Cells[0][0].Blocks.OfType<Paragraph>().Single()));
        Assert.False(ed.CanUndo);
    });

    [Fact]
    public void ReplaceAll_ClearsAnObjectSelection() => UiThread.Run(() =>
    {
        var img = new ImageBlock { Width = 10, Height = 10 };
        img.SetImageData(TinyPng, "image/png");
        var ed = Editor(P("abc"), img, P("abc"));
        SetField(ed, "_selectedBlock", ed.Document!.Blocks.OfType<ImageBlock>().Single());
        Assert.Equal(2, ed.ReplaceAll("b", "", matchCase: true));
        Assert.False(ed.HasBlockSelection);
    });

    // ---- #115/#117: a switch to read-only cancels every armed drag and pick ----

    [Fact]
    public void SwitchingToReadOnly_CancelsArmedResizesAndThePainter() => UiThread.Run(() =>
    {
        var img = new ImageBlock { Width = 10, Height = 10 };
        img.SetImageData(TinyPng, "image/png");
        var ed = Editor(P("a"), img, P("b"));
        // One gesture at a time (PointerGesture): a picture resize, then a column resize.
        ed._gesture.BeginResizeImage(ed.Document!.Blocks.OfType<ImageBlock>().Single(), undoPending: true);
        ed.StartFormatPainter();
        Assert.NotNull(Field(ed, "_painterFmt"));

        ed.IsReadOnly = true;

        Assert.Null(ed._gesture.ResizingImage);
        Assert.Null(Field(ed, "_painterFmt"));

        ed.IsReadOnly = false;
        ed._gesture.BeginResizeColumn(new TableBlock(), undoPending: true);
        ed.IsReadOnly = true;
        Assert.Null(ed._gesture.ResizingColumnTable);
    });

    // ---- #117: the alt text goes along when a picture changes between block and inline ----

    [Fact]
    public void ImageBlockInlineToggle_KeepsTheAltText() => UiThread.Run(() =>
    {
        var img = new ImageBlock { Width = 10, Height = 10, AltText = "a cat" };
        img.SetImageData(TinyPng, "image/png");
        var ed = Editor(P("a"), img, P("b"));
        Call(ed, "ConvertImageBlockToInline", ed.Document!.Blocks.OfType<ImageBlock>().Single());
        var inline = ed.Document!.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines).OfType<InlineImage>().Single();
        Assert.Equal("a cat", inline.AltText);

        var host = (Paragraph)inline.Parent!;
        Call(ed, "ConvertInlineImageToBlock", host, inline);
        Assert.Equal("a cat", ed.Document!.Blocks.OfType<ImageBlock>().Single().AltText);
    });

    // ---- #115: localization is safe off the UI thread; the accessible name is localized ----

    [Fact]
    public void Localization_NewKeys_AndConcurrentRegistrationDoesNotThrow()
    {
        Assert.Equal("Rich text editor", RichEditorLocalization.Tables["en"]["RichTextEditor"]);
        foreach (var lang in new[] { "en", "ko", "es" })
            foreach (var key in new[] { "RichTextEditor", "FileFilterDocuments", "FileFilterJson", "FileFilterFlow",
                                        "FileFilterHtml", "FileFilterRtf", "FileFilterPdf" })
                Assert.True(RichEditorLocalization.Tables[lang].ContainsKey(key), $"{lang} lacks {key}");

        // A dictionary written while another thread reads it can throw or loop; the lock makes it safe.
        var strings = Enumerable.Range(0, 200).ToDictionary(i => "Probe" + i, i => "v" + i);
        System.Threading.Tasks.Parallel.For(0, 64, i =>
        {
            if (i % 2 == 0) RichEditorLocalization.Register("xx-test" + (i % 8), strings);
            else for (int k = 0; k < 200; k++) _ = RichEditorLocalization.GetString("Probe" + k);
        });
        Assert.Throws<ArgumentException>(() => RichEditorLocalization.Register(" ", strings));
    }
    // ---- #115: an unusable print resolution is reported, not handed to Win2D ----

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(0.0)]
    [InlineData(-96.0)]
    [InlineData(double.PositiveInfinity)]
    public void PrintDpi_MustBeAPositiveFiniteNumber(double dpi) => UiThread.Run(() =>
    {
        var ed = Editor(P("page"));
        Assert.Throws<ArgumentOutOfRangeException>(() => ed.RenderPrintPage(0, dpi));
        using var ms = new System.IO.MemoryStream();
        Assert.Throws<ArgumentOutOfRangeException>(() => ed.SavePdf(ms, dpi));
        Assert.Equal(0, ms.Length);
    });
}
