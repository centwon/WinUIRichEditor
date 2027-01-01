using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.Graphics.Canvas;
using Windows.Foundation;
using Windows.UI;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>A table without borders (TableBlock.HasBorders): no line in a viewer or on paper, a pale guide while it is
/// edited. The tables are empty, so any mark on the white ground is a line's.</summary>
[Collection(UiTests.Collection)]
public class ControlTableWithoutBordersTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;

    public enum Where { Top, Nested, Inline }

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor());
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static FlowDocument Doc(Where where, bool borders, Action<TableBlock>? setUp = null)
    {
        var tb = new TableBlock(2, 2) { HasBorders = borders };
        setUp?.Invoke(tb);
        var doc = new FlowDocument();
        if (where == Where.Inline)
        {
            var p = new Paragraph();
            p.Inlines.Add(new InlineTable { Table = tb });
            doc.Blocks.Add(p);
        }
        else if (where == Where.Nested)
        {
            var outer = new TableBlock(1, 1) { HasBorders = false };
            outer.ColumnWidths[0] = 400;
            outer.Cells[0][0].Blocks.Add(tb);
            doc.Blocks.Add(outer);
        }
        else doc.Blocks.Add(tb);
        return doc;
    }

    private static (int Marked, int Darkest) Ink(Color[] px)
    {
        int marked = 0, darkest = 0;
        foreach (var c in px)
        {
            int ink = 255 - Math.Min(c.R, Math.Min(c.G, c.B));
            if (ink > 4) marked++;
            darkest = Math.Max(darkest, ink);
        }
        return (marked, darkest);
    }

    private static Color[] OnScreen(Where where, bool borders, bool readOnly = false, bool guides = true, Action<TableBlock>? setUp = null)
    {
        var ed = Shared.Value; // outside Run: hosting waits on the UI thread
        return UiThread.Run(() =>
        {
            try
            {
                ed.Document = Doc(where, borders, setUp);
                ed.IsReadOnly = readOnly;
                ed.ShowTableGuides = guides;
                typeof(RichEditor).GetMethod("RelayoutToViewport", NP)!.Invoke(ed, null);
                typeof(RichEditor).GetField("_caretOn", NP)!.SetValue(ed, false); // the caret is no line
                using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 600, 300, 96);
                using (var ds = rt.CreateDrawingSession())
                {
                    ds.Clear(Color.FromArgb(255, 255, 255, 255));
                    typeof(RichEditor).GetMethod("DrawDocument", NP)!.Invoke(ed, new object[] { ds, new Rect(0, 0, 600, 300) });
                }
                return rt.GetPixelColors();
            }
            finally { ed.IsReadOnly = false; ed.ShowTableGuides = true; }
        });
    }

    [Theory, InlineData(Where.Top), InlineData(Where.Nested), InlineData(Where.Inline)]
    public void AViewerShowsNoLine(Where where)
    {
        Assert.True(Ink(OnScreen(where, borders: true, readOnly: true)).Marked > 300);
        Assert.Equal(0, Ink(OnScreen(where, borders: false, readOnly: true)).Marked);
    }

    [Theory, InlineData(Where.Top), InlineData(Where.Nested), InlineData(Where.Inline)]
    public void WhileEdited_APaleGuideShows_UntilItIsTurnedOff(Where where)
    {
        var line = Ink(OnScreen(where, borders: true));
        var guide = Ink(OnScreen(where, borders: false));
        Assert.True(guide.Marked > 150, $"{guide}");
        Assert.True(guide.Darkest < line.Darkest * 0.7, $"guide {guide}, line {line}");
        Assert.Equal(0, Ink(OnScreen(where, borders: false, guides: false)).Marked);
    }

    [Fact]
    public void ATableWithItsLines_HasNoGuide()
        => Assert.Equal(OnScreen(Where.Top, borders: true, guides: false), OnScreen(Where.Top, borders: true));

    [Theory, InlineData(Where.Top), InlineData(Where.Nested), InlineData(Where.Inline)]
    public void OnPaper_ThereIsNeitherLineNorGuide(Where where)
    {
        int Print(bool borders) => UiThread.Run(() =>
        {
            var ed = new RichEditor { Document = Doc(where, borders) };
            using var page = ed.RenderPrintPage(0, 96);
            return Ink(page.GetPixelColors()).Marked;
        });
        Assert.True(Print(true) > 300);
        Assert.Equal(0, Print(false));
    }

    // A merged cell has no guide through it, and every boundary left has one, drawn once.
    [Fact]
    public void AGuideGoesAroundAMergedCell_NotThroughIt()
    {
        var all = Ink(OnScreen(Where.Top, borders: false));
        var merged = Ink(OnScreen(Where.Top, borders: false, setUp: tb => tb.MergeCells(0, 0, 0, 1)));
        Assert.True(merged.Marked < all.Marked, $"{merged} / {all}");
        Assert.Equal(all.Darkest, merged.Darkest);
    }

    // The background of a cell painted later must not cover half of the guide beside it.
    [Fact]
    public void TheGuideLiesOverTheBackgrounds()
    {
        int Marks(bool guides) => OnScreen(Where.Top, borders: false, guides: guides, setUp: tb =>
        {
            foreach (var cell in tb.Cells.SelectMany(r => r)) cell.Background = Color.FromArgb(255, 255, 255, 0);
        }).Count(c => c.R < 250); // yellow and the ground are both full in red
        Assert.Equal(0, Marks(false));
        Assert.True(Marks(true) > 150, $"{Marks(true)}");
    }

    [Fact]
    public void Undo_KeepsIt()
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            ed.Document = Doc(Where.Top, borders: false);
            TableBlock Table() => ed.Document!.Blocks.OfType<TableBlock>().Single();
            ed.PushUndo();
            Table().InsertRow(1);
            ed.Undo();
            Assert.Equal(2, Table().Rows);
            Assert.False(Table().HasBorders);
            ed.Redo();
            Assert.Equal(3, Table().Rows);
            Assert.False(Table().HasBorders);
        });
    }
}
