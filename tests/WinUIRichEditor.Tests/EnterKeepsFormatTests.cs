using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.UI;
using Windows.UI.Text;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Enter at the end of formatted text went on in plain 10 pt text: the new paragraph's empty run was made from
/// nothing. It carries the format the text typed at the caret would have had, as Word and HWP do.</summary>
[Collection(UiTests.Collection)]
public class EnterKeepsFormatTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FontWeight Bold = new() { Weight = 700 };

    private static void Enter(RichEditor ed) => typeof(RichEditor).GetMethod("InsertParagraphBreak", NP)!.Invoke(ed, new object[] { false });

    private static void At(RichEditor ed, Paragraph p, int offset)
    {
        foreach (var f in new[] { "_caret", "_selStart", "_selEnd" })
            typeof(RichEditor).GetField(f, NP)!.SetValue(ed, new TextPointer(p, offset));
    }

    private static Run Styled(string text) => new() { Text = text, FontSize = 28, FontWeight = Bold, FontStyle = FontStyle.Italic, FontFamily = "Arial", Foreground = Colors.Red, Background = Colors.Yellow };

    private static void IsStyled(Run r)
        => Assert.Equal((28d, Bold, FontStyle.Italic, "Arial", (Windows.UI.Color?)Colors.Red, (Windows.UI.Color?)Colors.Yellow), (r.FontSize, r.FontWeight, r.FontStyle, r.FontFamily, r.Foreground, r.Background));

    private static (RichEditor, Paragraph) Editor(Run run)
    {
        var p = new Paragraph { Inlines = { run } };
        return (new RichEditor { Document = new FlowDocument { Blocks = { p } } }, p);
    }

    private static List<Paragraph> Paras(RichEditor ed) => ed.Document!.Blocks.OfType<Paragraph>().ToList();
    private static string Text(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));

    [Fact]
    public void Enter_AtTheEnd_GoesOnInTheSameFormat() => UiThread.Run(() =>
    {
        var (ed, p) = Editor(Styled("text"));
        At(ed, p, 4);
        Enter(ed);
        Enter(ed);
        ed.InsertText("next");
        var ps = Paras(ed);
        Assert.Equal(new[] { "text", "", "next" }, ps.Select(Text));
        Assert.All(ps.SelectMany(q => q.Inlines.OfType<Run>()), IsStyled);
    });

    // At the start the text moves down, and the blank line it leaves above is of the same format.
    [Fact]
    public void Enter_AtTheStart_LeavesABlankLineOfTheSameFormat() => UiThread.Run(() =>
    {
        var (ed, p) = Editor(Styled("text"));
        At(ed, p, 0);
        Enter(ed);
        var ps = Paras(ed);
        Assert.Equal(new[] { "", "text" }, ps.Select(Text));
        Assert.All(ps.SelectMany(q => q.Inlines.OfType<Run>()), IsStyled);
    });

    // Bold turned on with nothing typed yet belongs to what is typed next, on whichever line.
    [Fact]
    public void Enter_CarriesAFormatPickedButNotTypedYet() => UiThread.Run(() =>
    {
        var (ed, p) = Editor(new Run { Text = "text " });
        At(ed, p, 5);
        ed.ToggleBold();
        Enter(ed);
        ed.InsertText("next");
        Assert.Equal((ushort)700, Paras(ed)[1].Inlines.OfType<Run>().Single().FontWeight.Weight);
        Assert.Equal((ushort)400, Paras(ed)[0].Inlines.OfType<Run>().Single().FontWeight.Weight);
    });

    // The link ends with its text, and so does its colour (HTML import writes the blue on the run).
    [Fact]
    public void Enter_AfterALink_StartsPlainText() => UiThread.Run(() =>
    {
        var (ed, p) = Editor(new Run { Text = "link", FontSize = 28, NavigateUri = "https://example.com/", Foreground = Colors.Blue });
        At(ed, p, 4);
        Enter(ed);
        ed.InsertText("next");
        var r = Paras(ed)[1].Inlines.OfType<Run>().Single();
        Assert.Equal(("next", 28d, null, null), (r.Text, r.FontSize, r.NavigateUri, (object?)r.Foreground));
    });

    // A heading's next line is body text (core rule), whatever the heading looks like.
    [Fact]
    public void Enter_AtTheEndOfAHeading_StillStartsBodyText() => UiThread.Run(() =>
    {
        var (ed, p) = Editor(Styled("head"));
        p.HeadingLevel = 1;
        At(ed, p, 4);
        Enter(ed);
        ed.InsertText("body");
        var q = Paras(ed)[1];
        var r = q.Inlines.OfType<Run>().Single();
        Assert.Equal((0, "body", 10d, (ushort)400), (q.HeadingLevel, r.Text, r.FontSize, r.FontWeight.Weight));
        Assert.Null(r.Foreground);
    });

    [Fact]
    public void Undo_TakesTheNewLineBack() => UiThread.Run(() =>
    {
        var (ed, p) = Editor(Styled("text"));
        At(ed, p, 4);
        Enter(ed);
        ed.Undo();
        Assert.Equal("text", Text(Assert.Single(Paras(ed))));
    });
}
