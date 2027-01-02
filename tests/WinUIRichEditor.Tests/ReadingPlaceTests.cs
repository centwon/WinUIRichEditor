using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The place being read stays on screen across a zoom and a change of width (RichEditor.ReadingPlace.cs). The view
/// kept its offset, a number of pixels: zooming in the middle of a long document showed other pages.</summary>
[Collection(UiTests.Collection)]
public class ReadingPlaceTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    private static object? Call(RichEditor ed, string name, params object?[] args)
        => T.GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(ed, args);

    private static FlowDocument Lines(int n, int words = 40)
    {
        var doc = new FlowDocument();
        for (int i = 0; i < n; i++)
            doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = $"[{i}] " + string.Join(' ', Enumerable.Range(0, words).Select(w => $"w{w}")) } } });
        return doc;
    }

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { Width = 1000, Height = 600 });
        UiThread.Host(ed);
        return ed;
    });

    private static ScrollViewer Scroll(RichEditor ed) => (ScrollViewer)T.GetField("_scroll", NP)!.GetValue(ed)!;

    private static async Task Settle(RichEditor ed)
    {
        for (int i = 0; i < 3; i++) { await Task.Delay(15); ed.UpdateLayout(); }
    }

    // The editor afresh with `body`'s document of 300 paragraphs, the caret at the start of one and the focus as asked.
    private static void Reading(RichEditorViewMode mode, int caret, Func<RichEditor, Task> body, bool focus = false)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            ed.Width = 1000;
            ed.Height = 600;
            ed.SetZoom(1);
            ed.PageSize = mode == RichEditorViewMode.Page ? RichEditorPageSize.A4 : RichEditorPageSize.Continuous;
            ed.ViewMode = mode;
            ed.Document = Lines(300);
            await Settle(ed);
            foreach (var f in new[] { "_caret", "_selStart", "_selEnd" }) T.GetField(f, NP)!.SetValue(ed, new TextPointer((Paragraph)ed.Document!.Blocks[caret], 0));
            T.GetField("_hasFocus", NP)!.SetValue(ed, focus);
            try { await body(ed); }
            finally { T.GetField("_hasFocus", NP)!.SetValue(ed, false); }
        });
    }

    // The paragraph at the top of the window.
    private static int Top(RichEditor ed)
    {
        var doc = (Point)Call(ed, "ViewToDoc", new Point(200 * ed.Zoom, Scroll(ed).VerticalOffset + 1))!;
        return ed.Document!.Blocks.IndexOf(((TextPointer)Call(ed, "GetPositionFromPoint", doc)!).Paragraph!);
    }

    // (Cast as it is: the fields of a tuple are not to be found by name under AOT.)
    private static (double X, double Y, double Height, double LineTop, double LineBottom) CaretAt(RichEditor ed, object caret)
        => ((double, double, double, double, double))Call(ed, "CaretToDocPoint", caret)!;

    private static async Task ScrollTo(RichEditor ed, int paragraph)
    {
        double y = ((Point)Call(ed, "DocToView", new Point(0, CaretAt(ed, new TextPointer((Paragraph)ed.Document!.Blocks[paragraph], 0)).LineTop))!).Y;
        Scroll(ed).ChangeView(null, y + 4, null, disableAnimation: true);
        await Settle(ed);
        Assert.Equal(y + 4, Scroll(ed).VerticalOffset, 0);
        Assert.Equal(paragraph, Top(ed)); // precondition
    }

    [Theory]
    [InlineData(RichEditorViewMode.Page, 2.0)]
    [InlineData(RichEditorViewMode.Page, 0.6)]
    [InlineData(RichEditorViewMode.Continuous, 2.0)]
    [InlineData(RichEditorViewMode.Continuous, 0.6)]
    public void Zooming_KeepsThePlaceBeingRead(RichEditorViewMode mode, double zoom) => Reading(mode, 0, async ed =>
    {
        await ScrollTo(ed, 200);
        double was = Scroll(ed).VerticalOffset;
        ed.SetZoom(zoom);
        await Settle(ed);
        Assert.Equal(200, Top(ed));
        Assert.True(Math.Abs(Scroll(ed).VerticalOffset - was) > 500, "precondition: the same offset is another place");
        ed.SetZoom(1);
        await Settle(ed);
        Assert.Equal(200, Top(ed));
    });

    // In steps, as Ctrl+wheel does, several in one turn: the place is not read anew at each.
    [Fact]
    public void ZoomingInSteps_ComesBackToTheSamePlace() => Reading(RichEditorViewMode.Continuous, 0, async ed =>
    {
        // In the middle of a long paragraph: where its lines begin is another place at each width.
        ed.Document = Lines(30, words: 1500);
        await Settle(ed);
        await ScrollTo(ed, 20);
        Scroll(ed).ChangeView(null, Scroll(ed).VerticalOffset + 205, null, disableAnimation: true);
        await Settle(ed);
        double was = Scroll(ed).VerticalOffset;
        for (int i = 1; i <= 15; i++) { ed.SetZoom(1 + i * 0.1); if (i % 3 == 0) await Settle(ed); }
        Assert.Equal(20, Top(ed));
        for (int i = 14; i >= 0; i--) { ed.SetZoom(1 + i * 0.1); if (i % 4 == 0) await Settle(ed); }
        await Settle(ed);
        Assert.Equal(was, Scroll(ed).VerticalOffset, 1.5);
    });

    [Theory]
    [InlineData(RichEditorViewMode.Page)]
    [InlineData(RichEditorViewMode.Continuous)]
    public void AnotherWidth_KeepsThePlaceBeingRead(RichEditorViewMode mode) => Reading(mode, 0, async ed =>
    {
        await ScrollTo(ed, 200);
        foreach (double width in new[] { 600.0, 450, 300, 700, 1000 })
        {
            ed.Width = width;
            await Settle(ed);
            Assert.Equal(width, ed.ActualWidth, 0); // precondition
            Assert.Equal(200, Top(ed));
        }
    });

    // Another paper, other margins or the other kind of view: each breaks the lines and the pages elsewhere.
    private static readonly (string Name, Action<RichEditor> Change)[] PageChanges =
    {
        ("continuous", ed => ed.ViewMode = RichEditorViewMode.Continuous),
        ("no paper", ed => ed.PageSize = RichEditorPageSize.Continuous),
        ("A5", ed => ed.PageSize = RichEditorPageSize.A5),
        ("landscape", ed => ed.PageOrientation = RichEditorPageOrientation.Landscape),
        ("margins", ed => ed.PageMargin = new PageMargins(50, 40, 50, 40)),
        ("no boundaries", ed => ed.ShowPageBoundaries = false),
        ("two at once", ed => { ed.PageSize = RichEditorPageSize.A5; ed.PageOrientation = RichEditorPageOrientation.Landscape; }),
        ("margins the paper cannot have", ed => { ed.PageMargin = new PageMargins(80, 30, 80, 30); ed.PageSize = RichEditorPageSize.A5; }),
    };
    public static TheoryData<string, bool> EachPageChange()
    {
        var data = new TheoryData<string, bool>();
        foreach (var (name, _) in PageChanges) { data.Add(name, false); data.Add(name, true); }
        return data;
    }

    private static (RichEditorPageSize, RichEditorPageOrientation, PageMargins, bool, RichEditorViewMode) Setup(RichEditor ed)
        => (ed.PageSize, ed.PageOrientation, ed.PageMargin, ed.ShowPageBoundaries, ed.ViewMode);

    private static void Restore(RichEditor ed, (RichEditorPageSize Size, RichEditorPageOrientation Way, PageMargins Margin, bool Boundaries, RichEditorViewMode View) to)
        => (ed.PageSize, ed.PageOrientation, ed.PageMargin, ed.ShowPageBoundaries, ed.ViewMode) = to;

    [Theory]
    [MemberData(nameof(EachPageChange))]
    public void AnotherPaperOrView_KeepsThePlaceBeingRead(string change, bool fit) => Reading(RichEditorViewMode.Page, 0, async ed =>
    {
        var before = Setup(ed);
        try
        {
            if (fit) { ed.FitToWidth(); await Settle(ed); }
            await ScrollTo(ed, 200);
            double was = Scroll(ed).VerticalOffset;
            PageChanges.Single(c => c.Name == change).Change(ed);
            await Settle(ed);
            Assert.InRange(Top(ed), 199, 201); // the line is where it was: what is at the top of a page may be a margin
            double at = OnScreen(ed, new TextPointer((Paragraph)ed.Document!.Blocks[200], 0));
            Assert.InRange(at, -60, 60);
            Assert.True(change == "no boundaries" || Math.Abs(Scroll(ed).VerticalOffset - was) > 300, "precondition: the same offset is another place");

            Restore(ed, before);
            await Settle(ed);
            Assert.Equal(200, Top(ed));
            Assert.InRange(Scroll(ed).VerticalOffset, was - 30, was + 30); // and back
        }
        finally { ed.SetZoom(1); Restore(ed, before); }
    });

    // With no caret on the screen the row at the top of the window is what is read.
    [Theory]
    [MemberData(nameof(EachPageChange))]
    public void AnotherPaperOrView_KeepsTheRowBeingRead(string change, bool fit) => RowStays(change, fit, table => table);

    [Theory]
    [InlineData("A5", 1)]
    [InlineData("continuous", 1)]
    [InlineData("margins", 1)]
    [InlineData("A5", 32)] // the words before it in its line are not the same on another paper
    [InlineData("continuous", 32)]
    [InlineData("margins", 32)]
    public void AnotherPaperOrView_KeepsTheRowBeingRead_InALineOfText(string change, int words)
        => RowStays(change, false, table => new Paragraph { Inlines = { new Run { Text = string.Concat(Enumerable.Repeat("with ", words)) }, new InlineTable { Table = table } } });

    // Beside what the nearest line is looked for in: the place is then some way down the line of text, which goes on over the pages.
    [Theory]
    [InlineData("A5")]
    [InlineData("margins")]
    public void AnotherPaperOrView_KeepsTheRowBeingRead_OfANarrowTableInALine(string change) => RowStays(change, false, table =>
    {
        (table.ColumnWidths[0], table.ColumnWidths[1]) = (40, 20);
        foreach (var row in table.Cells) row[0].Blocks[0] = new Paragraph { Inlines = { new Run { Text = "row" } } };
        return new Paragraph { Inlines = { new Run { Text = "with " }, new InlineTable { Table = table } } };
    });

    private static void RowStays(string change, bool fit, Func<TableBlock, Block> put) => Reading(RichEditorViewMode.Page, 0, async ed =>
    {
        var before = Setup(ed);
        try
        {
            var table = Table(300, 2);
            ed.Document!.Blocks.Insert(1, put(table));
            ed.NotifyDocumentChanged();
            if (fit) ed.FitToWidth();
            await Settle(ed);
            Scroll(ed).ChangeView(null, Scroll(ed).VerticalOffset + OnScreen(ed, new TextPointer((Paragraph)table.Cells[200][0].Blocks[0], 0)) + 2, null, disableAnimation: true);
            await Settle(ed);
            int RowAt(double y) => Enumerable.Range(8, 36).Max(i => // somewhere the table is, on narrow paper and on wide
            {
                var doc = (Point)Call(ed, "ViewToDoc", new Point(i * 20 * ed.Zoom, Scroll(ed).VerticalOffset + y))!;
                var p = ((TextPointer)Call(ed, "GetPositionFromPoint", doc)!).Paragraph!;
                return table.Cells.FindIndex(row => row.Any(c => c.Blocks.Contains(p)));
            });
            Assert.Equal(200, RowAt(1)); // precondition

            var went = new System.Collections.Generic.List<double>();
            void OnChanging(object? s, ScrollViewerViewChangingEventArgs e) => went.Add(e.NextView.VerticalOffset);
            Scroll(ed).ViewChanging += OnChanging;
            PageChanges.Single(c => c.Name == change).Change(ed);
            await Settle(ed);
            Scroll(ed).ViewChanging -= OnChanging;
            Assert.Equal(change is "two at once" or "margins the paper cannot have" ? 2 : 1, went.Count); // straight to it, with each property set
            Assert.Contains(200, Enumerable.Range(0, 12).Select(i => RowAt(1 + i * 5)));
            Assert.InRange(RowAt(1), 199, 200);
        }
        finally { ed.SetZoom(1); Restore(ed, before); }
    });

    // Nothing in it is text to go by.
    [Theory]
    [InlineData("A5")]
    [InlineData("continuous")]
    [InlineData("margins")]
    public void AnotherPaperOrView_KeepsThePartOfAPictureBeingRead(string change) => Reading(RichEditorViewMode.Page, 0, async ed =>
    {
        var before = Setup(ed);
        try
        {
            ed.Document!.Blocks.Insert(200, new ImageBlock { Width = 300, Height = 400 });
            ed.NotifyDocumentChanged();
            await Settle(ed);
            double PartAtTheTop()
            {
                var map = (System.Collections.Generic.List<(Block, double, double, int)>)Call(ed, "EnsureBlockLayout", T.GetField("_layoutWidth", NP)!.GetValue(ed))!;
                var (_, top, height, _) = map[200];
                return (((Point)Call(ed, "ViewToDoc", new Point(200, Scroll(ed).VerticalOffset + 1))!).Y - top) / height;
            }
            await ScrollTo(ed, 199);
            for (int i = 0; i < 2; i++)
            {
                Scroll(ed).ChangeView(null, Scroll(ed).VerticalOffset + (0.4 - PartAtTheTop()) * 400, null, disableAnimation: true);
                await Settle(ed);
            }
            Assert.InRange(PartAtTheTop(), 0.37, 0.43); // precondition
            PageChanges.Single(c => c.Name == change).Change(ed);
            await Settle(ed);
            Assert.InRange(PartAtTheTop(), 0.35, 0.45);
        }
        finally { Restore(ed, before); }
    });

    // In the bottom margin of a page what is read is the start of the next one.
    [Theory]
    [InlineData("A5")]
    [InlineData("continuous")]
    public void FromTheFootOfAPage_TheNextOneIsWhatIsRead(string change) => Reading(RichEditorViewMode.Page, 0, async ed =>
    {
        var before = Setup(ed);
        try
        {
            double start = ((RichEditor.PageList)Call(ed, "EnsurePageBreaks")!)[5];
            var first = (TextPointer)Call(ed, "GetPositionFromPoint", new Point(12, start + 3))!;
            double down = ed.PagePadTop + RichEditor.PageGap + 10;
            Scroll(ed).ChangeView(null, Scroll(ed).VerticalOffset + OnScreen(ed, first) - down, null, disableAnimation: true);
            await Settle(ed);
            Assert.InRange(OnScreen(ed, first), down - 4, down + 4); // precondition
            PageChanges.Single(c => c.Name == change).Change(ed);
            await Settle(ed);
            Assert.InRange(OnScreen(ed, first), down - 4, down + 4);
        }
        finally { Restore(ed, before); }
    });

    // A file on another paper is no change of paper: it starts at its top.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFileOnAnotherPaper_StartsAtItsTop_AlsoRightAfterAChangeOfPaper(bool changedBefore) => Reading(RichEditorViewMode.Page, 0, async ed =>
    {
        var before = Setup(ed);
        try
        {
            await ScrollTo(ed, 200);
            if (changedBefore) ed.PageOrientation = RichEditorPageOrientation.Landscape;
            var next = Lines(300);
            next.PageSetup = new PageSetup { PageSize = RichEditorPageSize.A5 };
            var went = new System.Collections.Generic.List<double>();
            void OnChanging(object? s, ScrollViewerViewChangingEventArgs e) => went.Add(e.NextView.VerticalOffset);
            Scroll(ed).ViewChanging += OnChanging;
            ed.Document = next;
            await Settle(ed);
            Scroll(ed).ViewChanging -= OnChanging;
            Assert.Equal(RichEditorPageSize.A5, ed.PageSize); // precondition
            Assert.Equal(0, Scroll(ed).VerticalOffset);
            Assert.All(went, v => Assert.Equal(0, v)); // no place was looked for, which lays the file out on the paper before
        }
        finally { Restore(ed, before); }
    });

    private static TableBlock Table(int rows, int columns)
    {
        var table = new TableBlock(rows, columns);
        for (int r = 0; r < rows; r++) table.Cells[r][0].Blocks[0] = new Paragraph { Inlines = { new Run { Text = string.Join(' ', Enumerable.Repeat($"r{r}", 1 + r % 40)) } } };
        return table;
    }

    // A margin the paper cannot have is refused: nothing changed.
    [Fact]
    public void ARefusedMargin_MovesNothing() => Reading(RichEditorViewMode.Page, 0, async ed =>
    {
        await ScrollTo(ed, 200);
        double was = Scroll(ed).VerticalOffset;
        ed.PageMargin = new PageMargins(300, 300, 300, 300);
        await Settle(ed);
        Assert.Equal(PageSetup.DefaultMargin, ed.PageMargin);
        Assert.Equal(was, Scroll(ed).VerticalOffset);
    });

    private static double OnScreen(RichEditor ed, object caret)
        => ((Point)Call(ed, "CaretToView", caret, CaretAt(ed, caret))!).Y - Scroll(ed).VerticalOffset;

    [Theory]
    [MemberData(nameof(EachPageChange))]
    public void AnotherPaperOrView_KeepsTheCaretsLineInPlace(string change, bool inACell) => Reading(RichEditorViewMode.Page, 200, async ed =>
    {
        var before = Setup(ed);
        try
        {
            if (inACell) // in the middle of a table of several pages
            {
                var table = Table(120, 2);
                ed.Document!.Blocks.Insert(200, table);
                ed.NotifyDocumentChanged();
                await Settle(ed);
                var p = (Paragraph)table.Cells[60][0].Blocks[0];
                foreach (var f in new[] { "_caret", "_selStart", "_selEnd" }) T.GetField(f, NP)!.SetValue(ed, new TextPointer(p, 0));
            }
            var caret = T.GetField("_caret", NP)!.GetValue(ed)!;
            Scroll(ed).ChangeView(null, Scroll(ed).VerticalOffset + OnScreen(ed, caret) - 250, null, disableAnimation: true);
            await Settle(ed);
            Assert.InRange(OnScreen(ed, caret), 240, 260); // precondition
            PageChanges.Single(c => c.Name == change).Change(ed);
            await Settle(ed);
            Assert.InRange(OnScreen(ed, caret), 240, 260);
        }
        finally { Restore(ed, before); }
    }, focus: true);

    // In a table in the line of a paragraph, in a table in a cell, and in the text beside a table of several pages.
    [Theory]
    [InlineData("A5", "in a cell")]
    [InlineData("A5", "in a line")]
    [InlineData("A5", "beside")]
    [InlineData("continuous", "in a cell")]
    [InlineData("continuous", "in a line")]
    [InlineData("continuous", "beside")]
    public void AnotherPaperOrView_KeepsACaretAtAnInnerTableInPlace(string change, string where) => Reading(RichEditorViewMode.Page, 200, async ed =>
    {
        var before = Setup(ed);
        try
        {
            var inner = Table(where == "beside" ? 120 : 20, 2);
            var line = new Paragraph { Inlines = { new Run { Text = "with " }, new InlineTable { Table = inner } } };
            var outer = new TableBlock(3, 1);
            outer.Cells[1][0].Blocks.Insert(0, where == "in a line" ? line : inner);
            outer.Cells[1][0].Blocks.Insert(0, new Paragraph { Inlines = { new Run { Text = "before" } } });
            ed.Document!.Blocks.Insert(200, where == "beside" ? line : outer);
            ed.NotifyDocumentChanged();
            await Settle(ed);
            var caret = where == "beside" ? new TextPointer(line, 3) : new TextPointer((Paragraph)inner.Cells[1][1].Blocks[0], 0); // what is over it breaks elsewhere
            foreach (var f in new[] { "_caret", "_selStart", "_selEnd" }) T.GetField(f, NP)!.SetValue(ed, caret);
            Scroll(ed).ChangeView(null, Scroll(ed).VerticalOffset + OnScreen(ed, caret) - 250, null, disableAnimation: true);
            await Settle(ed);
            Assert.InRange(OnScreen(ed, caret), 240, 260); // precondition
            PageChanges.Single(c => c.Name == change).Change(ed);
            await Settle(ed);
            Assert.InRange(OnScreen(ed, caret), 240, 260);
        }
        finally { Restore(ed, before); }
    }, focus: true);

    // At the very top nothing is lost, and the document stays there; one without paper on the screen does not move at all.
    [Theory]
    [MemberData(nameof(EachPageChange))]
    public void AnotherPaperOrView_AtTheTop_StaysThere(string change, bool focus) => Reading(RichEditorViewMode.Page, 1, async ed =>
    {
        var before = Setup(ed);
        try
        {
            PageChanges.Single(c => c.Name == change).Change(ed);
            await Settle(ed);
            Assert.Equal(0, Scroll(ed).VerticalOffset, 0);
            Restore(ed, before);
            await Settle(ed);
            Assert.Equal(0, Scroll(ed).VerticalOffset, 0);

            ed.ViewMode = RichEditorViewMode.Continuous;
            await Settle(ed);
            await ScrollTo(ed, 200);
            double was = Scroll(ed).VerticalOffset;
            ed.PageSize = RichEditorPageSize.A5;
            await Settle(ed);
            Assert.Equal(was, Scroll(ed).VerticalOffset);
        }
        finally { Restore(ed, before); }
    }, focus);

    // The caret's line, when it is on screen, is what is being read: it stays where it was.
    [Theory]
    [InlineData(RichEditorViewMode.Page)]
    [InlineData(RichEditorViewMode.Continuous)]
    public void Zooming_KeepsTheCaretsLineInPlace(RichEditorViewMode mode) => Reading(mode, 200, async ed =>
    {
        await ScrollTo(ed, 198);
        double OnScreen()
        {
            var caret = T.GetField("_caret", NP)!.GetValue(ed);
            return ((Point)Call(ed, "CaretToView", caret, CaretAt(ed, caret!))!).Y - Scroll(ed).VerticalOffset;
        }
        double before = OnScreen();
        Assert.InRange(before, 20, 500); // precondition
        ed.SetZoom(1.7);
        await Settle(ed);
        double after = OnScreen();
        Assert.True(Math.Abs(after - before) < 3, $"{before} -> {after}");
    }, focus: true);

    // Control: at the top there is nothing above to lose, and a file that is opened starts at its top.
    [Theory]
    [InlineData(RichEditorViewMode.Page)]
    [InlineData(RichEditorViewMode.Continuous)]
    public void ZoomingAtTheTop_StaysThere_AndAnOpenedFileStartsAtItsTop(RichEditorViewMode mode) => Reading(mode, 0, async ed =>
    {
        ed.SetZoom(2);
        await Settle(ed);
        Assert.Equal(0, Scroll(ed).VerticalOffset, 0);

        await ScrollTo(ed, 100);
        ed.SetZoom(1);
        ed.Document = Lines(300);
        await Settle(ed);
        Assert.Equal(0, Scroll(ed).VerticalOffset, 0);
    }, focus: true);

    // On another paper, which fit-to-width zooms to: with the caret of the document before still taken for this one's.
    [Fact]
    public void AFileOnAnotherPaper_StartsAtItsTop() => Reading(RichEditorViewMode.Page, 2, async ed =>
    {
        ed.FitToWidth();
        await Settle(ed);
        await ScrollTo(ed, 100);
        double zoom = ed.Zoom;
        var next = Lines(300);
        next.PageSetup = new PageSetup { PageSize = RichEditorPageSize.A5 };
        ed.Document = next;
        await Settle(ed);
        Assert.True(ed.Zoom > zoom, $"{zoom} -> {ed.Zoom}"); // precondition
        Assert.Equal(0, Scroll(ed).VerticalOffset, 0);
    });

    // Opened by a host's SizeChanged, while the place in the document before is still to be gone to, and by one that asks for
    // another paper.
    [Theory]
    [InlineData(RichEditorViewMode.Continuous, false)]
    [InlineData(RichEditorViewMode.Continuous, true)] // after the editor has seen to its own new width
    [InlineData(RichEditorViewMode.Page, false)]
    [InlineData(RichEditorViewMode.Page, true)]
    public void AFileOpenedWhileTheWindowChanges_StartsAtItsTop(RichEditorViewMode mode, bool after) => Reading(mode, 0, async ed =>
    {
        ed.FitToWidth();
        await Settle(ed);
        await ScrollTo(ed, 200);
        bool opened = false;
        void Open(object s, Microsoft.UI.Xaml.SizeChangedEventArgs e)
        {
            if (opened) return;
            opened = true;
            var next = Lines(300);
            if (mode == RichEditorViewMode.Page) next.PageSetup = new PageSetup { PageSize = RichEditorPageSize.A5 };
            ed.Document = next;
        }
        Microsoft.UI.Xaml.FrameworkElement changes = after ? Scroll(ed) : ed;
        changes.SizeChanged += Open;
        try
        {
            ed.Width = 500;
            await Settle(ed);
            Assert.True(opened);
            Assert.Equal(0, Scroll(ed).VerticalOffset, 0);
        }
        finally { changes.SizeChanged -= Open; }
    });

    // A caret sent somewhere in the turn of the zoom is what is to be seen.
    [Fact]
    public void ACaretSentSomewhereAfterTheZoom_IsShown() => Reading(RichEditorViewMode.Continuous, 0, async ed =>
    {
        await ScrollTo(ed, 200);
        ed.SetZoom(1.5);
        ed.FocusDocumentEnd();
        await Settle(ed);
        await Task.Delay(700); // the caret's own scroll is animated
        var caret = T.GetField("_caret", NP)!.GetValue(ed);
        var at = CaretAt(ed, caret!);
        double y = ((Point)Call(ed, "CaretToView", caret, at)!).Y, height = at.Height * ed.Zoom;
        Assert.InRange(y, Scroll(ed).VerticalOffset, Scroll(ed).VerticalOffset + 600 - height);
        Assert.Equal(299, ed.Document!.Blocks.IndexOf(((TextPointer)caret!).Paragraph!)); // precondition
    });
}
