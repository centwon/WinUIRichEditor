using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The two defects the upstream peer's height oracle found (AvaloniaRichEditor PR #58, 2026-09-30: an edited
/// editor must measure what a fresh editor measures for the same document), measured here.</summary>
[Collection(UiTests.Collection)]
public class LayoutCacheBackportTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    // NaN and 1.5 differ only in a double's top bits, and FNV's xor-multiply carries a difference only upward, so
    // two such changes in one edit could cancel in the signature and the cached layout and height were kept.
    [Fact]
    public void TwoWideChangesInOneEdit_NeverCancelInTheSignature()
    {
        var sig = T.GetMethod("ParagraphSig", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var cancelled = new List<string>();
        UiThread.Run(() =>
        {
            var ed = new RichEditor();
            var tb = new TableBlock(1, 1);
            var cell = tb.Cells[0][0].Para;
            cell.Inlines.Add(new Run { Text = "cell" });
            var host = new Paragraph { Inlines = { new Run { Text = "ab" }, new InlineTable { Table = tb }, new Run { Text = "cdef" } } };
            foreach (var v in new[] { 1.0, 1.5, 2.0, 2.5, 3.0, 1.6, 0.8 })
                foreach (var heading in new[] { 0, 1, 2, 3 })
                {
                    host.HeadingLevel = heading;
                    host.LineSpacing = cell.LineSpacing = double.NaN;
                    long before = (long)sig.Invoke(ed, [host])!;
                    host.LineSpacing = cell.LineSpacing = v;
                    if ((long)sig.Invoke(ed, [host])! == before) cancelled.Add($"{v}/h{heading}");
                }
        });
        Assert.Empty(cancelled);
    }

    // Bullets take a gutter from the wrap width, so toggling a list changes the height. Oracle: a fresh editor
    // measuring the same document.
    [Fact]
    public void TogglingAList_ChangesTheMeasuredHeight_ToWhatAFreshEditorMeasures()
    {
        static FlowDocument Doc(int words, ListKind list = ListKind.None)
            => new() { Blocks = { new Paragraph { ListType = list, Inlines = { new Run { Text = string.Concat(Enumerable.Range(0, words).Select(i => new string('n', 1 + i * 5 % 11) + " ")) } } } } };
        static double Height(RichEditor ed)
        {
            T.GetMethod("RelayoutToViewport", NP)!.Invoke(ed, null);
            return (double)T.GetField("_measuredHeight", NP)!.GetValue(ed)!;
        }

        // Continuous view wraps to the viewport, which differs by machine (1,264 here, narrower on CI): whether a
        // gutter adds a line at a given length is a coincidence of that width. So first find a length where it does.
        // The words differ in length: with one word repeated, every line leaves the same space at its end, and at some
        // widths (1,424) the gutter fits in it, so no length ever adds a line.
        var ed = UiThread.Run(() => new RichEditor { PageSize = RichEditorPageSize.Continuous });
        UiThread.Host(ed);
        var fresh = UiThread.Run(() => new RichEditor { PageSize = RichEditorPageSize.Continuous });
        UiThread.Host(fresh);
        UiThread.Run(() =>
        {
            int words = Enumerable.Range(1, 400).FirstOrDefault(n =>
            {
                fresh.Document = Doc(n); double p = Height(fresh);
                fresh.Document = Doc(n, ListKind.Bullet); return Height(fresh) > p;
            });
            Assert.True(words > 0, "no length up to 400 words where a bullet's gutter adds a line");
            ed.Document = Doc(words);

            double plain = Height(ed);
            ed.SelectAll();
            ed.ToggleBullet();
            double bulleted = (double)T.GetField("_measuredHeight", NP)!.GetValue(ed)!;
            Assert.True(bulleted > plain, $"height {plain} -> {bulleted}: the gutter narrowed the lines, so there are more of them");

            fresh.Document = Doc(words, ListKind.Bullet);
            Assert.Equal(Height(fresh), bulleted, 2);

            ed.ToggleBullet();
            Assert.Equal(plain, (double)T.GetField("_measuredHeight", NP)!.GetValue(ed)!, 2);
        });
    }
}
