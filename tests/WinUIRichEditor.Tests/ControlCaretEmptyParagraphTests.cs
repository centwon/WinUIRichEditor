using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.UI.Text;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Issue #92: the caret on an EMPTY paragraph must sit where it will sit once a character is typed.</summary>
[Collection(UiTests.Collection)]
public class ControlCaretEmptyParagraphTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private readonly ITestOutputHelper _out;
    public ControlCaretEmptyParagraphTests(ITestOutputHelper o) => _out = o;

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { Document = new FlowDocument(), PageSize = RichEditorPageSize.Continuous });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    // Under Native AOT CanvasTextLayout.LineMetrics throws and the caret runs on LineMetricsFromRegions; the
    // latch that path sets is set by hand so both paths are checked (as in ControlCaretTests).
    private static readonly FieldInfo FallbackLatch =
        typeof(RichEditor).GetField("_lineMetricsUnsupported", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static void OnPath(bool aotFallback, Action body)
    {
        FallbackLatch.SetValue(null, aotFallback);
        try { body(); }
        finally { FallbackLatch.SetValue(null, false); }
    }

    private static Paragraph Para(int heading, string text, double size, bool bold)
    {
        var p = new Paragraph { HeadingLevel = heading };
        var r = new Run { Text = text };
        if (size > 0) r.FontSize = size;
        if (bold) r.FontWeight = FontWeights.Bold;
        p.Inlines.Add(r);
        return p;
    }

    // (caret top, caret height) of a lone paragraph at the given offset, relative to the paragraph's top.
    private static (double top, double h) Caret(RichEditor ed, Paragraph p, int offset)
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(p);
        ed.Document = doc;
        typeof(RichEditor).GetMethod("RelayoutToViewport", NP)!.Invoke(ed, null);
        var box = typeof(RichEditor).GetMethod("CaretToDocPoint", NP)!.Invoke(ed, new object[] { new TextPointer(p, offset) })!;
        var ty = box.GetType();
        double F(string n) => (double)ty.GetField(n)!.GetValue(box)!;
        return (F("Item2"), F("Item3"));
    }

    [Theory]
    [InlineData(0, 0.0, false)]  // body text, unstyled
    [InlineData(1, 0.0, true)]   // H1, unstyled run (heading preset size)
    [InlineData(1, 26.0, true)]  // H1, explicit size (the issue's repro)
    [InlineData(0, 26.0, true)]  // body paragraph, explicit large bold run
    [InlineData(0, 28.0, false)]
    public void TheCaretOnAnEmptyParagraph_SitsWhereItWillOnceTextIsTyped(int heading, double size, bool bold)
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            foreach (bool aot in new[] { false, true }) OnPath(aot, () => {
            var empty = Caret(ed, Para(heading, "", size, bold), 0);
            var typed = Caret(ed, Para(heading, "s", size, bold), 1);
            _out.WriteLine($"[aot={aot}] H{heading} {size}pt: empty top {empty.top:0.0} h {empty.h:0.0} | typed top {typed.top:0.0} h {typed.h:0.0}");
            Assert.True(Math.Abs(empty.top - typed.top) < 1.0,
                $"[aot={aot}] H{heading} {size}pt: empty caret top {empty.top:0.0}, after typing {typed.top:0.0}");
            Assert.True(Math.Abs(empty.h - typed.h) < 1.0,
                $"[aot={aot}] H{heading} {size}pt: empty caret height {empty.h:0.0}, after typing {typed.h:0.0}");
            });
        });
    }

    // The other glyph-less line: the fresh line after a soft break (Shift+Enter) at a paragraph's end.
    [Theory]
    [InlineData(0, 0.0)]
    [InlineData(1, 0.0)]
    [InlineData(0, 26.0)]
    public void TheCaretOnTheFreshLineAfterASoftBreak_SitsWhereItWillOnceTextIsTyped(int heading, double size)
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            foreach (bool aot in new[] { false, true }) OnPath(aot, () => {
            var fresh = Caret(ed, Para(heading, "s\n", size, false), 2);
            var typed = Caret(ed, Para(heading, "s\ns", size, false), 3);
            _out.WriteLine($"[aot={aot}] H{heading} {size}pt fresh line: top {fresh.top:0.0} h {fresh.h:0.0} | typed top {typed.top:0.0} h {typed.h:0.0}");
            Assert.True(Math.Abs(fresh.top - typed.top) < 1.0,
                $"[aot={aot}] H{heading} {size}pt: caret top on the fresh line {fresh.top:0.0}, after typing {typed.top:0.0}");
            Assert.True(Math.Abs(fresh.h - typed.h) < 1.0,
                $"[aot={aot}] H{heading} {size}pt: caret height on the fresh line {fresh.h:0.0}, after typing {typed.h:0.0}");
            });
        });
    }

    // The second half of #92: a composition replaces its composed text on every update (delete the range,
    // insert the new text — OnImeTextUpdating's two calls, driven here because CoreTextTextUpdatingEventArgs
    // has no public constructor). Deleting the paragraph's only text used to refill it with a plain Run, so
    // the next update — and the commit — wrote plain 10pt text into a bold 26pt line.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ACompositionInAnEmptyFormattedParagraph_KeepsTheFormatThroughEveryUpdate(int heading)
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            var p = Para(heading, "", 26, bold: true);
            var doc = new FlowDocument();
            doc.Blocks.Add(p);
            ed.Document = doc;
            var del = typeof(RichEditor).GetMethod("DeleteLocalText", NP)!;
            var ins = typeof(RichEditor).GetMethod("TryInsertTextCore", NP)!;
            foreach (var (s, e, text) in new[] { (0, 0, "n"), (0, 1, "ni"), (0, 2, "你") })
            {
                if (e > s) del.Invoke(ed, new object[] { p, s, e - s });
                ins.Invoke(ed, new object[] { p, text, s });
                var runs = p.Inlines.OfType<Run>().Where(r => !string.IsNullOrEmpty(r.Text)).ToList();
                Assert.All(runs, r =>
                {
                    Assert.True(r.FontWeight.Weight >= 600, $"after \"{text}\": '{r.Text}' is weight {r.FontWeight.Weight}");
                    Assert.Equal(26, r.FontSize);
                });
            }
        });
    }

    // The same rule from the model: deleting all of a paragraph's text leaves an empty run in its format.
    [Fact]
    public void DeletingAllOfAParagraphsText_LeavesAnEmptyRunInItsFormat()
    {
        var p = new Paragraph();
        p.Inlines.Add(new Run { Text = "bold", FontSize = 26, FontWeight = FontWeights.Bold, NavigateUri = "https://example.com" });
        var doc = new FlowDocument();
        doc.Blocks.Add(p);
        new TextRange(new TextPointer(p, 0), new TextPointer(p, 4)).Delete();
        var r = Assert.IsType<Run>(Assert.Single(p.Inlines));
        Assert.Equal("", r.Text);
        Assert.Equal(26, r.FontSize);
        Assert.True(r.FontWeight.Weight >= 600);
        Assert.Null(r.NavigateUri);
    }

    // The empty paragraph's LINE follows its run too — otherwise the paragraph grows on the first keystroke
    // and everything below it moves.
    [Theory]
    [InlineData(0, 26.0)]
    [InlineData(1, 26.0)]
    public void AnEmptyParagraphWithASizedRun_IsAsTallAsItWillBeOnceTextIsTyped(int heading, double size)
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            double H(Paragraph p)
            {
                var doc = new FlowDocument();
                doc.Blocks.Add(p);
                ed.Document = doc;
                typeof(RichEditor).GetMethod("RelayoutToViewport", NP)!.Invoke(ed, null);
                var box = typeof(RichEditor).GetMethod("CaretToDocPoint", NP)!.Invoke(ed, new object[] { new TextPointer(p, 0) })!;
                var ty = box.GetType();
                return (double)ty.GetField("Item5")!.GetValue(box)! - (double)ty.GetField("Item4")!.GetValue(box)!;
            }
            double empty = H(Para(heading, "", size, false)), typed = H(Para(heading, "s", size, false));
            Assert.True(Math.Abs(empty - typed) < 1.0, $"H{heading} {size}pt: empty line box {empty:0.0}, after typing {typed:0.0}");
        });
    }
}
