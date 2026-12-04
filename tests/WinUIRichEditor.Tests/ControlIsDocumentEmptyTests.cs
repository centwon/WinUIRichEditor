using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary><c>RichEditor.IsDocumentEmpty</c>, the upstream control's property of the same name (its issue #97): a host
/// disables its own UI while the document has no content. "Empty" = only paragraphs with no characters; a table,
/// picture, divider or inline object is content, so is whitespace. The value follows every edit, undo/redo, document
/// replacement and <c>NotifyDocumentChanged</c> — before <c>TextChanged</c> is raised, so its handlers read it.</summary>
[Collection(UiTests.Collection)]
public class ControlIsDocumentEmptyTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;

    private static void Caret(RichEditor ed, Paragraph p, int offset)
    {
        var tp = new TextPointer(p, offset);
        foreach (var f in new[] { "_caret", "_selStart", "_selEnd" }) typeof(RichEditor).GetField(f, NP)!.SetValue(ed, tp);
    }

    [Fact]
    public void ANewEditor_IsEmpty_AndLoadingText_IsNot() => UiThread.Run(() =>
    {
        var ed = new RichEditor();
        Assert.True(ed.IsDocumentEmpty);

        ed.LoadHtml("<p>abc</p>");
        Assert.False(ed.IsDocumentEmpty);

        ed.Clear();
        Assert.True(ed.IsDocumentEmpty);
    });

    [Fact]
    public void Typing_Undo_Redo_FollowTheContent() => UiThread.Run(() =>
    {
        var ed = new RichEditor();
        ed.LoadHtml("<p></p>");
        Assert.True(ed.IsDocumentEmpty);

        ed.FocusDocumentEnd();
        ed.InsertText("X");
        Assert.False(ed.IsDocumentEmpty);

        ed.Undo();
        Assert.True(ed.IsDocumentEmpty);

        ed.Redo();
        Assert.False(ed.IsDocumentEmpty);
    });

    [Fact]
    public void DeletingTheLastCharacter_MakesItEmpty() => UiThread.Run(() =>
    {
        var p = new Paragraph();
        p.Inlines.Add(new Run { Text = "a" });
        var doc = new FlowDocument();
        doc.Blocks.Add(p);
        var ed = new RichEditor { Document = doc };
        Caret(ed, p, 1);
        Assert.False(ed.IsDocumentEmpty);

        typeof(RichEditor).GetMethod("Backspace", NP)!.Invoke(ed, null); // the key's own command

        Assert.True(ed.IsDocumentEmpty);
    });

    [Fact]
    public void Whitespace_IsContent() => UiThread.Run(() =>
    {
        var doc = new FlowDocument();
        var p = new Paragraph();
        p.Inlines.Add(new Run { Text = " " }); // HTML would collapse it
        doc.Blocks.Add(p);
        var ed = new RichEditor { Document = doc };
        Assert.False(ed.IsDocumentEmpty);
    });

    [Theory]
    [InlineData("<table><tr><td></td></tr></table>")]
    [InlineData("<hr>")]
    [InlineData("<p><img src=\"data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==\" width=\"16\" height=\"16\"></p>")]
    public void Objects_AreContent(string html) => UiThread.Run(() =>
    {
        var ed = new RichEditor();
        ed.LoadHtml(html);
        Assert.False(ed.IsDocumentEmpty);
    });

    [Fact]
    public void AHostEditOfTheModel_IsSeenAfterNotifyDocumentChanged() => UiThread.Run(() =>
    {
        var ed = new RichEditor();
        ed.LoadHtml("<p>abc</p>");
        Assert.False(ed.IsDocumentEmpty);

        ((Run)((Paragraph)ed.Document!.Blocks[0]).Inlines[0]).Text = "";
        ed.NotifyDocumentChanged();

        Assert.True(ed.IsDocumentEmpty);
    });

    [Fact]
    public void AChange_IsRaisedForBindings_OncePerRealChange_BeforeTextChanged() => UiThread.Run(() =>
    {
        var ed = new RichEditor();
        ed.LoadHtml("<p></p>");
        var seen = new List<bool>();
        bool? atTextChanged = null;
        ed.RegisterPropertyChangedCallback(RichEditor.IsDocumentEmptyProperty, (_, _) => seen.Add(ed.IsDocumentEmpty));
        ed.TextChanged += (_, _) => atTextChanged ??= ed.IsDocumentEmpty;

        ed.FocusDocumentEnd();
        ed.InsertText("X");
        ed.InsertText("Y");
        ed.Undo(); // each public InsertText is its own undo step: "X" is still there
        ed.Undo();

        Assert.Equal(new[] { false, true }, seen);
        Assert.False(atTextChanged);
    });
}
