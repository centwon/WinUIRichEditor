using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

// The upstream's issue #104 (AvaloniaRichEditor): nested ordered lists shared one counter there. This control already
// counted per level; two things differed from the rule the upstream now has, and RTF is a byte contract between the two:
// a bullet at the SAME level as the numbered items around it kept their count going (1. • 2.) where the upstream — and
// HTML, where they are two lists — starts over (1. • 1.); and the RTF writer numbered every ordered item in a table
// cell "1.". Rule: an ordered item steps its level and starts the deeper ones over, a bullet starts its level and the
// deeper ones over, anything that is not a list item starts the whole list over; a table cell counts on its own.
public class ListNumberingTests
{
    private static Paragraph Item(int level, ListKind kind = ListKind.Ordered) => new()
    {
        ListType = kind,
        ListLevel = level,
        Inlines = { new Run { Text = "x" } },
    };

    // The number the render gives each block's first item (OrderedStartFor returns the count before it).
    private static List<int> RenderNumbers(IEnumerable<Block> blocks)
    {
        var m = typeof(RichEditor).GetMethod("OrderedStartFor", BindingFlags.NonPublic | BindingFlags.Static)!;
        object?[] args = { null!, null };
        var result = new List<int>();
        foreach (var b in blocks)
        {
            args[0] = b;
            int start = (int)m.Invoke(null, args)!;
            if (b is Paragraph { ListType: ListKind.Ordered }) result.Add(start + 1);
        }
        return result;
    }

    private static List<int> RtfNumbers(FlowDocument doc)
        => Regex.Matches(RtfDocumentFormatter.Write(doc), @"\{\\\*\\armkn\d+\}(\d+)\.\\tab")
            .Select(m => int.Parse(m.Groups[1].Value)).ToList();

    private static FlowDocument Doc(params Block[] blocks)
    {
        var doc = new FlowDocument();
        doc.Blocks.Clear();
        foreach (var b in blocks) doc.Blocks.Add(b);
        return doc;
    }

    [Fact]
    public void ABulletAtTheSameLevel_StartsTheNumbersOver_OnScreenAndInRtf()
    {
        var blocks = new Block[] { Item(0), Item(0, ListKind.Bullet), Item(0) };
        Assert.Equal(new[] { 1, 1 }, RenderNumbers(blocks));
        Assert.Equal(new[] { 1, 1 }, RtfNumbers(Doc(Item(0), Item(0, ListKind.Bullet), Item(0))));
    }

    [Fact]
    public void ADeeperBullet_KeepsTheOuterCount()
    {
        var blocks = new Block[] { Item(0), Item(1, ListKind.Bullet), Item(0) };
        Assert.Equal(new[] { 1, 2 }, RenderNumbers(blocks));
        Assert.Equal(new[] { 1, 2 }, RtfNumbers(Doc(Item(0), Item(1, ListKind.Bullet), Item(0))));
    }

    // The upstream issue's sequence: levels 0, 1, 2, 1, 0, 1, 0.
    [Fact]
    public void EachLevelCountsOnItsOwn()
    {
        int[] levels = { 0, 1, 2, 1, 0, 1, 0 };
        int[] expected = { 1, 1, 1, 2, 2, 1, 3 };
        Assert.Equal(expected, RenderNumbers(levels.Select(l => (Block)Item(l)).ToList()));
        Assert.Equal(expected, RtfNumbers(Doc(levels.Select(l => (Block)Item(l)).ToArray())));
    }

    [Fact]
    public void InATableCell_RtfNumbersEachItem()
    {
        var tb = new TableBlock(1, 1);
        tb.Cells[0][0].Blocks.Clear();
        foreach (var p in new[] { Item(0), Item(1), Item(0) }) tb.Cells[0][0].Blocks.Add(p);
        var doc = Doc(new Paragraph { Inlines = { new Run { Text = "" } } }, tb, new Paragraph { Inlines = { new Run { Text = "" } } });

        Assert.Equal(new[] { 1, 1, 2 }, RtfNumbers(doc));
    }
}
