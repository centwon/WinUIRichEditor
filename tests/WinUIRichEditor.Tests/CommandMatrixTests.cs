using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.System;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Every command the editor has — keys, the public API, each context-menu item — run from every kind of
/// selection (a caret in text, in a cell, in a nested or inline table's cell; a range, a cell block, a selected picture
/// or table…) on one document that holds all of it. Upstream's <c>CommandMatrixTests</c> (its 2026-12-18 audit, PR
/// #126), on this control: the per-feature suites drive a command from the state it was written for, and
/// <see cref="ControlCommandFuzzTests"/> walks random sequences — a command meets every state only here.
/// <para>What is asserted is what must hold whatever the command is:</para>
/// <list type="bullet">
/// <item>editing: a change is exactly one undo step, Undo gives back the document as it was and Redo the edited one,
/// and a command that changed nothing left no step (the fuzz cannot see that one: it only checks steps that changed);</item>
/// <item>read-only: nothing changes, nothing is recorded, nothing is marked modified;</item>
/// <item>AllowTables/AllowImages off: no table and no picture comes in, by any path;</item>
/// <item>a host that calls in with no document, no caret, or the editor out of the tree, or that swaps or edits the
/// document from an event handler: no exception, and the structural invariants the command fuzz checks.</item>
/// </list>
/// <para>Differences from upstream's: keys go through <c>HandleKeyDown</c>/<c>HandleCharacter</c> (the handlers
/// minus their event args, which have no public constructor), not an injected key event — what the framework does
/// before the handler stays outside. Upstream's block-caret states (a caret on a table as a block) are not here: this
/// control has no block caret. Menu items that open a dialog or a second flyout (link editing, alt text, the table
/// grid, the cell-background palette) and Ctrl+K are skipped — a dialog needs a person.</para></summary>
[Collection(UiTests.Collection)]
public class CommandMatrixTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly Type T = typeof(RichEditor);

    private static readonly byte[] Bmp = ControlImageDecodeTests.SolidBmp(4, 4, 200, 60, 30);

    // One hosted editor (keys and menus need a real layout), the document rebuilt for every case.
    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { Document = new FlowDocument(), PageSize = RichEditorPageSize.Continuous });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static object? Call(object target, string name, params object?[] args)
    {
        try { return target.GetType().GetMethod(name, NP)!.Invoke(target, args); }
        catch (TargetInvocationException tie) when (tie.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(tie.InnerException).Throw();
            throw;
        }
    }

    private static void SetField(RichEditor ed, string name, object? value) => T.GetField(name, NP)!.SetValue(ed, value);

    private static int UndoCount(RichEditor ed)
    {
        var undo = T.GetField("_undo", NP)!.GetValue(ed)!;
        return ((ICollection)undo.GetType().GetField("_undoStack", NP)!.GetValue(undo)!).Count;
    }

    // ---- the document ----------------------------------------------------------------------------------

    internal sealed class Sink
    {
        public FlowDocument Doc = new();
        public Paragraph Heading = null!, List = null!, Host = null!, Tail = null!, Plain = null!, PicHost = null!, Empty = null!;
        public TableBlock Outer = null!, Nested = null!;
        public InlineTable Inline = null!;
        public ImageBlock Pic = null!, CellPic = null!;
        public InlineImage InlinePic = null!;
    }

    private static Paragraph P(string text) => new() { Inlines = { new Run { Text = text } } };

    internal static Sink Build()
    {
        var s = new Sink();
        var doc = s.Doc;
        doc.Blocks.Add(s.Heading = new Paragraph { HeadingLevel = 2, TextAlignment = TextAlignment.Center, Inlines = { new Run { Text = "Heading text" } } });
        doc.Blocks.Add(s.List = new Paragraph
        {
            ListType = ListKind.Ordered, ListMarker = ListMarkerStyle.LowerAlpha, LineSpacing = 1.5, Indent = 24,
            Inlines =
            {
                new Run { Text = "bold ", FontWeight = new Windows.UI.Text.FontWeight { Weight = 700 } },
                new Run { Text = "red ", Foreground = Colors.Red, FontSize = 18 },
                new Run { Text = "link", NavigateUri = "https://example.com/a?b=1" },
            }
        });
        doc.Blocks.Add(s.Plain = P("plain words here abc abc"));
        var outer = s.Outer = new TableBlock(3, 3);
        foreach (var (_, _, cell) in outer.LogicalCells()) cell.Para.Inlines.Clear();
        outer.Cells[0][0].Para.Inlines.Add(new Run { Text = "merged" });
        outer.MergeCells(0, 0, 0, 1);
        outer.Cells[0][2].Para.Inlines.Add(new Run { Text = "c02" });
        outer.Cells[1][0].Background = Colors.LightYellow;
        outer.Cells[1][0].Para.Inlines.Add(new Run { Text = "first" });
        outer.Cells[1][0].Blocks.Add(P("second"));
        var nested = s.Nested = new TableBlock(2, 2);
        foreach (var (_, _, cell) in nested.LogicalCells()) cell.Para.Inlines.Clear();
        nested.Cells[0][0].Para.Inlines.Add(new Run { Text = "n00" });
        nested.Cells[0][1].Para.Inlines.Add(new Run { Text = "n01" });
        nested.Cells[1][0].Para.Inlines.Add(new Run { Text = "n10" });
        outer.Cells[1][0].Blocks.Add(nested);
        outer.Cells[1][0].Blocks.Add(P("afterNested"));
        s.CellPic = new ImageBlock { Width = 40, Height = 40 };
        s.CellPic.SetImageData(Bmp, "image/bmp");
        outer.Cells[1][1].Blocks.Add(s.CellPic);
        outer.Cells[1][2].Para.Inlines.Add(new Run { Text = "c12" });
        outer.Cells[2][0].Para.Inlines.Add(new Run { Text = "c20" });
        outer.Cells[2][1].Para.Inlines.Add(new Run { Text = "c21" });
        doc.Blocks.Add(outer);
        s.Inline = new InlineTable { Table = new TableBlock(2, 2) };
        foreach (var (_, _, cell) in s.Inline.Table.LogicalCells()) cell.Para.Inlines.Clear();
        s.Inline.Table.Cells[0][0].Para.Inlines.Add(new Run { Text = "i0" });
        s.Inline.Table.Cells[0][1].Para.Inlines.Add(new Run { Text = "i1" });
        s.Host = new Paragraph();
        s.Host.Inlines.Add(new Run { Text = "before" });
        s.Host.Inlines.Add(s.Inline);
        s.Host.Inlines.Add(new Run { Text = "after" });
        doc.Blocks.Add(s.Host);
        doc.Blocks.Add(new DividerBlock());
        s.Pic = new ImageBlock { Width = 80, Height = 80 };
        s.Pic.SetImageData(Bmp, "image/bmp");
        doc.Blocks.Add(s.Pic);
        s.PicHost = new Paragraph();
        s.PicHost.Inlines.Add(new Run { Text = "pic" });
        s.InlinePic = new InlineImage { Width = 16, Height = 16 };
        s.InlinePic.SetImageData(Bmp, "image/bmp");
        s.PicHost.Inlines.Add(s.InlinePic);
        s.PicHost.Inlines.Add(new Run { Text = "ture" });
        doc.Blocks.Add(s.PicHost);
        doc.Blocks.Add(s.Empty = new Paragraph());
        doc.Blocks.Add(s.Tail = P("tail"));
        return s;
    }

    // ---- the states --------------------------------------------------------------------------------------

    private static void Sel(RichEditor ed, Paragraph p1, int o1, Paragraph p2, int o2)
    {
        SetField(ed, "_selStart", new TextPointer(p1, o1));
        SetField(ed, "_selEnd", new TextPointer(p2, o2));
        SetField(ed, "_caret", new TextPointer(p2, o2));
    }
    private static void At(RichEditor ed, Paragraph p, int o) => Sel(ed, p, o, p, o);

    private static MenuFlyout TextMenu(RichEditor ed)
    {
        var m = new MenuFlyout();
        bool sel = ed.HasSelection;
        ed.BuildTextMenu(m, sel, sel ? ed.CurrentLinkUri() : null);
        return m;
    }

    private static MenuFlyout LinkMenu(RichEditor ed, string uri)
    {
        var m = new MenuFlyout();
        Call(ed, "BuildLinkMenu", m, uri);
        return m;
    }

    private static MenuFlyout CellBlockMenu(RichEditor ed, TableBlock tb, int r, int c)
        => ed.BuildTableMenu(tb, r, c, (Action)Call(ed, "DeleteTableAction", tb)!,
                             (Action)Delegate.CreateDelegate(typeof(Action), ed, T.GetMethod("DeleteCellBlockContent", NP)!));

    internal record State(string Name, Action<RichEditor, Sink> Set, Func<RichEditor, Sink, MenuFlyout>? Menu = null);

    internal static readonly State[] States =
    {
        new("caret-mid-word", (e, s) => At(e, s.Plain, 8), (e, s) => TextMenu(e)),
        new("caret-para-start", (e, s) => At(e, s.Plain, 0)),
        new("caret-para-end", (e, s) => At(e, s.Plain, 24)),
        new("caret-heading", (e, s) => At(e, s.Heading, 3)),
        new("caret-list", (e, s) => At(e, s.List, 2)),
        new("caret-empty-para", (e, s) => At(e, s.Empty, 0)),
        new("caret-doc-start", (e, s) => At(e, s.Heading, 0)),
        new("caret-doc-end", (e, s) => At(e, s.Tail, 4)),
        new("caret-in-link", (e, s) => At(e, s.List, 11), (e, s) => LinkMenu(e, "https://example.com/a?b=1")),
        new("sel-in-para", (e, s) => Sel(e, s.Plain, 6, s.Plain, 11), (e, s) => TextMenu(e)),
        new("sel-backwards", (e, s) => Sel(e, s.Plain, 11, s.Plain, 6)),
        new("sel-two-paras", (e, s) => Sel(e, s.Heading, 3, s.List, 6), (e, s) => TextMenu(e)),
        new("sel-across-table", (e, s) => Sel(e, s.Plain, 6, s.Host, 3), (e, s) => TextMenu(e)),
        new("sel-over-inline-table", (e, s) => Sel(e, s.Host, 3, s.Host, 9)),
        new("sel-over-inline-pic", (e, s) => Sel(e, s.PicHost, 2, s.PicHost, 5)),
        new("sel-all", (e, s) => Sel(e, s.Heading, 0, s.Tail, 4)),
        new("caret-in-cell", (e, s) => At(e, s.Outer.Cells[2][0].Para, 1), (e, s) => TextMenu(e)),
        new("caret-in-merged-cell", (e, s) => At(e, s.Outer.Cells[0][0].Para, 1), (e, s) => TextMenu(e)),
        new("caret-in-cell-2nd-para", (e, s) => At(e, (Paragraph)s.Outer.Cells[1][0].Blocks[1], 2)),
        new("caret-in-nested-cell", (e, s) => At(e, s.Nested.Cells[0][1].Para, 1), (e, s) => TextMenu(e)),
        new("caret-in-inline-cell", (e, s) => At(e, s.Inline.Table.Cells[0][1].Para, 1), (e, s) => TextMenu(e)),
        new("caret-in-empty-cell", (e, s) => At(e, s.Outer.Cells[2][2].Para, 0)),
        new("cell-block-2x2", (e, s) => Sel(e, s.Outer.Cells[1][2].Para, 0, s.Outer.Cells[2][1].Para, 0), (e, s) => CellBlockMenu(e, s.Outer, 2, 1)),
        new("cell-block-row", (e, s) => Sel(e, s.Outer.Cells[2][0].Para, 0, s.Outer.Cells[2][2].Para, 0), (e, s) => CellBlockMenu(e, s.Outer, 2, 2)),
        new("cell-block-inline", (e, s) => Sel(e, s.Inline.Table.Cells[0][0].Para, 0, s.Inline.Table.Cells[1][1].Para, 0), (e, s) => CellBlockMenu(e, s.Inline.Table, 1, 1)),
        new("cell-block-nested", (e, s) => Sel(e, s.Nested.Cells[0][0].Para, 0, s.Nested.Cells[0][1].Para, 0), (e, s) => CellBlockMenu(e, s.Nested, 0, 1)),
        new("pic-selected", (e, s) => { At(e, s.Plain, 3); SetField(e, "_selectedBlock", s.Pic); }, (e, s) => e.BuildImageMenu(s.Pic, null)),
        new("cell-pic-selected", (e, s) => { At(e, s.Plain, 3); SetField(e, "_selectedBlock", s.CellPic); }, (e, s) => e.BuildImageMenu(s.CellPic, null)),
        new("nested-table-selected", (e, s) => { At(e, s.Plain, 3); SetField(e, "_selectedBlock", s.Nested); }, (e, s) => e.BuildBlockTableMenu(s.Nested)),
        new("inline-pic-selected", (e, s) => { At(e, s.PicHost, 4); SetField(e, "_selectedInline", ((Paragraph, InlineImage)?)(s.PicHost, s.InlinePic)); }, (e, s) => e.BuildImageMenu(null, s.InlinePic)),
        new("inline-table-selected", (e, s) => { At(e, s.Host, 7); SetField(e, "_selectedInlineTable", ((Paragraph, InlineTable)?)(s.Host, s.Inline)); }, (e, s) => e.BuildInlineTableMenu(s.Host, s.Inline)),
    };

    // ---- the commands -------------------------------------------------------------------------------------

    internal record Command(string Name, Action<RichEditor, Sink> Run, bool Clipboard = false);

    private static Command Key(string n, VirtualKey k, bool ctrl = false, bool shift = false, bool alt = false, bool clipboard = false)
        => new("key:" + n, (e, _) => e.HandleKeyDown(k, shift, ctrl, alt), clipboard);
    private static Command Api(string n, Action<RichEditor, Sink> a, bool clipboard = false) => new("api:" + n, a, clipboard);

    // The OS clipboard is shared with every process on the machine, and a clipboard call here can block the UI thread
    // while another holds it: in two of the first few full runs a paste case hung past the UI-thread budget, and the
    // stuck thread then failed the next class too (never the same case twice). About 400 clipboard cases is ten times
    // what the clipboard suites run, so by default they are left out; RICHEDITOR_MATRIX_CLIPBOARD=1 puts them back for
    // an audit run (they passed that way on 2026-12-20). The clipboard paths themselves stay covered by
    // ControlClipboardTests and the data-loss suites.
    private static readonly bool WithClipboard = Environment.GetEnvironmentVariable("RICHEDITOR_MATRIX_CLIPBOARD") == "1";

    internal static IEnumerable<Command> Commands() => AllCommands().Where(c => WithClipboard || !c.Clipboard);

    private static IEnumerable<Command> AllCommands()
    {
        yield return new("type:x", (e, _) => e.HandleCharacter('x'));
        yield return new("type:space", (e, _) => e.HandleCharacter(' '));
        yield return Key("Enter", VirtualKey.Enter); yield return Key("Shift+Enter", VirtualKey.Enter, shift: true); yield return Key("Ctrl+Enter", VirtualKey.Enter, ctrl: true);
        yield return Key("Back", VirtualKey.Back); yield return Key("Delete", VirtualKey.Delete);
        yield return Key("Ctrl+Back", VirtualKey.Back, ctrl: true); yield return Key("Ctrl+Delete", VirtualKey.Delete, ctrl: true);
        yield return Key("Shift+Delete", VirtualKey.Delete, shift: true, clipboard: true);
        yield return Key("Shift+Insert", VirtualKey.Insert, shift: true, clipboard: true);
        yield return Key("Ctrl+Insert", VirtualKey.Insert, ctrl: true, clipboard: true);
        yield return Key("Tab", VirtualKey.Tab); yield return Key("Shift+Tab", VirtualKey.Tab, shift: true);
        yield return Key("Escape", VirtualKey.Escape); yield return Key("F5", VirtualKey.F5);
        yield return Key("Ctrl+X", VirtualKey.X, ctrl: true, clipboard: true);
        yield return Key("Ctrl+V", VirtualKey.V, ctrl: true, clipboard: true);
        yield return Key("Ctrl+Shift+V", VirtualKey.V, ctrl: true, shift: true, clipboard: true);
        yield return Key("Ctrl+B", VirtualKey.B, ctrl: true); yield return Key("Ctrl+I", VirtualKey.I, ctrl: true); yield return Key("Ctrl+U", VirtualKey.U, ctrl: true);
        yield return Key("Ctrl+Shift+X", VirtualKey.X, ctrl: true, shift: true);
        yield return Key("Ctrl+Shift+.", (VirtualKey)190, ctrl: true, shift: true); yield return Key("Ctrl+Shift+,", (VirtualKey)188, ctrl: true, shift: true);
        yield return Key("Ctrl+M", VirtualKey.M, ctrl: true); yield return Key("Ctrl+Shift+M", VirtualKey.M, ctrl: true, shift: true);
        yield return Key("Ctrl+L", VirtualKey.L, ctrl: true); yield return Key("Ctrl+E", VirtualKey.E, ctrl: true);
        yield return Key("Ctrl+R", VirtualKey.R, ctrl: true); yield return Key("Ctrl+J", VirtualKey.J, ctrl: true);
        yield return Key("Ctrl+Alt+1", VirtualKey.Number1, ctrl: true, alt: true); yield return Key("Ctrl+Alt+2", VirtualKey.Number2, ctrl: true, alt: true);
        yield return Key("Ctrl+Alt+0", VirtualKey.Number0, ctrl: true, alt: true);
        yield return Key("Ctrl+Shift+8", VirtualKey.Number8, ctrl: true, shift: true); yield return Key("Ctrl+Shift+7", VirtualKey.Number7, ctrl: true, shift: true);
        yield return Key("Ctrl+1", VirtualKey.Number1, ctrl: true); yield return Key("Ctrl+5", VirtualKey.Number5, ctrl: true); yield return Key("Ctrl+2", VirtualKey.Number2, ctrl: true);
        yield return Key("Ctrl+Space", VirtualKey.Space, ctrl: true); yield return Key("Ctrl+Shift+C", VirtualKey.C, ctrl: true, shift: true);
        yield return Key("Ctrl+Z", VirtualKey.Z, ctrl: true); yield return Key("Ctrl+Y", VirtualKey.Y, ctrl: true);

        yield return Api("InsertText", (e, _) => e.InsertText("ins\nert"));
        yield return Api("InsertHtml-text", (e, _) => e.InsertHtml("<b>h</b>tml"));
        yield return Api("InsertHtml-table", (e, _) => e.InsertHtml("<p>a</p><table><tr><td>x</td><td>y</td></tr></table><p>b</p>"));
        yield return Api("InsertHtml-img", (e, _) => e.InsertHtml("<p>a<img width=100 height=100 src=\"data:image/bmp;base64," + Convert.ToBase64String(Bmp) + "\"/></p>"));
        yield return Api("InsertTable", (e, _) => e.InsertTable(2, 2));
        yield return Api("InsertInlineTable", (e, _) => e.InsertInlineTable(1, 2));
        yield return Api("InsertDivider", (e, _) => e.InsertDivider());
        yield return Api("InsertImageBytes", (e, _) => e.InsertImageBytes(Bmp));
        yield return Api("InsertImageBlock", (e, _) => e.InsertImageBlock(Bmp));
        yield return Api("InsertInlineImage", (e, _) => e.InsertInlineImage(Bmp));
        yield return Api("ToggleBold", (e, _) => e.ToggleBold());
        yield return Api("ToggleItalic", (e, _) => e.ToggleItalic());
        yield return Api("ToggleUnderline", (e, _) => e.ToggleUnderline());
        yield return Api("ToggleStrikethrough", (e, _) => e.ToggleStrikethrough());
        yield return Api("SetFontSize", (e, _) => e.SetFontSize(22));
        yield return Api("SetFontFamily", (e, _) => e.SetFontFamily("Arial"));
        yield return Api("SetRunFontFamily", (e, _) => e.SetRunFontFamily("Arial"));
        yield return Api("SetForeground", (e, _) => e.SetForeground(Colors.Green));
        yield return Api("SetForeground-null", (e, _) => e.SetForeground(null));
        yield return Api("SetHighlight", (e, _) => e.SetHighlight(Colors.Yellow));
        yield return Api("SetHighlight-null", (e, _) => e.SetHighlight(null));
        yield return Api("IncreaseFontSize", (e, _) => e.IncreaseFontSize());
        yield return Api("DecreaseFontSize", (e, _) => e.DecreaseFontSize());
        yield return Api("ClearFormatting", (e, _) => e.ClearFormatting());
        yield return Api("SetRunTag", (e, _) => e.SetRunTag("t"));
        yield return Api("SetRunTag-null", (e, _) => e.SetRunTag(null));
        yield return Api("SetHyperlink", (e, _) => e.SetHyperlink("https://example.org/"));
        yield return Api("SetHyperlink-null", (e, _) => e.SetHyperlink(null));
        yield return Api("TrySetHyperlinkAt", (e, _) => e.TrySetHyperlinkAt(new Point(60, 12), "https://example.org/"));
        yield return Api("SetHeading-1", (e, _) => e.SetHeading(1));
        yield return Api("SetHeading-2", (e, _) => e.SetHeading(2));
        yield return Api("SetHeading-0", (e, _) => e.SetHeading(0));
        yield return Api("SetTextAlignment", (e, _) => e.SetTextAlignment(TextAlignment.Right));
        yield return Api("SetTextAlignment-left", (e, _) => e.SetTextAlignment(TextAlignment.Left));
        yield return Api("SetLineHeight", (e, _) => e.SetLineHeight(30));
        yield return Api("SetLineSpacing", (e, _) => e.SetLineSpacing(2.0));
        yield return Api("Indent+", (e, _) => e.Indent(20));
        yield return Api("Indent-", (e, _) => e.Indent(-20));
        yield return Api("ToggleBullet", (e, _) => e.ToggleBullet());
        yield return Api("ToggleNumbering", (e, _) => e.ToggleNumbering());
        yield return Api("SetListStyle", (e, _) => e.SetListStyle(ListMarkerStyle.Square));
        yield return Api("RemoveList", (e, _) => e.RemoveList());
        yield return Api("ToggleQuote", (e, _) => e.ToggleQuote());
        yield return Api("DeleteSelection", (e, _) => e.DeleteSelection());
        yield return Api("SelectAll", (e, _) => e.SelectAll());
        yield return Api("CutAsync", (e, _) => GC.KeepAlive(e.CutAsync()), clipboard: true);
        yield return Api("CopyAsync", (e, _) => GC.KeepAlive(e.CopyAsync()), clipboard: true);
        yield return Api("PasteAsync", (e, _) => GC.KeepAlive(e.PasteAsync()), clipboard: true);
        yield return Api("PasteAsync-plain", (e, _) => GC.KeepAlive(e.PasteAsync(true)), clipboard: true);
        yield return Api("ReplaceNext", (e, _) => e.ReplaceNext("abc", "Z", false));
        yield return Api("ReplaceAll", (e, _) => e.ReplaceAll("abc", "ZZ", false));
        yield return Api("ReplaceAll-nomatch", (e, _) => e.ReplaceAll("qqq", "ZZ", false));
        yield return Api("ReplaceAll-same", (e, _) => e.ReplaceAll("abc", "abc", true));
        yield return Api("FindNext", (e, _) => e.FindNext("abc", false));
        yield return Api("InsertRowAbove", (e, _) => e.InsertRowAbove());
        yield return Api("InsertRowBelow", (e, _) => e.InsertRowBelow());
        yield return Api("DeleteRow", (e, _) => e.DeleteRow());
        yield return Api("InsertColumnLeft", (e, _) => e.InsertColumnLeft());
        yield return Api("InsertColumnRight", (e, _) => e.InsertColumnRight());
        yield return Api("DeleteColumn", (e, _) => e.DeleteColumn());
        yield return Api("InsertTableRow", (e, s) => e.InsertTableRow(s.Outer, 1));
        yield return Api("DeleteTableRow", (e, s) => e.DeleteTableRow(s.Outer, 1));
        yield return Api("InsertTableColumn", (e, s) => e.InsertTableColumn(s.Nested, 0));
        yield return Api("DeleteTableColumn", (e, s) => e.DeleteTableColumn(s.Inline.Table, 0));
        yield return Api("StartFormatPainter", (e, _) => e.StartFormatPainter());
        yield return Api("NotifyDocumentChanged", (e, _) => e.NotifyDocumentChanged());
        yield return Api("FocusDocumentEnd", (e, _) => e.FocusDocumentEnd());
        yield return Api("Undo", (e, _) => e.Undo());
        yield return Api("Redo", (e, _) => e.Redo());
        yield return Api("PageMargin", (e, _) => e.PageMargin = new PageMargins(30));
        yield return Api("PageOrientation", (e, _) => e.PageOrientation = RichEditorPageOrientation.Landscape);
        yield return Api("PageHeader", (e, _) => e.PageHeader = "hdr");
    }

    // Page setup is the host's property: kept in the document, and not an undo step. Undo/Redo on a fresh history do
    // nothing and are not edits of their own.
    private static bool NotAnEdit(string cmd) => cmd is "api:PageMargin" or "api:PageHeader" or "api:PageOrientation"
        or "api:Undo" or "api:Redo" or "key:Ctrl+Z" or "key:Ctrl+Y";

    // Items that open a dialog or a second flyout (a person answers them), copy, or walk the history.
    private static readonly HashSet<string> SkipMenu = new(new[]
    {
        "OpenLink", "EditLink", "InsertLink", "AltText", "InsertTable", "CellBackground",
        "Copy", "CopyLink", "Undo", "Redo", "SelectAll",
    }.Select(RichEditorLocalization.GetString));

    private static readonly HashSet<string> ClipboardMenu = new(new[] { "Cut", "Paste" }.Select(RichEditorLocalization.GetString));

    private static IEnumerable<(string path, MenuFlyoutItem leaf)> Leaves(IEnumerable<MenuFlyoutItemBase> items, string prefix)
    {
        var seen = new Dictionary<string, int>();
        foreach (var o in items)
        {
            if (!o.IsEnabled) continue;
            if (o is MenuFlyoutSubItem sub)
            {
                foreach (var x in Leaves(sub.Items, prefix + "/" + sub.Text)) yield return x;
            }
            else if (o is MenuFlyoutItem mi && !SkipMenu.Contains(mi.Text))
            {
                string p = prefix + "/" + mi.Text;
                int n = seen.TryGetValue(p, out int k) ? k + 1 : 0;
                seen[p] = n;
                yield return (n == 0 ? p : $"{p}#{n}", mi);
            }
        }
    }

    private static void Invoke(MenuFlyoutItem item) => ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(item)).Invoke();

    // ---- one case ----------------------------------------------------------------------------------------

    private static (int tables, int pics) Count(FlowDocument d)
    {
        int t = 0, p = 0;
        void Walk(IEnumerable<Block> blocks)
        {
            foreach (var b in blocks)
            {
                if (b is ImageBlock) p++;
                else if (b is TableBlock tb) { t++; foreach (var (_, _, c) in tb.LogicalCells()) Walk(c.Blocks); }
                else if (b is Paragraph para)
                    foreach (var inl in para.Inlines)
                        if (inl is InlineImage) p++;
                        else if (inl is InlineTable it) { t++; foreach (var (_, _, c) in it.Table.LogicalCells()) Walk(c.Blocks); }
            }
        }
        Walk(d.Blocks);
        return (t, p);
    }

    // The saved form plus what it leaves out: Run.Tag is the host's, in no format, and SetRunTag is an edit.
    private static string Snapshot(RichEditor ed)
    {
        var sb = new System.Text.StringBuilder(DocumentSerializer.Serialize(ed.Document!));
        void Walk(IEnumerable<Block> blocks)
        {
            foreach (var b in blocks)
                if (b is TableBlock tb) foreach (var (_, _, c) in tb.LogicalCells()) Walk(c.Blocks);
                else if (b is Paragraph para)
                    foreach (var inl in para.Inlines)
                        if (inl is Run r) sb.Append('|').Append(r.Tag);
                        else if (inl is InlineTable it) foreach (var (_, _, c) in it.Table.LogicalCells()) Walk(c.Blocks);
        }
        Walk(ed.Document!.Blocks);
        return sb.ToString();
    }

    private const string ClipboardText = "pa\tste\nro\tw2";

    // False when another process held the OS clipboard throughout: the case cannot run as written, and is counted as
    // skipped rather than failed (the OS clipboard tests here have always been at the mercy of other processes).
    private static bool PutTextOnTheClipboard()
    {
        var dp = new DataPackage();
        dp.SetText(ClipboardText);
        for (int i = 0; i < 50; i++)
        {
            try { Clipboard.SetContent(dp); return true; }
            catch (Exception) { Thread.Sleep(20); }
        }
        return false;
    }

    private sealed class ClipboardBusyException() : Exception("the OS clipboard stayed busy");

    private static int _clipboardSkips;

    // A fresh document in the shared editor, the flags put back, the state set: a case knows nothing of the one before.
    private static Sink Prepare(RichEditor ed, State state, Action<RichEditor>? configure = null)
    {
        ed.IsReadOnly = false;
        ed.AllowTables = true;
        ed.AllowImages = true;
        ed.CancelFormatPainter();
        ed.ClearFindHighlight();
        var s = Build();
        ed.Document = s.Doc;
        Call(ed, "RelayoutToViewport");
        configure?.Invoke(ed);
        state.Set(ed, s);
        ed.MarkSaved();
        if (UndoCount(ed) != 0) throw new InvalidOperationException("setup: the history was not empty");
        return s;
    }

    // Lets what a command posted run: a clipboard command awaits the clipboard, then inserts.
    private static async Task Settle(bool clipboard)
    {
        if (clipboard)
            for (int i = 0; i < 4; i++) await Task.Delay(25);
        else
            for (int i = 0; i < 3; i++) await Task.Yield();
        // Then until the UI thread has caught up: what the case posted (and the frames it invalidated) runs inside the
        // case, so a fault there is charged to it. Without this the cases ran back to back faster than the UI thread
        // could draw: about 9 ms of work a case was left behind, a second by the end of a state, and the next class to
        // host a control timed out waiting for it to load (measured 2026-12-21 - a Low-priority item queued after a
        // state took as long to run as a freshly added element took to load).
        var caughtUp = new TaskCompletionSource();
        if (!Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()
                .TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => caughtUp.SetResult()))
            return;
        await caughtUp.Task;
    }

    private static async Task Run(RichEditor ed, Sink s, Command cmd)
    {
        if (cmd.Clipboard && !PutTextOnTheClipboard()) throw new ClipboardBusyException();
        cmd.Run(ed, s);
        await Settle(cmd.Clipboard);
    }

    private static string Where(Exception e)
        => string.Join(" < ", (e.StackTrace ?? "").Split('\n').Where(l => l.Contains("WinUIRichEditor.Controls") || l.Contains("WinUIRichEditor.Documents"))
            .Take(2).Select(l => l.Trim().Split(" in ")[0]));

    private static string Line(Exception e) => $"{e.GetType().Name}: {e.Message.Split('\n')[0]}";

    // Every command of a state: the keys and the API, then each enabled leaf of the state's context menu.
    private static List<Command> CommandsFor(RichEditor ed, State state, bool menus, Action<RichEditor>? configure)
    {
        var list = Commands().ToList();
        if (!menus || state.Menu == null) return list;
        List<(string path, bool clipboard)> paths = null!;
        UiThread.Run(() =>
        {
            var s = Prepare(ed, state, configure);
            paths = Leaves(state.Menu(ed, s).Items, "").Select(x => (x.path, ClipboardMenu.Contains(x.leaf.Text))).ToList();
        });
        foreach (var (path, clip) in paths.Where(p => WithClipboard || !p.clipboard))
            list.Add(new("menu:" + path, (e, s) => Invoke(Leaves(state.Menu(e, s).Items, "").First(x => x.path == path).leaf), clip));
        return list;
    }

    // Each case is its own marshalled body: UiThread gives a body 60 s, and a case that hangs is then named instead of
    // timing out a whole state. A timed-out body still runs on the UI thread, so the first one ends the test.
    private static List<string> ForEachState(IEnumerable<State> states, bool menus, Func<RichEditor, State, Command, Task<string?>> one,
                                             Action<RichEditor>? configure = null)
    {
        var ed = Shared.Value;
        var bad = new List<string>();
        _clipboardSkips = 0;
        int cases = 0;
        try
        {
            foreach (var state in states)
            {
                foreach (var cmd in CommandsFor(ed, state, menus, configure))
                {
                    string tag = $"{state.Name} x {cmd.Name}";
                    cases++;
                    try
                    {
                        UiThread.RunAsync(async () =>
                        {
                            try { if (await one(ed, state, cmd) is { } why) bad.Add($"{why} | {tag}"); }
                            catch (ClipboardBusyException) { _clipboardSkips++; }
                            catch (Exception e) { bad.Add($"{Line(e)} | {tag} @ {Where(e)}"); }
                        });
                    }
                    catch (TimeoutException) { bad.Add($"HANG (no end within the UI-thread budget) | {tag}"); return bad; }
                }
            }
        }
        finally
        {
            if (!bad.Any(b => b.StartsWith("HANG")))
                UiThread.Run(() =>
                {
                    ed.IsReadOnly = false; ed.AllowTables = true; ed.AllowImages = true;
                    ed.CancelFormatPainter();
                    ed.Document = new FlowDocument(); // leave the shared editor clean for whoever hosts next
                });
        }
        // A few busy-clipboard skips are the machine's; many mean the clipboard commands did not run at all.
        if (_clipboardSkips > Math.Max(5, cases / 50)) bad.Add($"{_clipboardSkips} of {cases} cases skipped: the OS clipboard stayed busy");
        return bad;
    }

    // ---- the matrix ----------------------------------------------------------------------------------------

    [Fact]
    public void Editing_EveryChangeIsOneUndoStep_ThatUndoAndRedoReproduce()
    {
        int changes = 0;
        var bad = ForEachState(States, menus: true, async (ed, state, cmd) =>
        {
            if (NotAnEdit(cmd.Name)) return null;
            var s = Prepare(ed, state);
            string before = Snapshot(ed);
            int n0 = UndoCount(ed);
            await Run(ed, s, cmd);
            string after = Snapshot(ed);
            int d = UndoCount(ed) - n0;
            if (after == before)
            {
                if (d != 0) return "an undo step that undoes nothing";
                // NotifyDocumentChanged is the host's word that it changed the model itself: the editor cannot see what.
                if (ed.IsModified && cmd.Name != "api:NotifyDocumentChanged") return "marked modified with nothing changed";
                return null;
            }
            changes++;
            if (d != 1) return $"{d} undo steps for one change";
            if (!ed.IsModified) return "changed but not marked modified";
            ed.Undo();
            if (Snapshot(ed) != before) return "Undo does not give the document back";
            ed.Redo();
            if (Snapshot(ed) != after) return "Redo does not give the edit back";
            return null;
        });
        Assert.True(bad.Count == 0, $"{bad.Count} failure(s):\n" + string.Join("\n", bad.Take(80)));
        Assert.True(changes > 1000, $"only {changes} commands changed the document: the matrix is not reaching the editor");
    }

    // A few states are enough below: what is asked does not depend on where the caret is.
    private static IEnumerable<State> SomeStates => States.Where(s => s.Name is "caret-mid-word" or "sel-across-table"
        or "caret-in-cell" or "cell-block-2x2" or "pic-selected" or "inline-pic-selected" or "inline-table-selected");

    [Fact]
    public void ReadOnly_NoCommandChangesRecordsOrMarksAnything()
    {
        var bad = ForEachState(SomeStates, menus: false, async (ed, state, cmd) =>
        {
            // A host's own calls: its page setup, and its word that it changed the model.
            if (NotAnEdit(cmd.Name) || cmd.Name == "api:NotifyDocumentChanged") return null;
            var s = Prepare(ed, state, e => e.IsReadOnly = true);
            string before = Snapshot(ed);
            await Run(ed, s, cmd);
            if (Snapshot(ed) != before) return "changed";
            if (ed.CanUndo) return "undo step";
            if (ed.IsModified) return "modified";
            return null;
        });
        Assert.True(bad.Count == 0, $"{bad.Count} failure(s):\n" + string.Join("\n", bad.Take(80)));
    }

    [Fact]
    public void WithTablesAndImagesOff_NoCommandBringsOneIn()
    {
        Action<RichEditor> off = e => { e.AllowTables = false; e.AllowImages = false; };
        var bad = ForEachState(SomeStates, menus: true, async (ed, state, cmd) =>
        {
            var s = Prepare(ed, state, off);
            var had = Count(ed.Document!);
            await Run(ed, s, cmd);
            var has = Count(ed.Document!);
            if (has.tables > had.tables) return "a table came in";
            if (has.pics > had.pics) return "a picture came in";
            return null;
        }, off);
        Assert.True(bad.Count == 0, $"{bad.Count} failure(s):\n" + string.Join("\n", bad.Take(80)));
    }

    // Where a host can leave the editor: no document, no caret (nothing was ever clicked), out of the visual tree
    // (a closed tab that still gets its commands).
    [Theory]
    [InlineData("no-document")]
    [InlineData("no-caret")]
    [InlineData("detached")]
    public void CalledInAStateAHostCanLeaveItIn_NoCommandThrows(string how)
    {
        var state = States.First(s => s.Name == "caret-mid-word");
        var bad = new List<string>();
        var ed = Shared.Value;
        try
        {
            foreach (var cmd in Commands())
            {
                if (how == "detached" && !cmd.Name.StartsWith("api:")) continue; // no key reaches a control that is not shown
                try
                {
                    UiThread.RunAsync(async () =>
                    {
                        var target = ed;
                        Sink s;
                        if (how == "detached")
                        {
                            target = new RichEditor { PageSize = RichEditorPageSize.Continuous };
                            s = Build();
                            target.Document = s.Doc;
                            state.Set(target, s);
                        }
                        else s = Prepare(ed, state);
                        if (how == "no-document") target.Document = null;
                        if (how == "no-caret")
                            foreach (var f in new[] { "_caret", "_selStart", "_selEnd" }) SetField(target, f, new TextPointer(null, 0));
                        try
                        {
                            await Run(target, s, cmd);
                            if (target.Document != null) ControlCommandFuzzTests.Check(target, cmd.Name);
                        }
                        catch (ClipboardBusyException) { _clipboardSkips++; }
                        catch (Exception e) { bad.Add($"{Line(e)} | {cmd.Name} @ {Where(e)}"); }
                    });
                }
                catch (TimeoutException) { bad.Add($"HANG (no end within the UI-thread budget) | {cmd.Name}"); break; }
            }
        }
        finally { if (!bad.Any(b => b.StartsWith("HANG"))) UiThread.Run(() => ed.Document = new FlowDocument()); }
        Assert.True(bad.Count == 0, $"{bad.Count} failure(s):\n" + string.Join("\n", bad.Take(80)));
    }

    // A host that reacts to an event by replacing or editing the document, while the command that raised it is still
    // on the stack (StatusChanged is raised from inside it) or right after. Then the user types on: the caret must be
    // in the document that is there.
    [Theory]
    [InlineData("status", "new-document")]
    [InlineData("status", "clear")]
    [InlineData("status", "undo")]
    [InlineData("status", "insert")]
    [InlineData("text", "new-document")]
    [InlineData("text", "insert")]
    [InlineData("selection", "clear")]
    public void AHostThatEditsFromAnEventHandler_LeavesAUsableEditor(string ev, string action)
    {
        var states = States.Where(s => s.Name is "caret-mid-word" or "caret-in-cell" or "sel-across-table");
        var ed = Shared.Value;
        int fired = 0; bool busy = false, armed = false;
        void React(object? sender, EventArgs e)
        {
            if (!armed || busy || fired >= 2) return;
            busy = true; fired++;
            try
            {
                switch (action)
                {
                    case "new-document": ed.Document = new FlowDocument(); break;
                    case "clear": ed.Clear(); break;
                    case "undo": ed.Undo(); break;
                    case "insert": ed.InsertText("R"); break;
                }
            }
            finally { busy = false; }
        }
        UiThread.Run(() =>
        {
            if (ev == "status") ed.StatusChanged += React;
            if (ev == "text") ed.TextChanged += React;
            if (ev == "selection") ed.SelectionChanged += React;
        });
        List<string> bad;
        try
        {
            bad = ForEachState(states, menus: false, async (e, state, cmd) =>
            {
                armed = false;
                var s = Prepare(e, state);
                fired = 0; armed = true;
                try
                {
                    await Run(e, s, cmd);
                    e.HandleCharacter('z');
                    e.HandleKeyDown(VirtualKey.Left, true, false, false);
                    e.HandleKeyDown(VirtualKey.Delete, false, false, false);
                    await Settle(false);
                }
                finally { armed = false; }
                ControlCommandFuzzTests.Check(e, cmd.Name);
                return null;
            });
        }
        finally
        {
            UiThread.Run(() =>
            {
                ed.StatusChanged -= React; ed.TextChanged -= React; ed.SelectionChanged -= React;
            });
        }
        Assert.True(bad.Count == 0, $"{bad.Count} failure(s):\n" + string.Join("\n", bad.Take(40)));
    }
}
