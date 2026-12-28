using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>What was settled for 1.5.0 on 2026-12-27, controls half: Ctrl with Backspace, Delete and the arrows stops at a
/// picture or table in the line, a paper picked in the toolbar is an undo step of its own, and a big grid of pasted text goes in
/// whole.</summary>
[Collection(UiTests.Collection)]
public class Release15ChoiceControlTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { PageSize = RichEditorPageSize.Continuous, Width = 700, Height = 500 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static void Hosted(Action<RichEditor> body)
    {
        var ed = Shared.Value; // not on the UI thread: it waits for it
        UiThread.Run(() => body(ed));
    }

    private static object? Call(object o, string name, params object?[] args)
    {
        try { return o.GetType().GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(o, args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }
    private static T Get<T>(object o, string f) => (T)o.GetType().GetField(f, NP)!.GetValue(o)!;
    private static int Caret(RichEditor ed) => Get<TextPointer>(ed, "_caret").Offset;
    private static void At(RichEditor ed, Paragraph p, int offset)
    {
        foreach (string f in new[] { "_selStart", "_selEnd", "_caret" }) typeof(RichEditor).GetField(f, NP)!.SetValue(ed, new TextPointer(p, offset));
    }

    private static string Text(Paragraph p) => string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : "#"));
    private static string Text(RichEditor ed) => Text((Paragraph)ed.Document!.Blocks[0]);

    // ---- a word next to an object -----------------------------------------------------------------------------------

    private static Paragraph Line(string text, bool table)
    {
        var p = new Paragraph();
        foreach (var part in text.Split('#').SelectMany((s, i) => i == 0 ? new[] { s } : new[] { "#", s }))
        {
            if (part != "#") { p.Inlines.Add(new Run { Text = part }); continue; }
            if (table) { p.Inlines.Add(new InlineTable { Table = new TableBlock(1, 1) }); continue; }
            var picture = new InlineImage { Width = 20, Height = 20 };
            picture.SetImageData(Png, "image/png");
            p.Inlines.Add(picture);
        }
        return p;
    }

    // The picture or table went with the word against it. By a key of its own it goes alone, as with the plain key.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CtrlBackspaceAndDelete_StopAtAnObjectInTheLine(bool table) => Hosted(ed =>
    {
        foreach (var (line, at, key, left) in new[]
        {
            ("one two#three", 13, VirtualKey.Back, "one two#"), ("one two#", 8, VirtualKey.Back, "one two"), ("one two#three", 8, VirtualKey.Back, "one twothree"),
            ("one #two", 8, VirtualKey.Back, "one #"), ("a#  b", 4, VirtualKey.Back, "a#b"), ("a##b", 3, VirtualKey.Back, "a#b"), ("# ", 2, VirtualKey.Back, "#"),
            ("one#two", 0, VirtualKey.Delete, "#two"), ("one #two", 0, VirtualKey.Delete, "#two"), ("one#two", 3, VirtualKey.Delete, "onetwo"),
            ("one# two", 3, VirtualKey.Delete, "one two"), ("a##b", 1, VirtualKey.Delete, "a#b"),
            ("one two", 7, VirtualKey.Back, "one "), ("one two", 0, VirtualKey.Delete, "two"), // control
        })
        {
            var p = Line(line, table);
            ed.Document = new FlowDocument { Blocks = { p, new Paragraph() } };
            At(ed, p, at);
            Assert.True(ed.HandleKeyDown(key, false, ctrl: true, false));
            Assert.Equal(left, Text(p));
            Assert.Equal(key == VirtualKey.Back ? at - (line.Length - left.Length) : at, Caret(ed));
            ed.Undo();
            Assert.Equal(line, Text(ed));
        }
    });

    // Ctrl with an arrow stops where those keys do, so what Ctrl+Shift+arrow selects is what they delete.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CtrlArrows_StopOnBothSidesOfAnObject(bool table) => Hosted(ed =>
    {
        var p = Line("one two#three", table);
        ed.Document = new FlowDocument { Blocks = { p } };
        At(ed, p, 0);
        var stops = new List<int>();
        foreach (var key in new[] { VirtualKey.Right, VirtualKey.Left })
            for (int i = 0; i < 4; i++) { ed.HandleKeyDown(key, false, ctrl: true, false); stops.Add(Caret(ed)); }
        Assert.Equal(new[] { 4, 7, 8, 13, 8, 7, 4, 0 }, stops);
    });

    // ---- a paper picked in the toolbar -----------------------------------------------------------------------------------

    private static (RichEditor ed, RichEditorToolbar tb) WithToolbar(RichEditorPageSize paper = RichEditorPageSize.A4)
    {
        var ed = new RichEditor { PageSize = paper, ViewMode = RichEditorViewMode.Page, Document = new FlowDocument { Blocks = { new Paragraph() } } };
        var tb = new RichEditorToolbar { Target = ed, ToolbarLevel = ToolbarLevel.Maximum };
        Call(tb, "Sync");
        ed.MarkSaved();
        return (ed, tb);
    }

    private static void Pick(RichEditorToolbar tb, string what)
    {
        switch (what)
        {
            case "paper": var paper = Get<ComboBox>(tb, "_paper"); paper.SelectedItem = paper.Items.OfType<ComboBoxItem>().First(i => Equals(i.Content, "A5")); break;
            case "orientation": Get<ComboBox>(tb, "_orient").SelectedIndex = 1; break;
            default: Margin(tb, what == "margin" ? 4 : 2); break;
        }
    }

    private static void Margin(RichEditorToolbar tb, int step)
    {
        var chevron = ((StackPanel)Get<Border>(tb, "_marginBox").Child).Children.OfType<Button>().Last();
        ((IInvokeProvider)new MenuFlyoutItemAutomationPeer((MenuFlyoutItem)((MenuFlyout)chevron.Flyout).Items[step])).Invoke();
    }

    // The paper of the control, of the document and on the toolbar, which have to agree.
    private static object Page(RichEditor ed, RichEditorToolbar tb)
    {
        Call(tb, "Sync");
        var setup = ed.Document!.PageSetup;
        var shown = (ed.PageSize, ed.PageOrientation, ed.PageMargin, ed.ShowPageBoundaries);
        Assert.Equal(shown, (setup?.PageSize ?? default, setup?.Orientation ?? default, setup?.Margin ?? PageSetup.DefaultMargin, setup?.ShowPageBoundaries ?? ed.ShowPageBoundaries));
        Assert.Equal(ed.PageOrientation, ((ComboBoxItem)Get<ComboBox>(tb, "_orient").SelectedItem).Tag);
        return (shown, Get<ComboBox>(tb, "_paper").SelectedIndex, Get<TextBlock>(tb, "_marginLabel").Text);
    }

    private static void Type(RichEditor ed, string text) { foreach (char c in text) Assert.True(ed.HandleCharacter(c)); }

    // It was no step: Ctrl+Z after a pick took back the typing before it, and the paper along with it.
    [Theory]
    [InlineData("paper")]
    [InlineData("orientation")]
    [InlineData("margin")]
    public void APagePick_IsUndoneByItself(string what) => UiThread.Run(() =>
    {
        var (ed, tb) = WithToolbar();
        Type(ed, "abc");
        var before = Page(ed, tb);
        int raised = 0;
        ed.TextChanged += (_, _) => raised++;
        Pick(tb, what);
        Assert.Equal(1, raised); // a host that saves on TextChanged saves the paper too
        var after = Page(ed, tb);
        Assert.NotEqual(before, after); // precondition
        Type(ed, "d");

        ed.Undo();
        Assert.Equal(("abc", after), (Text(ed), Page(ed, tb))); // what was typed after the pick is a step of its own
        ed.Undo();
        Assert.Equal(("abc", before), (Text(ed), Page(ed, tb)));
        ed.Redo();
        Assert.Equal(("abc", after), (Text(ed), Page(ed, tb)));
        ed.Undo();
        ed.Undo();
        Assert.Equal(("", before), (Text(ed), Page(ed, tb)));
        Assert.False(ed.CanUndo);
    });

    // With no setup in the document at all, as in a plain one under a plain host: back to none.
    [Fact]
    public void UndoingTheFirstPaper_LeavesTheDocumentAsItWas() => UiThread.Run(() =>
    {
        var (ed, tb) = WithToolbar(RichEditorPageSize.Continuous);
        string json = ed.ToJson();
        Pick(tb, "paper");
        Assert.NotEqual(json, ed.ToJson());
        Assert.True(ed.CanUndo);
        ed.Undo();
        Assert.Equal(json, ed.ToJson());
        Assert.Equal(RichEditorPageSize.Continuous, ed.PageSize);
    });

    [Fact]
    public void APickThatChangesNothing_AViewersPick_AndAHostsPaper_AreNoStep() => UiThread.Run(() =>
    {
        var (ed, tb) = WithToolbar();
        Pick(tb, "the margin it has");
        ed.PageMargin = new PageMargins(10); // the host's
        Assert.False(ed.CanUndo || ed.IsModified);
        ed.IsReadOnly = true;
        Pick(tb, "paper");
        Assert.Equal(RichEditorPageSize.A5, ed.PageSize);
        Assert.False(ed.CanUndo || ed.IsModified);
    });

    // ---- a big grid of text ---------------------------------------------------------------------------------------------

    // The same bound cut a paste: 10,000 lines of 26 values were 9,615 rows.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABigGridOfPastedText_GoesInWhole(bool intoATable) => UiThread.Run(() =>
    {
        var (before, table) = (new Paragraph(), new TableBlock(1, 26));
        var ed = new RichEditor { Document = new FlowDocument { Blocks = { before, table, new Paragraph() } } };
        At(ed, intoATable ? table.Cells[0][0].Para : before, 0);
        string line = string.Join("\t", Enumerable.Range(0, 26));
        Call(ed, "InsertTableFromTsv", string.Join("\n", Enumerable.Repeat(line, 10_000)));
        var made = ed.Document.Blocks.OfType<TableBlock>().First();
        Assert.Equal((10_000, 26), (made.Rows, made.Columns));
        Assert.Equal("25", Text(made.Cells[9_999][25].Para));
    });

    // Control: one wide line does not make a million cells of many short ones.
    [Fact]
    public void AWideLineOverManyShortOnes_IsStillBounded() => UiThread.Run(() =>
    {
        var ed = new RichEditor { Document = new FlowDocument { Blocks = { new Paragraph() } } };
        At(ed, (Paragraph)ed.Document.Blocks[0], 0);
        Call(ed, "InsertTableFromTsv", new string('\t', 1999) + "\n" + string.Join("\n", Enumerable.Repeat("a\tb", 5_000)));
        var made = ed.Document.Blocks.OfType<TableBlock>().Single();
        Assert.Equal(5_001, made.Rows);
        Assert.InRange((long)made.Rows * made.Columns, 1, TableBlock.MaxImportCells + 2 * (2_000 + 10_000));
        Assert.True(made.Columns <= TableBlock.MaxImportColumns);
    });
}
