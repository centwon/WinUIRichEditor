using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.Graphics.Canvas;
using Windows.Foundation;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

public class ChecklistFormatterTests
{
    private static FlowDocument SampleChecklistDoc()
    {
        var doc = new FlowDocument();
        doc.Blocks.Clear();
        doc.Blocks.Add(new Paragraph
        {
            ListType = ListKind.Checklist,
            IsChecked = false,
            Inlines = { new Run { Text = "Buy milk" } },
        });
        doc.Blocks.Add(new Paragraph
        {
            ListType = ListKind.Checklist,
            IsChecked = true,
            ListLevel = 1,
            Inlines = { new Run { Text = "Oat milk" } },
        });
        doc.Blocks.Add(new Paragraph
        {
            Inlines = { new Run { Text = "Plain note" } },
        });
        return doc;
    }

    [Fact]
    public void ParagraphCloneAndCopyFormat_PreserveIsChecked()
    {
        var src = new Paragraph { ListType = ListKind.Checklist, IsChecked = true, ListLevel = 2 };
        var clone = (Paragraph)src.Clone();
        var fmt = src.CloneFormat();
        Assert.Equal(ListKind.Checklist, clone.ListType);
        Assert.True(clone.IsChecked);
        Assert.Equal(2, clone.ListLevel);
        Assert.Equal(ListKind.Checklist, fmt.ListType);
        Assert.True(fmt.IsChecked);
    }

    [Fact]
    public void JsonRoundTrip_PreservesChecklistAndCheckedState()
    {
        string json = DocumentSerializer.Serialize(SampleChecklistDoc());
        var back = DocumentSerializer.Deserialize(json);
        var paras = back.Blocks.OfType<Paragraph>().ToList();
        Assert.Equal(3, paras.Count);
        Assert.Equal(ListKind.Checklist, paras[0].ListType);
        Assert.False(paras[0].IsChecked);
        Assert.Equal("Buy milk", ((Run)paras[0].Inlines[0]).Text);
        Assert.Equal(ListKind.Checklist, paras[1].ListType);
        Assert.True(paras[1].IsChecked);
        Assert.Equal(1, paras[1].ListLevel);
        Assert.Equal("Oat milk", ((Run)paras[1].Inlines[0]).Text);
        Assert.Equal(ListKind.None, paras[2].ListType);
        Assert.False(paras[2].IsChecked);
    }

    [Fact]
    public void HtmlRoundTrip_PreservesChecklistAndCheckedState()
    {
        string html = HtmlDocumentFormatter.ToHtml(SampleChecklistDoc());
        Assert.Contains("type=\"checkbox\"", html);
        var back = HtmlDocumentFormatter.ParseHtml(html);
        var paras = back.Blocks.OfType<Paragraph>().ToList();
        Assert.Equal(3, paras.Count);
        Assert.Equal(ListKind.Checklist, paras[0].ListType);
        Assert.False(paras[0].IsChecked);
        Assert.Equal("Buy milk", string.Concat(paras[0].Inlines.OfType<Run>().Select(r => r.Text)));
        Assert.Equal(ListKind.Checklist, paras[1].ListType);
        Assert.True(paras[1].IsChecked);
        Assert.Equal(1, paras[1].ListLevel);
        Assert.Equal("Oat milk", string.Concat(paras[1].Inlines.OfType<Run>().Select(r => r.Text)));
        Assert.Equal(ListKind.None, paras[2].ListType);
    }

    [Fact]
    public void HtmlImport_ParsesForeignCheckboxList()
    {
        const string html = "<ul><li><input type=\"checkbox\" checked> Done task</li><li><input type=\"checkbox\"> Todo task</li></ul>";
        var doc = HtmlDocumentFormatter.ParseHtml(html);
        var paras = doc.Blocks.OfType<Paragraph>().ToList();
        Assert.Equal(2, paras.Count);
        Assert.Equal(ListKind.Checklist, paras[0].ListType);
        Assert.True(paras[0].IsChecked);
        Assert.Equal("Done task", string.Concat(paras[0].Inlines.OfType<Run>().Select(r => r.Text)));
        Assert.Equal(ListKind.Checklist, paras[1].ListType);
        Assert.False(paras[1].IsChecked);
        Assert.Equal("Todo task", string.Concat(paras[1].Inlines.OfType<Run>().Select(r => r.Text)));
    }

    [Fact]
    public void RtfRoundTrip_PreservesChecklistAndCheckedState()
    {
        string rtf = RtfDocumentFormatter.Write(SampleChecklistDoc());
        Assert.Contains(@"{\*\armkc0}", rtf);
        Assert.Contains(@"{\*\armkc1}", rtf);
        var back = RtfDocumentFormatter.Parse(rtf);
        var paras = back.Blocks.OfType<Paragraph>().ToList();
        Assert.Equal(3, paras.Count);
        Assert.Equal(ListKind.Checklist, paras[0].ListType);
        Assert.False(paras[0].IsChecked);
        Assert.Equal("Buy milk", string.Concat(paras[0].Inlines.OfType<Run>().Select(r => r.Text)));
        Assert.Equal(ListKind.Checklist, paras[1].ListType);
        Assert.True(paras[1].IsChecked);
        Assert.Equal(1, paras[1].ListLevel);
        Assert.Equal("Oat milk", string.Concat(paras[1].Inlines.OfType<Run>().Select(r => r.Text)));
        Assert.Equal(ListKind.None, paras[2].ListType);
    }
}

[Collection(UiTests.Collection)]
public class ChecklistEditorTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor());
        UiThread.Host(ed);
        return ed;
    }, System.Threading.LazyThreadSafetyMode.ExecutionAndPublication);

    private sealed class FakeCapture : RichEditor.IPointerCapture
    {
        public void Capture() { }
        public void Release() { }
    }

    [Fact]
    public void ToggleChecklist_ClearsHeadingAndTogglesOff()
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            var doc = new FlowDocument();
            doc.Blocks.Clear();
            doc.Blocks.Add(new Paragraph { HeadingLevel = 1, Inlines = { new Run { Text = "Title" } } });
            ed.Document = doc;
            ed.ToggleChecklist();
            var p = doc.Blocks.OfType<Paragraph>().First();
            Assert.Equal(ListKind.Checklist, p.ListType);
            Assert.Equal(0, p.HeadingLevel);
            Assert.False(p.IsChecked);
            Assert.Equal(ListKind.Checklist, ed.GetCaretFormat().List);

            ed.ToggleChecklist();
            Assert.Equal(ListKind.None, p.ListType);
            Assert.False(p.IsChecked);
        });
    }

    [Fact]
    public void ClickChecklistBox_TogglesIsCheckedAndSupportsUndoRedo()
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            var doc = new FlowDocument();
            doc.Blocks.Clear();
            var item = new Paragraph { ListType = ListKind.Checklist, IsChecked = false, Inlines = { new Run { Text = "Task" } } };
            doc.Blocks.Add(item);
            ed.Document = doc;
            T.GetMethod("RelayoutToViewport", NP)!.Invoke(ed, null);

            const int W = 500, H = 200;
            using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), W, H, 96);
            using (var ds = rt.CreateDrawingSession())
            {
                ds.Clear(Microsoft.UI.Colors.White);
                T.GetMethod("DrawDocument", NP)!.Invoke(ed, new object[] { ds, new Rect(0, 0, W, H) });
            }

            var rects = (Dictionary<Paragraph, Rect>)T.GetField("_checklistBoxRects", NP)!.GetValue(ed)!;
            Assert.True(rects.TryGetValue(item, out var box));
            var center = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
            ed.PointerPressedCore(new RichEditor.PointerStep(center, RightButton: false, Ctrl: false, Shift: false, new FakeCapture()));
            Assert.True(item.IsChecked);

            ed.Undo();
            Assert.False(ed.Document!.Blocks.OfType<Paragraph>().First().IsChecked);

            ed.Redo();
            Assert.True(ed.Document!.Blocks.OfType<Paragraph>().First().IsChecked);
        });
    }

    [Fact]
    public void EnterAndBackspace_ContinueAndExitChecklist()
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            var doc = new FlowDocument();
            doc.Blocks.Clear();
            var item = new Paragraph { ListType = ListKind.Checklist, IsChecked = true, Inlines = { new Run { Text = "Done" } } };
            doc.Blocks.Add(item);
            ed.Document = doc;
            ed.FocusDocumentEnd();

            // Enter on a checked item creates a new unchecked checklist item.
            T.GetMethod("InsertParagraphBreak", NP)!.Invoke(ed, new object[] { false });
            var paras = ed.Document!.Blocks.OfType<Paragraph>().ToList();
            Assert.Equal(2, paras.Count);
            Assert.True(paras[0].IsChecked);
            Assert.Equal(ListKind.Checklist, paras[1].ListType);
            Assert.False(paras[1].IsChecked);

            // Enter on the new empty checklist item exits checklist mode.
            T.GetMethod("InsertParagraphBreak", NP)!.Invoke(ed, new object[] { false });
            paras = ed.Document!.Blocks.OfType<Paragraph>().ToList();
            Assert.Equal(2, paras.Count);
            Assert.Equal(ListKind.None, paras[1].ListType);

            // Backspace at offset 0 of a checklist item exits checklist mode.
            ed.ToggleChecklist();
            Assert.Equal(ListKind.Checklist, ed.Document!.Blocks.OfType<Paragraph>().Last().ListType);
            T.GetMethod("Backspace", NP)!.Invoke(ed, null);
            Assert.Equal(ListKind.None, ed.Document!.Blocks.OfType<Paragraph>().Last().ListType);
        });
    }
}
