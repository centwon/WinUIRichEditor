using System.Linq;
using System.Reflection;
using System.Text.Json;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary><see cref="RichEditor.InsertJson"/> (centwon/AvaloniaRichEditor#132): text blocks a host keeps as JSON, put in at
/// the caret. The same cases as AvaloniaRichEditor's InsertJsonTests.</summary>
[Collection(UiTests.Collection)]
public class InsertJsonTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;

    private static Paragraph P(string text, params TabStop[] stops) => new() { TabStops = stops, Inlines = { new Run { Text = text } } };
    private static string Text(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));
    private static string[] Lines(RichEditor ed) => ed.Document!.Blocks.OfType<Paragraph>().Select(Text).ToArray();

    private static FlowDocument Doc(params Block[] blocks)
    {
        var d = new FlowDocument();
        d.Blocks.Clear();
        foreach (var b in blocks) { b.Parent = d; d.Blocks.Add(b); }
        return d;
    }

    private static string Json(params Block[] blocks) => DocumentSerializer.Serialize(Doc(blocks));
    private static RichEditor Editor(params Block[] blocks) => new() { Document = Doc(blocks) };

    private static void Select(RichEditor ed, Paragraph from, int start, Paragraph to, int end)
    {
        foreach (var (name, at) in new[] { ("_selStart", new TextPointer(from, start)), ("_selEnd", new TextPointer(to, end)), ("_caret", new TextPointer(to, end)) })
            typeof(RichEditor).GetField(name, NP)!.SetValue(ed, at);
    }

    [Fact]
    public void SeveralBlocks_GoInAtTheCaret_WithTheirFormat_AsOneUndoStep() => UiThread.Run(() =>
    {
        var p = P("Hello World");
        var ed = Editor(p);
        Select(ed, p, 6, p, 6);
        string before = ed.ToJson();
        var item = P("one\ttwo", new TabStop(120, TabAlignment.Right, TabLeader.Dot));
        item.ListType = ListKind.Bullet;

        ed.InsertJson(Json(P("Title"), item, P("end ")));

        Assert.Equal(new[] { "Hello Title", "one\ttwo", "end World" }, Lines(ed));
        var put = (Paragraph)ed.Document!.Blocks[1];
        Assert.Equal((ListKind.Bullet, new TabStop(120, TabAlignment.Right, TabLeader.Dot)), (put.ListType, Assert.Single(put.TabStops)));
        var caret = (TextPointer)typeof(RichEditor).GetField("_caret", NP)!.GetValue(ed)!;
        Assert.Equal(("end World", 4), (Text(caret.Paragraph!), caret.Offset));
        string after = ed.ToJson();
        ed.Undo();
        Assert.Equal(before, ed.ToJson());
        Assert.False(ed.CanUndo);
        ed.Redo();
        Assert.Equal(after, ed.ToJson());
    });

    [Fact]
    public void TheSelection_IsReplaced() => UiThread.Run(() =>
    {
        var (a, b) = (P("abc"), P("def"));
        var ed = Editor(a, b);
        Select(ed, a, 1, b, 2);
        ed.InsertJson(Json(P("X")));
        Assert.Equal(new[] { "aXf" }, Lines(ed));
    });

    // A block of one paragraph is text for the caret's line; without its stops the tabs in it mean nothing.
    [Theory]
    [InlineData("", 0, "a\tb", "a\tb", 100)]
    [InlineData("", 0, "ab", "ab", 0)]          // no tab: nothing to line up
    [InlineData("xy", 0, "a\tb", "xa\tby", 0)] // a line with text keeps its own stops, here none
    [InlineData("", 50, "a\tb", "a\tb", 50)]   // and so does an empty one that has some
    public void OneParagraph_JoinsTheCaretsLine_AndAnEmptyLineTakesItsStops(string line, double had, string block, string text, double stop) => UiThread.Run(() =>
    {
        var own = had > 0 ? new[] { new TabStop(had) } : new TabStop[0];
        var p = P(line, own);
        var ed = Editor(p);
        Select(ed, p, line.Length / 2, p, line.Length / 2);
        ed.InsertJson(Json(P(block, new TabStop(100))));
        Assert.Equal(new[] { text }, Lines(ed));
        Assert.Equal(stop > 0 ? new[] { new TabStop(stop) } : new TabStop[0], ((Paragraph)ed.Document!.Blocks[0]).TabStops);
        ed.Undo();
        Assert.Equal(own, ((Paragraph)ed.Document!.Blocks[0]).TabStops);
    });

    [Fact]
    public void ALineSelectedWhole_CountsAsEmpty() => UiThread.Run(() =>
    {
        var p = P("old");
        var ed = Editor(p);
        Select(ed, p, 0, p, 3);
        ed.InsertJson(Json(P("a\tb", new TabStop(100))));
        Assert.Equal(new[] { "a\tb" }, Lines(ed));
        Assert.Equal(new[] { new TabStop(100) }, ((Paragraph)ed.Document!.Blocks[0]).TabStops);
    });

    [Fact]
    public void BeforeTheFirstClick_ItGoesInAtTheStart() => UiThread.Run(() =>
    {
        var ed = Editor(P("text"));
        ed.InsertJson(Json(P("one"), P("two ")));
        Assert.Equal(new[] { "one", "two text" }, Lines(ed));
    });

    [Fact]
    public void InACell_ItStaysInTheCell() => UiThread.Run(() =>
    {
        var tb = new TableBlock(1, 2);
        var ed = Editor(P(""), tb, P(""));
        var cell = tb.Cells[0][1];
        var at = cell.Blocks.OfType<Paragraph>().First();
        Select(ed, at, 0, at, 0);
        ed.InsertJson(Json(P("one"), P("two")));
        Assert.Equal(new[] { "one", "two" }, cell.Blocks.OfType<Paragraph>().Select(Text));
        Assert.Equal(3, ed.Document!.Blocks.Count);
    });

    [Fact]
    public void WhatTheEditorDoesNotAllow_StaysOut() => UiThread.Run(() =>
    {
        var p = P("x");
        var ed = Editor(p);
        ed.AllowTables = ed.AllowImages = false;
        Select(ed, p, 1, p, 1);
        ed.InsertJson(Json(new ImageBlock()));
        Assert.Equal((false, 1), (ed.CanUndo, ed.Document!.Blocks.Count));

        var tb = new TableBlock(1, 1);
        tb.Cells[0][0].Blocks.OfType<Paragraph>().First().Inlines.Add(new Run { Text = "cell" });
        ed.InsertJson(Json(tb));
        Assert.Empty(ed.Document!.Blocks.OfType<TableBlock>());
        Assert.Contains("cell", string.Join("|", Lines(ed)));
    });

    // Not a document, nothing to put in, or an editor that takes nothing: the text stays, and there is no step to undo.
    [Theory]
    [InlineData("{ not json", true, false)]
    [InlineData("{\"name\":\"settings\"}", true, false)]
    [InlineData("", false, false)]
    [InlineData("null", false, false)]
    [InlineData("{\"Blocks\":[]}", false, false)]
    [InlineData(null, false, false)] // one empty paragraph
    [InlineData("P", false, true)]
    public void WhereNothingGoesIn_NothingChanges(string? json, bool throws, bool readOnly) => UiThread.Run(() =>
    {
        var p = P("text");
        var ed = Editor(p);
        ed.IsReadOnly = readOnly;
        ed.MarkSaved();
        Select(ed, p, 2, p, 2);
        string before = ed.ToJson();
        string put = json switch { null => Json(P("")), "P" => Json(P("new")), _ => json };
        if (throws) Assert.ThrowsAny<JsonException>(() => ed.InsertJson(put));
        else ed.InsertJson(put);
        Assert.Equal((before, false, false), (ed.ToJson(), ed.CanUndo, ed.IsModified));
    });
}
