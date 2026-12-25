using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Saves what was on the clipboard before the UI tests and puts it back after them.
/// <para>These tests drive the REAL system clipboard, because that is the thing under test — the copy
/// path builds a <c>DataPackage</c> and hands it to Windows, and the paste path reads back whatever
/// Windows returns, including its own normalizations (LF becomes CRLF, which the internal-snapshot guard
/// depends on). A fake would test the fake.</para>
/// <para>Through Win32, every format held in memory: the first WinRT read on a new thread found the clipboard empty, so
/// nothing was ever put back (2026-12-25). A bitmap handle or metafile is left out; Windows makes the bitmap from the DIB.</para></summary>
public sealed class ClipboardGuard : IDisposable
{
    private readonly List<(uint Format, byte[] Data)> _saved = new();

    public ClipboardGuard() => WithClipboard(() =>
    {
        for (uint f = EnumClipboardFormats(0); f != 0; f = EnumClipboardFormats(f))
        {
            if (f is 2 or 3 or 9 or 14 or (>= 0x80 and < 0xC000)) continue; // GDI handles, owner-drawn and private formats
            if (GetClipboardData(f) is not (not 0 and var h) || GlobalLock(h) is not (not 0 and var at)) continue;
            var data = new byte[(int)GlobalSize(h)];
            Marshal.Copy(at, data, 0, data.Length);
            GlobalUnlock(h);
            _saved.Add((f, data));
        }
    });

    public void Dispose() => WithClipboard(() =>
    {
        EmptyClipboard();
        foreach (var (format, data) in _saved)
        {
            nint h = GlobalAlloc(2, (nuint)Math.Max(1, data.Length)); // GMEM_MOVEABLE; the clipboard owns it from here
            Marshal.Copy(data, 0, GlobalLock(h), data.Length);
            GlobalUnlock(h);
            SetClipboardData(format, h);
        }
    });

    private static void WithClipboard(Action body)
    {
        nint owner = CreateWindowExW(0, "STATIC", null, 0, 0, 0, 0, 0, -3, 0, 0, 0); // message-only: without an owner nothing can be set
        for (int i = 0; i < 40; i++, Thread.Sleep(50)) // another program may have it open
        {
            if (!OpenClipboard(owner)) continue;
            try { body(); } finally { CloseClipboard(); }
            break;
        }
        DestroyWindow(owner);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(uint ex, string cls, string? name, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint h);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern uint EnumClipboardFormats(uint after);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint data);
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint h);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint h);
}

/// <summary>The clipboard path: what a copy actually puts on the system clipboard, and which flavour a
/// paste picks up. Interoperability with Word and HWP rides entirely on this and had no automated
/// coverage — the RTF flavour exists because without it a copied table pastes into HWP as plain text,
/// and that was found by a person trying it.</summary>
[Collection(UiTests.Collection)]
public class ControlClipboardTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    // Build the document FIRST and assign it: the Document setter is what wires Parent on every block.
    // Adding to Document.Blocks by hand leaves Parent null, and InsertDocumentAtCaret then silently takes
    // its plain-text fallback — a paste that does nothing, looking exactly like a product defect.
    private static RichEditor NewEditor(params Block[] blocks)
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph());
        foreach (var b in blocks) doc.Blocks.Add(b);
        var ed = new RichEditor { Document = doc };
        var first = (Paragraph)ed.Document!.Blocks.First(b => b is Paragraph);
        T.GetField("_caret", NP)!.SetValue(ed, new TextPointer(first, 0));
        return ed;
    }

    private static TableBlock Table2x2()
    {
        var tb = new TableBlock(2, 2);
        foreach (var (r, c, cell) in tb.LogicalCells())
            ((Run)cell.Para.Inlines[0]).Text = $"c{r}{c}";
        return tb;
    }

    // The Windows clipboard is a lock-based resource SHARED WITH OTHER PROCESSES — clipboard history and
    // sync are on by default — so any single call can fail with a COMException or lose a race, and no
    // amount of waiting on one attempt fixes that. The whole copy is retried, not just the read.
    private static void CopyBlock(RichEditor ed, Block block, string expect = "c00")
    {
        Exception? last = null;
        for (int attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                UiThread.RunAsync(() => (Task)T.GetMethod("CopyBlockToClipboard", NP)!.Invoke(ed, new object?[] { block })!);
                Settle(expect);
                return;
            }
            catch (Exception ex) { last = ex; System.Threading.Thread.Sleep(100); }
        }
        throw new InvalidOperationException(
            $"the clipboard could not be written and read back in 6 attempts (expected '{expect}')", last);
    }

    // Every read goes through here for the same reason.
    private static TResult Read<TResult>(Func<DataPackageView, TResult> read)
    {
        Exception? last = null;
        for (int attempt = 0; attempt < 20; attempt++)
        {
            try { return UiThread.Run(() => read(Clipboard.GetContent())); }
            catch (Exception ex) { last = ex; System.Threading.Thread.Sleep(50); }
        }
        throw new InvalidOperationException("the clipboard could not be read in 20 attempts", last);
    }

    // Clipboard.SetContent hands the data to Windows and returns; a read that follows immediately can
    // still see the PREVIOUS contents. Flush() commits it (that is what makes copied data outlive the
    // owning process), and the retry covers the moment in between.
    //
    // It waits for the text WE just copied, not merely for "some text": the previous test left text
    // behind, so a presence check returns instantly while the new content is still in flight. That
    // narrowed the failures from two runs in six to one in eight and no further — the remaining one was
    // this exact hole. It is a race in the test, not in the copy path; a real user is slower than this.
    private static void Settle(string expect)
    {
        UiThread.Run(() => { try { Clipboard.Flush(); } catch { /* nothing to flush */ } });

        for (int attempt = 0; attempt < 60; attempt++)
        {
            if (UiThread.Run(() =>
            {
                try
                {
                    var view = Clipboard.GetContent();
                    // All three flavours, not just the text: they do not necessarily become visible in
                    // the same instant, and a check that stops at the text let the RTF/HTML assertions
                    // race it. If a flavour were genuinely missing the wait below times out, which still
                    // fails the test — with a worse message than the assertion would have given, but
                    // never with a false pass.
                    return view.Contains(StandardDataFormats.Text)
                        && view.Contains(StandardDataFormats.Rtf)
                        && view.Contains(StandardDataFormats.Html)
                        && view.GetTextAsync().AsTask().GetAwaiter().GetResult().Contains(expect, StringComparison.Ordinal);
                }
                catch { return false; }
            }))
                return;
            System.Threading.Thread.Sleep(25);
        }
        throw new TimeoutException($"the clipboard never came to hold the copied text ('{expect}')");
    }

    private static string Flat(RichEditor ed)
        => string.Join(" ", ed.GetPlainText().Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries));

    // ---- what a copy puts on the clipboard -----------------------------------------------------------

    // The RTF flavour is not decoration. HWP (and Word) import table structure from RTF far more reliably
    // than from HTML, and without it a copied table arrives there as plain text — which is how its
    // absence was originally noticed, by hand.
    [Fact]
    public void CopyingATable_PutsText_Html_AndRtf_OnTheClipboard()
    {
        var table = Table2x2();
        RichEditor ed = UiThread.Run(() => NewEditor(table));
        CopyBlock(ed, table);

        var (hasText, hasHtml, hasRtf) = Read(v => (
            v.Contains(StandardDataFormats.Text),
            v.Contains(StandardDataFormats.Html),
            v.Contains(StandardDataFormats.Rtf)));
        Assert.True(hasText, "no plain text flavour");
        Assert.True(hasHtml, "no CF_HTML flavour");
        Assert.True(hasRtf, "no RTF flavour — HWP/Word would get plain text");

        // Tab-separated, so Excel and Notepad get something meaningful.
        Assert.Contains("c00\tc01", Read(v => v.GetTextAsync().AsTask().GetAwaiter().GetResult()));

        // A real RTF table, not just its text.
        Assert.Contains(@"\trowd", Read(v => v.GetRtfAsync().AsTask().GetAwaiter().GetResult()));

        Assert.Contains("<table", Read(v => HtmlFormatHelper.GetStaticFragment(
            v.GetHtmlFormatAsync().AsTask().GetAwaiter().GetResult())));
    }

    // Plain text goes out with the platform newline. LF-only shows as ONE line in Notepad and native text
    // boxes — and the internal-snapshot guard compares what Windows hands back, which is CRLF, so getting
    // this wrong silently costs the high-fidelity in-app paste as well.
    [Fact]
    public void CopiedPlainText_UsesPlatformNewlines()
    {
        var table = Table2x2();
        RichEditor ed = UiThread.Run(() => NewEditor(table));
        CopyBlock(ed, table);

        string text = Read(v => v.GetTextAsync().AsTask().GetAwaiter().GetResult());

        Assert.Contains("\r\n", text);
        Assert.DoesNotContain("\n\n", text.Replace("\r\n", "\n\n").Replace("\n\n", "\r\n")); // no bare LF left
    }

    // ---- what a paste picks up ------------------------------------------------------------------------

    // Into a DIFFERENT editor there is no internal snapshot, so this exercises the external path — the
    // same one Word and HWP content takes.
    [Fact]
    public void PastingIntoAnotherEditor_RebuildsTheTable_FromTheExternalFlavours()
    {
        var table = Table2x2();
        RichEditor source = UiThread.Run(() => NewEditor(table));
        CopyBlock(source, table);

        RichEditor target = UiThread.Run(() => NewEditor());
        UiThread.RunAsync(() => target.PasteAsync());

        UiThread.Run(() =>
        {
            Assert.Single(target.Document!.Blocks.OfType<TableBlock>());
            Assert.Equal("c00 c01 c10 c11", Flat(target));
        });
    }

    // A block table pasted with the caret in a table cell nests in THAT cell — cells are recursive
    // containers (rule #4) — not after the outer table. Both paste paths: the internal snapshot (same
    // editor) and the external flavours (another editor, the Word/HWP route).
    [Fact]
    public void PastingATable_IntoACell_NestsItThere_InternalSnapshot()
        => AssertPasteNestsInCell(sameEditor: true);

    [Fact]
    public void PastingATable_IntoACell_NestsItThere_ExternalFlavours()
        => AssertPasteNestsInCell(sameEditor: false);

    private static void AssertPasteNestsInCell(bool sameEditor)
    {
        var copied = Table2x2();
        RichEditor source = UiThread.Run(() => NewEditor(copied));
        CopyBlock(source, copied);

        var outer = Table2x2();
        RichEditor target = sameEditor ? source : UiThread.Run(() => NewEditor(outer));
        UiThread.Run(() =>
        {
            if (sameEditor)
            {
                // The document becomes [p, copied, p]; paste into the copied table's own cell.
                outer = target.Document!.Blocks.OfType<TableBlock>().Single();
            }
            T.GetField("_caret", NP)!.SetValue(target, new TextPointer(outer.Cells[1][1].Para, 3)); // after "c11"
        });
        int topTablesBefore = UiThread.Run(() => target.Document!.Blocks.OfType<TableBlock>().Count());

        UiThread.RunAsync(() => target.PasteAsync());

        UiThread.Run(() =>
        {
            Assert.Equal(topTablesBefore, target.Document!.Blocks.OfType<TableBlock>().Count());
            var nested = Assert.Single(outer.Cells[1][1].Blocks.OfType<TableBlock>());
            Assert.Equal((2, 2), (nested.Rows, nested.Columns));
            Assert.Same(outer.Cells[1][1], nested.Parent);
        });
    }

    // Into the SAME editor the internal rich snapshot wins, which is the loss-free path.
    [Fact]
    public void PastingIntoTheSameEditor_UsesTheInternalSnapshot()
    {
        var table = Table2x2();
        RichEditor ed = UiThread.Run(() => NewEditor(table));
        CopyBlock(ed, table);

        UiThread.Run(() => Assert.NotNull(T.GetField("_internalClipboardDoc", NP)!.GetValue(ed)));
        UiThread.RunAsync(() => ed.PasteAsync());

        UiThread.Run(() =>
        {
            // The original table plus the pasted one.
            Assert.Equal(2, ed.Document!.Blocks.OfType<TableBlock>().Count());
            Assert.Equal("c00 c01 c10 c11 c00 c01 c10 c11", Flat(ed));
        });
    }

    // Ctrl+Shift+V. Every rich flavour is skipped even though all three are sitting on the clipboard.
    [Fact]
    public void PasteAsPlainText_SkipsEveryRichFlavour()
    {
        var table = Table2x2();
        RichEditor source = UiThread.Run(() => NewEditor(table));
        CopyBlock(source, table);

        RichEditor target = UiThread.Run(() => NewEditor());
        UiThread.RunAsync(() => target.PasteAsync(plainOnly: true));

        UiThread.Run(() =>
        {
            Assert.Empty(target.Document!.Blocks.OfType<TableBlock>());
            Assert.Contains("c00", Flat(target));   // the text still arrives
        });
    }

    // A copy of an image clears the internal snapshot: leaving it would let the PREVIOUS text copy hijack
    // the next paste, because the snapshot is chosen on a text match the image copy never invalidates.
    [Fact]
    public void CopyingAnImage_ClearsTheStaleInternalSnapshot()
    {
        byte[] png = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAFElEQVR4nGP8//8/AzJgYkAD5AsAAP//A+8DTgn2rL0AAAAASUVORK5CYII=");

        var table = Table2x2();
        RichEditor ed = UiThread.Run(() => NewEditor(table));
        CopyBlock(ed, table);
        UiThread.Run(() => Assert.NotNull(T.GetField("_internalClipboardDoc", NP)!.GetValue(ed)));

        UiThread.RunAsync(() => ed.CopyImageToClipboardAsync(png, null, false, 32, 32));

        UiThread.Run(() => Assert.Null(T.GetField("_internalClipboardDoc", NP)!.GetValue(ed)));
    }

    // ---- TSV detection (pure, no clipboard) -----------------------------------------------------------

    // The rule: every non-empty line must contain a tab, AND at least one line must have two or more
    // non-empty cells. The second half is what keeps tab-INDENTED prose from becoming a table — one cell
    // per line, however many lines. A single row of two cells is a legitimate 1x2 grid and does count.
    [Theory]
    [InlineData("a\tb\nc\td", true)]
    [InlineData("a\tb\tc\nd\te\tf", true)]
    [InlineData("one line\twith a tab", true)]        // 1x2 is still a grid
    [InlineData("a\tb\n\nc\td", true)]                // blank lines are skipped, not disqualifying
    [InlineData("just some prose", false)]            // no tab at all
    [InlineData("\tindented\n\tprose", false)]        // tab-indented prose: one cell per line
    [InlineData("a\tb\nno tab here", false)]          // one line without a tab disqualifies the lot
    [InlineData("", false)]
    public void LooksTabular_RecognizesSpreadsheetText(string text, bool expected)
        => Assert.Equal(expected, RichEditor.LooksTabular(text));
}
