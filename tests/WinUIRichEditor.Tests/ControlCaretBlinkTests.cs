using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas;
using Microsoft.UI.Xaml;
using Windows.Foundation;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>A caret blink repaints the caret's own pixels and nothing else. It repainted everything in view, which also hid
/// any change that forgot to ask for a repaint: it showed up half a second later by itself. Both halves are pinned here.</summary>
[Collection(UiTests.Collection)]
public class ControlCaretBlinkTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private const int W = 1400, H = 2400;

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { PageSize = RichEditorPageSize.Continuous, Width = 800, Height = 600 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static object? Call(object o, string name, params object?[] args)
    {
        try { return o.GetType().GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(o, args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }
    private static object? Field(object o, string f) => o.GetType().GetField(f, NP)!.GetValue(o);
    private static void Set(object o, string f, object? v) => o.GetType().GetField(f, NP)!.SetValue(o, v);
    private static void Caret(RichEditor ed, Paragraph p, int at) { foreach (var f in new[] { "_caret", "_selStart", "_selEnd" }) Set(ed, f, new TextPointer(p, at)); }
    private static Paragraph P(string text, double size = 10) { var p = new Paragraph(); p.Inlines.Add(new Run { Text = text, FontSize = size }); return p; }

    // The document as the screen shows it, drawn off-screen in the units of a screen pass.
    private static byte[] Draw(RichEditor ed, int w = W, int h = H)
    {
        using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), w, h, 96);
        using (var ds = rt.CreateDrawingSession())
        {
            ds.Clear(Microsoft.UI.Colors.White);
            RichEditor.UseExactPixelOrigin(ds, ed.Zoom);
            Call(ed, "DrawDocument", ds, new Rect(0, 0, w, h));
        }
        return rt.GetPixelBytes();
    }

    // Drawn, and nothing more to draw: a new document resizes the canvas in the next layout pass, which paints it once more.
    private static void Settle(RichEditor ed)
    {
        UiThread.Run(() => ((DispatcherTimer)Field(ed, "_blink")!).Stop()); // its passes would never end, and are not the view's
        UiThread.WaitForDraw(ed);
        UiThread.RunAsync(async () =>
        {
            for (int seen = -1, i = 0; seen != ed.DrawPasses && i < 50; i++) { seen = ed.DrawPasses; await Task.Delay(120); }
        });
    }

    [Fact]
    public void ABlink_RepaintsOnlyTheCaret()
    {
        var ed = Shared.Value;
        var doc = UiThread.Run(() => { var d = new FlowDocument(); for (int i = 0; i < 40; i++) d.Blocks.Add(P("line " + i)); return d; });
        UiThread.Run(() => { ed.Document = doc; ed.Zoom = 1; ed.PageSize = RichEditorPageSize.Continuous; Set(ed, "_hasFocus", true); Caret(ed, (Paragraph)doc.Blocks[3], 2); });
        try
        {
            Settle(ed);
            double whole = UiThread.Run(() => ed.LastDrawArea);
            Assert.True(whole > 100_000, $"{whole}"); // Control: a repaint of the view

            var areas = new List<double>();
            UiThread.RunAsync(async () =>
            {
                var timer = (DispatcherTimer)Field(ed, "_blink")!;
                var interval = timer.Interval;
                timer.Interval = TimeSpan.FromMilliseconds(60);
                timer.Start();
                try
                {
                    for (int blink = 0; blink < 4; blink++) // off, on, off, on: the place is known while the caret is dark too
                    {
                        int before = ed.DrawPasses;
                        for (int i = 0; i < 800 && ed.DrawPasses == before; i++) await Task.Delay(5);
                        Assert.True(ed.DrawPasses > before, "no draw pass");
                        areas.Add(ed.LastDrawArea);
                    }
                }
                finally { timer.Stop(); timer.Interval = interval; }
            });
            Assert.All(areas, a => Assert.InRange(a, 1, 400));
        }
        finally { UiThread.Run(() => Set(ed, "_hasFocus", false)); }
    }

    // The blink draws one cell. The others in view counted as left behind by scrolling, and past 384 of them a blink threw
    // their layouts away for the next keystroke to shape again.
    [Fact]
    public void ABlink_KeepsWhatIsInView()
    {
        var ed = Shared.Value;
        var tb = UiThread.Run(() =>
        {
            var d = new FlowDocument(); var t = new TableBlock(20, 30); d.Blocks.Add(t);
            ed.Document = d; ed.Zoom = 1; ed.PageSize = RichEditorPageSize.Continuous;
            Set(ed, "_hasFocus", true); Caret(ed, (Paragraph)t.Cells[2][2].Blocks[0], 0);
            return t;
        });
        try
        {
            Settle(ed);
            int kept = UiThread.Run(() => ((System.Collections.ICollection)Field(ed, "_layoutCache")!).Count);
            Assert.True(kept > 384, $"{kept}"); // Control: more than are kept of what is out of view
            int before = UiThread.Run(() => ed.LayoutBuilds);
            UiThread.RunAsync(async () =>
            {
                int passes = ed.DrawPasses;
                Call(ed, "InvalidateCaret");
                for (int i = 0; i < 400 && ed.DrawPasses == passes; i++) await Task.Delay(10);
                Assert.InRange(ed.LastDrawArea, 1, 400);
            });
            Settle(ed);
            Assert.Equal(before, UiThread.Run(() => ed.LayoutBuilds));
        }
        finally { UiThread.Run(() => Set(ed, "_hasFocus", false)); }
    }

    // Everything that differs between the lit and the dark caret lies inside the place a blink repaints.
    [Theory]
    [InlineData("top", 1.0)]
    [InlineData("top", 1.5)]
    [InlineData("big", 1.0)]
    [InlineData("cell", 1.0)]
    [InlineData("cell", 1.3)]
    [InlineData("inline table", 1.0)]
    [InlineData("end of page 1", 1.0)]
    [InlineData("start of page 2", 1.0)]
    [InlineData("start of page 2", 0.8)]
    public void ThePlaceABlinkRepaints_IsWhereTheCaretIs(string where, double zoom)
    {
        var ed = Shared.Value; // hosted before the UI thread is taken
        UiThread.Run(() => PlaceOfTheCaret(ed, where, zoom));
    }

    private static void PlaceOfTheCaret(RichEditor ed, string where, double zoom)
    {
        var doc = new FlowDocument();
        Paragraph at; int offset = 1;
        if (where is "end of page 1" or "start of page 2")
        {
            // One paragraph over the page break: both pages draw it.
            doc.Blocks.Add(at = P(string.Join("\n", Enumerable.Range(0, 90).Select(i => $"line {i:00}"))));
        }
        else if (where == "cell")
        {
            var tb = new TableBlock(3, 3);
            doc.Blocks.Add(P("above")); doc.Blocks.Add(tb);
            at = (Paragraph)tb.Cells[1][2].Blocks[0]; at.Inlines.Clear(); at.Inlines.Add(new Run { Text = "cell", FontSize = 10 });
        }
        else if (where == "inline table")
        {
            var host = P("host ");
            var it = new InlineTable { Table = new TableBlock(1, 2) };
            host.Inlines.Add(it); host.Inlines.Add(new Run { Text = " after", FontSize = 10 });
            doc.Blocks.Add(P("above")); doc.Blocks.Add(host);
            at = (Paragraph)it.Table.Cells[0][1].Blocks[0]; at.Inlines.Clear(); at.Inlines.Add(new Run { Text = "in", FontSize = 10 });
        }
        else { doc.Blocks.Add(P("above")); doc.Blocks.Add(at = P("text here", where == "big" ? 48 : 10)); }

        ed.PageSize = where.Contains("page") ? RichEditorPageSize.A4 : RichEditorPageSize.Continuous;
        ed.Document = doc;
        ed.ViewMode = where.Contains("page") ? RichEditorViewMode.Page : RichEditorViewMode.Continuous;
        ed.Zoom = zoom;
        Call(ed, "RelayoutToViewport");
        try
        {
            if (where.Contains("page"))
            {
                Assert.True((bool)typeof(RichEditor).GetProperty("PagedChrome", NP)!.GetValue(ed)!); // Control: pages on a desk
                double breakAt = ((List<double>)Call(ed, "EnsurePageBreaks")!)[1];
                int line = 0;
                while (Line(line + 1) < breakAt - 1) line++; // the last line of page 1
                offset = (where == "end of page 1" ? line : line + 1) * 8 + 3;
                double Line(int n) => (((double X, double Y, double Height, double LineTop, double LineBottom)?)Call(ed, "CaretToDocPoint", new TextPointer(at, n * 8)))!.Value.LineTop;
            }
            Set(ed, "_hasFocus", true);
            Caret(ed, at, offset);
            Set(ed, "_caretOn", true);
            var lit = Draw(ed);
            Set(ed, "_caretDrawnAt", null);
            Set(ed, "_caretOn", false);
            var dark = Draw(ed);
            var place = Assert.IsType<Rect>(Field(ed, "_caretDrawnAt"));

            int inside = 0, outside = 0;
            for (int o = 0; o < lit.Length; o += 4)
            {
                if (lit[o] == dark[o] && lit[o + 1] == dark[o + 1] && lit[o + 2] == dark[o + 2]) continue;
                int x = o / 4 % W, y = o / 4 / W;
                if (x >= Math.Floor(place.Left) - 1 && x <= Math.Ceiling(place.Right) && y >= Math.Floor(place.Top) - 1 && y <= Math.Ceiling(place.Bottom)) inside++;
                else outside++;
            }
            Assert.True(inside > 8, $"the caret was not seen: {place}");
            Assert.Equal(0, outside);
            Assert.InRange(place.Width * place.Height, 1, 400);
        }
        finally
        {
            Set(ed, "_hasFocus", false);
            ed.Zoom = 1;
            ed.ViewMode = RichEditorViewMode.Continuous;
            ed.PageSize = RichEditorPageSize.Continuous;
        }
    }

    // What a command, a property or the pointer changes on the screen it asks to have painted.
    [Fact]
    public void WhateverChangesTheView_AsksForARepaint()
    {
        var ed = Shared.Value;
        var missing = new SortedDictionary<string, int>();
        var apply = typeof(ControlCommandFuzzTests).GetMethod("ApplyRandomCommand", BindingFlags.NonPublic | BindingFlags.Static)!;
        var seedDoc = typeof(ControlCommandFuzzTests).GetMethod("SeedDocument", BindingFlags.NonPublic | BindingFlags.Static)!;
        int changed = 0;
        for (int seed = 0; seed < SeedCount; seed++)
            UiThread.Run(() =>
            {
                var rng = new Random(seed);
                ed.PageSize = seed % 3 == 0 ? RichEditorPageSize.A5 : RichEditorPageSize.Continuous;
                ed.Document = (FlowDocument)seedDoc.Invoke(null, [rng])!;
                ed.ViewMode = seed % 3 == 0 ? RichEditorViewMode.Page : RichEditorViewMode.Continuous;
                Call(ed, "RelayoutToViewport");
                Set(ed, "_hasFocus", true); Set(ed, "_caretOn", true);
                var hand = new Pointer(ed, rng);
                ed.LaunchOverride = _ => Task.CompletedTask; // a click on a link opens it
                try
                {
                    var before = Draw(ed, 700, 700);
                    for (int i = 0; i < 60; i++)
                    {
                        ed.RepaintsAsked = 0;
                        string op = hand.Down || rng.Next(4) == 0 ? hand.Next()
                            : rng.Next(5) == 0 ? ChangeAProperty(ed, rng) : (string)apply.Invoke(null, [ed, rng])!;
                        int asked = ed.RepaintsAsked;
                        Set(ed, "_caretOn", true);
                        var after = Draw(ed, 700, 700);
                        if (!before.AsSpan().SequenceEqual(after)) { changed++; if (asked == 0) missing[op] = missing.GetValueOrDefault(op) + 1; }
                        before = after;
                    }
                }
                finally { hand.LetGo(); ed.LaunchOverride = null; Set(ed, "_hasFocus", false); Reset(ed); }
            });
        Assert.True(changed > SeedCount * 20, $"{changed}");
        foreach (var key in SetByTheFuzz) missing.Remove(key);
        Assert.True(missing.Count == 0, string.Join(", ", missing.Select(m => $"{m.Key} x{m.Value}")));
    }

    private static readonly int SeedCount = int.TryParse(Environment.GetEnvironmentVariable("RICHEDITOR_REPAINT_SEEDS"), out int s) && s > 0 ? s : 12;
    // The fuzz puts the caret and the selection there by reflection: nobody to ask. (The merge is one the table refused.)
    private static readonly string[] SetByTheFuzz = ["place-caret", "select-range", "format-painter", "table-merge"];

    // The mouse: hovers, presses (on a boundary or a picture's grip every other time), drags and lets go.
    private sealed class Pointer(RichEditor ed, Random rng) : RichEditor.IPointerCapture
    {
        public bool Down;
        private Point _at = new(60, 20);
        public void Capture() { }
        public void Release() { }

        private RichEditor.PointerStep Step() => new(_at, false, rng.Next(6) == 0, rng.Next(6) == 0, this);

        public string Next()
        {
            if (Down && rng.Next(3) == 0) { LetGo(); return "release"; }
            if (!Down && rng.Next(3) > 0)
            {
                var grips = Grips();
                _at = grips.Count > 0 && rng.Next(2) == 0 ? grips[rng.Next(grips.Count)] : new Point(rng.Next(600), rng.Next(300));
                ed.PointerPressedCore(Step());
                Down = true;
                return "press";
            }
            _at = rng.Next(3) == 0 ? new Point(rng.Next(600), rng.Next(500)) : new Point(_at.X + rng.Next(-40, 40), _at.Y + rng.Next(-30, 30));
            ed.PointerMovedCore(Step());
            return Down ? "drag" : "hover";
        }

        public void LetGo() { if (Down) ed.PointerReleasedCore(Step()); Down = false; }

        // Where the last drawing put something to drag, in view coordinates.
        private List<Point> Grips()
        {
            var rects = new List<Rect>();
            foreach (var f in new[] { "_columnBoundaries", "_rowBoundaries" })
                foreach (var list in ((System.Collections.IDictionary)Field(ed, f)!).Values)
                    foreach (object band in (System.Collections.IEnumerable)list)
                        rects.Add((Rect)band.GetType().GetFields()[^1].GetValue(band)!);
            var at = rects.Select(r => new Point(r.X + r.Width / 2, r.Y + r.Height / 2)).ToList();
            foreach (var (_, r) in (IEnumerable<(ImageBlock, Rect)>)Call(ed, "BlockImageRects")!)
                at.AddRange([new Point(r.Right - 1, r.Bottom - 1), new Point(r.X + r.Width / 2, r.Y + r.Height / 2)]);
            return at.Select(p => (Point)Call(ed, "DocToView", p)!).ToList();
        }
    }

    private static string ChangeAProperty(RichEditor ed, Random rng)
    {
        var c = Windows.UI.Color.FromArgb(255, (byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256));
        switch (rng.Next(15))
        {
            case 0: ed.DefaultForeground = new Microsoft.UI.Xaml.Media.SolidColorBrush(c); return "DefaultForeground";
            case 1: ed.CaretBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(c); return "CaretBrush";
            case 2: ed.SelectionBrush = new Microsoft.UI.Xaml.Media.SolidColorBrush(c); return "SelectionBrush";
            case 3: ed.PageHeader = rng.Next(3) == 0 ? null : "H" + rng.Next(9); return "PageHeader";
            case 4: ed.PageFooter = rng.Next(3) == 0 ? null : "F" + rng.Next(9); return "PageFooter";
            case 5: ed.ShowPageNumbers = !ed.ShowPageNumbers; return "ShowPageNumbers";
            case 6: ed.IsReadOnly = true; ed.ShowCaretWhenReadOnly = !ed.ShowCaretWhenReadOnly; ed.IsReadOnly = false; return "IsReadOnly";
            case 7: ed.Zoom = new[] { 0.5, 1.0, 1.25 }[rng.Next(3)]; return "Zoom";
            case 8: ed.SetFindHighlight("a", rng.Next(2) == 0); return "SetFindHighlight";
            case 9: ed.ClearFindHighlight(); return "ClearFindHighlight";
            case 10: ed.DefaultFontSize = rng.Next(9, 14); return "DefaultFontSize";
            case 11: ed.CanvasBackground = new Microsoft.UI.Xaml.Media.SolidColorBrush(c); return "CanvasBackground";
            case 12: ed.PageMargin = new PageMargins(rng.Next(5, 30)); return "PageMargin";
            case 13: ed.PageOrientation = (RichEditorPageOrientation)rng.Next(2); return "PageOrientation";
            default: ed.DefaultFontFamily = rng.Next(2) == 0 ? "Arial" : "Malgun Gothic"; return "DefaultFontFamily";
        }
    }

    private static void Reset(RichEditor ed)
    {
        ed.ClearValue(RichEditor.DefaultForegroundProperty); ed.ClearValue(RichEditor.CaretBrushProperty); ed.ClearValue(RichEditor.SelectionBrushProperty);
        ed.PageHeader = ed.PageFooter = null; ed.ShowPageNumbers = false; ed.Zoom = 1; ed.ClearFindHighlight();
        ed.DefaultFontSize = 10; ed.DefaultFontFamily = "Malgun Gothic";
        ed.ClearValue(RichEditor.CanvasBackgroundProperty); ed.PageOrientation = RichEditorPageOrientation.Portrait;
        ed.ViewMode = RichEditorViewMode.Continuous;
        ed.PageSize = RichEditorPageSize.Continuous;
    }
}
