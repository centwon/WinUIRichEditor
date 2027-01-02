using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>What 1.5.0 had put off around the editor: a cell block that lost its format when it was emptied, the caret on a
/// dark canvas, a failed import that said nothing, the find bar and the table picker without a mouse, a picture a file
/// names and does not hold.</summary>
[Collection(UiTests.Collection)]
public class DeferredDefectsControlTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    private static object? Call(RichEditor ed, string name, params object?[] args)
        => T.GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(ed, args);

    private static Paragraph P(string text) => new() { Inlines = { new Run { Text = text } } };
    private static string Text(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));
    private static void Select(RichEditor ed, Paragraph from, int a, Paragraph to, int b)
    {
        T.GetField("_selStart", NP)!.SetValue(ed, new TextPointer(from, a));
        foreach (var f in new[] { "_caret", "_selEnd" }) T.GetField(f, NP)!.SetValue(ed, new TextPointer(to, b));
    }

    private static int UndoSteps(RichEditor ed)
    {
        int n = 0;
        for (; ed.CanUndo; n++) ed.Undo();
        for (int i = 0; i < n; i++) ed.Redo();
        return n;
    }

    // ---- a cell block that is emptied ---------------------------------------------------------------------

    // The text went with its format: what was typed next came out plain and to the left, where a line emptied by the same
    // key keeps its own.
    [Theory]
    [InlineData(VirtualKey.Delete)]
    [InlineData(VirtualKey.Back)]
    public void AnEmptiedCellBlock_KeepsItsFormat(VirtualKey key) => UiThread.Run(() =>
    {
        var tb = new TableBlock(2, 3);
        foreach (var (r, c, cell) in tb.LogicalCells()) ((Run)cell.Para.Inlines[0]).Text = $"{r}{c}";
        var bold = tb.Cells[0][0].Para;
        bold.TextAlignment = Microsoft.UI.Xaml.TextAlignment.Center;
        bold.ListType = ListKind.Bullet;
        ((Run)bold.Inlines[0]).FontWeight = FontWeights.Bold;
        bold.Inlines.Add(new Run { Text = "plain" });
        tb.Cells[0][0].Blocks.Add(P("second"));
        ((Run)tb.Cells[1][0].Para.Inlines[0]).NavigateUri = "https://example.com";
        tb.Cells[1][1].Blocks.Insert(0, new ImageBlock { Width = 10, Height = 10 });
        var ed = new RichEditor { Document = new FlowDocument { Blocks = { new Paragraph(), tb, new Paragraph() } } };
        string before = ed.ToJson();
        void Block() => Select(ed, tb.Cells[0][0].Para, 1, tb.Cells[1][1].Blocks.OfType<Paragraph>().First(), 1);
        void Blocked() => Select(ed, tb.Cells[0][0].Para, 0, tb.Cells[1][1].Para, 0);

        Block();
        ed.HandleKeyDown(key, false, false, false);
        foreach (var cell in new[] { tb.Cells[0][0], tb.Cells[0][1], tb.Cells[1][0], tb.Cells[1][1] })
            Assert.Equal("", Text(Assert.IsType<Paragraph>(Assert.Single(cell.Blocks))));
        Assert.Equal("02", Text(tb.Cells[0][2].Para));
        Assert.Equal((Microsoft.UI.Xaml.TextAlignment.Center, ListKind.Bullet), (tb.Cells[0][0].Para.TextAlignment, tb.Cells[0][0].Para.ListType));
        ed.InsertText("x");
        Assert.Equal(("x", FontWeights.Bold.Weight), (Text(tb.Cells[0][0].Para), tb.Cells[0][0].Para.Inlines.OfType<Run>().Single().FontWeight.Weight));
        Assert.Null(tb.Cells[1][0].Para.Inlines.OfType<Run>().Single().NavigateUri); // the link went with its text

        ed.Undo();
        ed.Undo();
        Assert.Equal(before, ed.ToJson());

        // Pressed again it has nothing to take: no undo step, whatever the cells' format.
        tb = ed.Document!.Blocks.OfType<TableBlock>().Single();
        Block();
        ed.HandleKeyDown(key, false, false, false);
        before = ed.ToJson();
        int steps = UndoSteps(ed);
        tb = ed.Document!.Blocks.OfType<TableBlock>().Single();
        Blocked();
        Assert.NotNull(Call(ed, "CellBlockSelection")); // precondition
        ed.HandleKeyDown(key, false, false, false);
        Assert.Equal((before, steps), (ed.ToJson(), UndoSteps(ed)));
    });

    // ---- the caret's colour -------------------------------------------------------------------------------

    private static Color Caret(RichEditor ed) => (Color)T.GetProperty("CaretColor", NP)!.GetValue(ed)!;

    // Black on a dark canvas it was not to be seen, and a host that set the text's colour had no reason to think of it.
    [Fact]
    public void TheCaret_HasTheColourOfTheText_UntilOneIsSet() => UiThread.Run(() =>
    {
        var ed = new RichEditor { PageSize = RichEditorPageSize.Continuous };
        Assert.Equal(Colors.Black, Caret(ed));
        ed.DefaultForeground = new SolidColorBrush(Colors.White);
        Assert.Equal(Colors.White, Caret(ed));
        ed.CaretBrush = new SolidColorBrush(Colors.Red);
        Assert.Equal(Colors.Red, Caret(ed));
        ed.CaretBrush = new SolidColorBrush(Colors.Black); // asked for, it is black
        Assert.Equal(Colors.Black, Caret(ed));
        ed.ClearValue(RichEditor.CaretBrushProperty);
        Assert.Equal(Colors.White, Caret(ed));

        ed.PageSize = RichEditorPageSize.A4; // on the white paper of a page the text is black, and so is the caret
        ed.ViewMode = RichEditorViewMode.Page;
        Assert.Equal(Colors.Black, Caret(ed));
    });

    // ---- an import that fails -----------------------------------------------------------------------------

    // A toolbar cannot be put in this harness's window (ToolbarLazyBuildTests): what it opens is looked at, not seen open.
    [Theory]
    [InlineData("{\"Blocks\":[", 1)]       // JSON cut short
    [InlineData("PK\u0003\u0004nothing", 1)] // a ZIP that is none
    [InlineData("{\\rtf1\\ansi cut sho", 0)]
    [InlineData("plain words", 1)]
    [InlineData("", 0)]
    public void AFailedImport_SaysSo_AndLeavesTheDocument(string file, int reported)
    {
        UiThread.RunAsync(async () =>
        {
            var view = new RichEditorView { Document = new FlowDocument { Blocks = { P("before") } } };
            string before = view.Editor.ToJson();
            int faults = 0;
            RichEditorDiagnostics.Reset(); // the same one is reported once
            void OnFault(object? s, RichEditorFaultEventArgs e) => faults++;
            RichEditorDiagnostics.Fault += OnFault;
            try { await view.Toolbar.ImportAsync(() => view.Toolbar.ImportBytesAsync(Encoding.UTF8.GetBytes(file))); }
            finally { RichEditorDiagnostics.Fault -= OnFault; }

            Assert.NotNull(view.Toolbar._failed);
            Assert.Equal(RichEditorLocalization.GetString("ImportFailed"), ((TextBlock)view.Toolbar._failed!.Content).Text);
            Assert.Equal(Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Bottom, view.Toolbar._failed.Placement);
            Assert.Equal(before, view.Editor.ToJson());
            Assert.True(faults >= reported, $"{faults} reported"); // the diagnostics hear of it as before
        });
    }

    // Control: nothing to say about a file that opened.
    [Fact]
    public void AnImportThatWorks_SaysNothing()
    {
        UiThread.RunAsync(async () =>
        {
            var view = new RichEditorView { Document = new FlowDocument { Blocks = { P("before") } } };
            await view.Toolbar.ImportAsync(() => view.Toolbar.ImportBytesAsync(Encoding.UTF8.GetBytes("<p>new</p>")));
            Assert.Equal("new", Text((Paragraph)view.Document!.Blocks[0]));
            Assert.Null(view.Toolbar._failed);
        });
    }

    [Fact]
    public void TheNotice_IsInEveryLanguage()
    {
        string was = RichEditorLocalization.Language;
        try
        {
            var said = new[] { "en", "ko", "es" }.Select(l => { RichEditorLocalization.Language = l; return RichEditorLocalization.GetString("ImportFailed"); }).ToArray();
            Assert.Equal(3, said.Distinct().Count());
            Assert.DoesNotContain("ImportFailed", said);
        }
        finally { RichEditorLocalization.Language = was; }
    }

    // ---- the find bar from its buttons --------------------------------------------------------------------

    [Fact]
    public void FromTheWholeFindBar_F3Searches_AndEscapeCloses() => UiThread.Run(() =>
    {
        var view = new RichEditorView { Document = new FlowDocument { Blocks = { P("one two one two one") } } };
        view.Editor.RaiseFindRequested(false);
        T2<TextBox>(view.FindBar, "_findBox").Text = "one";
        int At() => ((TextPointer)T.GetField("_selStart", NP)!.GetValue(view.Editor)!).Offset;
        Assert.True(view.FindBar.FindBarKey(VirtualKey.F3, shift: false));
        int first = At();
        Assert.True(view.FindBar.FindBarKey(VirtualKey.F3, shift: false));
        Assert.True(At() > first, $"{first} -> {At()}");
        Assert.True(view.FindBar.FindBarKey(VirtualKey.F3, shift: true));
        Assert.Equal(first, At());
        Assert.False(view.FindBar.FindBarKey(VirtualKey.Enter, shift: false)); // the button's own
        Assert.False(view.FindBar.FindBarKey(VirtualKey.Tab, shift: false));
        Assert.True(view.FindBar.FindBarKey(VirtualKey.Escape, shift: false));
        Assert.Equal(Visibility.Collapsed, T2<Border>(view.FindBar, "_findBarHost").Visibility);
    });

    private static TField T2<TField>(object o, string name) where TField : class => (TField)o.GetType().GetField(name, NP)!.GetValue(o)!;

    // ---- the table picker ---------------------------------------------------------------------------------

    private static bool Armed(RichEditor ed) => T.GetField("_pendingTableDraw", NP)!.GetValue(ed) != null;

    [Theory]
    [InlineData(VirtualKey.Enter)]
    [InlineData(VirtualKey.Space)]
    public void ATableSizePickedWithTheKeyboard_GoesInAtTheCaret(VirtualKey pick)
    {
        var place = UiThread.Run(() => new Border { Width = 40, Height = 40 }); // the button's stead
        UiThread.Host(place);
        UiThread.RunAsync(async () =>
        {
            var doc = new FlowDocument { Blocks = { P("a"), P("b") } };
            var view = new RichEditorView { Document = doc };
            Select(view.Editor, (Paragraph)doc.Blocks[0], 1, (Paragraph)doc.Blocks[0], 1);
            view.Toolbar.ToolbarLevel = ToolbarLevel.Maximum;
            var flyout = T2<Button>(view.Toolbar, "_tableBtn").Flyout;
            flyout.ShowAt(place);
            for (int i = 0; i < 200 && view.Toolbar._tableGridKey == null; i++) await Task.Delay(20);
            var key = view.Toolbar._tableGridKey!;
            foreach (var k in new[] { VirtualKey.Right, VirtualKey.Right, VirtualKey.Down, pick }) Assert.True(key(k));

            var table = Assert.Single(view.Document!.Blocks.OfType<TableBlock>());
            Assert.Equal((2, 3), (table.Rows, table.Columns));
            Assert.Equal(1, view.Document.Blocks.IndexOf(table)); // after "a"
            Assert.False(Armed(view.Editor));
            for (int i = 0; i < 200 && flyout.IsOpen; i++) await Task.Delay(20);
            Assert.False(flyout.IsOpen);
            view.Editor.Undo();
            Assert.Empty(view.Document!.Blocks.OfType<TableBlock>());
        });
    }

    // Typing on is not drawing: the next click, whenever it came, put the table where it landed.
    [Theory]
    [InlineData("type")]
    [InlineData("type on")]
    [InlineData("enter")]
    [InlineData("backspace")]
    [InlineData("bold")]
    [InlineData("undo")]
    public void AnEdit_EndsAPendingTable(string edit) => UiThread.Run(() =>
    {
        var doc = new FlowDocument { Blocks = { P("abc"), P("def") } };
        var ed = new RichEditor { Document = doc };
        Select(ed, (Paragraph)doc.Blocks[0], 2, (Paragraph)doc.Blocks[0], 2);
        if (edit is "type on" or "undo") ed.InsertText("a"); // the letter after it makes no undo step of its own
        ed.BeginTableDraw(2, 2);
        Assert.True(Armed(ed));
        switch (edit)
        {
            case "type": case "type on": ed.InsertText("a"); break;
            case "enter": ed.HandleKeyDown(VirtualKey.Enter, false, false, false); break;
            case "backspace": ed.HandleKeyDown(VirtualKey.Back, false, false, false); break;
            case "undo": ed.Undo(); break;
            default: ed.SelectAll(); ed.ToggleBold(); break;
        }
        Assert.False(Armed(ed));
    });

    // Control: moving about to find the place is not an edit.
    [Fact]
    public void LookingForThePlace_KeepsAPendingTable()
    {
        var ed = UiThread.Run(() => new RichEditor { Width = 600, Height = 300, Document = new FlowDocument { Blocks = { P("abc"), P("def") } } });
        UiThread.Host(ed);
        UiThread.Run(() =>
        {
            ed.BeginTableDraw(2, 2);
            foreach (var key in new[] { VirtualKey.Down, VirtualKey.Right, VirtualKey.PageDown, VirtualKey.Home }) ed.HandleKeyDown(key, false, false, false);
            Assert.True(Armed(ed));
            Call(ed, "CancelTableDraw");
        });
    }

    // ---- a picture the file names and does not hold --------------------------------------------------------

    // Its place stays empty, and the next save writes it so: that went by without a word.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)] // Control: the whole file
    public void APictureMissingFromAFile_IsReported(bool package, bool whole) => UiThread.Run(() =>
    {
        byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
        var doc = new FlowDocument { Blocks = { P("a"), new ImageBlock { Width = 10, Height = 10 }, P("b") } };
        ((ImageBlock)doc.Blocks[1]).SetImageData(png, "image/png");
        doc.Blocks.Add(new ImageBlock { Width = 5, Height = 5 }); // one that never had any is no news
        int faults = 0;
        void OnFault(object? s, RichEditorFaultEventArgs e) => faults++;
        RichEditorDiagnostics.Reset();
        FlowDocument read;
        if (package)
        {
            var file = new MemoryStream();
            DocumentPackage.Save(doc, file);
            if (!whole)
                using (var zip = new ZipArchive(file, ZipArchiveMode.Update, leaveOpen: true))
                    zip.Entries.Single(e => e.FullName.StartsWith("images/")).Delete();
            file.Position = 0;
            RichEditorDiagnostics.Fault += OnFault;
            try { read = DocumentPackage.Load(file); } finally { RichEditorDiagnostics.Fault -= OnFault; }
        }
        else
        {
            string json = DocumentSerializer.Serialize(doc);
            var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
            string pool = node.Single(n => n.Key.Equals("images", StringComparison.OrdinalIgnoreCase)).Key;
            node[pool] = new System.Text.Json.Nodes.JsonObject();
            RichEditorDiagnostics.Fault += OnFault;
            try { read = DocumentSerializer.Deserialize(node.ToJsonString()); } finally { RichEditorDiagnostics.Fault -= OnFault; }
        }
        Assert.Equal(whole ? 0 : 1, faults);
        Assert.Equal(2, read.Blocks.OfType<ImageBlock>().Count());
    });
}
