using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;

using Microsoft.UI.Xaml;

namespace WinUIRichEditor.Controls;

// Phase 5: clipboard. Copy/cut put plain text + HTML (CF_HTML) on the system clipboard and keep an
// internal rich snapshot for high-fidelity in-app paste. Paste priority: internal rich → external
// HTML → plain text (mirrors the Avalonia original).
public partial class RichEditor
{
    private FlowDocument? _internalClipboardDoc;
    private string? _internalClipboardText;

    // Windows lets one process open the clipboard at a time, and whatever watches it (clipboard history, a
    // clipboard manager, a remote-desktop client) opens it right after each change. A call landing in that
    // window fails with CLIPBRD_E_CANT_OPEN, and every call site below swallows it and moves on. Measured
    // 2026-09-24 on a dev machine: 6% of pastes lost the HTML read (a web page pasted as plain text, or
    // nothing when the text read failed too) and 6% of SetContent calls threw (the copy silently lost).
    // The window is milliseconds, so the calls retry that one error briefly; any other error is not retried.
    private const int ClipboardBusy = unchecked((int)0x800401D0); // CLIPBRD_E_CANT_OPEN
    private const int ClipboardAttempts = 10;
    private const int ClipboardRetryMs = 20;

    // The wait must be an await, never a sleep - for the synchronous SetContent/GetContent too. The watcher
    // that holds the clipboard is often reading it: it asks THIS process to render the formats we offered,
    // and that request is served on our UI thread. A Thread.Sleep retry blocks that thread, so the watcher
    // keeps the clipboard until it gives up and every retry fails (measured: 5 of 300 copies still lost with
    // 10 × 20 ms of sleeping; 0 with the same budget awaited).
    private static Task RetryWhileClipboardBusyAsync(Action call)
        => RetryWhileClipboardBusyAsync(() => { call(); return Task.FromResult(0); });

    private static async Task<T> RetryWhileClipboardBusyAsync<T>(Func<Task<T>> read)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { return await read(); }
            catch (Exception ex) when (ex.HResult == ClipboardBusy && attempt < ClipboardAttempts)
            {
                await Task.Delay(ClipboardRetryMs);
            }
        }
    }

    /// <summary>Copies the current selection to the clipboard (plain text + HTML). Also copies a
    /// block-selected object (table / image / inline table), which has no text selection.</summary>
    public Task CopyAsync()
    {
        // Block-selected object: copy the whole object (there is no text selection for these).
        if (_selectedBlock is { } blk)
        {
            if (blk is ImageBlock ib)
                return CopyImageToClipboardAsync(ib.RawBytes, ib.Image, false, ib.Width, ib.Height);
            return CopyBlockToClipboard(blk); // table, divider, …
        }
        if (_selectedInline is { } sinl)
            return CopyImageToClipboardAsync(sinl.img.RawBytes, sinl.img.Image, true, sinl.img.Width, sinl.img.Height);
        if (_selectedInlineTable is { } sit)
            return CopyTableToClipboard(sit.it.Table);

        // A rectangular table-cell block selection: copy just the selected cells as a sub-table (so an
        // in-app paste, and the HTML/RTF handed to Word/HWP, reproduce only the highlighted rectangle —
        // not the whole table the linear BuildSelectionDocument would clone). All of an INLINE table's cells
        // (a staged Ctrl+A) are that inline table, and copy as it (CopyTableToClipboard).
        if (CellBlockSelection() is { } cb)
            return cb.tb.Parent is InlineTable && cb.r0 == 0 && cb.c0 == 0
                   && cb.r1 == cb.tb.Rows - 1 && cb.c1 == cb.tb.Columns - 1
                ? CopyTableToClipboard(cb.tb)
                : CopyBlockToClipboard(cb.tb.Extract(cb.r0, cb.c0, cb.r1, cb.c1));

        if (!HasSelection) return Task.CompletedTask;
        var range = new TextRange(_selStart, _selEnd);
        return SetClipboardFromSelection(BuildSelectionDocument(range), range.GetText());
    }

    // Puts a selection sub-document on the system clipboard as plain text + HTML (CF_HTML) + RTF, and keeps
    // the internal rich snapshot for a loss-free in-app paste. RTF matters for tables: HWP (and Word)
    // import table structure far more reliably from RTF than from HTML — without it, a copied table pastes
    // into HWP as plain text. The internal/HTML/RTF read paths all understand these.
    private async Task SetClipboardFromSelection(FlowDocument selDoc, string plain)
    {
        // Plain text is built with LF between paragraphs; LF-only shows as a single line in many Windows
        // consumers (Notepad, native text boxes), so normalize to the platform newline (CRLF) before it
        // reaches the system clipboard. Store the SAME normalized form internally so the paste round-trip
        // guard (system GetTextAsync == _internalClipboardText) still holds after the OS hands text back
        // as CRLF — otherwise the high-fidelity in-app rich paste is silently missed.
        plain = plain.ReplaceLineEndings();

        var dp = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
        if (!string.IsNullOrEmpty(plain)) dp.SetText(plain);

        // One flavour at a time: each is handed to the package (which keeps its own copy) and let go before
        // the next is built. With a picture in the selection both carry its bytes as text — base64 in the
        // HTML twice over (the fragment and CF_HTML), hex in the RTF — and building all of them before
        // handing any over held 93 MB of strings at once for one 10 MB picture (CopyAllocationProbeTests).
        string? html = BuildSelectionHtml(selDoc);
        if (!string.IsNullOrEmpty(html))
            try { dp.SetHtmlFormat(HtmlFormatHelper.CreateHtmlFormat(html)); }
            catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
        html = null;

        string? rtf = null;
        // RTF is best-effort
        try { rtf = RtfDocumentFormatter.Write(selDoc); }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
        if (!string.IsNullOrEmpty(rtf))
            try { dp.SetRtf(rtf); }
            catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
        rtf = null;

        _internalClipboardDoc = selDoc.Clone();
        _internalClipboardText = plain;
        try { await RetryWhileClipboardBusyAsync(() => Clipboard.SetContent(dp)); }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
    }

    /// <summary>Cuts the current selection (copy + delete). Also cuts a block-selected object.</summary>
    public async Task CutAsync()
    {
        if (IsReadOnly) return;
        // Delete BEFORE awaiting the copy. What is copied is captured synchronously when CopyAsync starts, but
        // the clipboard write may wait for a busy clipboard (RetryWhileClipboardBusyAsync), and during that wait
        // the UI thread handles input - a keystroke could move the selection, and the cut would delete that.
        if (HasBlockSelection)
        {
            var copyObject = CopyAsync();
            DeleteSelectedObject(); // pushes its own undo checkpoint + AfterEdit
            await copyObject;
            return;
        }
        if (!HasSelection) return;
        // A cell block takes its cells with it — the whole table, whole rows (it spans every column) or whole columns
        // (it spans every row); any other rectangle leaves its cells empty, as Delete does (as upstream, 2026-11-09).
        if (CellBlockSelection() is { } cb)
        {
            var tb = cb.tb;
            bool allRows = cb.r0 == 0 && cb.r1 == tb.Rows - 1, allCols = cb.c0 == 0 && cb.c1 == tb.Columns - 1;
            if (allRows && allCols)
            {
                var copyTable = CopyAsync();
                ClearObjectSelection();
                if (tb.Parent is InlineTable it && it.Parent is Paragraph host) _selectedInlineTable = (host, it);
                else _selectedBlock = tb;
                DeleteSelectedObject(); // pushes its own undo checkpoint + AfterEdit
                await copyTable;
                return;
            }
            if (allRows || allCols)
            {
                var copyCells = CopyAsync();
                PushUndo(null);
                if (allCols)
                {
                    for (int r = cb.r1; r >= cb.r0; r--) tb.DeleteRow(r);
                    UpdateParents(Document!);
                    SetCaretToCell(CellCaretTarget(tb, Math.Min(cb.r0, tb.Rows - 1), 0));
                }
                else
                {
                    for (int c = cb.c1; c >= cb.c0; c--) tb.DeleteColumn(c);
                    UpdateParents(Document!);
                    SetCaretToCell(CellCaretTarget(tb, 0, Math.Min(cb.c0, tb.Columns - 1)));
                }
                AfterStructuralEdit(tb);
                await copyCells;
                return;
            }
        }
        var copy = CopyAsync();
        if (!SelectionDeleteIsNoOp()) PushUndo(null); // empty cells: an undo step that undid nothing
        DeleteSelectionCore();
        AfterEdit();
        await copy;
    }

    // Copies a whole block object selected as an object (table, divider, …). Builds a one-block selection
    // document so the internal-rich and HTML clipboards reproduce the structure on paste (an in-app paste
    // re-inserts the real block; Word/HWP/Excel receive the <table> HTML and TSV text).
    private Task CopyBlockToClipboard(Block block)
    {
        var selDoc = new FlowDocument();
        selDoc.Blocks.Add((Block)block.Clone());
        return SetClipboardFromSelection(selDoc, BlockPlainText(block));
    }

    // Copies a table as what it is. An inline table ("treat as character") goes out as a one-paragraph fragment
    // holding it, which paste puts at the caret as an inline table (InsertDocumentAtCaret → InsertInlinesAtCaret);
    // it came back a block table, splitting the paragraph it was pasted into (user decision, 2026-09-13). The
    // HTML and RTF built from that fragment carry the inline marker, so a paste of them into this editor stays
    // inline too. Any other table copies as a block.
    private Task CopyTableToClipboard(TableBlock tb)
    {
        if (tb.Parent is not InlineTable it) return CopyBlockToClipboard(tb);
        var line = new Paragraph();
        line.Inlines.Add((Inline)it.Clone());
        var selDoc = new FlowDocument();
        selDoc.Blocks.Add(line);
        return SetClipboardFromSelection(selDoc, BlockPlainText(tb));
    }

    // Plain-text projection of a single block: a table becomes TSV (tab between cells, newline between
    // rows) so the system clipboard text is meaningful for Excel/Notepad and the internal round-trip guard
    // (clipText == _internalClipboardText) matches; other blocks reuse PlainTextOf.
    private static string BlockPlainText(Block block)
    {
        if (block is TableBlock tb)
        {
            var sb = new System.Text.StringBuilder();
            for (int r = 0; r < tb.Rows; r++)
            {
                for (int c = 0; c < tb.Columns; c++)
                {
                    if (c > 0) sb.Append('\t');
                    sb.Append(CellPlainText(tb.Cells[r][c]));
                }
                if (r < tb.Rows - 1) sb.Append('\n');
            }
            return sb.ToString();
        }
        var fd = new FlowDocument();
        fd.Blocks.Add(block);
        return PlainTextOf(fd);
    }

    private static string CellPlainText(TableCell cell)
    {
        var sb = new System.Text.StringBuilder();
        bool first = true;
        foreach (var b in cell.Blocks)
            if (b is Paragraph p)
            {
                if (!first) sb.Append(' ');
                first = false;
                foreach (var inl in p.Inlines) if (inl is Run r && r.Text != null) sb.Append(r.Text);
            }
        return sb.ToString();
    }

    private int _pasteGeneration; // see Stale() in PasteAsync

    /// <summary>Pastes clipboard content at the caret (internal rich → RTF → HTML → image → TSV → plain
    /// text). When <paramref name="plainOnly"/> is <see langword="true"/> (Ctrl+Shift+V) every rich format
    /// is skipped and only the plain text is inserted.</summary>
    public async Task PasteAsync(bool plainOnly = false)
    {
        if (IsReadOnly || Document == null || _caret.Paragraph == null) return;
        // Every await below can outlast a change of document or of read-only (a pasted page's pictures download for up to
        // 5 s); the paste then landed in the newly loaded document, or in one that had gone read-only. Checked before each
        // insert's undo step. (Upstream code review, 2026-11-01.)
        // A newer paste is stale-making too: two pastes whose awaits interleave inserted out of order (upstream #116).
        var pasteInto = Document;
        int pasteGen = ++_pasteGeneration;
        bool Stale() => !ReferenceEquals(Document, pasteInto) || IsReadOnly || pasteGen != _pasteGeneration;
        DataPackageView view;
        try { view = await RetryWhileClipboardBusyAsync(() => Task.FromResult(Clipboard.GetContent())); }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); return; }

        string? clipText = null;
        if (view.Contains(StandardDataFormats.Text))
        {
            try { clipText = await RetryWhileClipboardBusyAsync(() => view.GetTextAsync().AsTask()); }
            catch (Exception ex) { RichEditorDiagnostics.Report(ex); clipText = null; }
        }

        // 1) Internal rich snapshot — only when the system clipboard text still matches what we copied.
        if (!plainOnly && AllowRichPaste && _internalClipboardDoc != null && clipText != null && clipText == _internalClipboardText)
        {
            var snapshot = AdaptToCapabilities(_internalClipboardDoc.Clone(), out bool emptied);
            if (emptied) return; // everything it held is disallowed here: nothing to paste
            if (Stale()) return;
            PushUndo(null);
            if (HasSelection) DeleteSelectionCore();
            InsertDocumentAtCaret(snapshot);
            AfterEdit();
            return;
        }

        // 2) External RTF (Word/HWP): tried before CF_HTML because RTF embeds image bytes, whereas
        //    Word's CF_HTML only references temp files that may already be gone.
        if (!plainOnly && AllowRichPaste && view.Contains(StandardDataFormats.Rtf))
        {
            try
            {
                string rtf = await RetryWhileClipboardBusyAsync(() => view.GetRtfAsync().AsTask());
                if (!string.IsNullOrEmpty(rtf) && RtfDocumentFormatter.LooksLikeRtf(rtf))
                {
                    var parsedRtf = RtfDocumentFormatter.Parse(rtf);
                    if (!IsEmptyContent(parsedRtf))
                    {
                        FlowDocument chosen = parsedRtf;
                        // HWP/Word often embed pictures as WMF/EMF, which the RTF parser can't decode.
                        // When the RTF clearly carried pictures we lost, prefer the HTML flavor if IT
                        // yields images (data: URIs or clipboard temp files); otherwise keep the RTF
                        // result — its table fidelity is better.
                        if (!HasAnyImage(parsedRtf) && rtf.Contains(@"\pict") && view.Contains(StandardDataFormats.Html))
                        {
                            try
                            {
                                string cfhtml0 = await RetryWhileClipboardBusyAsync(() => view.GetHtmlFormatAsync().AsTask());
                                string frag0 = ExtractHtmlFragment(cfhtml0);
                                if (!string.IsNullOrWhiteSpace(frag0))
                                {
                                    var hd = await HtmlDocumentFormatter.ParseHtmlAsync(frag0, AllowImages && AllowLocalFileImagesOnPaste, AllowImages && AllowRemoteImagesOnPaste);
                                    if (HasAnyImage(hd)) chosen = FitWebTables(hd);
                                }
                            }
                            // keep the RTF result
                            catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
                        }
                        chosen = AdaptToCapabilities(chosen, out bool emptiedRtf);
                        if (emptiedRtf) return;
                        if (Stale()) return;
                        PushUndo(null);
                        if (HasSelection) DeleteSelectionCore();
                        InsertDocumentAtCaret(chosen);
                        AfterEdit();
                        return;
                    }
                }
            }
            // fall through to HTML/plain
            catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
        }

        // 3) External HTML.
        if (!plainOnly && AllowRichPaste && view.Contains(StandardDataFormats.Html))
        {
            try
            {
                string cfhtml = await RetryWhileClipboardBusyAsync(() => view.GetHtmlFormatAsync().AsTask());
                string fragment = ExtractHtmlFragment(cfhtml);
                if (!string.IsNullOrWhiteSpace(fragment))
                {
                    // Async: remote (http) images download off the UI thread so a slow network can't freeze
                    // the paste (the model build itself still runs on the UI thread inside ParseHtmlAsync).
                    var pd = AdaptToCapabilities(
                        await HtmlDocumentFormatter.ParseHtmlAsync(fragment, AllowImages && AllowLocalFileImagesOnPaste, AllowImages && AllowRemoteImagesOnPaste),
                        out bool emptiedHtml);
                    if (emptiedHtml) return;
                    if (Stale()) return;
                    // A fragment that gives nothing (a picture that could not be read: Chrome's "Copy image" is one <img>
                    // beside the bitmap) deleted the selection, put in nothing, and the bitmap was never tried.
                    if (!IsEmptyContent(pd))
                    {
                        PushUndo(null);
                        if (HasSelection) DeleteSelectionCore();
                        InsertDocumentAtCaret(FitWebTables(pd));
                        AfterEdit();
                        return;
                    }
                }
            }
            // fall through to image/TSV/plain text
            catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
        }

        // 4) Bitmap image (e.g. a screenshot or copied picture). An image copied in-app carries our own
        //    original bytes (no PNG re-encode) plus an "inline;w;h" meta restoring inline-ness and size.
        if (!plainOnly && AllowRichPaste && AllowImages
            && (view.Contains(StandardDataFormats.Bitmap) || view.Contains(ImageBytesFormat)))
        {
            try
            {
                var meta = await TryGetImageMetaAsync(view);
                var bytes = await TryGetOwnImageBytesAsync(view) ?? await ReadClipboardBitmapBytesAsync(view);
                if (bytes is { Length: > 0 })
                {
                    // Snapshot BEFORE deleting the replaced selection, so one undo restores both the
                    // removed image and the text it replaced (the insert must not push its own step).
                    if (Stale()) return;
                    PushUndo(null);
                    if (HasSelection) DeleteSelectionCore();
                    if (meta is { Inline: true } im)
                        InsertInlineImage(bytes, null, im.W, im.H, pushUndo: false);
                    else
                        // Our own picture (it has the meta) goes back as it was; one from elsewhere comes in.
                        InsertImageBlock(meta == null ? ImageDecoder.Upright(bytes) : bytes, null, meta?.W ?? 0, meta?.H ?? 0, pushUndo: false);
                    return;
                }
            }
            // fall through to TSV/plain text
            catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
        }

        // 5) Tab-separated text (e.g. Excel/HWP cells copied without HTML) -> rebuild as a table.
        if (!plainOnly && AllowRichPaste && AllowTables && CaretCanHostBlock && !string.IsNullOrEmpty(clipText) && LooksTabular(clipText!))
        {
            if (Stale()) return;
            PushUndo(null);
            InsertTableFromTsv(clipText!);
            AfterEdit();
            return;
        }

        // 6) Plain text. Multi-line text splits into PARAGRAPHS (Word/HWP behavior — Enter = new
        //    paragraph in this model); single-line text splices inline.
        if (clipText != null && !Stale()) InsertPlainTextBlock(clipText);
    }

    // Inserts plain text at the caret, mapping newlines to paragraph breaks — each line a paragraph with the caret
    // paragraph's format and the caret's character format (PlainLineParagraphs, the same rule as upstream's; they were
    // plain body paragraphs, 2026-11-09). Falls back to the inline InsertText for single-line text (keeps its
    // formatting-inheritance and undo-coalescing behavior).
    private void InsertPlainTextBlock(string text)
    {
        text = NormalizeLineBreaks(text);
        if (!text.Contains('\n')) { InsertText(text); return; }
        if (Document == null || IsReadOnly || _caret.Paragraph == null) return;
        PushUndo(null);
        if (HasSelection) DeleteSelectionCore();
        if (_caret.Paragraph is not { } p) return;
        var pd = new FlowDocument();
        foreach (var b in PlainLineParagraphs(text, p, _caret.Offset)) pd.Blocks.Add(b);
        // A format turned on at the caret is for what goes in next, as it is for a single pasted line (InsertText). It
        // was passed over, and then went on what was typed after the paste.
        if (_pendingCaretStyles is { Count: > 0 } armed)
            foreach (var run in pd.Blocks.OfType<Paragraph>().SelectMany(q => q.Inlines.OfType<Run>()))
                foreach (var style in armed) style(run);
        _pendingCaretStyles = null;
        InsertDocumentAtCaret(pd);
        AfterEdit();
    }

    // Plain text of several lines as paragraphs to splice in at the caret: one per line, each with the format of the
    // paragraph the caret is in and the character format typing there would use (TypingSource; an empty heading's
    // preset) — so lines pasted into a list item are list items, as in Word. A link at the caret does not carry over.
    // One rule for both controls (2026-11-09).
    private static List<Block> PlainLineParagraphs(string text, Paragraph caretParagraph, int offset)
    {
        var (src, _, _, _) = TypingSource(caretParagraph, offset);
        var blocks = new List<Block>();
        foreach (var line in text.Split('\n'))
        {
            var p = new Paragraph();
            p.CopyFormatFrom(caretParagraph);
            var run = src != null ? (Run)src.Clone() : new Run();
            if (src == null && HeadingStyle.IsHeading(caretParagraph.HeadingLevel)) HeadingStyle.ApplyPreset(run, caretParagraph.HeadingLevel);
            run.Text = line;
            run.NavigateUri = null;
            run.Parent = p;
            p.Inlines.Add(run);
            blocks.Add(p);
        }
        return blocks;
    }

    // Application-private clipboard formats: the image's original encoded bytes (base64, so an in-editor
    // copy/paste round-trips without re-encoding to PNG) plus a small meta string "inline;width;height" (so
    // an inline image pastes back as inline at its displayed size). A decoded bitmap is written alongside
    // them for other applications.
    private const string ImageBytesFormat = "WinUIRichEditor.Image";
    private const string ImageMetaFormat = "WinUIRichEditor.ImageMeta";

    /// <summary>Copies an image to the system clipboard. Writes a decoded bitmap (for other apps) plus the
    /// original encoded bytes and an "inline;w;h" meta string (for a loss-free in-app round-trip that
    /// restores inline-ness and the displayed size). Encodes the decoded bitmap to PNG when no original
    /// bytes are available.</summary>
    internal async Task CopyImageToClipboardAsync(byte[]? raw, Microsoft.Graphics.Canvas.CanvasBitmap? bmp,
        bool inline = false, double width = 0, double height = 0)
    {
        byte[]? bytes = raw ?? ImageEncoder.ToPngBytes(bmp);
        if (bytes is not { Length: > 0 }) return;

        // The internal rich snapshot is now stale; clear it so it can't hijack the next paste.
        _internalClipboardDoc = null;
        _internalClipboardText = null;

        try
        {
            var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            using (var w = new Windows.Storage.Streams.DataWriter(stream))
            {
                w.WriteBytes(bytes);
                await w.StoreAsync();
                await w.FlushAsync();
                w.DetachStream();
            }
            stream.Seek(0);
            var reference = Windows.Storage.Streams.RandomAccessStreamReference.CreateFromStream(stream);
            var dp = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            dp.SetBitmap(reference);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            dp.SetData(ImageMetaFormat, $"{(inline ? 1 : 0)};{width.ToString(inv)};{height.ToString(inv)}");
            // Original bytes (base64) only when we have them — avoids the PNG re-encode on in-app paste.
            if (raw is { Length: > 0 }) dp.SetData(ImageBytesFormat, Convert.ToBase64String(raw));
            await RetryWhileClipboardBusyAsync(() => Clipboard.SetContent(dp));
        }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
    }

    // The application-private original bytes (base64) when present, decoded back to the raw encoded image.
    private static async Task<byte[]?> TryGetOwnImageBytesAsync(DataPackageView view)
    {
        if (!view.Contains(ImageBytesFormat)) return null;
        try
        {
            if (await ReadClipboardStringAsync(view, ImageBytesFormat) is { Length: > 0 } b64)
                return Convert.FromBase64String(b64);
        }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
        return null;
    }

    // The application-private "inline;w;h" meta string, parsed. Null when absent or malformed.
    private static async Task<(bool Inline, double W, double H)?> TryGetImageMetaAsync(DataPackageView view)
    {
        if (!view.Contains(ImageMetaFormat)) return null;
        string? meta;
        try { meta = await ReadClipboardStringAsync(view, ImageMetaFormat); }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); return null; }
        if (string.IsNullOrEmpty(meta)) return null;
        var parts = meta.Split(';');
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (parts.Length != 3
            || !int.TryParse(parts[0], out int inl)
            || !double.TryParse(parts[1], System.Globalization.NumberStyles.Float, inv, out double w)
            || !double.TryParse(parts[2], System.Globalization.NumberStyles.Float, inv, out double h)
            || !double.IsFinite(w) || !double.IsFinite(h) || w < 0 || h < 0) // another app can write this format too
            return null;
        return (inl == 1, w, h);
    }

    // A string we put on the clipboard under a private format. Only while the DataPackage is still ours and
    // unflushed does it come back as that string; once Windows holds it — a copy in ANOTHER app, or after
    // Clipboard.Flush() — it is a stream of UTF-16LE with a terminating NUL. Reading only the string form made
    // the private image formats work inside one process and never between apps (2026-10-15).
    private static async Task<string?> ReadClipboardStringAsync(DataPackageView view, string format)
    {
        object data = await RetryWhileClipboardBusyAsync(() => view.GetDataAsync(format).AsTask());
        if (data is string s) return s;
        Windows.Storage.Streams.IRandomAccessStream stream;
        try { stream = WinRT.CastExtensions.As<Windows.Storage.Streams.IRandomAccessStream>(data); }
        catch (Exception) { return null; } // null, or neither form: not something we wrote
        using (stream)
        {
            uint size = (uint)stream.Size;
            if (size == 0) return null;
            var bytes = new byte[size];
            using var reader = new Windows.Storage.Streams.DataReader(stream);
            await reader.LoadAsync(size);
            reader.ReadBytes(bytes);
            return System.Text.Encoding.Unicode.GetString(bytes).TrimEnd('\0');
        }
    }

    private static async Task<byte[]?> ReadClipboardBitmapBytesAsync(DataPackageView view)
    {
        var bmpRef = await RetryWhileClipboardBusyAsync(() => view.GetBitmapAsync().AsTask());
        using var stream = await bmpRef.OpenReadAsync();
        uint size = (uint)stream.Size;
        if (size == 0) return null;
        var bytes = new byte[size];
        using var reader = new Windows.Storage.Streams.DataReader(stream);
        await reader.LoadAsync(size);
        reader.ReadBytes(bytes);
        return bytes;
    }

    // Heuristic for "this plain text is a copied spreadsheet grid". Every non-empty line must contain a
    // tab, and at least one line must have 2+ non-empty cells (so tab-indented prose isn't mistaken for
    // a table).
    internal static bool LooksTabular(string text)
    {
        bool anyMultiCell = false;
        foreach (var line in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            if (line.Length == 0) continue;
            if (!line.Contains('\t')) return false;
            int nonEmpty = 0;
            foreach (var f in line.Split('\t')) if (!string.IsNullOrWhiteSpace(f)) nonEmpty++;
            if (nonEmpty >= 2) anyMultiCell = true;
        }
        return anyMultiCell;
    }

    internal void InsertTableFromTsv(string text)
    {
        if (Document == null) return;
        var lines = new List<string>(text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'));
        lines.RemoveAll(l => l.Length == 0);
        if (lines.Count == 0) return;
        // The rows are the lines; another break character inside a field is a line break in that cell.
        for (int i = 0; i < lines.Count; i++) lines[i] = NormalizeLineBreaks(lines[i]);

        // A cell block is where the grid starts, not a bound: rows are added past it as from a caret in a cell (as
        // upstream, 2026-12-03 — filling only the block put one value into a one-cell F5 block).
        if (CellBlockSelection() is { } cb)
        {
            FillTableCellsFromTsv(cb.tb, cb.r0, cb.c0, lines);
            return;
        }
        // A selection that reaches into the table from outside it is replaced and the grid goes in as a new table; one
        // inside the table is not deleted — filling replaces the caret cell whole, and deleting first emptied the other
        // cells a selection across cells touched (as upstream, 2026-12-03). Either way across the table's edge: a
        // selection from a cell to past the table left the caret in the cell once deleted, and filling that cell took
        // its unselected text too (1.4.0 audit, as upstream).
        bool acrossTheTable = HasSelection
            && !ReferenceEquals(_selStart.Paragraph is { } sp ? FindCell(sp)?.tb : null,
                                _selEnd.Paragraph is { } ep ? FindCell(ep)?.tb : null);
        if (acrossTheTable) DeleteSelectionCore();
        if (!acrossTheTable && _caret.Paragraph is { } cp && FindCell(cp) is { } cellLoc)
        {
            FillTableCellsFromTsv(cellLoc.tb, cellLoc.r, cellLoc.c, lines);
            return;
        }
        // Any other selection is replaced, as every paste replaces it (as upstream): the block went in after it and the
        // selected text stayed.
        if (HasSelection) DeleteSelectionCore();
        if (_caret.Paragraph is { } caretP && TableNesting.DepthAt(caretP) >= TableNesting.Max)
        {
            InsertPlainNoUndo(text);
            return;
        }

        int cols = new ImportCellBudget().Columns(lines.Count, lines.Max(ValuesIn), lines.Sum(l => (long)ValuesIn(l)));
        var tb = new TableBlock(lines.Count, cols);
        for (int r = 0; r < lines.Count; r++)
        {
            var parts = lines[r].Split('\t');
            for (int c = 0; c < cols; c++)
                ((Run)tb.Cells[r][c].Para.Inlines[0]).Text = c < parts.Length ? parts[c] : "";
        }
        InsertBlockAtCaret(tb);
    }

    private static int ValuesIn(string line) => line.Count(c => c == '\t') + 1;

    // Fills the table from the anchor of (startR, startC), a line per row: rows are added at the bottom, as many as the lines
    // take (short lines to a wide table: within the bound of ImportCellBudget), values past the right edge are dropped. A merged cell takes one value (its anchor), and a value that lands
    // on a cell covered from above is dropped, so the rest of the line keeps its columns. A filled cell keeps its first
    // paragraph's format and the format typing there would use; a link is not kept. (As upstream,
    // 2026-12-03: a merge took a value per column it spanned, and every format was lost.)
    private void FillTableCellsFromTsv(TableBlock tb, int startR, int startC, List<string> lines)
    {
        var (r0, c0) = tb.AnchorOf(startR, startC);
        long room = (TableBlock.MaxImportCells + 2 * lines.Sum(l => (long)ValuesIn(l))) / Math.Max(1, tb.Columns);
        tb.AppendRows((int)Math.Min(room, r0 + lines.Count - tb.Rows));
        Paragraph? lastPara = null;
        int r = r0;
        for (int li = 0; li < lines.Count && r < tb.Rows; li++, r++)
        {
            var parts = lines[li].Split('\t');
            int c = c0;
            for (int pi = 0; pi < parts.Length && c < tb.Columns; pi++)
            {
                var (ar, ac) = tb.AnchorOf(r, c);
                var (cs, _) = tb.SpanOf(ar, ac);
                if (ar == r)
                    lastPara = SetCellTextKeepingFormat(tb.Cells[ar][ac], parts[pi]);
                c = ac + Math.Max(1, cs);
            }
        }
        if (Document != null) UpdateParents(Document);
        InvalidateTableMeasure(tb);
        if (lastPara != null)
        {
            _caret = new TextPointer(lastPara, GetParagraphLength(lastPara));
            CollapseSelectionToCaret();
        }
    }

    private static Paragraph SetCellTextKeepingFormat(TableCell cell, string val)
    {
        var firstPara = cell.Blocks.OfType<Paragraph>().FirstOrDefault();
        var srcRun = firstPara != null ? TypingSource(firstPara, 0).Run : null;
        var p = firstPara != null ? firstPara.CloneFormat() : new Paragraph();
        p.Parent = cell;
        var run = srcRun != null ? (Run)srcRun.Clone() : new Run();
        if (srcRun == null && HeadingStyle.IsHeading(p.HeadingLevel)) HeadingStyle.ApplyPreset(run, p.HeadingLevel);
        run.Text = val;
        run.NavigateUri = null;
        run.Parent = p;
        p.Inlines.Add(run);
        cell.Blocks.Clear();
        cell.Blocks.Add(p);
        return p;
    }

    // Inserts a block (table/image/divider) at the caret, splitting the caret paragraph so the block
    // lands between the head and the remainder. Works in any block container — top-level Document.Blocks
    // or a table cell's block list (rule #3: containers generalize) — so tables/dividers nest in cells.
    private void InsertBlockAtCaret(Block block)
    {
        if (Document == null) return;
        MoveCaretToInsertionPoint();
        if (_caret.Paragraph is not { } p) return;
        if (!TableNesting.Fits(p, block)) return;
        IList<Block>? container = p.Parent switch
        {
            FlowDocument d => d.Blocks,
            TableCell tc => tc.Blocks,
            _ => null
        };
        if (container == null) return;
        int idx = container.IndexOf(p);
        if (idx < 0) return;

        // At the paragraph's start the block goes BEFORE it, at its end AFTER it; only in between does the paragraph
        // split. Always splitting left an empty paragraph ahead of (or behind) the block (upstream round 34 — the
        // rule DropBlock already had). An empty paragraph takes the block after it, as before.
        int len = GetParagraphLength(p);
        int off = Math.Clamp(_caret.Offset, 0, len);
        if (len > 0 && (off == 0 || off == len))
        {
            block.Parent = p.Parent;
            container.Insert(off == 0 ? idx : idx + 1, block);
            UpdateParents(Document); // NormalizeBlocks puts a paragraph after a block that ends the list
            int bi = container.IndexOf(block);
            var landing = bi + 1 < container.Count && container[bi + 1] is Paragraph next ? next : p;
            _caret = new TextPointer(landing, 0);
            CollapseSelectionToCaret();
            return;
        }

        int splitIdx = SplitInlinesAt(p, _caret.Offset);
        // The tail is the same paragraph's continuation, so it keeps the FULL paragraph format
        // (the old two-field copy dropped list/heading/spacing/quote across a block insert).
        var tail = p.CloneFormat();
        while (p.Inlines.Count > splitIdx)
        {
            var inl = p.Inlines[splitIdx];
            p.Inlines.RemoveAt(splitIdx);
            inl.Parent = tail;
            tail.Inlines.Add(inl);
        }
        if (tail.Inlines.Count == 0) tail.Inlines.Add(new Run { Text = "" });
        if (p.Inlines.Count == 0) p.Inlines.Add(new Run { Text = "" });
        block.Parent = p.Parent;
        tail.Parent = p.Parent;
        container.Insert(idx + 1, block);
        container.Insert(idx + 2, tail);

        _caret = new TextPointer(tail, 0);
        CollapseSelectionToCaret();
        UpdateParents(Document);
    }

    // True when the caret paragraph lives in a container that can receive a sibling block. Checked
    // BEFORE PushUndo so an impossible insert doesn't leave an empty undo step.
    private bool CaretCanHostBlock
        => _caret.Paragraph is { } p && (p.Parent is FlowDocument or TableCell);

    // file:// images in pasted HTML are blocked by default (don't read arbitrary local files on paste).
    // The HTML parser still allows paths under %TEMP% even when this is false — Word/HWP CF_HTML
    // reference the images they just copied via clipboard temp files (see HtmlDocumentFormatter.LoadImage).
    private bool AllowLocalFileImagesOnPaste => false;

    // The copied part of CF_HTML: between its two comments, or where the header says. HtmlFormatHelper.GetStaticFragment cuts
    // the same part but cleans it as well: a picture written into the page lost its address (<img src="data:…">), hidden text
    // its `hidden`, a percent-encoded path its letters, and a style what that function does not know. The reader takes markup
    // from anywhere and leaves scripts and script links out itself.
    internal static string ExtractHtmlFragment(string raw)
    {
        const string startMark = "<!--StartFragment-->", endMark = "<!--EndFragment-->";
        raw = raw.TrimEnd('\0');
        // The first and the LAST: a page keeps the comments of what was once pasted into it.
        int from = raw.IndexOf(startMark, StringComparison.OrdinalIgnoreCase), to = raw.LastIndexOf(endMark, StringComparison.OrdinalIgnoreCase);
        bool marked = from >= 0 && to >= from + startMark.Length;
        if (marked) from += startMark.Length;

        if (!raw.StartsWith("Version:", StringComparison.OrdinalIgnoreCase)) return marked ? raw[from..to] : raw;
        int markup = raw.IndexOf('<');
        if (markup < 0) return ""; // a header and nothing else

        // The header wins when what it states holds the comments (which are then the page's own); the comments when it does not:
        // programs that count letters for bytes state a place inside or before the text.
        int start = CharAt(raw, HeaderNumber(raw.AsSpan(0, markup), "StartFragment:")), end = CharAt(raw, HeaderNumber(raw.AsSpan(0, markup), "EndFragment:"));
        if (start >= markup && end >= start && (!marked || (start <= from && end >= to))) return raw[start..end];
        return marked ? raw[from..to] : raw[markup..];
    }

    private static long HeaderNumber(ReadOnlySpan<char> header, string name)
    {
        int at = header.IndexOf(name, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return -1;
        var rest = header[(at + name.Length)..];
        int line = rest.IndexOfAny('\r', '\n');
        return long.TryParse(line < 0 ? rest : rest[..line], System.Globalization.NumberStyles.AllowLeadingWhite | System.Globalization.NumberStyles.AllowTrailingWhite,
            System.Globalization.CultureInfo.InvariantCulture, out long n) ? n : -1;
    }

    // Where in the string a place counted in UTF-8 bytes is, or -1 when it is outside or inside a character.
    private static int CharAt(string s, long bytes)
    {
        int i = 0;
        for (; bytes > 0 && i < s.Length; i++) bytes -= s[i] < 0x80 ? 1 : s[i] < 0x800 || char.IsSurrogate(s[i]) ? 2 : 3;
        return bytes == 0 ? i : -1;
    }

    // Whether a parsed document contains any image (block or inline, at any table nesting depth).
    private static bool HasAnyImage(FlowDocument d)
    {
        static bool InBlocks(System.Collections.Generic.IEnumerable<Block> blocks)
        {
            foreach (var b in blocks)
            {
                switch (b)
                {
                    case ImageBlock: return true;
                    case Paragraph p:
                        foreach (var inl in p.Inlines)
                        {
                            if (inl is InlineImage) return true;
                            if (inl is InlineTable it)
                                foreach (var row in it.Table.Cells)
                                    foreach (var cell in row)
                                        if (InBlocks(cell.Blocks)) return true;
                        }
                        break;
                    case TableBlock tb:
                        foreach (var row in tb.Cells)
                            foreach (var cell in row)
                                if (InBlocks(cell.Blocks)) return true;
                        break;
                }
            }
            return false;
        }
        return InBlocks(d.Blocks);
    }

    /// <summary>Identifies the <see cref="AllowRemoteImagesOnPaste"/> dependency property.</summary>
    public static readonly DependencyProperty AllowRemoteImagesOnPasteProperty = DependencyProperty.Register(
        nameof(AllowRemoteImagesOnPaste), typeof(bool), typeof(RichEditor), new PropertyMetadata(true));

    /// <summary>Whether parsing HTML may download remote (http/https) images. Default true; set false
    /// for privacy-sensitive hosts — markup can reference tracking pixels, and loading it would
    /// otherwise issue network requests. Downloads are capped at 20MB per image and ~5s per parse.
    /// <para>Despite the name this governs every HTML entry point, not only paste:
    /// <see cref="LoadHtmlAsync"/> (the one other path that actually reaches the network) plus
    /// <see cref="LoadHtml"/>/<see cref="InsertHtml"/>, which are threaded for consistency even though
    /// the synchronous parser never performs network I/O.</para></summary>
    public bool AllowRemoteImagesOnPaste
    {
        get => (bool)GetValue(AllowRemoteImagesOnPasteProperty);
        set => SetValue(AllowRemoteImagesOnPasteProperty, value);
    }

    // A trimmed FlowDocument for the current selection that preserves each paragraph's
    // list/heading/alignment/indent/background AND inline images, and keeps whole tables / block images /
    // dividers the selection spans — so internal copy/paste (and copied-out HTML) round-trips structure,
    // not just runs. Mirrors the Avalonia original's CaptureBlockStructure + CloneParagraphRange. A selection
    // inside one paragraph's inline tables or one cell is taken paragraph by paragraph (FlattenSelection).
    //
    // What it holds is what Delete removes: both go by the range's covered parts (TextRange.Covered). A table an
    // endpoint lies in is copied with only its covered text — it used to be copied whole while Delete cleared only
    // the covered cells, and the paragraph holding an inline table an endpoint lies in was copied to its end
    // (pre-publish audit, 2026-10-18: a cut pasted back more than it took).
    private FlowDocument BuildSelectionDocument(TextRange range)
    {
        var doc = new FlowDocument();
        var sp = range.Start.Paragraph;
        var ep = range.End.Paragraph;
        if (Document == null || sp == null || ep == null) return BuildInlineSelectionDocument(range);

        var startTop = FindTopLevelBlock(sp);
        var endTop = FindTopLevelBlock(ep);
        int si = startTop != null ? Document.Blocks.IndexOf(startTop) : -1;
        int ei = endTop != null ? Document.Blocks.IndexOf(endTop) : -1;
        if (si < 0 || ei < 0 || si > ei) return BuildInlineSelectionDocument(range);

        var parts = range.Covered();
        var spans = new Dictionary<Paragraph, (int From, int To)>();
        foreach (var c in parts) spans[c.Paragraph] = (c.From, c.To);

        // Single top-level block.
        if (si == ei)
        {
            var b = Document.Blocks[si];
            if (b is Paragraph)
            {
                // An endpoint inside the paragraph's inline table: its cell paragraphs, each with its format.
                if (!ReferenceEquals(b, sp) || !ReferenceEquals(b, ep)) return FlattenSelection(parts, range);
                doc.Blocks.Add(CloneParagraphRange(sp, range.Start.Offset, range.End.Offset));
                return doc;
            }
            // A selection confined to a single table cell: keep intra-cell block structure (paragraphs, images, dividers, nested tables).
            if (b is TableBlock && FindCell(sp) is { } sc && FindCell(ep) is { } ec
                && ReferenceEquals(sc.tb, ec.tb) && sc.r == ec.r && sc.c == ec.c)
            {
                var cellBlocks = sc.tb.Cells[sc.r][sc.c].Blocks;
                if (TrimBlockSlice(cellBlocks, sp, ep, spans) is { Count: > 0 } slice)
                {
                    foreach (var sb in slice) doc.Blocks.Add(sb);
                    return doc;
                }
                return FlattenSelection(parts, range);
            }
            // A table the selection runs through: its structure, with the covered text.
            if (b is TableBlock tb) { doc.Blocks.Add(TrimTable(tb, spans)); return doc; }
            if (b.Clone() is Block whole) doc.Blocks.Add(whole);
            return doc;
        }

        // Spans multiple top-level blocks: the first and last trimmed to the selection, the rest (other paragraphs and
        // any tables/images/dividers) whole.
        for (int k = si; k <= ei; k++)
        {
            var b = Document.Blocks[k];
            bool between = k > si && k < ei;
            if (!between && b is Paragraph para)
            {
                var (from, to) = spans.TryGetValue(para, out var sp2) ? sp2 : (0, 0);
                doc.Blocks.Add(TrimParagraph(para, from, to, spans, embedPartialTables: true));
            }
            else if (!between && b is TableBlock etb) doc.Blocks.Add(TrimTable(etb, spans));
            else if (b.Clone() is Block whole) doc.Blocks.Add(whole);
        }
        return doc;
    }

    private static List<Block>? TrimBlockSlice(IList<Block> blocks, Paragraph sp, Paragraph ep, Dictionary<Paragraph, (int From, int To)> spans)
    {
        int sbi = -1, ebi = -1;
        for (int i = 0; i < blocks.Count; i++)
        {
            if (sbi < 0 && BlockContains(blocks[i], sp)) sbi = i;
            if (BlockContains(blocks[i], ep)) ebi = i;
        }
        if (sbi < 0 || ebi < 0 || sbi >= ebi) return null;
        var res = new List<Block>();
        for (int k = sbi; k <= ebi; k++)
        {
            var blk = blocks[k];
            bool between = k > sbi && k < ebi;
            if (!between && blk is Paragraph para)
            {
                var (from, to) = spans.TryGetValue(para, out var sp2) ? sp2 : (0, 0);
                res.Add(TrimParagraph(para, from, to, spans, embedPartialTables: true));
            }
            else if (!between && blk is TableBlock etb) res.Add(TrimTable(etb, spans));
            else if (blk.Clone() is Block whole) res.Add(whole);
        }
        return res;
    }

    // The covered paragraphs in position order, each trimmed to its part with its paragraph format — the structure
    // between them (cells, tables) is not kept. For a selection inside one table cell or one paragraph's inline
    // tables: taken as bare runs, a bulleted list copied out of a cell pasted as plain lines, and a selection across
    // an inline table cell's two paragraphs was cut at the first (2026-10-15). An inline table the selection takes
    // whole comes along inside its paragraph, not cell by cell.
    private FlowDocument FlattenSelection(List<TextRange.CoveredPart> parts, TextRange range)
    {
        var units = parts.Where(c => !c.InsideCoveredObject).ToList();
        if (units.Count == 0) return BuildInlineSelectionDocument(range);
        units.Sort((a, b) => ReferenceEquals(a.Paragraph, b.Paragraph) ? 0
            : ComparePositions(new TextPointer(a.Paragraph, a.From), new TextPointer(b.Paragraph, b.From)));
        var doc = new FlowDocument();
        foreach (var c in units) doc.Blocks.Add(CloneParagraphRange(c.Paragraph, c.From, c.To));
        return doc;
    }

    // A paragraph's covered part [from, to) with its format. An inline object inside the part comes whole; with
    // embedPartialTables, an inline table holding an endpoint comes too, holding only its own covered text (it stays
    // in the document when the selection is deleted, so it is no part of the copy otherwise).
    private static Paragraph TrimParagraph(Paragraph p, int from, int to, Dictionary<Paragraph, (int From, int To)> spans, bool embedPartialTables)
    {
        if (!embedPartialTables) return CloneParagraphRange(p, from, to);
        var np = CloneParagraphRange(p, 0, 0); // the format, no content
        np.Inlines.Clear();
        int idx = 0;
        foreach (var inl in p.Inlines)
        {
            int len = InlineLen(inl);
            int segStart = idx, segEnd = idx + len;
            idx = segEnd;
            if (len == 0) continue;
            if (inl is Run r && r.Text != null)
            {
                int x = Math.Max(from, segStart) - segStart, y = Math.Min(to, segEnd) - segStart;
                if (y > x) { var c = (Run)r.Clone(); c.Text = r.Text.Substring(x, y - x); c.Parent = np; np.Inlines.Add(c); }
            }
            else if (segStart >= from && segEnd <= to)
            {
                var c = (Inline)inl.Clone(); c.Parent = np; np.Inlines.Add(c);
            }
            else if (inl is InlineTable it && TouchesTable(it.Table, spans))
                np.Inlines.Add(new InlineTable { Table = TrimTable(it.Table, spans), Parent = np });
        }
        if (np.Inlines.Count == 0) np.Inlines.Add(new Run { Text = "", Parent = np });
        return np;
    }

    private static bool TouchesTable(TableBlock tb, Dictionary<Paragraph, (int From, int To)> spans)
    {
        foreach (var p in BlockWalk.Paragraphs(new Block[] { tb }))
            if (spans.TryGetValue(p, out var s) && s.From < s.To) return true;
        return false;
    }

    // A table with its structure (rows, columns, merges, widths, cell formats) and only the covered text in its cells
    // — what deleting the selection empties. Blocks other than paragraphs and tables stay in the document, so not here.
    private static TableBlock TrimTable(TableBlock tb, Dictionary<Paragraph, (int From, int To)> spans)
    {
        var copy = (TableBlock)tb.Clone();
        for (int r = 0; r < tb.Cells.Count && r < copy.Cells.Count; r++)
            for (int c = 0; c < tb.Cells[r].Count && c < copy.Cells[r].Count; c++)
            {
                var src = tb.Cells[r][c];
                var dst = copy.Cells[r][c];
                dst.Blocks.Clear();
                foreach (var blk in src.Blocks)
                {
                    if (blk is Paragraph cp)
                    {
                        var (from, to) = spans.TryGetValue(cp, out var s) ? s : (0, 0);
                        dst.Blocks.Add(TrimParagraph(cp, from, to, spans, embedPartialTables: true));
                    }
                    else if (blk is TableBlock nested) dst.Blocks.Add(TrimTable(nested, spans));
                }
                if (dst.Blocks.Count == 0) dst.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "" } } });
                foreach (var blk in dst.Blocks) blk.Parent = dst;
            }
        return copy;
    }

    // Wraps the selection's exported HTML so consumers inherit the editor's base font/size. ToHtml omits
    // the 10pt body default and an empty font-family, which would otherwise fall back to the consumer's own
    // defaults (Word/HWP → Calibri 11pt) and look like the font/size was lost; runs with an explicit
    // font/size still emit overriding spans. data-are-base: for them only, this library reads the text without it (it then
    // has no font of its own, as where it was copied). Double-quoted attribute + single-quoted family (valid for
    // multi-word / CJK names), matching ToHtml. Null when there is nothing to emit.
    private string? BuildSelectionHtml(FlowDocument doc)
    {
        // Written into one pre-sized builder: formatting the HTML to a string and then interpolating it into
        // the <div> copied a picture's whole base64 payload once more (see HtmlDocumentFormatter.EstimateCapacity).
        string family = (DefaultFontFamily ?? "").Replace("'", "").Replace("\"", "");
        string open = $"<div data-are-base=\"1\" style=\"font-family:'{family}';font-size:10pt\">";
        var sb = new System.Text.StringBuilder(HtmlDocumentFormatter.EstimateCapacity(doc) + open.Length + 6);
        sb.Append(open);
        HtmlDocumentFormatter.AppendHtml(sb, doc);
        if (sb.Length == open.Length) return null; // nothing to put in it
        return sb.Append("</div>").ToString();
    }

    // Inline-only fallback: builds a FlowDocument from a selection's rich inlines, splitting paragraphs at
    // the "\n" run markers GetRichInlines inserts between paragraphs. Used for intra-cell text and any
    // selection whose block structure we can't resolve (paragraph properties don't matter there — the
    // destination paragraph keeps its own).
    private FlowDocument BuildInlineSelectionDocument(TextRange range)
    {
        var doc = new FlowDocument();
        var p = new Paragraph();
        foreach (var inl in range.GetRichInlines())
        {
            if (inl is Run r && r.Text == "\n") { doc.Blocks.Add(p); p = new Paragraph(); }
            else p.Inlines.Add(inl);
        }
        doc.Blocks.Add(p);
        return doc;
    }

    // The top-level Document.Blocks entry that (directly or via nested table cells / inline tables) contains
    // the given paragraph. Null when it isn't reachable from Document.Blocks.
    private Block? FindTopLevelBlock(Paragraph p)
    {
        if (Document == null) return null;
        foreach (var b in Document.Blocks)
            if (BlockContains(b, p)) return b;
        return null;
    }

    private static bool BlockContains(Block b, Paragraph p)
    {
        if (ReferenceEquals(b, p)) return true;
        if (b is TableBlock tb)
        {
            for (int r = 0; r < tb.Rows; r++)
                for (int c = 0; c < tb.Columns; c++)
                    foreach (var cb in tb.Cells[r][c].Blocks)
                        if (BlockContains(cb, p)) return true;
        }
        else if (b is Paragraph para)
        {
            foreach (var inl in para.Inlines)
                if (inl is InlineTable it)
                {
                    var t = it.Table;
                    for (int r = 0; r < t.Rows; r++)
                        for (int c = 0; c < t.Columns; c++)
                            foreach (var cb in t.Cells[r][c].Blocks)
                                if (BlockContains(cb, p)) return true;
                }
        }
        return false;
    }

    // Clones one paragraph's formatting plus the inlines (text runs trimmed to [from,to); atomic inline
    // objects whose extent falls inside the range) — so HTML export and in-app paste keep bullets/numbers,
    // headings, alignment, indent, background, and pasted-back inline pictures.
    private static Paragraph CloneParagraphRange(Paragraph p, int from, int to)
    {
        var np = p.CloneFormat();
        int idx = 0;
        foreach (var inl in p.Inlines)
        {
            int len = InlineLen(inl);
            int segStart = idx, segEnd = idx + len;
            idx = segEnd;
            if (len == 0 || segEnd <= from || segStart >= to) continue;
            if (inl is Run r && r.Text != null)
            {
                int a = Math.Max(from, segStart) - segStart;
                int b = Math.Min(to, segEnd) - segStart;
                if (b > a) { var c = (Run)r.Clone(); c.Text = r.Text.Substring(a, b - a); c.Parent = np; np.Inlines.Add(c); }
            }
            else if (inl is not Run && segStart >= from && segEnd <= to)
            {
                var c = (Inline)inl.Clone(); c.Parent = np; np.Inlines.Add(c);
            }
        }
        if (np.Inlines.Count == 0) np.Inlines.Add(new Run { Text = "" });
        return np;
    }

    // Inserts a document's content at the caret. Single-paragraph content is spliced inline (keeps
    // formatting, no new paragraph); multi-block content splits the caret paragraph and inserts blocks.
    // TAKES OWNERSHIP of pd's blocks — they are wired into the live document directly. Every caller
    // hands over a throwaway document (a fresh RTF/HTML/plain-text parse, or an explicit Clone for the
    // retained internal-clipboard snapshot), so the full deep clone this used to do per paste was pure
    // duplicate work — on top of the parse itself, big pastes were cloned once more for nothing.
    private void InsertDocumentAtCaret(FlowDocument pd)
    {
        if (Document == null || _caret.Paragraph == null) return;
        ClearObjectSelection(); // see InsertTextCore
        var p = _caret.Paragraph;
        TableNesting.Flatten(pd.Blocks, Math.Max(0, TableNesting.Max - TableNesting.DepthAt(p)));
        var pasted = pd.Blocks;
        if (pasted.Count == 0) return;

        if (pasted.Count == 1 && pasted[0] is Paragraph onlyP)
        {
            InsertInlinesAtCaret(onlyP.Inlines);
            UpdateParents(Document);
            return;
        }

        // Container generalization (rule #3): Document.Blocks for a top-level caret, the cell's block
        // list for a caret in a table cell. A cell used to fall back to PLAIN TEXT here, which flattened
        // every pasted paragraph — bullets/numbering, headings, alignment and character formatting were
        // all dropped when pasting multi-paragraph content into a cell. Cells are recursive containers
        // (rule #4) and hold exactly these blocks, so the same splice works unchanged.
        // The plain-text path stays for a caret whose parent chain isn't wired to either container.
        // NOT InsertText there: every caller already pushed the undo snapshot (and deleted the
        // selection), so InsertText's own PushUndo(null) would split one paste into two undo steps.
        if (BlockContainerOf(p) is not { } container || p.Parent is not { } owner)
        {
            InsertPlainNoUndo(PlainTextOf(pd));
            return;
        }

        int idx = container.IndexOf(p);
        if (idx < 0) { InsertPlainNoUndo(PlainTextOf(pd)); return; }

        // One rule for both controls (2026-11-08, upstream same day) — the same paste had saved as different JSON in the
        // two: the first pasted paragraph joins the text before the caret and the last the text after it (this control
        // left the last as a paragraph of its own: `Hello |World` + two paragraphs gave three lines); a side that is EMPTY
        // takes the format of the pasted paragraph joining it; runs of equal format rejoin and nothing empty is left
        // behind; the caret ends after the pasted content.
        int caretAt = _caret.Offset;
        bool headEmpty = caretAt == 0, tailEmpty = caretAt >= GetParagraphLength(p);

        // Split the caret paragraph: head stays (p), tail becomes a new paragraph inserted right after.
        // The tail is p's own continuation — carry the full paragraph format (see InsertBlockAtCaret).
        int splitIdx = SplitInlinesAt(p, caretAt);
        var tail = p.CloneFormat();
        while (p.Inlines.Count > splitIdx)
        {
            var inl = p.Inlines[splitIdx];
            p.Inlines.RemoveAt(splitIdx);
            inl.Parent = tail;
            tail.Inlines.Add(inl);
        }

        var middle = pasted.ToList();
        bool headJoined = false;
        if (middle[0] is Paragraph fp)
        {
            headJoined = true;
            middle.RemoveAt(0);
            if (headEmpty) { p.CopyFormatFrom(fp); p.Inlines.Clear(); }
            foreach (var inl in fp.Inlines.ToList()) { inl.Parent = p; p.Inlines.Add(inl); }
            TidyPasted(p);
        }
        int caretOff = 0;
        bool caretInTail = false;
        if (middle.Count > 0 && middle[^1] is Paragraph lp)
        {
            middle.RemoveAt(middle.Count - 1);
            if (tailEmpty) { tail.CopyFormatFrom(lp); tail.Inlines.Clear(); }
            int pos = 0;
            foreach (var inl in lp.Inlines.ToList()) { inl.Parent = tail; tail.Inlines.Insert(pos++, inl); caretOff += InlineLen(inl); }
            TidyPasted(tail);
            caretInTail = true;
        }
        if (tail.Inlines.Count == 0) tail.Inlines.Add(new Run { Text = "" });
        if (p.Inlines.Count == 0) p.Inlines.Add(new Run { Text = "" });

        int insertAt = idx + 1;
        foreach (var b in middle) { b.Parent = owner; container.Insert(insertAt++, b); }
        tail.Parent = owner;
        container.Insert(insertAt, tail);
        // An empty side left next to a pasted block is not text anyone wrote: drop it, and let the normalization in
        // UpdateParents put back a paragraph only where a block needs one (the edges, between two blocks).
        Block? lastBlock = middle.Count > 0 ? middle[^1] : null;
        if (!headJoined && GetParagraphLength(p) == 0) container.Remove(p);
        if (!caretInTail && GetParagraphLength(tail) == 0) container.Remove(tail);
        UpdateParents(Document);

        var caretPara = tail;
        if (!caretInTail && !container.Contains(tail))
        {
            // The paragraph after the last pasted block (the normalization guarantees one).
            caretPara = p;
            int li = lastBlock != null ? container.IndexOf(lastBlock) : -1;
            for (int i = li + 1; i < container.Count; i++)
                if (container[i] is Paragraph after) { caretPara = after; break; }
            caretOff = 0;
        }
        _caret = new TextPointer(caretPara, caretOff);
        CollapseSelectionToCaret();
    }

    // A pasted seam: drop empty runs when there is anything else (keep one when there is nothing), rejoin equal-format runs.
    private static void TidyPasted(Paragraph p)
    {
        if (p.Inlines.Any(i => !(i is Run r && string.IsNullOrEmpty(r.Text))))
            p.Inlines.RemoveAll(i => i is Run r && string.IsNullOrEmpty(r.Text));
        else if (p.Inlines.Count > 1)
            p.Inlines.RemoveRange(1, p.Inlines.Count - 1);
        if (p.Inlines.Count == 0) p.Inlines.Add(new Run { Text = "", Parent = p });
        TextRange.CoalesceRuns(p);
    }

    // Inserts plain text at the caret WITHOUT pushing an undo step — for fallback paths whose caller
    // already snapshotted (paste, InsertHtml). Newlines stay soft breaks; the caller runs AfterEdit.
    private void InsertPlainNoUndo(string text)
    {
        if (_caret.Paragraph is not { } p) return;
        ClearObjectSelection(); // see InsertTextCore
        text = NormalizeLineBreaks(text);
        int at = _caret.Offset;
        TryInsertTextCore(p, text, at);
        _caret = new TextPointer(p, at + text.Length);
        CollapseSelectionToCaret();
    }

    // Splices a list of inlines into the caret paragraph (single-paragraph paste). Caret advances past
    // them. The inlines are MOVED, not cloned — the only caller is InsertDocumentAtCaret, which owns
    // its source document (see there); cloning here deep-copied any inline table a second time.
    private void InsertInlinesAtCaret(IList<Inline> inlines)
    {
        var p = _caret.Paragraph!;
        int splitIdx = SplitInlinesAt(p, _caret.Offset);
        int addedLen = 0, n = 0;
        foreach (var inl in inlines)
        {
            // Skip a lone trailing empty run that paragraphs carry as a placeholder.
            if (inl is Run r && string.IsNullOrEmpty(r.Text) && inlines.Count > 1) continue;
            inl.Parent = p;
            p.Inlines.Insert(splitIdx + n, inl);
            n++;
            addedLen += InlineLen(inl);
        }
        _caret = new TextPointer(p, _caret.Offset + addedLen);
        TextRange.CoalesceRuns(p);
        CollapseSelectionToCaret();
    }

    private static string PlainTextOf(FlowDocument pd)
    {
        var sb = new System.Text.StringBuilder();
        bool first = true;
        foreach (var b in pd.Blocks)
            if (b is Paragraph p)
            {
                if (!first) sb.Append('\n');
                first = false;
                foreach (var inl in p.Inlines) if (inl is Run r && r.Text != null) sb.Append(r.Text);
            }
        return sb.ToString();
    }

    // ---- capability flags on INCOMING content -------------------------------------------------------
    // Foreign content — every rich paste flavour, and InsertHtml — is adapted to what this editor allows
    // before it is spliced in: with AllowImages off its pictures are dropped, with AllowTables off its
    // tables are unwrapped into their cells' content (the text survives, only the grid goes). Both flags
    // promise that ("image insertion and image paste", "table insertion"), yet the rich paste paths
    // checked only AllowRichPaste, so a host that turned images or tables off still received them from
    // any web page or Word document pasted in. (Decided 2026-09-12. Upstream drops inline images from
    // in-app paste only.)
    // NOT for content already in the document: a text drag moves it (DragText also splices through
    // InsertDocumentAtCaret, and adapting there would delete a picture the user merely moved; with Ctrl it copies,
    // and that is adapted), and opening a document (Load*) is not an insert.
    // `emptied`: the flags removed everything the content had — the caller then inserts nothing, so the
    // paste leaves no empty undo step and no modified flag behind.
    private FlowDocument AdaptToCapabilities(FlowDocument pd, out bool emptied)
    {
        emptied = false;
        if (AllowImages && AllowTables) return pd;
        bool had = !IsEmptyContent(pd);
        var blocks = AdaptBlocks(pd.Blocks);
        pd.Blocks.Clear();
        foreach (var b in blocks) { b.Parent = pd; pd.Blocks.Add(b); }
        emptied = had && IsEmptyContent(pd);
        return pd;
    }

    private List<Block> AdaptBlocks(IEnumerable<Block> source)
    {
        var result = new List<Block>();
        foreach (var b in source)
        {
            switch (b)
            {
                case ImageBlock when !AllowImages:
                    break;
                case TableBlock tb when !AllowTables:
                    // Unwrapped in reading order, one cell after another; an empty cell adds no blank line.
                    foreach (var (_, _, cell) in tb.LogicalCells())
                        foreach (var inner in AdaptBlocks(cell.Blocks))
                            if (!(inner is Paragraph ip && IsBlank(ip))) result.Add(inner);
                    break;
                case TableBlock tb:
                    AdaptCells(tb);
                    result.Add(tb);
                    break;
                case Paragraph p:
                    AdaptInlines(p);
                    result.Add(p);
                    break;
                default:
                    result.Add(b);
                    break;
            }
        }
        return result;
    }

    // A table that stays keeps its grid; what its cells hold is adapted, and each cell keeps its
    // never-paragraph-less invariant.
    private void AdaptCells(TableBlock tb)
    {
        foreach (var (_, _, cell) in tb.LogicalCells())
        {
            var blocks = AdaptBlocks(cell.Blocks);
            if (!blocks.Any(x => x is Paragraph)) blocks.Add(new Paragraph { Inlines = { new Run { Text = "" } } });
            cell.Blocks = blocks;
        }
    }

    private void AdaptInlines(Paragraph p)
    {
        for (int i = p.Inlines.Count - 1; i >= 0; i--)
        {
            switch (p.Inlines[i])
            {
                case InlineImage when !AllowImages:
                    p.Inlines.RemoveAt(i);
                    break;
                case InlineTable it when !AllowTables:
                    // An inline table becomes its cells' text, in place, a space between cells.
                    p.Inlines.RemoveAt(i);
                    int at = i;
                    bool first = true;
                    foreach (var (_, _, cell) in it.Table.LogicalCells())
                        foreach (var inner in AdaptBlocks(cell.Blocks))
                        {
                            if (inner is not Paragraph ip || IsBlank(ip)) continue;
                            if (!first) p.Inlines.Insert(at++, new Run { Text = " " });
                            first = false;
                            foreach (var inl in ip.Inlines.ToList()) p.Inlines.Insert(at++, inl);
                        }
                    break;
                case InlineTable it:
                    AdaptCells(it.Table);
                    break;
            }
        }
        if (p.Inlines.Count == 0) p.Inlines.Add(new Run { Text = "" });
    }

    private static bool IsBlank(Paragraph p) => p.Inlines.All(i => i is Run r && string.IsNullOrEmpty(r.Text));
    private static bool IsEmptyContent(FlowDocument pd) => pd.Blocks.All(b => b is Paragraph p && IsBlank(p));
}
