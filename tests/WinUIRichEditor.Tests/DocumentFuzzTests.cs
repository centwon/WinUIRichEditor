using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Windows.UI;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

// Randomized edit-sequence fuzz over the document model.
//
// Why this exists: every other detection method in this codebase has been exhausted, and the defects
// that kept surviving them were not "unread code" but UNTRIED COMBINATIONS — a table between two texts
// passed while a table alone in its paragraph failed; one round trip passed while two grew a separator;
// 100% line spacing passed while 300% broke caret movement. Reading finds none of those, because each
// piece is individually correct. A fuzz walks combinations no hand-written case enumerates, and checks
// invariants after EVERY step so a failure points at the operation that broke them rather than at the
// end state. (The Avalonia original found a real defect this way — a list toggle that cloned inline
// objects and detached them — that nothing else had caught.)
//
// Scope: the model layer, which is headless. The control (RichEditor) needs the WinUI runtime, so the
// editing commands are out of reach; what IS reachable is the document model, TextRange/TextPointer,
// RunNormalizer, and all four formatters — which is where structural corruption would land anyway.
public class DocumentFuzzTests
{
    // 400 seeds is the CI budget — about three seconds, and the reason it is not 24 any more: EVERY
    // defect the 2026-08-06 audit found lived past seed 24 (nested list items came back reordered at
    // 53, a table could be left with no reachable cells at 1559). Seeds are cheap; the old budget was
    // the binding constraint on what this fuzz could see.
    //
    // Widen further with RICHEDITOR_FUZZ_SEEDS, so an audit run needs no source edit (an
    // edit-and-revert dance is how a widened run silently becomes the committed default).
    //
    // Clean to 20000 seeds as of 2026-08-06. Nothing is known-failing; a failure here is a new defect.
    private static readonly int Seeds =
        int.TryParse(Environment.GetEnvironmentVariable("RICHEDITOR_FUZZ_SEEDS"), out int s) && s > 0 ? s : 400;
    private const int StepsPerSeed = 300;

    [Fact]
    public void RandomEditSequences_KeepTheDocumentStructurallyValid()
    {
        var failures = new List<string>();
        for (int seed = 0; seed < Seeds; seed++)
        {
            var rng = new Random(seed);
            var doc = SeedDocument(rng);
            string lastOp = "(seed)";
            try
            {
                CheckInvariants(doc);
                for (int step = 0; step < StepsPerSeed; step++)
                {
                    lastOp = ApplyRandomOp(doc, rng);
                    CheckInvariants(doc);
                }
            }
            catch (Exception ex)
            {
                failures.Add(
                    $"seed {seed} broke after '{lastOp}': {ex.GetType().Name}: {ex.Message}\n{Dump(doc)}\n--- origin ---\n{ex.StackTrace}");
            }
        }
        if (failures.Count > 0)
            throw new Xunit.Sdk.XunitException(
                $"{failures.Count} failure(s) over {Seeds} seeds:\n\n" + string.Join("\n\n", failures.Take(6)) +
                (failures.Count > 6 ? $"\n\n… and {failures.Count - 6} more" : ""));
    }

    // The same sequences, then through every export format twice. A single round trip hides anything
    // that ACCUMULATES; comparing cycle 1 against cycle 2 is what catches a separator turning into
    // content (RTF gained a newline before a nested table, HTML a space after an inline table).
    [Fact]
    public void RandomDocuments_RoundTripIdempotentlyThroughEveryFormat()
    {
        // Collect instead of throwing on the first seed. A widened audit run exists to survey the space,
        // and stopping at seed 26 hid whatever seeds 27..399 had to say — the failure detail below is
        // still the first one's, but the tally tells you whether you are looking at one defect or five.
        var failures = new List<string>();
        // RICHEDITOR_FUZZ_ONLY=N runs seed N alone, to look at one failure without the other 1999.
        bool only = int.TryParse(Environment.GetEnvironmentVariable("RICHEDITOR_FUZZ_ONLY"), out int onlySeed);
        for (int seed = only ? onlySeed : 0; seed < (only ? onlySeed + 1 : Seeds); seed++)
        {
            var rng = new Random(seed);
            var doc = SeedDocument(rng);
            for (int step = 0; step < 40; step++) ApplyRandomOp(doc, rng);

            foreach (var (name, round) in RoundTrips())
            {
                FlowDocument once, twice;
                try
                {
                    once = round(doc);
                    twice = round(once);
                }
                catch (Exception ex)
                {
                    failures.Add($"seed {seed} / {name} threw: {ex}\n{Dump(doc)}");
                    continue;
                }
                try
                {
                    CheckInvariants(once);
                    CheckInvariants(twice);
                }
                catch (Exception ex)
                {
                    failures.Add($"seed {seed} / {name} broke an invariant: {ex.Message}");
                    continue;
                }
                string a = Shape(once), b = Shape(twice);
                if (a != b)
                    failures.Add($"seed {seed} / {name} is not idempotent — cycle 2 differs from cycle 1.\n" + Diff(a, b));
                // Idempotency cannot see a loss every cycle makes alike, so the link addresses — which every format
                // carries — are compared against the ORIGINAL. A query's &amp; came back as the address itself.
                string la = Links(doc), lb = Links(once);
                if (la != lb)
                    failures.Add($"seed {seed} / {name} changed a link address.\n  before: {la}\n  after:  {lb}\n" +
                        $"  {Dump(doc)}\n  after:  {Dump(once)}" +
                        (only ? "\n  written: " + Written(name, doc) : ""));
            }
        }
        if (failures.Count > 0)
            throw new Xunit.Sdk.XunitException(
                $"{failures.Count} failure(s) over {Seeds} seeds:\n\n" + string.Join("\n\n", failures.Take(12)) +
                (failures.Count > 12 ? $"\n\n… and {failures.Count - 12} more" : ""));
    }

    // The two NATIVE formats must be lossless, and idempotency cannot tell you whether they are: a
    // format that every cycle drops equally is idempotent and gone. JSON and .flow are this editor's own
    // save formats — a document saved and reopened has to come back identical, formatting included — so
    // here the comparison is against the ORIGINAL rather than against the previous cycle. (HTML and RTF
    // are excluded on purpose: they are interchange formats with documented losses, so only the
    // idempotency test above applies to them.)
    [Fact]
    public void RandomDocuments_SurviveTheNativeFormatsWithoutLoss()
    {
        var failures = new List<string>();
        for (int seed = 0; seed < Seeds; seed++)
        {
            var rng = new Random(seed);
            var doc = SeedDocument(rng);
            for (int step = 0; step < 40; step++) ApplyRandomOp(doc, rng);
            string before = Shape(doc);

            foreach (var (name, round) in RoundTrips())
            {
                if (name is not ("json" or "flow")) continue;
                string after;
                try { after = Shape(round(doc)); }
                catch (Exception ex) { failures.Add($"seed {seed} / {name} threw: {ex}"); continue; }
                if (before != after)
                    failures.Add($"seed {seed} / {name} lost or changed something.\n" + Diff(before, after));
            }
        }
        if (failures.Count > 0)
            throw new Xunit.Sdk.XunitException(
                $"{failures.Count} failure(s) over {Seeds} seeds:\n\n" + string.Join("\n\n", failures.Take(12)) +
                (failures.Count > 12 ? $"\n\n… and {failures.Count - 12} more" : ""));
    }

    // What RTF does carry, against the ORIGINAL: a paragraph's text, heading level, quote, indent, margins and line spacing (a
    // ratio before a height: there is one \sl), and a table's indent and row heights (1.5.0). Every cycle dropping them alike, the idempotency test above was content without them.
    [Fact]
    public void RandomDocuments_KeepWhatRtfCarries()
    {
        // A paragraph that holds an object may come back in pieces (a table in a cell's line is a block there): only those
        // of text alone are asked for, and what comes back may have more.
        static List<string> Texts(FlowDocument doc) => BlockWalk.Paragraphs(doc.Blocks).Where(p => p.Inlines.All(i => i is Run))
            .Select(p => (p, text: string.Concat(p.Inlines.Select(i => ((Run)i).Text)))).Where(x => x.text.Length > 0)
            .Select(x => $"{x.text} h{x.p.HeadingLevel} q{x.p.IsQuote} in{Num(x.p.Indent)} mt{Num(x.p.MarginTop)} mb{Num(x.p.MarginBottom)} mr{Num(x.p.MarginRight)} ls{Math.Round(x.p.LineSpacing, 3)} lh{Num(x.p.LineSpacing > 0 ? double.NaN : x.p.LineHeight)}").ToList();
        static IEnumerable<TableBlock> Tables(FlowDocument doc) => BlockWalk.DocumentOrder(doc.Blocks).SelectMany(b => b switch
        {
            TableBlock t => new[] { t },
            Paragraph p => p.Inlines.OfType<InlineTable>().Select(i => i.Table),
            _ => Enumerable.Empty<TableBlock>(),
        });
        static string Rows(FlowDocument doc) => string.Join("\n", Tables(doc).Select(t =>
            $"T{Num(t.Indent)} {string.Join(",", Enumerable.Range(0, t.Rows).Select(r => Num(r < t.RowHeights.Count ? t.RowHeights[r] : 0)))}").Order(StringComparer.Ordinal));

        var failures = new List<string>();
        for (int seed = 0; seed < Seeds; seed++)
        {
            var rng = new Random(seed);
            var doc = SeedDocument(rng);
            for (int step = 0; step < 40; step++) ApplyRandomOp(doc, rng);
            foreach (var t in Tables(doc))
            {
                t.Indent = rng.Next(3) * 15;
                t.RowHeights = Enumerable.Range(0, t.Rows).Select(_ => rng.Next(3) * 30.0).ToList();
            }
            var back = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(doc));
            var got = Texts(back);
            int at = 0;
            foreach (var want in Texts(doc))
            {
                int found = got.IndexOf(want, at);
                if (found < 0) { failures.Add($"seed {seed} lost: {want}\n  has: {string.Join(" / ", got.Skip(at).Take(4))}"); break; }
                at = found + 1;
            }
            if (Rows(doc) != Rows(back)) failures.Add($"seed {seed} changed a table.\n" + Diff(Rows(doc), Rows(back)));
        }
        if (failures.Count > 0)
            throw new Xunit.Sdk.XunitException($"{failures.Count} failure(s) over {Seeds} seeds:\n\n" + string.Join("\n\n", failures.Take(12)));
    }

    // The history axis. Undo restores a SNAPSHOT, and a snapshot is a Clone, so walking a random edit
    // sequence backwards checks two things at once: that every earlier state comes back, and that Clone
    // is faithful enough for that to be true. A property Clone drops is invisible in normal editing —
    // it only surfaces when an undo brings back a document that has quietly lost it, which is the worst
    // moment to find out.
    //
    // Until this test the fuzz never touched the history at all: it made edits and never took one back.
    // (Upstream's fuzz drives Undo/Redo through the control, which Avalonia's headless mode allows. Here
    // the manager is driven directly — same coverage of the model half, no runtime needed.)
    [Fact]
    public void UndoWalksBackThroughEveryEarlierShapeOfTheDocument()
    {
        const int Steps = 20; // under both history bounds, so nothing is trimmed out from under the walk
        var failures = new List<string>();

        for (int seed = 0; seed < Seeds; seed++)
        {
            var rng = new Random(seed);
            var doc = SeedDocument(rng);
            var undo = new WinUIRichEditor.Controls.UndoManager();
            var shapes = new List<string> { Shape(doc) };
            var ops = new List<string>();

            for (int step = 0; step < Steps; step++)
            {
                var caret = AnyCaret(doc);
                if (caret == null) break; // no paragraph to anchor a checkpoint to; nothing to record
                undo.PushState(doc, caret); // the control checkpoints BEFORE the edit
                ops.Add(ApplyRandomOp(doc, rng));
                shapes.Add(Shape(doc));
            }

            for (int i = shapes.Count - 1; i >= 1; i--)
            {
                var state = undo.Undo(doc, AnyCaret(doc) ?? new TextPointer(null, 0));
                if (state == null)
                {
                    failures.Add($"seed {seed}: the history ran out {shapes.Count - i} step(s) back, " +
                                 $"with {i} still to undo (last op '{ops[i - 1]}')");
                    break;
                }
                doc = state.Value.Document;
                string got = Shape(doc);
                if (got != shapes[i - 1])
                {
                    failures.Add($"seed {seed}: undoing '{ops[i - 1]}' did not restore the state before it.\n" +
                                 Diff(shapes[i - 1], got));
                    break;
                }
            }
        }

        if (failures.Count > 0)
            throw new Xunit.Sdk.XunitException(
                $"{failures.Count} failure(s) over {Seeds} seeds:\n\n" + string.Join("\n\n", failures.Take(6)) +
                (failures.Count > 6 ? $"\n\n… and {failures.Count - 6} more" : ""));
    }

    // Any paragraph will do as the checkpoint's caret — this axis is about the document coming back, not
    // about where the caret lands (UndoHistoryTests pins that, at every depth).
    private static TextPointer? AnyCaret(FlowDocument doc)
    {
        foreach (var block in BlockWalk.DocumentOrder(doc.Blocks))
            if (block is Paragraph p) return new TextPointer(p, 0);
        return null;
    }

    private static (string, Func<FlowDocument, FlowDocument>)[] RoundTrips() => new (string, Func<FlowDocument, FlowDocument>)[]
    {
        ("json", d => DocumentSerializer.Deserialize(DocumentSerializer.Serialize(d))),
        ("flow", d =>
        {
            using var ms = new System.IO.MemoryStream();
            DocumentPackage.Save(d, ms);
            ms.Position = 0;
            return DocumentPackage.Load(ms);
        }),
        ("html", d => HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(d))),
        ("rtf",  d => RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(d))),
    };

    // ---- document generation -------------------------------------------------------------------

    private static FlowDocument SeedDocument(Random rng)
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(Para("시작"));
        int n = rng.Next(1, 4);
        for (int i = 0; i < n; i++) doc.Blocks.Add(rng.Next(3) == 0 ? NewTable(rng) : Para("문단 " + i));
        doc.Blocks.Add(Para("끝"));
        return doc;
    }

    private static Paragraph Para(string text)
    {
        var p = new Paragraph();
        p.Inlines.Add(new Run { Text = text });
        return p;
    }

    // A 2×2 PNG. Real bytes, because every format carries images differently (base64 in JSON/.flow, a
    // data: URI in HTML, hex \pict in RTF) and a placeholder would exercise none of it. Kept tiny so
    // widening the seed count stays affordable.
    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAFElEQVR4nGP8//8/AzJgYkAD5AsAAP//A+8DTgn2rL0AAAAASUVORK5CYII=");

    private static ImageBlock CellImage(Random rng)
    {
        var ib = new ImageBlock { Width = 20 + rng.Next(40), Height = 20 + rng.Next(40) };
        ib.SetImageData(TinyPng, "image/png");
        return ib;
    }

    private static TableBlock NewTable(Random rng)
    {
        var tb = new TableBlock(rng.Next(1, 4), rng.Next(1, 4));
        foreach (var (r, c, cell) in tb.LogicalCells())
            ((Run)cell.Para.Inlines[0]).Text = $"c{r}{c}";
        return tb;
    }

    // ---- operations ----------------------------------------------------------------------------

    private static string ApplyRandomOp(FlowDocument doc, Random rng)
    {
        var paras = AllParagraphs(doc).ToList();
        var tables = AllTables(doc).ToList();

        // 25 ops, and `default` is still one of them (RunNormalizer.Compact) — a new case must WIDEN this
        // bound, not take the last number, or the default branch silently stops running.
        switch (rng.Next(25))
        {
            case 23:
            {
                // The page setup — paper, orientation, header/footer, page numbers and, since the 1.3 cycle, the
                // four margins in millimetres. None of it was generated (or observed, see PageFmt) until the
                // 2026-09-24 audit, so the fields that cycle added to JSON/.flow and RTF were outside the fuzz.
                var sizes = Enum.GetValues<WinUIRichEditor.Controls.RichEditorPageSize>();
                var ps = doc.PageSetup ??= new PageSetup();
                ps.PageSize = sizes[rng.Next(sizes.Length)];
                ps.Orientation = (WinUIRichEditor.Controls.RichEditorPageOrientation)rng.Next(2);
                if (rng.Next(3) == 0) ps.ShowPageBoundaries = rng.Next(2) == 0;
                ps.Header = rng.Next(3) == 0 ? "머리 " + rng.Next(10) : null;
                ps.Footer = rng.Next(3) == 0 ? "바닥 " + rng.Next(10) : null;
                ps.ShowPageNumbers = rng.Next(3) == 0;
                // Three kinds of millimetre: the picker's steps, tenths (what the RTF reader snaps back to), and
                // values between tenths (which it must NOT move). All usable on A5 landscape, the smallest page.
                double Mm() => rng.Next(3) switch
                {
                    0 => new[] { 5.0, 10, 15, 20, 30 }[rng.Next(5)],
                    1 => rng.Next(351) / 10.0,
                    _ => Math.Round(rng.NextDouble() * 35, 3),
                };
                ps.Margin = rng.Next(4) == 0 ? PageSetup.DefaultMargin : new PageMargins(Mm(), Mm(), Mm(), Mm());
                return "page setup";
            }
            case 24:
            {
                // The gap above a table, picture or divider: NaN is "one line gap, the editor's choice"
                // (Block.AutoTopMargin) and has no JSON spelling — it goes out as no field at all.
                var objs = BlockWalk.DocumentOrder(doc.Blocks).Where(x => x is not Paragraph).ToList();
                if (objs.Count == 0) return "object top margin (skipped)";
                objs[rng.Next(objs.Count)].MarginTop = rng.Next(3) == 0 ? Block.AutoTopMargin : rng.Next(4) * 6;
                return "object top margin";
            }
            case 18:
                doc.Blocks.Insert(rng.Next(doc.Blocks.Count + 1), new DividerBlock());
                return "insert divider";
            case 19:
                // An EMPTY paragraph is a blank line the author typed, and it is a different shape from
                // a paragraph with text: HTML drops elements that produce no inline, so it needed a
                // marker to survive at all.
                doc.Blocks.Insert(rng.Next(doc.Blocks.Count + 1), new Paragraph());
                return "insert blank paragraph";
            case 20:
            {
                // A block image. RTF spells one as `\pard <pict>\par`, and reading that \par as content
                // grew a blank paragraph under every picture on every cycle.
                var ib = new ImageBlock { Width = 80 + rng.Next(60), Height = 40 + rng.Next(60) };
                ib.SetImageData(TinyPng, "image/png");
                doc.Blocks.Insert(rng.Next(doc.Blocks.Count + 1), ib);
                return "insert block image";
            }
            case 21:
            {
                var p = Pick(paras, rng); if (p == null) return "inline image (skipped)";
                var im = new InlineImage { Width = 12 + rng.Next(20), Height = 12 + rng.Next(20) };
                im.SetImageData(TinyPng, "image/png");
                p.Inlines.Insert(rng.Next(p.Inlines.Count + 1), im);
                return "insert inline image";
            }
            case 0:
                doc.Blocks.Insert(rng.Next(doc.Blocks.Count + 1), Para("새 문단"));
                return "insert paragraph";
            case 1:
                if (doc.Blocks.Count > 1) { doc.Blocks.RemoveAt(rng.Next(doc.Blocks.Count)); return "remove top block"; }
                return "remove top block (skipped)";
            case 2:
            {
                var p = Pick(paras, rng); if (p == null) return "add run (skipped)";
                p.Inlines.Insert(rng.Next(p.Inlines.Count + 1), new Run { Text = RandomText(rng) });
                return "add run";
            }
            case 3:
            {
                var p = Pick(paras, rng); if (p == null) return "style run (skipped)";
                foreach (var r in p.Inlines.OfType<Run>())
                {
                    if (rng.Next(2) == 0) r.FontWeight = FontWeightValues.Bold;
                    if (rng.Next(3) == 0) r.Foreground = Color.FromArgb(255, (byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256));
                    if (rng.Next(4) == 0) r.Background = Color.FromArgb(255, (byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256));
                    if (rng.Next(4) == 0) r.NavigateUri = RandomLink(rng);
                    // The rest of the character format. Italic, the decorations and an explicit family/size
                    // were never generated, so nothing downstream of them was fuzzed at all — and a
                    // fractional size is the one that has bitten this codebase before (10.5pt never
                    // matched the toolbar's combo because an int round-tripped where a double was meant).
                    if (rng.Next(3) == 0) r.FontStyle = Windows.UI.Text.FontStyle.Italic;
                    if (rng.Next(3) == 0) r.TextDecorations |= (TextDecorationFlags)(1 + rng.Next(3));
                    if (rng.Next(4) == 0) r.FontFamily = rng.Next(2) == 0 ? "Segoe UI" : "맑은 고딕";
                    if (rng.Next(4) == 0) r.FontSize = 8 + rng.Next(20) + (rng.Next(2) == 0 ? 0.5 : 0);
                }
                return "style runs";
            }
            case 4:
            {
                var p = Pick(paras, rng); if (p == null) return "paragraph format (skipped)";
                p.HeadingLevel = rng.Next(7);
                p.IsQuote = rng.Next(3) == 0;
                p.Indent = rng.Next(3) * 20;
                p.ListType = (ListKind)rng.Next(3);
                p.ListLevel = rng.Next(3);
                if (rng.Next(3) == 0) p.LineSpacing = 1.0 + rng.Next(4) * 0.5; // 1.0 … 2.5
                // Also never generated: alignment, the marker style that refines ListType, the paragraph
                // fill, the right margin and an absolute line height. Each has its own writer/reader pair
                // in all four formats.
                if (rng.Next(3) == 0) p.TextAlignment = (Microsoft.UI.Xaml.TextAlignment)rng.Next(4);
                // The marker must belong to the KIND. The editor derives one from the other
                // (RichEditor.SetListType takes a marker and computes the kind with KindOf), so a bullet
                // list carrying "A)" is a state the product cannot reach — and the renderer ignores a
                // mismatched marker anyway (ListMarkers.Text falls through to "•"). Generating the pair
                // freely produced one HTML non-idempotency at seed 14205 that no user can ever see; a
                // fuzz that reports unreachable states spends the reader's attention on nothing.
                if (rng.Next(3) == 0)
                    p.ListMarker = p.ListType == ListKind.Ordered
                        ? new[] { ListMarkerStyle.Default, ListMarkerStyle.Decimal, ListMarkerStyle.DecimalParen,
                                  ListMarkerStyle.LowerAlpha, ListMarkerStyle.UpperAlpha, ListMarkerStyle.LowerRoman }[rng.Next(6)]
                        : new[] { ListMarkerStyle.Default, ListMarkerStyle.Disc, ListMarkerStyle.Circle,
                                  ListMarkerStyle.Square, ListMarkerStyle.Dash }[rng.Next(5)];
                if (rng.Next(4) == 0) p.Background = Color.FromArgb(255, (byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256));
                if (rng.Next(5) == 0) p.MarginRight = rng.Next(3) * 15;
                if (rng.Next(5) == 0) p.MarginTop = rng.Next(3) * 12;
                if (rng.Next(6) == 0) p.MarginBottom = rng.Next(4) * 8;
                if (rng.Next(6) == 0) p.LineHeight = 12 + rng.Next(20);
                return "paragraph format";
            }
            case 22:
            {
                // Alt text — the accessibility description, which round-trips through JSON/.flow and HTML
                // and has no RTF spelling at all. Never generated before this audit.
                var imgs = AllImages(doc).ToList();
                if (imgs.Count == 0) return "alt text (skipped)";
                var target = imgs[rng.Next(imgs.Count)];
                string alt = "설명 " + rng.Next(50);
                if (target is ImageBlock ib2) ib2.AltText = alt; else ((InlineImage)target).AltText = alt;
                return "alt text";
            }
            case 5:
            {
                var tb = Pick(tables, rng); if (tb == null) return "insert row (skipped)";
                tb.InsertRow(rng.Next(tb.Rows + 1));
                return "InsertRow";
            }
            case 6:
            {
                var tb = Pick(tables, rng); if (tb == null || tb.Rows <= 1) return "delete row (skipped)";
                tb.DeleteRow(rng.Next(tb.Rows));
                return "DeleteRow";
            }
            case 7:
            {
                var tb = Pick(tables, rng); if (tb == null) return "insert column (skipped)";
                tb.InsertColumn(rng.Next(tb.Columns + 1));
                return "InsertColumn";
            }
            case 8:
            {
                var tb = Pick(tables, rng); if (tb == null || tb.Columns <= 1) return "delete column (skipped)";
                tb.DeleteColumn(rng.Next(tb.Columns));
                return "DeleteColumn";
            }
            case 9:
            {
                var tb = Pick(tables, rng); if (tb == null) return "merge (skipped)";
                int r0 = rng.Next(tb.Rows), c0 = rng.Next(tb.Columns);
                int r1 = Math.Min(tb.Rows - 1, r0 + rng.Next(3)), c1 = Math.Min(tb.Columns - 1, c0 + rng.Next(3));
                tb.MergeCells(r0, c0, r1, c1);
                return $"MergeCells({r0},{c0},{r1},{c1})";
            }
            case 10:
            {
                var tb = Pick(tables, rng); if (tb == null) return "unmerge (skipped)";
                tb.UnmergeCell(rng.Next(tb.Rows), rng.Next(tb.Columns));
                return "UnmergeCell";
            }
            case 11:
            {
                var tb = Pick(tables, rng); if (tb == null) return "cell block (skipped)";
                // Materialize once. Counting one enumeration and indexing another turned "this table has
                // no reachable cells" into an ArgumentOutOfRangeException from inside LINQ, which reads
                // like a harness bug and buries the real finding; CheckTable now asserts that condition
                // directly, and this just stays out of its way.
                var cells = tb.LogicalCells().Select(x => x.cell).ToList();
                if (cells.Count == 0) return "add block to cell (skipped)";
                var cell = cells[rng.Next(cells.Count)];
                cell.Blocks.Add(rng.Next(4) switch
                {
                    0 => Para("셀 문단"),
                    1 => NewTable(rng),          // a nested table
                    2 => new DividerBlock(),
                    _ => CellImage(rng),
                });
                return "add block to cell";
            }
            case 12:
            {
                var tb = Pick(tables, rng); if (tb == null) return "cell style (skipped)";
                foreach (var (_, _, cell) in tb.LogicalCells())
                {
                    if (rng.Next(3) == 0) cell.Background = Color.FromArgb(255, (byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256));
                    if (rng.Next(4) == 0) cell.VerticalAlignment = (CellVerticalAlignment)rng.Next(3);
                }
                return "cell style";
            }
            case 13:
            {
                // An inline table — the shape that has produced three separate defects this session.
                var p = Pick(paras, rng); if (p == null) return "inline table (skipped)";
                var it = new InlineTable { Table = NewTable(rng) };
                // Deliberately sometimes at index 0 (the table ALONE opens its paragraph) and sometimes
                // between runs: those two shapes take different writer/reader paths.
                p.Inlines.Insert(rng.Next(2) == 0 ? 0 : rng.Next(p.Inlines.Count + 1), it);
                return "insert inline table";
            }
            case 14:
            {
                var p = Pick(paras, rng); if (p == null) return "soft break (skipped)";
                p.Inlines.Add(new Run { Text = "a\nb" }); // hard line inside a paragraph
                return "soft break run";
            }
            case 15:
            {
                if (paras.Count < 2) return "range delete (skipped)";
                var a = paras[rng.Next(paras.Count)];
                var b = paras[rng.Next(paras.Count)];
                var range = new TextRange(new TextPointer(a, 0), new TextPointer(b, TextLen(b)));
                try { range.Delete(); } catch (Exception e) { throw new InvalidOperationException("TextRange.Delete threw", e); }
                return "TextRange.Delete";
            }
            case 16:
            {
                var p = Pick(paras, rng); if (p == null) return "coalesce (skipped)";
                TextRange.CoalesceRuns(p);
                return "CoalesceRuns";
            }
            default:
                RunNormalizer.Compact(doc);
                return "RunNormalizer.Compact";
        }
    }

    // Tokens, not chars: an astral character is two UTF-16 units, and picking one unit at a time would make lone
    // surrogates. The characters each format escapes (& < > " ' { } \) and an emoji were never generated, so every
    // escaping defect of 2026-11-01 (HTML &amp; growing per cycle, RTF header braces, emoji as two surrogate
    // references) lived outside what this fuzz could see.
    private static readonly string[] TextTokens =
    {
        "가", "나", "다", "a", "b", "c", " ", "1", "2", "3", "\t",
        "&", "<", ">", "\"", "'", "{", "}", "\\", "\U0001F600", "é", "&amp;", "<b>",
    };

    private static string RandomText(Random rng)
    {
        var sb = new StringBuilder();
        int n = rng.Next(1, 8);
        for (int i = 0; i < n; i++) sb.Append(TextTokens[rng.Next(TextTokens.Length)]);
        return sb.ToString();
    }

    // Link addresses with what their formats escape: a query's &, non-ASCII, a backslash.
    private static string RandomLink(Random rng) => rng.Next(4) switch
    {
        0 => "https://example.com/" + rng.Next(100),
        1 => "https://example.com/?a=1&b=" + rng.Next(100),
        2 => "https://ko.wikipedia.org/wiki/한글" + rng.Next(100),
        _ => @"file:///C:\docs\" + rng.Next(100) + ".txt",
    };

    // The distinct link addresses on runs with visible text, sorted — a set, so a format that splits or merges the
    // runs of one link is not reported.
    private static string Links(FlowDocument doc)
    {
        var set = new SortedSet<string>(StringComparer.Ordinal);
        void Walk(IEnumerable<Block> blocks)
        {
            foreach (var b in blocks)
            {
                if (b is Paragraph p)
                    foreach (var inl in p.Inlines)
                    {
                        if (inl is Run r && !string.IsNullOrEmpty(r.NavigateUri) && !string.IsNullOrWhiteSpace(r.Text)) set.Add(r.NavigateUri!);
                        else if (inl is InlineTable it) foreach (var row in it.Table.Cells) foreach (var c in row) Walk(c.Blocks);
                    }
                else if (b is TableBlock tb) foreach (var row in tb.Cells) foreach (var c in row) Walk(c.Blocks);
            }
        }
        Walk(doc.Blocks);
        return string.Join(" | ", set);
    }

    private static T? Pick<T>(List<T> xs, Random rng) where T : class => xs.Count == 0 ? null : xs[rng.Next(xs.Count)];

    // ---- invariants ----------------------------------------------------------------------------

    // internal: ControlCommandFuzzTests checks the same invariants after every editor command.
    internal static void CheckInvariants(FlowDocument doc)
    {
        foreach (var b in doc.Blocks)
        {
            if (b == null) throw new InvalidOperationException("null block at the document's top level");
            CheckBlock(b);
        }
    }

    private static void CheckBlock(Block b)
    {
        switch (b)
        {
            case Paragraph p:
                foreach (var inl in p.Inlines)
                {
                    if (inl == null) throw new InvalidOperationException("null inline");
                    if (inl is InlineTable it)
                    {
                        if (it.Table == null) throw new InvalidOperationException("InlineTable with a null Table");
                        CheckTable(it.Table);
                    }
                }
                break;
            case TableBlock tb:
                CheckTable(tb);
                break;
        }
    }

    private static void CheckTable(TableBlock tb)
    {
        if (tb.Rows != tb.Cells.Count)
            throw new InvalidOperationException($"Rows={tb.Rows} but Cells.Count={tb.Cells.Count}");
        if (tb.ColSpans.Count != tb.Rows || tb.RowSpans.Count != tb.Rows)
            throw new InvalidOperationException("span grids do not have one row each");
        for (int r = 0; r < tb.Rows; r++)
        {
            if (tb.Cells[r].Count != tb.Columns)
                throw new InvalidOperationException($"row {r} has {tb.Cells[r].Count} cells, expected {tb.Columns}");
            if (tb.ColSpans[r].Count != tb.Columns || tb.RowSpans[r].Count != tb.Columns)
                throw new InvalidOperationException($"row {r} span widths disagree with Columns");
            for (int c = 0; c < tb.Columns; c++)
            {
                if (tb.Cells[r][c] == null) throw new InvalidOperationException($"null cell at {r},{c}");
                // The model's documented convention: an anchor reports (>=1, >=1) and a covered slot
                // reports exactly (0,0). Pin both directions — a covered cell with a stale non-zero span
                // is exactly how a merge grid silently goes wrong.
                var (cs, rs) = tb.SpanOf(r, c);
                if (tb.IsCovered(r, c))
                {
                    if (cs != 0 || rs != 0)
                        throw new InvalidOperationException($"covered slot {r},{c} reports span ({cs},{rs}), expected (0,0)");
                    // A covered slot must be covered BY SOMETHING. Skipping this (the earlier version
                    // just continued here) let an ORPHANED cell pass every check: still flagged covered
                    // after its anchor was deleted or shrunk away, so LogicalCells never yields it, its
                    // content is unreachable from every command, and a whole table could end up with no
                    // logical cells at all. The other direction — an anchor's reach — is checked below.
                    var (car, cac) = tb.AnchorOf(r, c);
                    if (car < 0 || cac < 0 || car >= tb.Rows || cac >= tb.Columns)
                        throw new InvalidOperationException($"covered slot {r},{c} has off-grid anchor ({car},{cac})");
                    if (car == r && cac == c)
                        throw new InvalidOperationException($"covered slot {r},{c} is its own anchor");
                    if (tb.IsCovered(car, cac))
                        throw new InvalidOperationException($"covered slot {r},{c} resolves to ({car},{cac}), which is itself covered");
                    var (acs, ars) = tb.SpanOf(car, cac);
                    if (r < car || r >= car + ars || c < cac || c >= cac + acs)
                        throw new InvalidOperationException(
                            $"covered slot {r},{c} claims anchor ({car},{cac}), whose span ({acs},{ars}) does not reach it");
                    continue;
                }
                if (cs < 1 || rs < 1) throw new InvalidOperationException($"anchor {r},{c} reports span ({cs},{rs})");
                if (c + cs > tb.Columns || r + rs > tb.Rows)
                    throw new InvalidOperationException($"span at {r},{c} = ({cs},{rs}) runs past the grid");
                // An anchor must not be covered by anyone else, and a covered slot must resolve to a
                // real anchor — the two directions of the same relation.
                var (ar, ac) = tb.AnchorOf(r, c);
                if (ar < 0 || ac < 0 || ar >= tb.Rows || ac >= tb.Columns)
                    throw new InvalidOperationException($"AnchorOf({r},{c}) = ({ar},{ac}) is off-grid");
                if (tb.IsCovered(ar, ac))
                    throw new InvalidOperationException($"anchor ({ar},{ac}) of ({r},{c}) is itself covered");
            }
            foreach (var cell in tb.Cells[r])
                foreach (var cb in cell.Blocks)
                {
                    if (cb == null) throw new InvalidOperationException("null block inside a cell");
                    CheckBlock(cb);
                }
        }
        // LogicalCells must visit each anchor exactly once and nothing else.
        var seen = new HashSet<(int, int)>();
        foreach (var (r, c, _) in tb.LogicalCells())
        {
            if (tb.IsCovered(r, c)) throw new InvalidOperationException($"LogicalCells yielded covered slot {r},{c}");
            if (!seen.Add((r, c))) throw new InvalidOperationException($"LogicalCells yielded {r},{c} twice");
        }
    }

    // ---- shape (format-independent structural signature) ---------------------------------------

    internal static string Shape(FlowDocument doc)
    {
        var sb = new StringBuilder(PageFmt(doc.PageSetup));
        foreach (var b in doc.Blocks) ShapeBlock(sb, b);
        return sb.ToString();
    }

    private static void ShapeBlock(StringBuilder sb, Block b)
    {
        switch (b)
        {
            case Paragraph p:
                sb.Append("P").Append(ParaFmt(p)).Append('[');
                ShapeInlines(sb, p);
                sb.Append(']');
                break;
            case TableBlock tb: sb.Append("T").Append(ObjFmt(tb)); ShapeTable(sb, tb); break;
            case ImageBlock ib: sb.Append("IMGBLK").Append(ObjFmt(ib)).Append(ImgFmt(ib.Width, ib.Height, ib.AltText)); break;
            case DividerBlock dv: sb.Append("HR").Append(ObjFmt(dv)); break;
        }
    }

    // A paragraph's inlines, canonical with respect to RUN BOUNDARIES. Where one run ends and the next
    // begins is not part of the document's content when both carry the same formatting, and the loaders
    // coalesce such neighbours on purpose (RunNormalizer exists to do it). A signature that recorded the
    // boundaries reported every one of those as a difference — 12 of them on the first wide run — which
    // is exactly how a real finding gets buried. Empty runs are skipped for the same reason: they carry
    // no content, and a loader is free to drop them.
    private static void ShapeInlines(StringBuilder sb, Paragraph p)
    {
        string text = "", fmt = "";
        bool pending = false;
        void Flush()
        {
            if (!pending) return;
            sb.Append(text).Append(fmt);
            pending = false; text = "";
        }

        foreach (var inl in p.Inlines)
        {
            if (inl is Run r)
            {
                if (string.IsNullOrEmpty(r.Text)) continue;
                string f = RunFmt(r);
                if (pending && f == fmt) { text += r.Text; continue; }
                Flush();
                text = r.Text!; fmt = f; pending = true;
            }
            else if (inl is InlineTable it) { Flush(); sb.Append("<IT"); ShapeTable(sb, it.Table); sb.Append('>'); }
            else if (inl is InlineImage im) { Flush(); sb.Append("<IMG").Append(ImgFmt(im.Width, im.Height, im.AltText)).Append('>'); }
        }
        Flush();
    }

    // ---- formatting signatures -----------------------------------------------------------------
    //
    // The fuzz has been STYLING documents since it was written (case 3 sets weight, colours and link
    // targets; case 4 sets heading/quote/indent/list/spacing; case 12 sets cell fills and alignment) and
    // then comparing shapes that recorded NONE of it. That is the same hole the 2026-08-06 image/divider
    // round found from the other side — generation without observation is silently 0% coverage — so these
    // signatures close the pair: what the ops produce is now what the comparison reads.
    //
    // Only non-defaults are emitted, so an unstyled document's signature is empty and the shapes stay
    // readable. Doubles are rounded, because a format that legitimately quantizes (RTF half-points,
    // twips) settles in cycle 1 and this test compares cycle 1 against cycle 2 — the failures it reports
    // are formats that keep MOVING, not formats a writer cannot express.
    private static string Num(double d) => double.IsNaN(d) ? "nan" : Math.Round(d, 2).ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Col(Color? c) => c is { } k ? $"#{k.A:X2}{k.R:X2}{k.G:X2}{k.B:X2}" : "";

    private static string Wrap(List<string> parts) => parts.Count == 0 ? "" : "{" + string.Join(",", parts) + "}";

    private static string RunFmt(Run r)
    {
        var parts = new List<string>();
        if (r.FontWeight.Weight != 400) parts.Add("w" + r.FontWeight.Weight);
        if (r.FontStyle != Windows.UI.Text.FontStyle.Normal) parts.Add("i" + r.FontStyle);
        if (r.TextDecorations != TextDecorationFlags.None) parts.Add("d" + r.TextDecorations);
        if (r.Foreground != null) parts.Add("fg" + Col(r.Foreground));
        if (r.Background != null) parts.Add("bg" + Col(r.Background));
        if (r.FontFamily != null) parts.Add("ff" + r.FontFamily);
        if (Math.Abs(r.FontSize - 10) > 0.005) parts.Add("fs" + Num(r.FontSize));
        if (!string.IsNullOrEmpty(r.NavigateUri)) parts.Add("a" + r.NavigateUri);
        return Wrap(parts);
    }

    private static string ParaFmt(Paragraph p)
    {
        var parts = new List<string>();
        if (p.HeadingLevel != 0) parts.Add("h" + p.HeadingLevel);
        if (p.IsQuote) parts.Add("q");
        if (p.ListType != ListKind.None) parts.Add("l" + p.ListType + "/" + p.ListLevel + "/" + p.ListMarker);
        if (p.TextAlignment != Microsoft.UI.Xaml.TextAlignment.Left) parts.Add("al" + p.TextAlignment);
        if (p.Background != null) parts.Add("bg" + Col(p.Background));
        if (p.Indent != 0) parts.Add("in" + Num(p.Indent));
        if (p.MarginRight != 0) parts.Add("mr" + Num(p.MarginRight));
        if (p.MarginTop != 0) parts.Add("mt" + Num(p.MarginTop));
        if (p.MarginBottom != 10) parts.Add("mb" + Num(p.MarginBottom)); // 10 = Block.MarginBottom's default
        if (!double.IsNaN(p.LineSpacing)) parts.Add("ls" + Num(p.LineSpacing));
        if (!double.IsNaN(p.LineHeight)) parts.Add("lh" + Num(p.LineHeight));
        return Wrap(parts);
    }

    // The gap above an object block. NaN (Block.AutoTopMargin, a new block's default) is its own value, not
    // "unset": the editor turns it into a line gap, while 0 means flush.
    private static string ObjFmt(Block b) => double.IsNaN(b.MarginTop) ? "" : "{mt" + Num(b.MarginTop) + "}";

    // A document with no setup and one whose setup says nothing (PageSetup.IsDefault) are the same document —
    // a writer may drop the empty one. Margins go through Num like every other length (two decimals).
    private static string PageFmt(PageSetup? ps)
    {
        if (ps == null || ps.IsDefault) return "";
        var parts = new List<string> { ps.PageSize + "/" + ps.Orientation };
        if (!ps.ShowPageBoundaries) parts.Add("nobounds");
        if (!string.IsNullOrEmpty(ps.Header)) parts.Add("hd" + ps.Header);
        if (!string.IsNullOrEmpty(ps.Footer)) parts.Add("ft" + ps.Footer);
        if (ps.ShowPageNumbers) parts.Add("pn");
        var m = ps.Margin;
        parts.Add("m" + Num(m.Left) + "/" + Num(m.Top) + "/" + Num(m.Right) + "/" + Num(m.Bottom));
        return "PAGE" + Wrap(parts);
    }

    private static string CellFmt(TableCell cell)
    {
        var parts = new List<string>();
        if (cell.Background != null) parts.Add("bg" + Col(cell.Background));
        if (cell.VerticalAlignment != CellVerticalAlignment.Top) parts.Add("va" + cell.VerticalAlignment);
        return Wrap(parts);
    }

    private static string ImgFmt(double w, double h, string? alt)
    {
        var parts = new List<string> { Num(w) + "x" + Num(h) };
        if (!string.IsNullOrEmpty(alt)) parts.Add("alt" + alt);
        return Wrap(parts);
    }

    private static void ShapeTable(StringBuilder sb, TableBlock tb)
    {
        sb.Append('(').Append(tb.Rows).Append('x').Append(tb.Columns);
        foreach (var (r, c, cell) in tb.LogicalCells())
        {
            var (cs, rs) = tb.SpanOf(r, c);
            sb.Append('|').Append(r).Append(',').Append(c);
            if (cs > 1 || rs > 1) sb.Append('s').Append(cs).Append('x').Append(rs);
            sb.Append(CellFmt(cell)).Append(':');
            foreach (var cb in cell.Blocks) ShapeBlock(sb, cb);
        }
        sb.Append(')');
    }

    private static string Trunc(string s) => s.Length <= 900 ? s : s[..900] + "…";

    // Only the neighbourhood of the FIRST divergence — a whole fuzzed document's shape is unreadable,
    // and the first difference is where the non-idempotent step actually happened.
    internal static string Diff(string a, string b)
    {
        int i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        int from = Math.Max(0, i - 60);
        string Win(string s) => from >= s.Length ? "(end)" : s[from..Math.Min(s.Length, i + 60)].Replace("\n", "\\n");
        return $"first difference at {i}\n  once : …{Win(a)}…\n  twice: …{Win(b)}…";
    }

    // What the format wrote for the document — for a single-seed run (RICHEDITOR_FUZZ_ONLY), where its length is fine.
    private static string Written(string format, FlowDocument doc) => format switch
    {
        "html" => HtmlDocumentFormatter.ToHtml(doc),
        "rtf" => RtfDocumentFormatter.Write(doc),
        _ => "(not a text format)",
    };

    private static string Dump(FlowDocument doc) => "doc: " + Trunc(Shape(doc));

    // ---- walkers -------------------------------------------------------------------------------

    private static IEnumerable<Paragraph> AllParagraphs(FlowDocument doc) => ParasIn(doc.Blocks);

    private static IEnumerable<Paragraph> ParasIn(IEnumerable<Block> blocks)
    {
        foreach (var b in blocks)
        {
            if (b is Paragraph p)
            {
                yield return p;
                foreach (var inl in p.Inlines)
                    if (inl is InlineTable it)
                        foreach (var (_, _, cell) in it.Table.LogicalCells())
                            foreach (var q in ParasIn(cell.Blocks)) yield return q;
            }
            else if (b is TableBlock tb)
                foreach (var (_, _, cell) in tb.LogicalCells())
                    foreach (var q in ParasIn(cell.Blocks)) yield return q;
        }
    }

    // Every picture in the document, block or inline, at any nesting depth — returned as the base
    // TextElement because the two types share no image interface.
    private static IEnumerable<TextElement> AllImages(FlowDocument doc) => ImagesIn(doc.Blocks);

    private static IEnumerable<TextElement> ImagesIn(IEnumerable<Block> blocks)
    {
        foreach (var b in blocks)
        {
            if (b is ImageBlock ib) yield return ib;
            else if (b is Paragraph p)
            {
                foreach (var inl in p.Inlines)
                {
                    if (inl is InlineImage im) yield return im;
                    else if (inl is InlineTable it)
                        foreach (var (_, _, cell) in it.Table.LogicalCells())
                            foreach (var x in ImagesIn(cell.Blocks)) yield return x;
                }
            }
            else if (b is TableBlock tb)
                foreach (var (_, _, cell) in tb.LogicalCells())
                    foreach (var x in ImagesIn(cell.Blocks)) yield return x;
        }
    }

    private static IEnumerable<TableBlock> AllTables(FlowDocument doc) => TablesIn(doc.Blocks);

    private static IEnumerable<TableBlock> TablesIn(IEnumerable<Block> blocks)
    {
        foreach (var b in blocks)
        {
            if (b is TableBlock tb)
            {
                yield return tb;
                foreach (var (_, _, cell) in tb.LogicalCells())
                    foreach (var t in TablesIn(cell.Blocks)) yield return t;
            }
            else if (b is Paragraph p)
                foreach (var inl in p.Inlines)
                    if (inl is InlineTable it)
                    {
                        yield return it.Table;
                        foreach (var (_, _, cell) in it.Table.LogicalCells())
                            foreach (var t in TablesIn(cell.Blocks)) yield return t;
                    }
        }
    }

    private static int TextLen(Paragraph p)
    {
        int n = 0;
        foreach (var inl in p.Inlines) n += inl is Run r ? (r.Text?.Length ?? 0) : 1;
        return n;
    }
}
