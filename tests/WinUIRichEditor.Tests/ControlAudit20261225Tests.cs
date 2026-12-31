using System;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Automation.Text;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics.Printing;
using Windows.UI;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>The file-by-file audit of 2026-12-25, controls half: links, pictures, UI Automation, the toolbar, the view and
/// pasting. Every test here failed on the code before it, except the ones marked "Control".</summary>
[Collection(UiTests.Collection)]
public class ControlAudit20261225Tests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { PageSize = RichEditorPageSize.Continuous, Width = 800, Height = 600 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static void Hosted(FlowDocument doc, Action<RichEditor> body)
    {
        var ed = Shared.Value;
        UiThread.Run(() => { ed.Document = doc; ed.UpdateLayout(); Call(ed, "RelayoutToViewport"); body(ed); });
    }

    // Opens a document and waits until it is what stands on the screen. Opened while the caret scroll of the test before is
    // on its way (0.4 s), it slides down to its top from where that one was: the scroller says 0 from the start, and what is
    // at a point is what the slide shows there. A frame is drawn long before the slide ends, so it is the content's own
    // place that tells.
    private static void HostedAtTheTop(FlowDocument doc)
    {
        Hosted(doc, _ => { });
        Assert.True(SpinWait.SpinUntil(() => UiThread.Run(() => StandsAtTheTop(Shared.Value)), 10_000), "the view never came to the top");
    }
    private static bool StandsAtTheTop(RichEditor ed)
    {
        var canvas = (FrameworkElement)Field(ed, "_canvas")!;
        return canvas.TransformToVisual(ed).TransformPoint(default).Y == canvas.Margin.Top;
    }

    private static object? Call(object o, string name, params object?[] args)
    {
        try { return o.GetType().GetMethods(NP).Single(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(o, args); }
        catch (TargetInvocationException e) when (e.InnerException != null) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }
    private static object? Field(object o, string f) => o.GetType().GetField(f, NP)!.GetValue(o);
    private static void Set(object o, string f, object? v) => o.GetType().GetField(f, NP)!.SetValue(o, v);
    private static void Select(RichEditor ed, Paragraph a, int from, int to)
    {
        Set(ed, "_selStart", new TextPointer(a, from));
        Set(ed, "_selEnd", new TextPointer(a, to));
        Set(ed, "_caret", new TextPointer(a, to));
    }

    private static string Text(Paragraph p) => string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : "#"));
    private static Paragraph P(params Run[] runs) { var p = new Paragraph(); foreach (var r in runs) p.Inlines.Add(r); return p; }
    private static Paragraph P(string text) => P(new Run { Text = text, FontSize = 10 });
    private static FlowDocument Doc(params Block[] blocks) { var d = new FlowDocument(); foreach (var b in blocks) d.Blocks.Add(b); return d; }

    // A PNG header naming a size; nothing here decodes it.
    private static byte[] Png(int w, int h)
    {
        var b = new byte[33];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52 }.CopyTo(b, 0);
        b[18] = (byte)(w >> 8); b[19] = (byte)w; b[22] = (byte)(h >> 8); b[23] = (byte)h;
        return b;
    }

    // A screen reader asks for the text again and again while it reads: the same one, until an edit.
    [Fact]
    public void TheTextAScreenReaderGets_IsPutTogetherOncePerEdit() => Hosted(Doc(P("one"), P("two")), ed =>
    {
        string told = ed.AutomationGetText();
        Assert.Equal("one\ntwo", told);
        _ = ed.AutomationGetSelection();
        Assert.Same(told, ed.AutomationGetText());
        ed.InsertText("X");
        Assert.Equal("Xone\ntwo", ed.AutomationGetText());
        ed.Undo();
        Assert.Equal("one\ntwo", ed.AutomationGetText());
        ed.Document = Doc(P("other"));
        Assert.Equal("other", ed.AutomationGetText());
    });

    // The canvas ends where the text does. Below it was no part of the editor: a click there did nothing (in a new document
    // everywhere but on the first line), nor did a right-click or Ctrl+wheel, and the canvas colour and the desk ended there.
    [Fact]
    public void TheSpaceBelowTheText_IsTheEditors()
    {
        var doc = Doc(P("one"), P("two"));
        // What stands at a point is answered from the last frame drawn: until there is a new one, that is what the test
        // before this one showed, and under a long document the canvas is everywhere. And while the view slides to the top
        // the content ends above the foot of the editor.
        HostedAtTheTop(doc);
        UiThread.WaitForDraw(Shared.Value);
        Hosted(doc, ed =>
        {
            Assert.True(StandsAtTheTop(ed));
            var content = (UIElement)((ScrollViewer)Field(ed, "_scroll")!).Content;
            // The foot of the editor, or of the window: nothing is found outside it, and on a small screen it is the shorter.
            var at = ed.TransformToVisual(null).TransformPoint(new Point(0, 0));
            var below = new Point(at.X + 100, Math.Min(at.Y + ed.ActualHeight, ed.XamlRoot.Size.Height) - 10);
            var hit = VisualTreeHelper.FindElementsInHostCoordinates(below, ed).ToList();
            Assert.DoesNotContain((UIElement)Field(ed, "_canvas")!, hit); // Control: this is below the text
            Assert.Contains(content, hit);
            Assert.True(content.ActualSize.Y >= 590, $"{content.ActualSize}");
            Color? Shown() => ((content as Panel)?.Background as SolidColorBrush)?.Color;
            var red = Color.FromArgb(255, 255, 0, 0);
            var size = ed.PageSize;
            try
            {
                ed.CanvasBackground = new SolidColorBrush(red);
                Assert.Equal(red, Shown());
                ed.PageSize = RichEditorPageSize.A5; ed.ViewMode = RichEditorViewMode.Page;
                Assert.Equal(Color.FromArgb(255, 0xDA, 0xDA, 0xDA), Shown()); // the desk around the paper
                ed.ViewMode = RichEditorViewMode.Continuous;
                Assert.Equal(red, Shown());
                ed.CanvasBackground = null;
                Assert.Equal(0, Shown()!.Value.A); // still there to be clicked
            }
            finally { ed.CanvasBackground = null; ed.ViewMode = RichEditorViewMode.Continuous; ed.PageSize = size; }
        });
    }

    // ---- links ------------------------------------------------------------------------------------------------

    // The link dialog opens with "https://" typed, and what is pasted after it or over it was the address as it stood.
    [Theory]
    [InlineData("https://https://example.org/a", "https://example.org/a")]
    [InlineData("https://http://example.org", "http://example.org")]
    [InlineData("https://mailto:a@example.org", "mailto:a@example.org")]
    [InlineData("www.example.org", "https://www.example.org")]
    [InlineData("https://", "")]
    [InlineData("  https://example.org/a?u=https://b.example ", "https://example.org/a?u=https://b.example")]
    [InlineData("mailto:a@example.org", "mailto:a@example.org")]
    [InlineData("#place", "#place")]
    [InlineData("", "")]
    public void WhatTheLinkDialogMeans(string typed, string address) => Assert.Equal(address, RichEditor.DialogAddress(typed));

    // A link with a bold word in it is several runs. Changed by its place, only the run there was.
    [Fact]
    public void ALinkOfSeveralRuns_IsChangedWhole()
    {
        const string old = "https://old.example/";
        var p = P(new Run { Text = "see " }, new Run { Text = "the ", NavigateUri = old }, new Run { Text = "bold", NavigateUri = old, FontWeight = Microsoft.UI.Text.FontWeights.Bold },
                  new Run { Text = " one", NavigateUri = old }, new Run { Text = " and " }, new Run { Text = "another", NavigateUri = old });
        // The view may still be on its way back from where the test before left it, and a point is what is seen there.
        var doc = Doc(p);
        HostedAtTheTop(doc);
        Hosted(doc, ed =>
        {
            object at = Call(ed, "CaretToDocPoint", new TextPointer(p, 9))!; // inside "bold"
            var point = new Point((double)at.GetType().GetField("Item1")!.GetValue(at)! + 2, (double)at.GetType().GetField("Item2")!.GetValue(at)! + 6);
            Assert.True(ed.TrySetHyperlinkAt(point, "https://new.example/"));
            Assert.Equal(new[] { null, "new", "new", "new", null, "old" },
                         ((Paragraph)ed.Document!.Blocks[0]).Inlines.Cast<Run>().Select(r => r.NavigateUri is { } u ? u.Substring(8, 3) : null));
        });
    }

    // ---- pictures ---------------------------------------------------------------------------------------------

    // Capped to the editor's width, an inline picture stuck out of a narrow cell.
    [Fact]
    public void AnInlinePicture_FitsItsCell()
    {
        var tb = new TableBlock(1, 2) { ColumnWidths = { [0] = 90, [1] = 90 } };
        var body = P("body");
        Hosted(Doc(tb, body), ed =>
        {
            ed.UpdateLayout();
            var cell = tb.Cells[0][0].Para;
            Select(ed, cell, 0, 0);
            ed.InsertInlineImage(Png(400, 200), "image/png");
            var pic = cell.Inlines.OfType<InlineImage>().Single();
            Assert.InRange(pic.Width, 40, 90);
            Assert.Equal(2, pic.Width / pic.Height, 2);
            Select(ed, body, 0, 0); // Control: in the body, as before
            ed.InsertInlineImage(Png(400, 200), "image/png");
            Assert.Equal(240, body.Inlines.OfType<InlineImage>().Single().Width);
        });
    }

    // Replaced by one of another shape, a picture was drawn stretched into the old one's box.
    [Fact]
    public void AReplacedPicture_KeepsItsOwnShape()
    {
        var block = new ImageBlock { Width = 200, Height = 100 };
        block.SetImageData(Png(400, 200), "image/png");
        var inline = new InlineImage { Width = 40, Height = 20 };
        inline.SetImageData(Png(400, 200), "image/png");
        var p = P("a"); p.Inlines.Add(inline);
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            ed.Document = Doc(p, block, P("b"));
            ed.UpdateLayout();
            ed.ImageReplacePicker = () => Task.FromResult<byte[]?>(Png(300, 600));
            try { await (Task)Call(ed, "ReplaceImageBytesAsync", block)!; await (Task)Call(ed, "ReplaceImageBytesAsync", inline)!; }
            finally { ed.ImageReplacePicker = null; }
        });
        UiThread.Run(() =>
        {
            Assert.Equal((200.0, 400.0), (block.Width, block.Height));
            Assert.Equal((40.0, 80.0), (inline.Width, inline.Height));
        });
    }

    // A picture in a line is never taller than the page either: what is past the page's foot is cut off.
    [Fact]
    public void AnInlinePicture_FitsItsPage()
    {
        var icon = new InlineImage { Width = 240, Height = 180 };
        icon.SetImageData(Png(400, 300), "image/png");
        Paragraph line = P("b"), other = P("c"); line.Inlines.Add(icon);
        var ed = Shared.Value;
        UiThread.RunAsync(async () =>
        {
            ed.Document = Doc(line, other);
            var (mode, size) = (ed.ViewMode, ed.PageSize);
            ed.ViewMode = RichEditorViewMode.Page; ed.PageSize = RichEditorPageSize.A4;
            ed.UpdateLayout();
            ed.ImageReplacePicker = () => Task.FromResult<byte[]?>(Png(300, 3000));
            try
            {
                await (Task)Call(ed, "ReplaceImageBytesAsync", icon)!;
                ed.FocusDocumentEnd();
                ed.InsertInlineImage(Png(300, 3000), "image/png");
                foreach (var pic in new[] { icon, other.Inlines.OfType<InlineImage>().Single() })
                {
                    Assert.InRange(pic.Height, 100, ed.PaperContentHeight);
                    Assert.Equal(10, pic.Height / pic.Width, 3);
                }
            }
            finally { ed.ImageReplacePicker = null; ed.ViewMode = mode; ed.PageSize = size; }
        });
    }

    // The host's picker outlasts a document swap: its picture went into the document opened meanwhile.
    [Fact]
    public void APicturePickedForAnotherDocument_IsDropped()
    {
        int pictures = -1;
        UiThread.RunAsync(async () =>
        {
            var ed = new RichEditor { Document = Doc(P("first")) };
            var picked = new TaskCompletionSource<byte[]?>();
            var tb = new RichEditorToolbar { Target = ed, ToolbarLevel = ToolbarLevel.Maximum, ImagePicker = () => picked.Task };
            var running = (Task)Call(tb, "PickAndInsertImageAsync")!;
            ed.Document = Doc(P("second"));
            picked.SetResult(Png(100, 100));
            await running;
            pictures = ed.Document!.Blocks.OfType<ImageBlock>().Count();
        });
        Assert.Equal(0, pictures);
    }

    // ---- UI Automation ----------------------------------------------------------------------------------------

    // An emoji is one character of two code units; a screen reader was given each half.
    [Fact]
    public void AnEmoji_IsOneCharacter() => Hosted(Doc(P("a\U0001F600b")), ed =>
    {
        var r = ((ITextProvider)new RichEditorAutomationPeer(ed)).DocumentRange.Clone();
        r.ExpandToEnclosingUnit(TextUnit.Character);
        Assert.Equal("a", r.GetText(-1));
        Assert.Equal(1, r.Move(TextUnit.Character, 1));
        Assert.Equal("\U0001F600", r.GetText(-1));
        Assert.Equal(1, r.Move(TextUnit.Character, 1));
        Assert.Equal("b", r.GetText(-1));
        Assert.Equal(-1, r.Move(TextUnit.Character, -1));
        Assert.Equal("\U0001F600", r.GetText(-1));
    });

    // ---- toolbar, view, print ---------------------------------------------------------------------------------

    // The font box compared the caret's font with the one it last put there, not with what it shows: after a pick that
    // changed nothing it went on showing the pick.
    [Fact]
    public void TheFontBox_ShowsTheCaretsFont_AfterAPickThatDidNotTake() => UiThread.Run(() =>
    {
        var p = P(new Run { Text = "text", FontFamily = "Arial" });
        var ed = new RichEditor { Document = Doc(p), FontFamilyChoices = new[] { "Arial", "Georgia" } };
        Select(ed, p, 1, 1);
        var tb = new RichEditorToolbar { Target = ed, ToolbarLevel = ToolbarLevel.Maximum };
        Call(tb, "PopulateFontList");
        Call(tb, "Sync");
        var box = (ComboBox)Field(tb, "_font")!;
        string? Shown() => (box.SelectedItem as ComboBoxItem)?.Content as string;
        Assert.Equal("Arial", Shown());
        Set(tb, "_suppress", true); // the box changes; the document does not
        box.SelectedIndex = 1;
        Set(tb, "_suppress", false);
        Assert.Equal("Georgia", Shown());
        Call(tb, "Sync");
        Assert.Equal("Arial", Shown());
    });

    // Every caret move counted the document's words and laid out its pages for a bar nobody saw.
    [Fact]
    public void AHiddenStatusBar_IsNotWorkedOut() => UiThread.Run(() =>
    {
        var view = new RichEditorView { ShowStatusBar = false };
        var status = (TextBlock)Field(view, "_status")!;
        view.Document = Doc(P("one two three"));
        string hidden = status.Text;
        Call(view, "UpdateStatus");
        Assert.Equal(hidden, status.Text);
        Assert.DoesNotContain("3", hidden);
        view.ShowStatusBar = true; // Control: up to date once it is seen
        Assert.Contains("3", status.Text);
    });

    // An inline table grows with the margins inside its cells, and the line it stands in did not hear of it.
    [Fact]
    public void AMarginInsideAnInlineTable_ChangesItsLine()
    {
        var inner = new TableBlock(1, 1);
        var host = P("a"); host.Inlines.Add(new InlineTable { Table = inner });
        Hosted(Doc(host, P("below")), ed =>
        {
            var sig = typeof(RichEditor).GetMethod("ParagraphSig", BindingFlags.NonPublic | BindingFlags.Static)!;
            object before = sig.Invoke(null, new object[] { host })!;
            Assert.Equal(before, sig.Invoke(null, new object[] { host }));
            inner.Cells[0][0].Para.MarginBottom += 30;
            Assert.NotEqual(before, sig.Invoke(null, new object[] { host }));
        });
    }

    [Fact]
    public void ThePrintDialog_OpensOnTheDocumentsPaper()
    {
        Assert.Equal(PrintMediaSize.IsoA4, RichEditorPrintHelper.MediaSizeOf(RichEditorPageSize.A4));
        Assert.Equal(PrintMediaSize.JisB5, RichEditorPrintHelper.MediaSizeOf(RichEditorPageSize.B5)); // this editor's B sizes are JIS
        Assert.Null(RichEditorPrintHelper.MediaSizeOf(RichEditorPageSize.Continuous));
        foreach (var size in Enum.GetValues<RichEditorPageSize>().Where(s => s != RichEditorPageSize.Continuous))
            Assert.NotNull(RichEditorPrintHelper.MediaSizeOf(size));
    }

    // ---- pasting ----------------------------------------------------------------------------------------------

    // A flavour that reads as nothing deleted the selection and put nothing in its place; the plain text beside it was
    // not looked at.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APasteThatReadsAsNothing_FallsThroughToTheText(bool rtf)
    {
        var p = P("keep this");
        string text = "";
        for (int attempt = 0; attempt < 3 && !text.Contains("plain"); attempt++) // the clipboard is shared with other programs
            UiThread.RunAsync(async () =>
            {
                p = P("keep this");
                var ed = new RichEditor { Document = Doc(p) };
                Select(ed, p, 5, 9);
                var dp = new DataPackage();
                if (rtf) dp.SetRtf(@"{\rtf1\ansi{\*\generator x;}\pard\par}");
                else dp.SetHtmlFormat(HtmlFormatHelper.CreateHtmlFormat("<svg width=\"9\" height=\"9\"><path d=\"M0 0\"/></svg>"));
                dp.SetText("plain");
                Clipboard.SetContent(dp);
                await ed.PasteAsync();
                text = Text((Paragraph)ed.Document!.Blocks[0]);
            });
        Assert.Equal("keep plain", text);
    }
}
