using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The caret's scroll asked the scroller where the view was, and the scroller answers with what WAS until its
/// next layout: <c>ChangeView</c> is applied then, against the extent of the layout before. Three things went wrong,
/// all of them with the caret left off screen (measured 2026-12-26):
/// <list type="bullet">
/// <item>a document opened over one that was scrolled down asks for its top, and a caret sent somewhere in the same turn
/// was looked for in the old view — a place inside it was taken for one on screen;</item>
/// <item>a place past the extent the content had before it grew stopped the view at the old end — the end of a long
/// paste, a longer document opened over a shorter one;</item>
/// <item>a second caret move in one turn read the view the first was about to leave.</item>
/// </list>
/// Every test states the view it starts from right before it acts: a scroll asked for by the test before lands late on
/// a shared editor (see <c>Round37EditingTests.ViewAt</c>).</summary>
[Collection(UiTests.Collection)]
public class CaretScrollStaleViewTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    private static readonly Lazy<RichEditor> Shared = new(NewEditor, LazyThreadSafetyMode.ExecutionAndPublication);

    private static RichEditor NewEditor()
    {
        var ed = UiThread.Run(() => new RichEditor { PageSize = RichEditorPageSize.Continuous, Width = 700, Height = 400 });
        UiThread.Run(() => ed.Document = Lines(300));
        UiThread.Host(ed);
        return ed;
    }

    private static ScrollViewer Scroller(RichEditor ed) => (ScrollViewer)T.GetField("_scroll", NP)!.GetValue(ed)!;

    // 21.5 px a line at the default size: line 102 is at 2193, line 163 at 3504, line 046 at 989.
    private static FlowDocument Lines(int n)
    {
        var doc = new FlowDocument();
        for (int i = 0; i < n; i++) doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = $"line {i:000}" } } });
        return doc;
    }

    // With Windows' animations off, as they are on the server that CI runs on, every scroll is a jump: there is no view on its
    // way to act on. Only that skips a test: on a machine that animates, a view never seen on its way is still a failure.
    private static bool Animated => new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
    private const string NotAnimated = "Windows has its animations off here: a scroll jumps, and there is no view on its way to test";

    private static async Task Settle(RichEditor ed, int rounds = 5)
    {
        for (int i = 0; i < rounds; i++) { ed.UpdateLayout(); await Task.Delay(30); }
    }

    // The caret's line inside the scroller's window: (top, bottom) from the window's own top.
    private static (double Top, double Bottom) CaretInWindow(RichEditor ed)
    {
        var caret = T.GetField("_caret", NP)!.GetValue(ed)!;
        var cp = (System.Runtime.CompilerServices.ITuple)T.GetMethod("CaretToDocPoint", NP)!.Invoke(ed, new[] { caret })!;
        var v = (Point)T.GetMethod("DocToView", NP)!.Invoke(ed, new object[] { new Point((double)cp[0]!, (double)cp[1]!) })!;
        var canvas = (Microsoft.UI.Xaml.UIElement)T.GetField("_canvas", NP)!.GetValue(ed)!;
        double y = canvas.TransformToVisual(Scroller(ed)).TransformPoint(new Point(0, v.Y)).Y;
        return (y, y + (double)cp[2]!);
    }

    private static bool CaretOnScreen(RichEditor ed)
    {
        var (top, bottom) = CaretInWindow(ed);
        return top >= -0.5 && bottom <= Scroller(ed).ViewportHeight + 0.5;
    }

    // The caret's scroll is asked for when the turn ends, starts a frame or more after that and is animated (about
    // 0.4 s): the view the scroller reads back until then is the one before, and a caret that happens to be in it says
    // nothing. So: wait until the view has stopped moving, then look.
    private static double? WhereTheViewIsGoing(RichEditor ed) => (((double? H, double? V))T.GetMethod("ViewTarget", NP)!.Invoke(ed, null)!).V;

    private static async Task WaitForTheViewToRest(RichEditor ed)
    {
        var s = Scroller(ed);
        await Task.Delay(120); // the request is not out before the turn ends, nor applied before the next layout
        double v = double.NaN, h = double.NaN;
        for (int still = 0, i = 0; still < 6 && i < 150; i++)
        {
            ed.UpdateLayout();
            still = s.VerticalOffset == v && s.HorizontalOffset == h ? still + 1 : 0;
            (v, h) = (s.VerticalOffset, s.HorizontalOffset);
            await Task.Delay(30);
        }
    }

    private static async Task AssertCaretComesOnScreen(RichEditor ed, string what)
    {
        await WaitForTheViewToRest(ed);
        ed.UpdateLayout();
        var (top, bottom) = CaretInWindow(ed);
        var s = Scroller(ed);
        Assert.True(CaretOnScreen(ed), $"{what}: the caret's line is at {top:0.0}..{bottom:0.0} of a window {s.ViewportHeight:0.0} high (view at {s.VerticalOffset:0.0} of {s.ScrollableHeight:0.0})");
    }

    // Puts the view at `to` (or the end, if that is nearer) and sees that it STAYS there: a scroll still in flight — an
    // animation of the test before on this shared editor, or of this test's own setup — lands after a jump and takes
    // the view with it, and the test would then act from somewhere else and pass or fail for that.
    private static async Task<double> PutViewAt(RichEditor ed, double to)
    {
        var s = Scroller(ed);
        double want = 0;
        for (int i = 0; i < 6; i++)
        {
            s.ChangeView(null, to, null, disableAnimation: true);
            await Settle(ed);
            want = Math.Min(to, s.ScrollableHeight);
            if (Math.Abs(s.VerticalOffset - want) >= 1) continue;
            await Task.Delay(250);
            if (Math.Abs(s.VerticalOffset - want) < 1) return want;
        }
        Assert.Fail($"setup: the view at {want:0.0}, got {s.VerticalOffset:0.0}");
        return want;
    }

    // Puts a document of that many lines in, scrolled to `from` and at rest: the test acts from there.
    private static async Task StartFrom(RichEditor ed, int lines, double from)
    {
        ed.ViewMode = RichEditorViewMode.Continuous;
        ed.PageSize = RichEditorPageSize.Continuous;
        ed.Zoom = 1;
        ed.Document = Lines(lines);
        await Settle(ed);
        await PutViewAt(ed, from);
    }

    private static void Go(RichEditor ed, string where)
    {
        foreach (var step in where.Split('+'))
        {
            if (step == "end") ed.FocusDocumentEnd();
            else Assert.True(ed.FindNext(step, true), $"setup: '{step}' is in the document");
        }
    }

    // ---- 1. a document just opened --------------------------------------------------------------------------------

    [Theory]
    [InlineData(300, 2000, "end")]            // now and then: the caret's scroll went by the old offset (3 of 25)
    [InlineData(300, 2000, "line 102")]       // a place the OLD view covered: taken for one on screen, every time
    [InlineData(300, 2000, "line 163")]       // below it
    [InlineData(300, 2000, "line 046")]       // above it
    [InlineData(150, 2000, "end")]            // the document before was shorter: the view stopped at ITS end
    [InlineData(150, 0, "end")]               // the same with nothing to go to the top from
    [InlineData(2, 0, "end")]                 // and after one that did not scroll at all
    [InlineData(300, 2000, "end+line 005")]   // two moves: the second is the one to show
    public void ACaretSentSomewhereRightAfterOpening_IsOnScreen(int linesBefore, double from, string where)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, linesBefore, from);
            ed.Document = Lines(300);
            Go(ed, where); // the same turn: nothing has been laid out since the document came in
            await AssertCaretComesOnScreen(ed, $"{where} after {linesBefore} lines at {from}");
        });
    }

    // A caret scroll asked for before the document came in is about the document that left: where it was taking the view
    // says nothing of the one opened, which asks for its top.
    [Fact]
    public void AMoveMadeBeforeOpening_DoesNotCountForTheDocumentOpened()
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            // From 2000 and not from the top: a jump to where the view already is is refused, and the open's would be.
            await StartFrom(ed, 300, 2000);
            ed.FocusDocumentEnd();           // the view is on its way to the end …
            ed.Document = Lines(300);        // … and a document opens in the same turn, which takes it to the top
            Go(ed, "line 290");              // 6235: inside the view the first move was going to
            await AssertCaretComesOnScreen(ed, "line 290 in a document opened after a move to the end");
        });
    }

    // What the fix must not change: a document opened and left alone is shown from its top.
    [Fact]
    public void Control_ADocumentJustOpened_IsStillShownFromItsTop()
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 2000);
            ed.Document = Lines(300);
            await Settle(ed);
            await Task.Delay(400);
            Assert.Equal(0, Scroller(ed).VerticalOffset, 3);
        });
    }

    // ---- 2. the content grew under the caret ----------------------------------------------------------------------

    [Theory]
    [InlineData(100_000, 150)] // the view at the end, where a paste at the end is made
    [InlineData(1000, 150)]
    [InlineData(0, 150)]
    [InlineData(100_000, 30)]
    [InlineData(100_000, 3)]   // one more line fitted the margin under the last one; three did not
    public void TheEndOfALongInsert_IsOnScreen(double from, int lines)
    {
        var ed = Shared.Value;
        string text = string.Join("\n", Enumerable.Range(0, lines + 1).Select(i => $"more {i:000}"));
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 150, 0);
            ed.FocusDocumentEnd();
            await AssertCaretComesOnScreen(ed, "setup: at the end");
            var s = Scroller(ed);
            double want = await PutViewAt(ed, from), extent = s.ScrollableHeight;

            ed.InsertText(text);
            await AssertCaretComesOnScreen(ed, $"{lines} lines put in at the end, the view at {want:0.0}");
            Assert.True(s.ScrollableHeight > extent + lines * 15, $"setup: the document grew, {extent:0.0} -> {s.ScrollableHeight:0.0}");
        });
    }

    // A host that edits in a loop: one look when the turn ends, for where the caret is then. A look for each edit ran
    // a layout for each, since each had just grown the content (BringScrollerUpToDate).
    [Fact]
    public void ManyEditsInOneTurn_AreLookedAtOnce_WhenItEnds()
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 150, 0);
            ed.FocusDocumentEnd();
            await AssertCaretComesOnScreen(ed, "setup: at the end");
            var s = Scroller(ed);
            int layouts = 0;
            EventHandler<object> count = (_, _) => layouts++;
            s.LayoutUpdated += count;
            try
            {
                for (int i = 0; i < 200; i++) ed.InsertText($"\nmore {i:000}");
                Assert.True(layouts == 0, $"no layout is run inside the turn, got {layouts}");
            }
            finally { s.LayoutUpdated -= count; }
            await AssertCaretComesOnScreen(ed, "200 lines put in one by one in one turn");
        });
    }

    // ---- 3. two caret moves in one turn ---------------------------------------------------------------------------

    [Theory]
    [InlineData(0, "end+line 005")]         // the second place is inside the view the first leaves
    [InlineData(2000, "end+line 100")]
    [InlineData(0, "line 200+line 005")]
    [InlineData(0, "line 200+line 205")]    // and one the first move's view covers: nothing more to do
    public void ASecondCaretMoveInTheSameTurn_IsTheOneShown(double from, string where)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, from);
            Go(ed, where);
            await AssertCaretComesOnScreen(ed, $"{where} from {from}");
        });
    }

    // Where the view was going is forgotten when it is there: a caret move after that goes by where the view IS. The
    // view is put back at the top by hand here, and a place on screen there must leave it alone — judged by the end,
    // where the first move had sent it, the line would be "above" and the view would be moved to it. (A target is not
    // believed for long either; that is taken away here, so that only the arrival can have forgotten it.)
    [Fact]
    public void WhereTheViewWasGoing_IsForgottenWhenItIsThere()
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            int life = RichEditor.ScrollTargetLifeMs;
            RichEditor.ScrollTargetLifeMs = int.MaxValue;
            try
            {
                await StartFrom(ed, 300, 0);
                var s = Scroller(ed);
                ed.FocusDocumentEnd();
                await AssertCaretComesOnScreen(ed, "setup: at the end");
                Assert.True(s.VerticalOffset > 5000, $"setup: the view went to the end, got {s.VerticalOffset:0.0}");

                await PutViewAt(ed, 0); // back at the top, by hand

                Assert.True(ed.FindNext("line 005", true)); // 110 px down: on screen as the view is
                await Settle(ed);
                await Task.Delay(500);
                Assert.Equal(0, s.VerticalOffset, 3);
            }
            finally { RichEditor.ScrollTargetLifeMs = life; }
        });
    }

    // And when something else takes the view elsewhere on the way — here a jump by hand, after which the rest of the
    // way is gone from where the jump put it; the wheel and the scroll bars do the same — the view is read as it is
    // from then on: a line inside the view the caret scroll was going to, and outside the one it came to rest in, is
    // gone to. (However long a request is waited for: the view moving away from where it was going is what says so.)
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a caret move on the first line asks for the top, where the view is: nothing to wait for, or to allow for
    public void AViewTakenElsewhereOnTheWay_IsReadAsItIs(bool afterAMoveOnTheFirstLine)
    {
        Assert.SkipUnless(Animated, NotAnimated);
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            int life = RichEditor.ScrollTargetLifeMs;
            try
            {
                RichEditor.ScrollTargetLifeMs = int.MaxValue;
                await StartFrom(ed, 300, 0);
                var s = Scroller(ed);
                if (afterAMoveOnTheFirstLine)
                {
                    ed.HandleKeyDown(Windows.System.VirtualKey.End, false, false, false);
                    await Task.Delay(100);
                }
                ed.FocusDocumentEnd();
                await Task.Delay(80);
                s.ChangeView(null, 0, null, disableAnimation: true); // on the way: the rest is gone from the top
                await Task.Delay(1500);
                double rest = s.VerticalOffset;
                Assert.True(rest > 400 && rest < 5600, $"setup: the view came to rest short of the end, at {rest:0.0}");

                Assert.True(ed.FindNext("line 290", true)); // 6235: inside the view the caret scroll was going to
                await AssertCaretComesOnScreen(ed, "line 290, after a caret scroll taken elsewhere on its way");
            }
            finally { RichEditor.ScrollTargetLifeMs = life; }
        });
    }

    // The same with the view at rest: a caret on the first line asks for the top with every move, nothing moves and
    // nothing says the view has arrived — and the view taken somewhere by hand is not at the top any more.
    [Fact]
    public void AViewTakenElsewhereAfterARequestForWhereItWas_IsReadAsItIs()
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            int life = RichEditor.ScrollTargetLifeMs;
            try
            {
                RichEditor.ScrollTargetLifeMs = int.MaxValue;
                await StartFrom(ed, 300, 0);
                ed.HandleKeyDown(Windows.System.VirtualKey.End, false, false, false); // on the first line: asks for the top
                await Task.Delay(100);
                await PutViewAt(ed, 2000);

                Assert.True(ed.FindNext("line 005", true)); // on screen from the top, not from 2000
                await AssertCaretComesOnScreen(ed, "line 005, the view taken to 2000 by hand after a caret move on the first line");
            }
            finally { RichEditor.ScrollTargetLifeMs = life; }
        });
    }

    // A caret scroll that something else ends short of where it was going — here another animated request, for half
    // the rest of the way — with the view at rest there: it has not moved away from where it was going, and no event
    // says it is not going on. It is not waited for for long.
    [Fact]
    public void AViewStoppedShortOfWhereItWasGoing_IsReadAsItIs_BeforeLong()
    {
        Assert.SkipUnless(Animated, NotAnimated);
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 0);
            var s = Scroller(ed);
            ed.FocusDocumentEnd();
            await Task.Delay(60);
            double from = s.VerticalOffset, half = from + (s.ScrollableHeight - from) / 2;
            s.ChangeView(null, half, null);
            await WaitForTheViewToRest(ed);
            Assert.True(Math.Abs(s.VerticalOffset - half) < 2 && half < 5000,
                $"setup: the view stopped half the way, at {half:0.0} from {from:0.0}; it is at {s.VerticalOffset:0.0}");
            await Task.Delay(RichEditor.ScrollTargetLifeMs + 200);

            Assert.True(ed.FindNext("line 290", true)); // inside the view the caret scroll was going to
            await AssertCaretComesOnScreen(ed, "line 290, after the caret scroll to the end was stopped half the way");
        });
    }

    // ---- a request the scroller refuses ------------------------------------------------------------------------------
    //
    // A request for a place, called back before a frame by one for where the view is: from then on the scroller
    // refuses that place — it takes itself to be going there — until it is asked for another. Made here on the scroller
    // alone, in one turn or in two, and looked at: it happens most times, not every time (23 of 24 alone) — and on an
    // editor of its own: on the one the tests before have scrolled, the top was never refused (12 tries of 12).
    // False when it never did, as on a machine too busy to draw in time: there is nothing to test then.

    private static async Task<bool> MakeTheScrollerRefuse(RichEditor ed, double from, double place)
    {
        var s = Scroller(ed);
        for (int attempt = 0; attempt < 10; attempt++)
        {
            await PutViewAt(ed, from);
            s.ChangeView(null, place, null);
            if (attempt % 2 == 1) await Task.Yield(); // a turn later, and no frame yet
            s.ChangeView(null, s.VerticalOffset, null);
            await Task.Delay(700);
            bool took = s.ChangeView(null, place, null);
            await Task.Delay(150);
            if (!took && Math.Abs(s.VerticalOffset - from) < 1) return true;

            await WaitForTheViewToRest(ed); // it went there this time: a real move elsewhere, and once more
            s.ChangeView(null, Math.Abs(place - 40) < 1 ? 80 : 40, null, disableAnimation: true);
            await Settle(ed);
        }
        return false;
    }

    private const string NeverRefused = "the scroller took the request every time in ten tries: there was no refusal to test";

    // The caret sent there is shown all the same.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACaretSentWhereTheScrollerRefusesToGo_IsOnScreen(bool up)
    {
        var ed = NewEditor();
        bool refused = false;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 0);
            var s = Scroller(ed);
            ed.FocusDocumentEnd();
            await AssertCaretComesOnScreen(ed, "setup: the end");
            double end = s.VerticalOffset;
            try
            {
                refused = await MakeTheScrollerRefuse(ed, up ? 2000 : 0, up ? 0 : end);
                if (!refused) return;

                ed.HandleKeyDown(up ? Windows.System.VirtualKey.Home : Windows.System.VirtualKey.End, false, true, false);
                await AssertCaretComesOnScreen(ed, up ? "the start, where the scroller refused to go" : "the end, where the scroller refused to go");
            }
            finally
            {
                // A scroller left refusing a place would refuse it to the tests after this one: a real move frees it.
                s.ChangeView(null, 40, null, disableAnimation: true);
                await Settle(ed);
                await PutViewAt(ed, 0);
            }
        });
        Assert.SkipUnless(refused, NeverRefused);
    }

    // And a document opened then is shown from its top.
    [Fact]
    public void ADocumentOpenedWhenTheScrollerRefusesTheTop_IsShownFromItsTop()
    {
        var ed = NewEditor();
        bool refused = false;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 0);
            var s = Scroller(ed);
            try
            {
                refused = await MakeTheScrollerRefuse(ed, 2000, 0);
                if (!refused) return;

                ed.Document = Lines(300);
                await Settle(ed);
                await Task.Delay(700);
                Assert.Equal(0, s.VerticalOffset, 3);
            }
            finally
            {
                s.ChangeView(null, 40, null, disableAnimation: true);
                await Settle(ed);
                await PutViewAt(ed, 0);
            }
        });
        Assert.SkipUnless(refused, NeverRefused);
    }

    // The editor's own way into that: the caret sent to the start and, a turn later and before a frame, back to where
    // it was. (Whether the scroller then refuses the top hangs on what it did before; the document is shown from its
    // top either way.)
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the document opened a turn later: the request for where the view is has gone out
    public void ADocumentOpenedAfterTheCaretWentToTheStartAndBack_IsShownFromItsTop(bool aTurnLater)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 0);
            var s = Scroller(ed);
            Assert.True(ed.FindNext("line 150", true));
            await AssertCaretComesOnScreen(ed, "setup: line 150");
            double there = s.VerticalOffset;
            Assert.True(there > 2000, $"setup: the view went down to line 150, got {there:0.0}");

            ed.HandleKeyDown(Windows.System.VirtualKey.Home, false, true, false);
            await Task.Yield();
            Assert.True(ed.FindNext("line 150", true));
            if (aTurnLater) await Task.Yield();
            ed.Document = Lines(300);
            await Settle(ed);
            await WaitForTheViewToRest(ed);
            await Task.Delay(400);
            // Not to the last digit: a view turned round on its way comes to rest up to half a pixel off (the scroller's own).
            Assert.True(Math.Abs(s.VerticalOffset) < 1, $"shown from {s.VerticalOffset:0.000}, not from its top");
        });
    }

    // A move taken back before the next frame: a request for where the view is, and the scroller refuses it when a jump
    // has named that place and moved the view along the other axis only. The request before it then went on. Here the
    // jump is that of a document opened over a page scrolled sideways, or down.
    [Theory]
    [InlineData("down", "home")]     // Ctrl+End, Ctrl+Home
    [InlineData("down", "open")]     // Ctrl+End, a document opened: it was shown from its end
    [InlineData("sideways", "home")] // End, Home
    public void AMoveTakenBackBeforeTheViewLeft_LeavesItThere(string move, string back)
    {
        var ed = Shared.Value;
        bool down = move == "down";
        FlowDocument Wide() => new() { Blocks = { new Paragraph { Inlines = { new Run { Text = string.Concat(Enumerable.Repeat("wide ", 12)).TrimEnd() } } } } };
        UiThread.RunAsync(async () =>
        {
            try
            {
                await StartFrom(ed, 2, 0);
                ed.PageSize = RichEditorPageSize.A4;
                ed.ViewMode = RichEditorViewMode.Page;
                ed.PageMargin = new PageMargins(0); // the start of a line at the left edge
                ed.Zoom = 3;
                ed.Document = Wide();
                await Settle(ed);
                await Task.Delay(RichEditor.ScrollTargetLifeMs); // nothing on its way: the document opened jumps to its top
                var s = Scroller(ed);
                s.ChangeView(down ? 600 : 0, down ? 0 : 1000, null, disableAnimation: true);
                await Settle(ed);
                Assert.Equal((down ? 600.0 : 0, down ? 0.0 : 1000), (s.HorizontalOffset, s.VerticalOffset));
                if (down)
                {
                    ed.ViewMode = RichEditorViewMode.Continuous;
                    ed.PageSize = RichEditorPageSize.Continuous;
                    ed.Zoom = 1;
                }
                ed.Document = down ? Lines(300) : Wide();
                await Settle(ed);
                double At() => down ? s.VerticalOffset : s.HorizontalOffset;
                Assert.True(At() == 0 && (down ? s.ScrollableHeight : s.ScrollableWidth) > 1000, $"setup: at the start of a long way, {At():0.0}");

                ed.HandleKeyDown(Windows.System.VirtualKey.End, false, down, false);
                await Task.Yield(); // the request is out, and as a rule no frame has drawn
                if (back == "home") ed.HandleKeyDown(Windows.System.VirtualKey.Home, false, down, false);
                else ed.Document = Lines(300);
                await WaitForTheViewToRest(ed);
                await Task.Delay(400);
                Assert.True(Math.Abs(At()) < 1, $"the view stays where it was, {At():0.000}");

                // Control: the same move left alone goes there.
                ed.HandleKeyDown(Windows.System.VirtualKey.End, false, down, false);
                await WaitForTheViewToRest(ed);
                Assert.True(At() > 400, $"the move made again is shown, {At():0.0}");
            }
            finally
            {
                ed.ViewMode = RichEditorViewMode.Continuous;
                ed.PageSize = RichEditorPageSize.Continuous;
                ed.PageMargin = PageSetup.DefaultMargin;
                ed.Zoom = 1;
            }
        });
    }

    // ---- 3b. the first move still on its way (the scroll is animated, about 0.4 s) ---------------------------------

    // A second move to a line the view is passing just then: on screen as the scroller reads, and left behind.
    [Theory]
    [InlineData(0, 30)]
    [InlineData(0, 80)]
    [InlineData(0, 150)]
    [InlineData(0, 250)]
    [InlineData(2000, 30)]
    [InlineData(2000, 150)]
    public void ASecondMoveWhileTheFirstIsOnItsWay_IsTheOneShown(double from, int afterMs)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, from);
            var s = Scroller(ed);
            ed.FocusDocumentEnd();
            await Task.Delay(afterMs);
            double passing = s.VerticalOffset;
            int line = Math.Clamp((int)((passing + 200) / 21.5), 0, 270); // mid-window as the view passes; not the end, where it is going
            Assert.True(ed.FindNext($"line {line:000}", true));
            await AssertCaretComesOnScreen(ed, $"line {line:000}, gone to as the view passed {passing:0.0} on its way to the end");
        });
    }

    // A document opened then: the jump to its top was applied and the rest of the way was then gone from the top.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 30)]
    [InlineData(0, 100)]
    [InlineData(0, 250)]
    [InlineData(2000, 0)]
    [InlineData(2000, 30)]
    [InlineData(2000, 100)]
    [InlineData(2000, 250)]
    [InlineData(0, -1)]    // a turn later and no frame between: the request is out and not started on
    [InlineData(2000, -1)]
    public void ADocumentOpenedWhileACaretScrollIsOnItsWay_IsShownFromItsTop(double from, int afterMs)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, from);
            var s = Scroller(ed);
            ed.FocusDocumentEnd();
            if (afterMs > 0) await Task.Delay(afterMs); else if (afterMs < 0) await Task.Yield();
            double passing = s.VerticalOffset;
            ed.Document = Lines(300);
            for (int i = 0; i < 100 && s.VerticalOffset != 0; i++) { ed.UpdateLayout(); await Task.Delay(30); }
            await Task.Delay(800);
            Assert.True(Math.Abs(s.VerticalOffset) < 1, $"opened as the view passed {passing:0.0}: shown from {s.VerticalOffset:0.0}, not from its top");
            Assert.True(CaretOnScreen(ed), "the caret of the document opened is on screen");
        });
    }

    // The scroller counts a request it was given as the place the view is going to even after that request was
    // replaced, in its own turn, by one to where the view already was — and refuses the same request from then on,
    // for as long as the view stays (measured on the scroller alone). Both ways there are from here: a document opened
    // over a move to the end, and a move there and back.
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the document opened a turn later and no frame between: the request is out, and not started on
    public void TheSameMoveAgain_AfterADocumentOpenedOverIt_IsShown(bool aTurnLater)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 0);
            var s = Scroller(ed);
            ed.FocusDocumentEnd();
            if (aTurnLater) await Task.Yield();
            ed.Document = Lines(300); // the same length: the move to its end is the same request again
            await Task.Delay(800);
            Assert.True(Math.Abs(s.VerticalOffset) < 1, $"setup: the document opened is shown from its top, got {s.VerticalOffset:0.0}");

            ed.FocusDocumentEnd();
            await AssertCaretComesOnScreen(ed, "the end, gone to again after a document opened over the first move there");
        });
    }

    [Theory]
    [InlineData(300)]
    [InlineData(800)]
    public void ThereAndBackInOneTurn_ThenThereAgain_IsShown(int afterMs)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 0);
            var s = Scroller(ed);
            ed.HandleKeyDown(Windows.System.VirtualKey.Home, false, true, false);
            await Task.Delay(300);
            ed.HandleKeyDown(Windows.System.VirtualKey.End, false, true, false);
            ed.HandleKeyDown(Windows.System.VirtualKey.Home, false, true, false);
            await Task.Delay(afterMs);
            Assert.True(Math.Abs(s.VerticalOffset) < 1, $"setup: there and back leaves the view at the top, got {s.VerticalOffset:0.0}");

            ed.HandleKeyDown(Windows.System.VirtualKey.End, false, true, false);
            await AssertCaretComesOnScreen(ed, "the end, gone to again after a move there and back in one turn");
        });
    }

    // The same with a turn between the two moves and no frame: the request for the end is out and not started on
    // when the one back to where the view is replaces it.
    [Theory]
    [InlineData(300)]
    [InlineData(800)]
    public void ThereAndBackInTwoTurns_ThenThereAgain_IsShown(int afterMs)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 0);
            var s = Scroller(ed);
            ed.HandleKeyDown(Windows.System.VirtualKey.Home, false, true, false);
            await Task.Delay(300);
            ed.HandleKeyDown(Windows.System.VirtualKey.End, false, true, false);
            await Task.Yield(); // the turn ends and the request goes out; no frame has drawn yet
            ed.HandleKeyDown(Windows.System.VirtualKey.Home, false, true, false);
            await Task.Delay(afterMs);
            await AssertCaretComesOnScreen(ed, "the top, gone back to a turn after going to the end");

            ed.HandleKeyDown(Windows.System.VirtualKey.End, false, true, false);
            await AssertCaretComesOnScreen(ed, "the end, gone to again after a move there and back in two turns");
        });
    }

    // And a caret sent somewhere in that document before the view is at its top: looked for in the view that is going
    // to the top, not in the one still read back.
    // Nor in the one the scroll on its way was going to (the end): that is not where the view goes any more.
    [Theory]
    [InlineData(0, false)]
    [InlineData(100, false)]
    [InlineData(0, true)]
    [InlineData(100, true)]
    public void ACaretSentSomewhereInADocumentOpenedOnTheWay_IsOnScreen(int afterMs, bool toTheEnd)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 2000);
            var s = Scroller(ed);
            ed.FocusDocumentEnd();
            if (afterMs > 0) await Task.Delay(afterMs);
            ed.Document = Lines(300);
            double passing = s.VerticalOffset; // what the scroller reads back right after the open
            int line = Math.Clamp((int)((passing + 200) / 21.5), 30, 270);
            if (toTheEnd) ed.FocusDocumentEnd();
            else Assert.True(ed.FindNext($"line {line:000}", true));
            await AssertCaretComesOnScreen(ed, $"{(toTheEnd ? "the end" : $"line {line:000}")} in a document opened as the view read {passing:0.0}");
        });
    }

    // And a second one a moment later, while the view is on its way to the first. Several times over: the request of
    // the document opened and the caret's go out in one turn, and about 1 time in 8 the view moves a frame towards the
    // top before it turns — which is not the view being taken elsewhere.
    [Theory]
    [InlineData(30)]
    [InlineData(120)]
    public void ASecondCaretMoveInADocumentOpenedOnTheWay_IsOnScreen(int afterMs)
    {
        var ed = Shared.Value;
        for (int round = 0; round < 8; round++)
        {
            UiThread.RunAsync(async () =>
            {
                await StartFrom(ed, 300, 2000);
                var s = Scroller(ed);
                ed.FocusDocumentEnd();
                await Task.Delay(100);
                ed.Document = Lines(300);
                Assert.True(ed.FindNext("line 250", true));
                await Task.Delay(afterMs);
                double passing = s.VerticalOffset;
                int line = Math.Clamp((int)((passing + 200) / 21.5), 30, 230);
                Assert.True(ed.FindNext($"line {line:000}", true));
                await AssertCaretComesOnScreen(ed, $"line {line:000}, gone to as the view read {passing:0.0} on its way to line 250 in a document opened on the way (round {round})");
            });
        }
    }

    // ---- a view that something else is moving --------------------------------------------------------------------------
    //
    // The wheel, or a host that scrolls the editor's own scroller. An animated request of the host stands for both: the
    // scroller reports it as it does the wheel's (measured with a real one, 2026-12-27).

    // Has the view moved by something else, and returns while it is on its way: that long after it has begun, however slow
    // the machine is to draw. Where it is then.
    private static async Task<double> SomethingElseMovesTheView(ScrollViewer s, double to, int afterMs, bool sideways = false)
    {
        double At() => sideways ? s.HorizontalOffset : s.VerticalOffset;
        double from = At();
        for (int tries = 0; tries < 5; tries++)
        {
            s.ChangeView(sideways ? to : null, sideways ? null : to, null);
            for (int i = 0; i < 400 && At() == from; i++) await Task.Delay(5);
            await Task.Delay(afterMs);
            double at = At();
            if (at != from && Math.Abs(at - to) > 200) return at;
            await Task.Delay(600); // there already, or nearly: from the start again
            s.ChangeView(sideways ? from : null, sideways ? null : from, null, disableAnimation: true);
            s.UpdateLayout();
        }
        Assert.Fail($"setup: the view was never seen on its way from {from:0} to {to:0}");
        return 0;
    }

    // The document opened was shown from as far down as the movement still had to go.
    [Theory]
    [InlineData(0)]
    [InlineData(60)]
    [InlineData(120)]
    public void ADocumentOpenedWhileSomethingElseMovesTheView_IsShownFromItsTop(int afterMs)
    {
        Assert.SkipUnless(Animated, NotAnimated);
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 2000);
            var s = Scroller(ed);
            await SomethingElseMovesTheView(s, 3500, afterMs);

            ed.Document = Lines(300);
            await WaitForTheViewToRest(ed);
            Assert.True(Math.Abs(s.VerticalOffset) < 1, $"shown from {s.VerticalOffset:0.0}, not from its top");

            // And a move in it is shown as ever.
            ed.HandleKeyDown(Windows.System.VirtualKey.End, false, true, false);
            await AssertCaretComesOnScreen(ed, "the end of the document opened");
        });
    }

    // A caret sent into the passing view counted as on screen, and the view moved on without it.
    [Theory]
    [InlineData(3500, 0)]
    [InlineData(3500, 80)]
    [InlineData(500, 0)]
    [InlineData(500, 80)]
    public void ACaretMoveWhileSomethingElseMovesTheView_IsOnScreen(double to, int afterMs)
    {
        Assert.SkipUnless(Animated, NotAnimated);
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 2000);
            double passing = await SomethingElseMovesTheView(Scroller(ed), to, afterMs);
            int line = (int)((passing + (to > 2000 ? 60 : 300)) / 21.5); // in the view now, far from the view there

            Assert.True(ed.FindNext($"line {line:000}", true));
            await AssertCaretComesOnScreen(ed, $"line {line:000}, in the passing view");
        });
    }

    // More of the wheel on the way: it is the place the view goes to now that counts, not the one it was going to first.
    [Fact]
    public void ACaretMoveWhereTheViewWasBeingMovedBeforeItWasMovedOn_IsOnScreen()
    {
        Assert.SkipUnless(Animated, NotAnimated);
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 2000);
            var s = Scroller(ed);
            await SomethingElseMovesTheView(s, 3500, 40);
            s.ChangeView(null, 5400, null);
            for (int i = 0; i < 400 && s.VerticalOffset <= 3500; i++) await Task.Delay(5); // on the second way by then

            int line = (int)((s.VerticalOffset + 40) / 21.5); // in the view as it passes, and in the one at 3500
            Assert.True(ed.FindNext($"line {line:000}", true));
            await AssertCaretComesOnScreen(ed, $"line {line:000}, and the view moved on past it");
        });
    }

    // A caret scroll that something else takes over, before it has begun or on the way. The view was still held to be
    // going to the caret, for up to a second.
    [Theory]
    [InlineData("the same way, and not as far")]
    [InlineData("a jump")]
    [InlineData("a jump on the way")]
    [InlineData("back to where the caret was sent before")]
    public void ACaretMoveAfterItsScrollWasTakenOver_IsOnScreen(string how)
    {
        var ed = Shared.Value;
        int life = RichEditor.ScrollTargetLifeMs;
        UiThread.RunAsync(async () =>
        {
            try
            {
                await StartFrom(ed, 300, 2000);
                var s = Scroller(ed);
                RichEditor.ScrollTargetLifeMs = 60_000; // known from the scroller, and not by the time that has passed
                ed.FocusDocumentEnd();
                await Task.Yield(); // the request is out, and no frame has drawn
                switch (how)
                {
                    case "the same way, and not as far": s.ChangeView(null, 3000, null); break;
                    case "a jump": s.ChangeView(null, 3000, null, disableAnimation: true); break;
                    case "a jump on the way": await Task.Delay(150); s.ChangeView(null, 3000, null, disableAnimation: true); break;
                    default:
                        double end = WhereTheViewIsGoing(ed)!.Value;
                        await Task.Delay(60);
                        Assert.True(ed.FindNext("line 005", true)); // in place of that movement
                        await Task.Delay(100);
                        s.ChangeView(null, end, null);
                        break;
                }
                if (how != "a jump") await WaitForTheViewToRest(ed);
                else ed.UpdateLayout();
                Assert.False(CaretOnScreen(ed), "setup: the view was taken elsewhere");

                ed.HandleKeyDown(Windows.System.VirtualKey.Home, false, false, false);
                await AssertCaretComesOnScreen(ed, "where it was sent, once more");
            }
            finally { RichEditor.ScrollTargetLifeMs = life; }
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    public void ACaretMoveWhileSomethingElseMovesTheViewSideways_IsOnScreen(int afterMs)
    {
        Assert.SkipUnless(Animated, NotAnimated);
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            try
            {
                await StartOnAWidePage(ed, 3);
                double passing = await SomethingElseMovesTheView(Scroller(ed), 1000, afterMs, sideways: true);

                ed.HandleKeyDown(Windows.System.VirtualKey.Home, false, false, false);
                while (CaretAcrossWindow(ed).Left < 200) ed.HandleKeyDown(Windows.System.VirtualKey.Right, false, false, false);
                await AssertCaretComesOnScreenSideways(ed, $"well inside the view as it passed {passing:0}");
            }
            finally
            {
                ed.ViewMode = RichEditorViewMode.Continuous;
                ed.PageSize = RichEditorPageSize.Continuous;
                ed.PageMargin = PageSetup.DefaultMargin;
                ed.Zoom = 1;
            }
        });
    }

    // Into the view where it will be: the movement goes on, and nothing is asked for.
    [Fact]
    public void ACaretMoveToWhereTheViewIsBeingMoved_LetsItGoOn()
    {
        Assert.SkipUnless(Animated, NotAnimated);
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 1000);
            var s = Scroller(ed);
            await SomethingElseMovesTheView(s, 3500, 40);

            Assert.True(ed.FindNext("line 170", true));
            await WaitForTheViewToRest(ed);
            Assert.True(Math.Abs(s.VerticalOffset - 3500) < 1, $"the view went to {s.VerticalOffset:0.0}");
            Assert.True(CaretOnScreen(ed));
        });
    }

    // The scroller still read back the view the host had just left.
    [Theory]
    [InlineData(700)]
    [InlineData(5000)]
    public void ACaretMoveRightAfterTheHostJumped_IsOnScreen(double to)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 2000);
            Assert.True(ed.FindNext("line 099", true)); // the first look after opening is made by the layout anyway
            await Settle(ed);
            Scroller(ed).ChangeView(null, to, null, disableAnimation: true);
            Assert.True(ed.FindNext("line 100", true)); // in the view as it was
            await AssertCaretComesOnScreen(ed, "line 100, after the host's jump");
        });
    }

    // The other way round it is the host that has the last word: a caret and a scroll position put back together.
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void AHostThatScrollsAfterTheCaretMove_HasItsWay(bool jump, bool justOpened)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 2000);
            var s = Scroller(ed);
            if (!justOpened)
            {
                Assert.True(ed.FindNext("line 099", true));
                await Settle(ed);
            }
            Assert.True(ed.FindNext("line 100", true)); // in the view
            s.ChangeView(null, 700, null, disableAnimation: jump);
            await WaitForTheViewToRest(ed);
            Assert.True(Math.Abs(s.VerticalOffset - 700) < 1, $"the view is at {s.VerticalOffset:0.0}");
        });
    }

    // Content that shrinks under the view moves it as a jump does, and it is not the host that moved it.
    [Fact]
    public void ContentThatShrinksAfterTheCaretMove_DoesNotKeepTheCaretOffScreen()
    {
        var ed = Shared.Value;
        string text = string.Join("\n", Enumerable.Range(0, 200).Select(i => $"more {i:000}"));
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 100, 0);
            var s = Scroller(ed);
            Assert.True(ed.FindNext("line 020", true));
            ed.InsertText(text);
            ed.FocusDocumentEnd();
            await WaitForTheViewToRest(ed);
            double far = s.VerticalOffset;

            ed.Undo(); // back to line 020, far above where the view can stay
            ed.UpdateLayout(); // and the view is moved before the turn ends
            Assert.True(far > 5000 && s.VerticalOffset is > 1000 and < 2000, $"setup: the view was moved up from {far:0.0} to the new end, {s.VerticalOffset:0.0}");
            await AssertCaretComesOnScreen(ed, "the undo of a long insert");
        });
    }

    // A caret move inside the view moves nothing (the view is not brought anywhere "to be sure").
    [Fact]
    public void Control_ACaretMoveInsideTheView_LeavesItWhereItIs()
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 300, 2000);
            Assert.True(ed.FindNext("line 100", true)); // 2150: inside 2000..2400
            await Settle(ed);
            await Task.Delay(500);
            Assert.Equal(2000, Scroller(ed).VerticalOffset, 3);
            Assert.True(CaretOnScreen(ed));
        });
    }
    // ---- 4. sideways: a page wider than the window ----------------------------------------------------------------

    private static (double Left, double Right) CaretAcrossWindow(RichEditor ed)
    {
        var caret = T.GetField("_caret", NP)!.GetValue(ed)!;
        var cp = (System.Runtime.CompilerServices.ITuple)T.GetMethod("CaretToDocPoint", NP)!.Invoke(ed, new[] { caret })!;
        var v = (Point)T.GetMethod("DocToView", NP)!.Invoke(ed, new object[] { new Point((double)cp[0]!, (double)cp[1]!) })!;
        var canvas = (Microsoft.UI.Xaml.UIElement)T.GetField("_canvas", NP)!.GetValue(ed)!;
        double x = canvas.TransformToVisual(Scroller(ed)).TransformPoint(new Point(v.X, 0)).X;
        return (x, x + 2);
    }

    private static async Task AssertCaretComesOnScreenSideways(RichEditor ed, string what)
    {
        bool On() { var (l, r) = CaretAcrossWindow(ed); return l >= -0.5 && r <= Scroller(ed).ViewportWidth + 0.5; }
        await WaitForTheViewToRest(ed);
        ed.UpdateLayout();
        var (left, _) = CaretAcrossWindow(ed);
        var s = Scroller(ed);
        Assert.True(On(), $"{what}: the caret is at {left:0.0} of a window {s.ViewportWidth:0.0} wide (view at {s.HorizontalOffset:0.0} of {s.ScrollableWidth:0.0})");
    }

    // An A4 page at 300 % is 2,382 px wide in a 700 px window. Long lines of one length, the caret at the start.
    private static async Task StartOnAWidePage(RichEditor ed, double zoom, int lines = 1)
    {
        await StartFrom(ed, 2, 0);
        var doc = new FlowDocument();
        for (int i = 0; i < lines; i++)
            doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = string.Concat(Enumerable.Repeat("wide ", 12)).TrimEnd() } } });
        ed.PageSize = RichEditorPageSize.A4;
        ed.ViewMode = RichEditorViewMode.Page;
        ed.Document = doc;
        ed.Zoom = zoom;
        await Settle(ed);
        ed.FocusEditor();
        ed.HandleKeyDown(Windows.System.VirtualKey.Home, false, true, false);
        await Settle(ed);
        await Task.Delay(400);
        Scroller(ed).ChangeView(0, 0, null, disableAnimation: true);
        await Settle(ed);
        Assert.Equal(0, Scroller(ed).HorizontalOffset, 3); // setup: the view at the left
    }

    // 0: in the same turn. Later: while the first is on its way, when the start of the line is still inside the view
    // the scroller reads back.
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(40)]
    [InlineData(150)]
    public void ASecondMoveSideways_IsTheOneShown(int afterMs)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            try
            {
                await StartOnAWidePage(ed, 3);
                var s = Scroller(ed);
                Assert.True(s.ScrollableWidth > 1000, $"setup: the page is wider than the window, {s.ScrollableWidth:0.0}");

                // Control: the end of the line is off to the right, and going there moves the view.
                ed.HandleKeyDown(Windows.System.VirtualKey.End, false, false, false);
                await AssertCaretComesOnScreenSideways(ed, "setup: End");
                Assert.True(s.HorizontalOffset > 100, $"setup: End moved the view sideways, {s.HorizontalOffset:0.0}");
                ed.HandleKeyDown(Windows.System.VirtualKey.Home, false, false, false);
                await AssertCaretComesOnScreenSideways(ed, "setup: Home");

                // The view at the left edge and the caret ten letters into the line: well inside the window, and for
                // the first part of the way to the end of the line still inside the view the scroller reads back.
                void TenLettersIn()
                {
                    ed.HandleKeyDown(Windows.System.VirtualKey.Home, false, false, false);
                    for (int i = 0; i < 10; i++) ed.HandleKeyDown(Windows.System.VirtualKey.Right, false, false, false);
                }
                s.ChangeView(0, null, null, disableAnimation: true);
                await Settle(ed);
                TenLettersIn();
                await Settle(ed);
                await Task.Delay(500);
                var (at, _) = CaretAcrossWindow(ed);
                Assert.True(s.HorizontalOffset < 1 && at > 150 && at < 600, $"setup: the view at the left ({s.HorizontalOffset:0.0}), the caret well inside it ({at:0.0})");

                ed.HandleKeyDown(Windows.System.VirtualKey.End, false, false, false);
                if (afterMs > 0) await Task.Delay(afterMs);
                double passing = s.HorizontalOffset;
                TenLettersIn();
                await AssertCaretComesOnScreenSideways(ed, $"End and, {afterMs} ms later (the view passing {passing:0.0}), back ten letters into the line");
            }
            finally { ed.ViewMode = RichEditorViewMode.Continuous; ed.PageSize = RichEditorPageSize.Continuous; ed.Zoom = 1; }
        });
    }

    // The second move is along the other axis only, and its request must not drop where the first was taking the view:
    // a request that leaves an axis out does not always keep that axis of the one it replaces (the scroller alone, with
    // the same two requests, lost the first every time). 0: in the same turn, where one look sees both. Later: while
    // the first is on its way. Sideways and then down, or down and then sideways.
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 30)]
    [InlineData(false, 150)]
    [InlineData(true, 30)]
    [InlineData(true, 150)]
    public void ASecondMoveAlongTheOtherAxis_KeepsTheFirst(bool downFirst, int afterMs)
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            try
            {
                await StartOnAWidePage(ed, 3, lines: 30);
                var s = Scroller(ed);
                Assert.True(s.ScrollableWidth > 1000 && s.ScrollableHeight > 1000,
                    $"setup: the page is wider and taller than the window, {s.ScrollableWidth:0.0} x {s.ScrollableHeight:0.0}");

                string what = downFirst ? $"down the left edge and, {afterMs} ms later, End" : $"End and, {afterMs} ms later, Ctrl+End";
                if (downFirst)
                    for (int i = 0; i < 29; i++) ed.HandleKeyDown(Windows.System.VirtualKey.Down, false, false, false); // one turn: one request, down only
                else ed.HandleKeyDown(Windows.System.VirtualKey.End, false, false, false); // sideways, to the end of the first line
                if (afterMs > 0) await Task.Delay(afterMs);
                if (downFirst) ed.HandleKeyDown(Windows.System.VirtualKey.End, false, false, false); // sideways only, on the last line
                else ed.HandleKeyDown(Windows.System.VirtualKey.End, false, true, false);            // down, to the end of the last: as far right
                await AssertCaretComesOnScreenSideways(ed, what + ": sideways");
                await AssertCaretComesOnScreen(ed, what);
                Assert.True(s.HorizontalOffset > 100 && s.VerticalOffset > 100, $"the view moved both ways, {s.HorizontalOffset:0.0} x {s.VerticalOffset:0.0}");
            }
            finally { ed.ViewMode = RichEditorViewMode.Continuous; ed.PageSize = RichEditorPageSize.Continuous; ed.Zoom = 1; }
        });
    }

    // The page grows sideways with the zoom, and the scroller knows the old width until its next layout: with nothing to
    // scroll sideways by its count, the caret's sideways scroll was not even tried.
    [Fact]
    public void AMoveRightAfterZoomingIn_FollowsTheCaretSideways()
    {
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            try
            {
                await StartOnAWidePage(ed, 0.5);
                var s = Scroller(ed);
                Assert.True(s.ScrollableWidth < 1, $"setup: at 50 % the page fits the window, {s.ScrollableWidth:0.0}");

                ed.Zoom = 3;
                ed.HandleKeyDown(Windows.System.VirtualKey.End, false, false, false); // the same turn
                await AssertCaretComesOnScreenSideways(ed, "End right after zooming to 300 %");
                Assert.True(s.HorizontalOffset > 100, $"the view moved sideways, {s.HorizontalOffset:0.0}");
            }
            finally { ed.ViewMode = RichEditorViewMode.Continuous; ed.PageSize = RichEditorPageSize.Continuous; ed.Zoom = 1; }
        });
    }

    // ---- undo and redo (they bring the changed place into view since #121) ----------------------------------------

    // A redo that puts a long insert back: the content has just grown, as in a paste, and its end is where the caret
    // goes.
    [Fact]
    public void ARedoThatGrowsTheDocument_ShowsItsCaret()
    {
        var ed = Shared.Value;
        string text = string.Join("\n", Enumerable.Range(0, 151).Select(i => $"more {i:000}"));
        UiThread.RunAsync(async () =>
        {
            await StartFrom(ed, 150, 0);
            ed.FocusDocumentEnd();
            await AssertCaretComesOnScreen(ed, "setup: at the end");
            var s = Scroller(ed);
            double before = s.ScrollableHeight;
            ed.InsertText(text);
            await AssertCaretComesOnScreen(ed, "setup: the insert");
            Assert.True(s.ScrollableHeight > before + 2000, $"setup: the document grew, {before:0.0} -> {s.ScrollableHeight:0.0}");

            ed.Undo();
            await AssertCaretComesOnScreen(ed, "the undo of a long insert");
            Assert.True(s.ScrollableHeight < before + 50, $"setup: the undo took the insert out, {s.ScrollableHeight:0.0}");

            ed.Redo();
            await AssertCaretComesOnScreen(ed, "the redo of a long insert");
            Assert.True(s.ScrollableHeight > before + 2000, $"setup: the redo put it back, {s.ScrollableHeight:0.0}");
        });
    }
}
