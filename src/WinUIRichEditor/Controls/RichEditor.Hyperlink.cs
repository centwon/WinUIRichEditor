using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinUIRichEditor.Documents;

namespace WinUIRichEditor.Controls;

// Phase 5: hyperlinks. A run's NavigateUri is rendered underlined (BuildTextLayout) and editable via a
// ContentDialog (context menu "Edit Link..."). Opening a link launches the system handler.
public partial class RichEditor
{
    /// <summary>Applies a hyperlink to the selection; pass null/empty to remove it. With nothing selected it changes
    /// the whole link the caret is in, else the caret's word.</summary>
    public void SetHyperlink(string? url)
    {
        var u = string.IsNullOrWhiteSpace(url) ? null : url.Trim();
        ApplyStyleToSelection(r => r.NavigateUri = u, CaretLinkRange() is { } link ? new StyleTarget(null, link, false) : null);
    }

    // The whole link the caret is in (CurrentLinkUri's rule: the character before the caret), across the runs its
    // formatting splits it into; null with a selection or outside a link. Removing or changing a link of several words
    // touched only the word at the caret and left the rest linked to the old address.
    private TextRange? CaretLinkRange()
    {
        if (HasSelection || CellBlockSelection() != null || _caret.Paragraph is not { } p || CurrentLinkUri() is not { Length: > 0 } uri) return null;
        int at = Math.Max(0, _caret.Offset - 1), pos = 0, start = -1;
        foreach (var inl in p.Inlines)
        {
            int len = InlineLen(inl);
            if (len == 0) continue;
            if (inl is Run r && r.NavigateUri == uri) { if (start < 0) start = pos; }
            else
            {
                if (start >= 0 && at < pos) break;
                start = -1;
            }
            pos += len;
        }
        return start >= 0 ? new TextRange(new TextPointer(p, start), new TextPointer(p, pos)) : null;
    }

    /// <summary>The target of the link under <paramref name="point"/>, or null when there is no link there.
    /// The point is relative to this editor, as <c>e.GetCurrentPoint(editor).Position</c> gives it.</summary>
    public string? GetHyperlinkAt(Windows.Foundation.Point point) => LinkRunAtPoint(EditorPointToDoc(point))?.NavigateUri;

    /// <summary>Changes the target of the link under <paramref name="point"/> to <paramref name="url"/>, or removes
    /// the link when it is null or blank. The selection is left as it is. The point is relative to this editor,
    /// as <c>e.GetCurrentPoint(editor).Position</c> gives it.</summary>
    /// <returns>False when there is no link at that point or the editor is read-only.</returns>
    public bool TrySetHyperlinkAt(Windows.Foundation.Point point, string? url)
    {
        if (Document == null || IsReadOnly) return false;
        if (LinkRunAtPoint(EditorPointToDoc(point)) is not { } run) return false;
        var u = string.IsNullOrWhiteSpace(url) ? null : url.Trim();
        if (run.NavigateUri == u) return true; // unchanged: no empty undo step
        PushUndo(null);
        // The whole link, as SetHyperlink changes it (CaretLinkRange): a bold word in a link is a run of its own, and the
        // rest of the link kept the old address.
        string old = run.NavigateUri!;
        if ((run.Parent as Paragraph)?.Inlines is { } inlines && inlines.IndexOf(run) is >= 0 and var at)
        {
            bool InLink(int i) => inlines[i] is Run r && (r.NavigateUri == old || string.IsNullOrEmpty(r.Text));
            int from = at, to = at;
            while (from > 0 && InLink(from - 1)) from--;
            while (to < inlines.Count - 1 && InLink(to + 1)) to++;
            for (int i = from; i <= to; i++)
                if (inlines[i] is Run r && r.NavigateUri == old) r.NavigateUri = u;
        }
        else run.NavigateUri = u;
        AfterFormat();
        return true;
    }

    // A point in the editor's own space (a host's pointer position) to document space: through the scroller to
    // the canvas (scroll offset and the canvas margin), then ViewToDoc (zoom and the page stack).
    private Windows.Foundation.Point EditorPointToDoc(Windows.Foundation.Point point)
        => ViewToDoc(TransformToVisual(_canvas).TransformPoint(point));

    /// <summary>The hyperlink URL at the caret, or null if the caret is not on a linked run.</summary>
    public string? CurrentLinkUri()
    {
        if (_caret.Paragraph is not { } p) return null;
        return RunAtOffset(p, _caret.Offset > 0 ? _caret.Offset - 1 : 0)?.NavigateUri;
    }

    /// <summary>Opens a dialog to set/edit the hyperlink on the selection (or the link or word at the caret). The dialog
    /// offers OK (apply), Remove (clear), and Cancel.</summary>
    public async Task EditHyperlinkAsync()
    {
        if (Document == null || IsReadOnly || XamlRoot == null || HasBlockSelection) return; // a picture held selected is no text to link
        var doc = Document;
        string? current = CurrentLinkUri();
        var box = new TextBox
        {
            Text = current ?? "https://",
            AcceptsReturn = false,
            Width = 360,
        };
        // Named for assistive tech: the dialog's only field had no label but its text (upstream #115's InputDialog).
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, RichEditorLocalization.GetString("Hyperlink"));
        var dlg = new ContentDialog
        {
            Title = RichEditorLocalization.GetString("Hyperlink"),
            Content = box,
            PrimaryButtonText = RichEditorLocalization.GetString("OK"),
            SecondaryButtonText = RichEditorLocalization.GetString("RemoveLink"),
            CloseButtonText = RichEditorLocalization.GetString("Cancel"),
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        // ShowAsync throws when another ContentDialog is already open — and every caller invokes this as
        // `_ = EditHyperlinkAsync()`, so the throw would die in an unobserved Task with nothing on screen
        // and nothing in the fault channel. Same fire-and-forget hole the toolbar's file actions had.
        // Ready to type: focus in the box with the caret after the address ("https://|"). The box opened with no
        // focus, so the address could not be typed until it was clicked (live check, 2026-09-14).
        dlg.Opened += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            box.Select(box.Text.Length, 0);
        };
        ContentDialogResult result;
        try { result = await dlg.ShowAsync(); }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); return; }
        // Not when the document was swapped or went read-only while the dialog was open, and not for OK on the
        // unchanged address with nothing selected: that re-applied the same link to the caret's word — an undo step
        // that undid nothing, and a modified document. (Upstream second review, 2026-11-01.)
        bool stale = !ReferenceEquals(Document, doc) || IsReadOnly;
        bool unchanged = !HasSelection && current != null && box.Text.Trim() == current;
        if (!stale && result == ContentDialogResult.Primary && !unchanged) ApplyHyperlinkFromDialog(box.Text);
        else if (!stale && result == ContentDialogResult.Secondary) SetHyperlink(null);
        _canvas.Focus(FocusState.Programmatic); // back to the caret the dialog was opened from
    }

    // The link dialog's OK: the selection or the caret's word gets the link. With neither — a blank spot — the
    // address itself goes in as the link's text, as Word does: arming a link for "the next typed text" showed
    // nothing at all, so the inserted link looked lost (live check, 2026-09-14).
    private void ApplyHyperlinkFromDialog(string url)
    {
        var u = DialogAddress(url);
        if (u.Length == 0) return;
        bool blank = CaretLinkRange() == null && ResolveStyleTarget().Pending;
        SetHyperlink(u);          // blank: arms the link for the text typed next
        if (blank) InsertText(u); // …which is the address
    }

    // The address meant by what is in the link dialog, which opens with "https://" typed: an address pasted after that has
    // two schemes, one pasted over it may have none ("www.…" was a link that opened nothing), and as it opened it is none.
    // (Upstream's rule, round 37.)
    internal static string DialogAddress(string typed)
    {
        const string prefix = "https://";
        typed = typed.Trim();
        if (typed.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) return prefix + typed;
        if (!typed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return typed;
        string rest = typed[prefix.Length..].TrimStart();
        return rest.Length == 0 || System.Text.RegularExpressions.Regex.IsMatch(rest, @"^([a-zA-Z][a-zA-Z0-9+.\-]*://|mailto:)") ? rest : typed;
    }

    /// <summary>Identifies the <see cref="AutoLinkOnType"/> dependency property.</summary>
    public static readonly DependencyProperty AutoLinkOnTypeProperty = DependencyProperty.Register(
        nameof(AutoLinkOnType), typeof(bool), typeof(RichEditor), new PropertyMetadata(true));

    /// <summary>When true (default), typing a space/tab/Enter right after a URL-looking token
    /// (http://, https://, www.) turns it into a hyperlink (Word/HWP behavior).
    /// <para>A dependency property, like every other behaviour flag (<see cref="IsReadOnly"/>,
    /// <c>Allow*</c>), so it can be bound and styled rather than only assigned in code.</para></summary>
    public bool AutoLinkOnType
    {
        get => (bool)GetValue(AutoLinkOnTypeProperty);
        set => SetValue(AutoLinkOnTypeProperty, value);
    }

    // Called after a whitespace commit at `boundary` (the offset just past the token). Applies
    // NavigateUri to the completed token when it parses as an http(s) URL; runs inside the same undo
    // group as the typing. "www." tokens link to "https://" + token. Trailing sentence punctuation is
    // excluded, an already-linked token is left alone (don't clobber a manually edited link).
    private void TryAutoLink(Paragraph p, int boundary)
    {
        string plain = BuildPlain(p);
        int end = Math.Clamp(boundary, 0, plain.Length);
        int start = end;
        while (start > 0 && !char.IsWhiteSpace(plain[start - 1]) && plain[start - 1] != '￼') start--;
        if (end - start < 8) return; // shortest sensible candidate ("http://x", "www.a.bc")
        string token = TrimUrlTail(plain.Substring(start, end - start));
        if (token.Length < 8) return;

        bool www = token.StartsWith("www.", StringComparison.OrdinalIgnoreCase);
        bool http = token.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                 || token.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (!www && !http) return;
        string url = www ? "https://" + token : token;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !uri.Host.Contains('.')) return;
        if (RunAtOffset(p, start)?.NavigateUri is { Length: > 0 }) return;

        new Documents.TextRange(new Documents.TextPointer(p, start), new Documents.TextPointer(p, start + token.Length))
            .ApplyPropertyValue(r => r.NavigateUri = url);
    }

    // Sentence punctuation after a URL is not part of it — but a closing bracket that CLOSES one inside the
    // URL is: Wikipedia's .../wiki/Foo_(bar). Trimming ')' unconditionally linked ".../Foo_(bar", a different
    // page (measured; upstream has the same TrimEnd). A closer is dropped only while the token has more
    // closers than openers, so "(see https://example.com)" still loses its ')'.
    internal static string TrimUrlTail(string token)
    {
        while (token.Length > 0)
        {
            char c = token[^1];
            if (c is '.' or ',' or ';' or ':' or '!' or '?' or '"' or '\'') { token = token[..^1]; continue; }
            if (c == ')' && Count(token, ')') > Count(token, '(')) { token = token[..^1]; continue; }
            if (c == ']' && Count(token, ']') > Count(token, '[')) { token = token[..^1]; continue; }
            break;
        }
        return token;

        static int Count(string s, char ch)
        {
            int n = 0;
            foreach (var x in s) if (x == ch) n++;
            return n;
        }
    }

    // The hyperlinked run under a document point: the character UNDER the pointer. Hover, Ctrl+click and the
    // read-only click all used to ask "is the run before the caret a link" — but the caret a click produces
    // is the NEAREST character boundary, so the left half of a link's first character landed on the
    // boundary before it (not a link) and the left half of the character just AFTER a link landed on its
    // end (a link): a click half a character outside a link opened it, one inside its first character did
    // not (measured). Upstream hit-tests the character itself (IsInside). This derives the same answer from
    // the one layout the caret already comes from (core rule #1): pointer left of the caret → the character
    // before it, right of it → the character at it, and none when that character is on another line — the
    // pointer is past a line's end or before its start.
    private Run? LinkRunAtPoint(Windows.Foundation.Point pt) => LinkHitAtPoint(pt)?.run;

    // LinkRunAtPoint with the character it hit — a right-click puts the caret just past it (CaretJustPast).
    private (Paragraph p, int ch, Run run)? LinkHitAtPoint(Windows.Foundation.Point pt)
    {
        if (GetPositionFromPoint(pt) is not { Paragraph: { } p } tp) return null;
        if (CaretToDocPoint(tp) is not { } c || pt.Y < c.LineTop || pt.Y > c.LineBottom) return null;
        int ch;
        if (pt.X >= c.X)
        {
            if (tp.AtLineEnd || tp.Offset >= GetParagraphLength(p) || BuildPlain(p)[tp.Offset] == '\n') return null;
            ch = tp.Offset;
        }
        else
        {
            if (tp.Offset == 0) return null;
            if (CaretToDocPoint(new TextPointer(p, tp.Offset - 1)) is not { } prev || Math.Abs(prev.LineTop - c.LineTop) > 0.5) return null;
            ch = tp.Offset - 1;
        }
        int pos = 0;
        foreach (var inl in p.Inlines)
        {
            int n = InlineLen(inl);
            if (ch < pos + n) return inl is Run { NavigateUri: { Length: > 0 } } r ? (p, ch, r) : null;
            pos += n;
        }
        return null;
    }

    // The caret just past character `ch` — inside a link when `ch` is one of its characters, which is what the
    // caret-based link actions (CurrentLinkUri, OpenLinkAtCaretAsync, EditHyperlinkAsync) read. Kept on `ch`'s
    // own line when that boundary is also a soft-wrap point (AtLineEnd), so the caret does not jump a line.
    private TextPointer CaretJustPast(Paragraph p, int ch)
    {
        var after = new TextPointer(p, ch + 1);
        if (CaretToDocPoint(after) is { } a && CaretToDocPoint(new TextPointer(p, ch)) is { } b
            && Math.Abs(a.LineTop - b.LineTop) > 0.5)
            after.AtLineEnd = true;
        return after;
    }

    /// <summary>Opens the hyperlink at the caret, if any. Raises <see cref="HyperlinkClicked"/> first; unless the host
    /// handles it, <c>http</c> and <c>https</c> addresses are launched with the system browser.</summary>
    public Task OpenLinkAtCaretAsync() => ActivateLinkAsync(CurrentLinkUri());

    /// <summary>Raised when a hyperlink is clicked or opened (a click, the context menu, or
    /// <see cref="OpenLinkAtCaretAsync"/>), before the editor launches it. Set
    /// <see cref="HyperlinkClickedEventArgs.Handled"/> to <see langword="true"/> to handle a custom scheme or replace
    /// the browser launch. With a subscriber, links of any scheme are offered (the host decides); without one, only
    /// <c>http</c>/<c>https</c> links open.</summary>
    public event EventHandler<HyperlinkClickedEventArgs>? HyperlinkClicked;

    // Whether a link can be activated at all: one the editor would launch itself, or any link once the host listens.
    internal bool CanActivateLink(string? url)
        => !string.IsNullOrEmpty(url) && (IsLaunchableLink(url, out _) || HyperlinkClicked != null);

    // Every gesture that opens a link comes here: the host sees it first, and only an unhandled one is launched.
    internal Task ActivateLinkAsync(string? url)
    {
        if (string.IsNullOrEmpty(url)) return Task.CompletedTask;
        if (HyperlinkClicked is { } handler)
        {
            var args = new HyperlinkClickedEventArgs(url);
            handler(this, args);
            if (args.Handled) return Task.CompletedTask;
        }
        return OpenUriAsync(url);
    }

    // Test seam: set, the URI goes here instead of the system browser. WHICH gesture launches a link
    // (Ctrl+click when editable, a plain click in a viewer, and neither on a drag) had no automated test
    // at all, because asserting it means launching a browser on the test machine. The decision itself
    // (IsLaunchableLink) is tested directly; this covers the path that reaches it.
    internal Func<Uri, Task>? LaunchOverride { get; set; }

    // Launches a specific absolute URI. Callers that captured the link at press time (the read-only
    // plain-click path) pass it in rather than re-reading the caret, which may have moved since.
    internal async Task OpenUriAsync(string? url)
    {
        if (!IsLaunchableLink(url, out var uri)) return;
        try
        {
            if (LaunchOverride is { } launch) await launch(uri);
            else await Windows.System.Launcher.LaunchUriAsync(uri);
        }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); }
    }

    // Only WEB links are launched. A document's links come from anywhere — a pasted web page, an RTF from
    // Word or HWP, someone else's file — and the launcher hands any scheme to whatever handler is registered
    // for it: search-ms:, ms-settings:, ms-msdt: (the Follina handler), an application's own protocol… with
    // no prompt, from one Ctrl+click, or in a read-only viewer a plain click. This used to launch whatever
    // Uri.TryCreate accepted. Upstream's OpenUrl already allows http/https only; converged on the same rule
    // (so mailto: links, too, are left to the host).
    internal static bool IsLaunchableLink(string? url, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Uri? uri)
    {
        uri = null;
        if (url is not { Length: > 0 } || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)) return false;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return false;
        uri = u;
        return true;
    }
}
