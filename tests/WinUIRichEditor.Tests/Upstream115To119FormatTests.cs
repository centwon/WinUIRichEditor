using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.UI;
using Windows.UI;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>Model and formatter fixes from upstream AvaloniaRichEditor #115–#119 (2026-12-15/16), compared and
/// ported: the file formats must stay byte-identical between the two controls, and the readers see the same
/// untrusted input. Each test fails without its fix.</summary>
public class Upstream115To119FormatTests
{
    private const string TinyPngBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
    private static readonly byte[] TinyPng = Convert.FromBase64String(TinyPngBase64);

    // Parents wired the way the editor's UpdateParents does: TextRange reaches the document through them.
    private static FlowDocument Doc(params Block[] blocks)
    {
        var d = new FlowDocument();
        foreach (var b in blocks) { d.Blocks.Add(b); b.Parent = d; }
        return d;
    }
    private static Paragraph Para(params Inline[] inlines)
    {
        var p = new Paragraph();
        foreach (var i in inlines) { p.Inlines.Add(i); i.Parent = p; }
        return p;
    }
    private static string Text(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));

    // ---- #115 (issue #114): the separator space between two inline elements keeps the enclosing format ----

    [Fact]
    public void HtmlSeparatorSpace_KeepsEnclosingBackgroundAndLink()
    {
        var doc = HtmlDocumentFormatter.ParseHtml("<p><span style=\"background-color:#ffff00\"><b>a</b> <i>b</i></span></p>");
        var runs = doc.Blocks.OfType<Paragraph>().Single().Inlines.OfType<Run>().ToList();
        Assert.Equal("a b", string.Concat(runs.Select(r => r.Text)));
        Assert.Equal(3, runs.Count);
        Assert.All(runs, r => Assert.Equal(Color.FromArgb(255, 255, 255, 0), r.Background));

        var linkDoc = HtmlDocumentFormatter.ParseHtml("<p><a href=\"entry:Foo\"><b>hello</b> <i>world</i></a></p>");
        var linkRuns = linkDoc.Blocks.OfType<Paragraph>().Single().Inlines.OfType<Run>().ToList();
        Assert.Equal("hello world", string.Concat(linkRuns.Select(r => r.Text)));
        Assert.All(linkRuns, r => Assert.Equal("entry:Foo", r.NavigateUri));
    }

    // ---- #115 P0: ColorUtil ReDoS, anchoring, overflow ----

    // The pattern itself has no time limit, so one that backtracks would not end: waited for from outside, it is a failure
    // and not a suite that hangs.
    private static async Task<Color?> ReadColour(string value, int withinSeconds)
        => await Task.Run(() => ColorUtil.Parse(value)).WaitAsync(TimeSpan.FromSeconds(withinSeconds));

    [Fact]
    public async Task ColorUtil_RedosInput_ReturnsQuickly_GradientRejected_LargeChannelsClampTo255()
    {
        string digits = new string('1', 250);
        Assert.Null(await ReadColour($"rgb({digits},{digits},{digits},{digits}!", withinSeconds: 5)); // 0.04 ms, and compiling it

        Assert.Null(ColorUtil.Parse("linear-gradient(rgb(255,0,0), rgb(0,0,255))"));

        var clamped = ColorUtil.Parse("rgba(3000000000, 0, 0, 10000000000)");
        Assert.NotNull(clamped);
        Assert.Equal(255, clamped!.Value.R);
        Assert.Equal(255, clamped.Value.A);
    }

    // The pattern had a limit of 100 ms of wall-clock time. The first match of a process, compiling included, went past it
    // on a slow machine, and the exception came out of whatever was reading the document. A value long enough to take longer
    // than that stands in for the slow machine here.
    [Fact]
    public async Task AColourThatTakesLongToRead_IsNoColour_NotAnException()
    {
        string digits = new string('1', 4_000_000);
        Assert.Null(await ReadColour($"rgb({digits},{digits},{digits},{digits}!", withinSeconds: 60));
    }

    // ---- #115 P0: HTML font-family sanitizing, non-finite font-size, SafeHref, image type allow-list ----

    [Fact]
    public void Html_FontFamilyEntities_FontSizeInfinity_SafeHref_AndSvgMime()
    {
        string html = HtmlDocumentFormatter.ToHtml(Doc(Para(new Run { Text = "hi", FontFamily = "Foo & Bar\\';color:red" })));
        Assert.Contains("font-family:'Foo &amp; Barcolor:red'", html);
        Assert.DoesNotContain("&amp ", html);

        string huge = new string('9', 400);
        var inf = HtmlDocumentFormatter.ParseHtml($"<p><span style=\"font-size:{huge}pt\">hi</span></p>");
        var run = inf.Blocks.OfType<Paragraph>().Single().Inlines.OfType<Run>().Single();
        Assert.True(double.IsFinite(run.FontSize));
        Assert.Equal(10, run.FontSize);
        _ = DocumentSerializer.Serialize(inf);

        Assert.Equal("data", HtmlDocumentFormatter.SafeHref("data"));
        Assert.Equal("javascript", HtmlDocumentFormatter.SafeHref("javascript"));
        Assert.Null(HtmlDocumentFormatter.SafeHref("ms-msdt:/id"));
        Assert.Null(HtmlDocumentFormatter.SafeHref("shell:AppsFolder"));
        Assert.Equal("entry:Some%20Name", HtmlDocumentFormatter.SafeHref("entry:Some%20Name"));

        // A dropped script link is no link: not painted link blue either.
        var dropped = HtmlDocumentFormatter.ParseHtml("<p><a href=\"javascript:alert(1)\">click</a></p>")
            .Blocks.OfType<Paragraph>().Single().Inlines.OfType<Run>().Single();
        Assert.Null(dropped.NavigateUri);
        Assert.Null(dropped.Foreground);

        Assert.Equal("image/png", ImageMime.Safe("image/svg+xml", TinyPng));
    }

    [Theory]
    [InlineData("image/x-icon")]
    [InlineData("image/vnd.microsoft.icon")]
    [InlineData("image/png")]
    [InlineData("image/jpeg")]
    public void ImageMime_Safe_KeepsRasterTypes(string mime)
        => Assert.Equal(mime, ImageMime.Safe(mime, TinyPng));

    // ---- #115 P0 + #117: .flow duplicate entries, picture total, document shape ----

    [Fact]
    public void Package_DuplicateEntries_Skipped_AndTotalCapCountsEveryEntry()
    {
        using (var dup = new MemoryStream())
        {
            using (var zip = new ZipArchive(dup, ZipArchiveMode.Create, leaveOpen: true))
            {
                using (var w = new StreamWriter(zip.CreateEntry("document.json").Open(), Encoding.UTF8))
                    w.Write("{\"Version\":\"1.0\",\"Blocks\":[{\"Type\":\"Image\",\"ImageRef\":\"K1\"}],\"Images\":{\"K1\":{\"MimeType\":\"image/png\"}}}");
                using (var s = zip.CreateEntry("images/K1").Open()) s.Write(TinyPng);
                using (var s = zip.CreateEntry("images/K1").Open()) s.Write(new byte[800]);
            }
            dup.Position = 0;
            var (_, pool) = DocumentPackage.ReadPackage(dup, maxPictureTotal: 500);
            Assert.Equal(TinyPng, pool["K1"].Bytes);
        }

        using var two = new MemoryStream();
        using (var zip = new ZipArchive(two, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var w = new StreamWriter(zip.CreateEntry("document.json").Open(), Encoding.UTF8))
                w.Write("{\"Version\":\"1.0\",\"Blocks\":[{\"Type\":\"Image\",\"ImageRef\":\"K1\"},{\"Type\":\"Image\",\"ImageRef\":\"K2\"}],\"Images\":{\"K1\":{\"MimeType\":\"image/png\"},\"K2\":{\"MimeType\":\"image/png\"}}}");
            using (var s = zip.CreateEntry("images/K1").Open()) s.Write(new byte[600]);
            using (var s = zip.CreateEntry("images/K2").Open()) s.Write(new byte[600]);
        }
        two.Position = 0;
        Assert.Throws<InvalidDataException>(() => DocumentPackage.ReadPackage(two, maxPictureTotal: 1000));
    }

    [Fact]
    public void PackageLoad_RefusesAZipWhoseDocumentIsNotOne()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        using (var w = new StreamWriter(zip.CreateEntry("document.json").Open(), Encoding.UTF8))
            w.Write("{\"Something\":1}");
        ms.Position = 0;
        Assert.Throws<JsonException>(() => DocumentPackage.Load(ms));
    }

    // ---- #115 P1: TextPointer / TextRange correctness ----

    [Fact]
    public void TextPointer_CompareTo_IsAntisymmetric_ForDetachedAndCrossDocumentPointers()
    {
        var detached = Para(new Run { Text = "x" });
        var pA = Para(new Run { Text = "a" }); _ = Doc(pA);
        var pB = Para(new Run { Text = "b" }); _ = Doc(pB);
        var d = new TextPointer(detached, 0); var a = new TextPointer(pA, 0); var b = new TextPointer(pB, 0);
        Assert.Equal(-a.CompareTo(d), d.CompareTo(a));
        Assert.Equal(-b.CompareTo(a), a.CompareTo(b));
        Assert.NotEqual(0, a.CompareTo(d));
        Assert.NotEqual(0, a.CompareTo(b));
    }

    [Fact]
    public void TextRange_Merge_DoesNotCarryTheEmptiedFormatRun_AndGuardsNullAndNegativeOffset()
    {
        var p1 = Para(new Run { Text = "Hello", FontWeight = new() { Weight = 700 }, FontSize = 20 });
        var p2 = Para(new Run { Text = "World", FontSize = 10 });
        var doc = Doc(p1, p2);
        new TextRange(new TextPointer(p1, 3), new TextPointer(p2, 5)).Delete();
        Assert.Single(doc.Blocks);
        Assert.Equal("Hel", Text(p1));

        new TextRange(new TextPointer(p1, 0), new TextPointer(p1, 3)).Delete();
        var kept = Assert.Single(p1.Inlines.OfType<Run>());
        Assert.Equal(700, kept.FontWeight.Weight);
        Assert.Equal(20, kept.FontSize);

        Assert.Throws<ArgumentNullException>(() => new TextRange(new TextPointer(p1, 0), null!));
        Assert.Equal("", new TextRange(new TextPointer(p1, -5), new TextPointer(p1, 0)).GetText());
    }

    // ---- #115 P1: JSON — divider indent, version overflow, nesting cap ----

    [Fact]
    public void Json_DividerIndentRoundTrips_MajorVersionOverflowRejected_DeepTablesFlattened()
    {
        var doc = Doc(Para(new Run { Text = "a" }), new DividerBlock { Indent = 40 });
        string json = DocumentSerializer.Serialize(doc);
        Assert.Contains("\"Type\":\"Divider\",\"Indent\":40", json);
        Assert.Equal(40, DocumentSerializer.Deserialize(json).Blocks.OfType<DividerBlock>().Single().Indent);

        Assert.Throws<JsonException>(() => DocumentSerializer.DeserializeDocument("{\"Version\":\"999999999999999999999.0\",\"Blocks\":[]}"));
        Assert.Throws<JsonException>(() => DocumentSerializer.DeserializeDocument("{\"Version\":\"3000000000\",\"Blocks\":[]}"));

        var root = new TableBlock(1, 1);
        var cur = root;
        for (int i = 0; i < TableNesting.Max + 4; i++)
        {
            var inner = new TableBlock(1, 1);
            cur.Cells[0][0].Blocks.Add(inner);
            cur = inner;
        }
        cur.Cells[0][0].Para.Inlines.Add(new Run { Text = "deep" });
        var loaded = DocumentSerializer.Deserialize(DocumentSerializer.Serialize(Doc(root)));
        Assert.True(TableNesting.Height(loaded.Blocks.OfType<TableBlock>().Single()) <= TableNesting.Max);
    }

    // ---- #116/#117: ImageInfo reads OS/2 BMP, JPEG DNL heights, ICO entries ----

    [Fact]
    public void ImageInfo_ReadsOs2BitmapCoreHeader()
    {
        var bmp = new byte[26];
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BitConverter.GetBytes(12).CopyTo(bmp, 14);
        BitConverter.GetBytes((ushort)320).CopyTo(bmp, 18);
        BitConverter.GetBytes((ushort)240).CopyTo(bmp, 20);
        Assert.Equal((320d, 240d), ImageInfo.GetPixelSize(bmp));
    }

    [Fact]
    public void ImageInfo_ReadsJpegDnlHeight_AlsoAfterEntropyByteStuffing()
    {
        byte[] plain =
        [
            0xFF, 0xD8,
            0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x00, 0x00, 0x4E, 0x20, 0x01, 0x01, 0x11, 0x00,
            0xFF, 0xDC, 0x00, 0x04, 0x27, 0x10,
            0xFF, 0xD9,
        ];
        Assert.Equal((20000d, 10000d), ImageInfo.GetPixelSize(plain));

        byte[] stuffed =
        [
            0xFF, 0xD8,
            0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x00, 0x00, 0x4E, 0x20, 0x01, 0x01, 0x11, 0x00,
            0xFF, 0xDA, 0x00, 0x06, 0x01, 0x01, 0x00, 0x00,
            0x12, 0xFF, 0x00, 0x00, 0x01, 0xFF, 0xD0, 0x34,
            0xFF, 0xDC, 0x00, 0x04, 0x27, 0x10,
            0xFF, 0xD9,
        ];
        Assert.Equal((20000d, 10000d), ImageInfo.GetPixelSize(stuffed));
    }

    [Fact]
    public void ImageInfo_ReadsIcoEntries_EmbeddedPngAndDib()
    {
        var pngHdr = new byte[24];
        pngHdr[0] = 0x89; pngHdr[1] = 0x50; pngHdr[2] = 0x4E; pngHdr[3] = 0x47;
        pngHdr[18] = 0x4E; pngHdr[19] = 0x20; pngHdr[22] = 0x4E; pngHdr[23] = 0x20; // 20000 x 20000
        var ico = new byte[6 + 16 + pngHdr.Length];
        ico[2] = 1; ico[4] = 1; ico[6] = 16; ico[7] = 16;
        BitConverter.GetBytes(pngHdr.Length).CopyTo(ico, 6 + 8);
        BitConverter.GetBytes(6 + 16).CopyTo(ico, 6 + 12);
        Buffer.BlockCopy(pngHdr, 0, ico, 22, pngHdr.Length);
        Assert.Equal((20000d, 20000d), ImageInfo.GetPixelSize(ico));

        var dib = new byte[40];
        BitConverter.GetBytes(40).CopyTo(dib, 0);
        BitConverter.GetBytes(64).CopyTo(dib, 4);
        BitConverter.GetBytes(128).CopyTo(dib, 8); // AND mask doubles the height
        var icoDib = new byte[6 + 16 + dib.Length];
        icoDib[2] = 1; icoDib[4] = 1;
        BitConverter.GetBytes(dib.Length).CopyTo(icoDib, 6 + 8);
        BitConverter.GetBytes(22).CopyTo(icoDib, 6 + 12);
        Buffer.BlockCopy(dib, 0, icoDib, 22, dib.Length);
        Assert.Equal((64d, 64d), ImageInfo.GetPixelSize(icoDib));
    }

    // ---- #116/#117: HTML block-leaf text style, media headings, spans, CSS regex, NaN margins ----

    [Fact]
    public void Html_BlockLeafStyle_ReachesItsRuns_WithoutDuplicatingTheParagraphBackground()
    {
        var doc = HtmlDocumentFormatter.ParseHtml("<p style=\"color:#FF0000;font-size:18pt;font-weight:bold;background-color:#FFFF00\">Hello</p>");
        var p = Assert.IsType<Paragraph>(Assert.Single(doc.Blocks));
        Assert.Equal(Color.FromArgb(255, 255, 255, 0), p.Background);
        var run = Assert.IsType<Run>(Assert.Single(p.Inlines));
        Assert.Equal(18, run.FontSize);
        Assert.Equal(700, run.FontWeight.Weight);
        Assert.Equal(Color.FromArgb(255, 255, 0, 0), run.Foreground);
        Assert.Null(run.Background);
    }

    [Fact]
    public void Html_ListItemStyle_ReachesItsRuns()
    {
        var doc = HtmlDocumentFormatter.ParseHtml("<ul><li style=\"color:#0000FF;font-style:italic\">Item</li></ul>");
        var p = Assert.IsType<Paragraph>(Assert.Single(doc.Blocks));
        Assert.Equal(ListKind.Bullet, p.ListType);
        var run = Assert.IsType<Run>(Assert.Single(p.Inlines));
        Assert.Equal(Windows.UI.Text.FontStyle.Italic, run.FontStyle);
        Assert.Equal(Color.FromArgb(255, 0, 0, 255), run.Foreground);
    }

    [Fact]
    public void Html_HeadingHoldingAPicture_KeepsHeadingSizeAndBold_ThroughInlineWrappers()
    {
        var doc = HtmlDocumentFormatter.ParseHtml($"<h1>Title <img src=\"data:image/png;base64,{TinyPngBase64}\" width=\"16\" height=\"16\"/></h1>");
        var p = Assert.IsType<Paragraph>(Assert.Single(doc.Blocks));
        Assert.Equal(1, p.HeadingLevel);
        var first = p.Inlines.OfType<Run>().First();
        Assert.Equal(20, first.FontSize);
        Assert.Equal(700, first.FontWeight.Weight);

        var nested = HtmlDocumentFormatter.ParseHtml(
            $"<h1 style=\"color:#FF0000\"><span><b>Hello</b> <i>World</i><img src=\"data:image/png;base64,{TinyPngBase64}\" width=\"16\" height=\"16\"/></span></h1>");
        var runs = Assert.IsType<Paragraph>(Assert.Single(nested.Blocks)).Inlines.OfType<Run>().ToList();
        Assert.NotEmpty(runs);
        Assert.All(runs, r =>
        {
            Assert.Equal(20, r.FontSize);
            Assert.Equal(Color.FromArgb(255, 255, 0, 0), r.Foreground);
        });
    }

    [Fact]
    public void Html_OverlappingTableSpans_AreMadeConsistent()
    {
        var doc = HtmlDocumentFormatter.ParseHtml("<table><tr><td rowspan=\"2\">A</td><td>B</td></tr><tr><td colspan=\"2\">C</td></tr></table>");
        var tb = Assert.IsType<TableBlock>(Assert.Single(doc.Blocks));
        for (int r = 0; r < tb.Rows; r++)
            for (int c = 0; c < tb.Columns; c++)
            {
                var (ar, ac) = tb.AnchorOf(r, c);
                Assert.InRange(ar, 0, tb.Rows - 1);
                Assert.InRange(ac, 0, tb.Columns - 1);
                var (cs, rs) = tb.SpanOf(ar, ac);
                Assert.True(ar + rs > r && ac + cs > c, $"({r},{c}) is covered by an anchor that does not reach it");
            }
    }

    [Fact]
    public void Html_TextDecorationRegex_IsLinear_AndOnlyMatchesADeclaration()
    {
        string evil = string.Concat(Enumerable.Repeat("text-decoration ", 4000));
        var sw = Stopwatch.StartNew();
        var doc = HtmlDocumentFormatter.ParseHtml($"<p><span style=\"{evil}\">safe</span></p>");
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 1000, $"took {sw.ElapsedMilliseconds} ms");
        Assert.Equal("safe", Text(doc.Blocks.OfType<Paragraph>().First()));

        // Inside a font name, "text-decoration: underline" is not a declaration.
        var run = HtmlDocumentFormatter.ParseHtml("<p><span style=\"font-family:'x text-decoration underline'\">a</span></p>")
            .Blocks.OfType<Paragraph>().Single().Inlines.OfType<Run>().Single();
        Assert.Equal(TextDecorationFlags.None, run.TextDecorations);
    }

    [Fact]
    public void ToHtml_NonFiniteMarginsAndPictureSizes_DoNotWriteNaN()
    {
        var p = new Paragraph { MarginTop = double.NaN, MarginBottom = double.NaN, MarginRight = double.NaN };
        p.Inlines.Add(new Run { Text = "ok" });
        var ib = new ImageBlock { Width = double.PositiveInfinity, Height = double.NaN };
        ib.SetImageData(TinyPng, "image/png");
        string html = HtmlDocumentFormatter.ToHtml(Doc(p, ib));
        Assert.DoesNotContain("NaN", html);
        Assert.DoesNotContain("width=\"-", html);
    }

    // ---- #115/#117: RTF reader destinations, merges, picture bounds ----

    [Fact]
    public void Rtf_SkippedPictures_DoNotLeak_AndCombinedMergesRoundTrip()
    {
        string hex = Convert.ToHexString(TinyPng).ToLowerInvariant();
        var doc = RtfDocumentFormatter.Parse("{\\rtf1\\ansi" +
            "{\\header{\\pict\\pngblip\\picwgoal150\\pichgoal150 " + hex + "}}" +
            "{\\nonshppict{\\pict\\pngblip\\picwgoal150\\pichgoal150 " + hex + "}}" +
            "hello\\par}");
        Assert.Empty(doc.Blocks.OfType<ImageBlock>());
        Assert.Empty(doc.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines).OfType<InlineImage>());

        var tb = new TableBlock(3, 3);
        tb.MergeCells(0, 0, 0, 1);
        tb.MergeCells(0, 2, 1, 2);
        var back = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(Doc(tb))).Blocks.OfType<TableBlock>().Single();
        Assert.Equal((2, 1), back.SpanOf(0, 0));
        Assert.Equal((1, 2), back.SpanOf(0, 2));
        Assert.True(back.IsCovered(0, 1));
        Assert.True(back.IsCovered(1, 2));
    }

    [Fact]
    public void Rtf_MalformedDibPalette_DoesNotThrow()
    {
        var dib = new byte[40];
        BitConverter.GetBytes(40).CopyTo(dib, 0);
        BitConverter.GetBytes((ushort)8).CopyTo(dib, 14);
        BitConverter.GetBytes(0x7FFFFFFF).CopyTo(dib, 32);
        var doc = RtfDocumentFormatter.Parse(@"{\rtf1\ansi {\pict\dibitmap " + Convert.ToHexString(dib).ToLowerInvariant() + @"}ok\par}");
        Assert.Contains("ok", Text(doc.Blocks.OfType<Paragraph>().First()));
    }

    [Fact]
    public void Rtf_ParagraphShading_AndBlackCellShading_RoundTrip()
    {
        var p = new Paragraph { Background = Color.FromArgb(255, 0xFF, 0xEE, 0xAA) };
        p.Inlines.Add(new Run { Text = "shaded" });
        var tb = new TableBlock(1, 1);
        tb.Cells[0][0].Background = Colors.Black;
        tb.Cells[0][0].Para.Inlines.Add(new Run { Text = "dark" });
        string rtf = RtfDocumentFormatter.Write(Doc(p, tb));
        Assert.Contains(@"\cbpat", rtf);
        Assert.Contains(@"\clcbpat", rtf);

        var back = RtfDocumentFormatter.Parse(rtf);
        Assert.Equal(Color.FromArgb(255, 0xFF, 0xEE, 0xAA), Assert.IsType<Paragraph>(back.Blocks[0]).Background);
        Assert.Equal(Colors.Black, Assert.IsType<TableBlock>(back.Blocks[1]).Cells[0][0].Background);
    }

    [Fact]
    public void Rtf_MultiParagraphCell_ResetsParagraphPropertiesBetweenParagraphs()
    {
        var tb = new TableBlock(1, 1);
        var cell = tb.Cells[0][0];
        cell.Blocks.Clear();
        var p1 = new Paragraph { ListType = ListKind.Bullet, Indent = 20 };
        p1.Inlines.Add(new Run { Text = "first" });
        var p2 = new Paragraph();
        p2.Inlines.Add(new Run { Text = "second" });
        cell.Blocks.Add(p1);
        cell.Blocks.Add(p2);
        string rtf = RtfDocumentFormatter.Write(Doc(tb));
        Assert.Contains(@"\par \pard\intbl", rtf);
        var back = RtfDocumentFormatter.Parse(rtf).Blocks.OfType<TableBlock>().Single();
        Assert.Equal(2, back.Cells[0][0].Blocks.Count);
        Assert.Equal(0, Assert.IsType<Paragraph>(back.Cells[0][0].Blocks[1]).Indent);
    }

    [Fact]
    public void Rtf_ParInSkippedGroup_AndHeaderListWords_DoNotTouchTheBody()
    {
        var doc = RtfDocumentFormatter.Parse(@"{\rtf1\ansi Hello{\*\somedest note\par line2\par} World\par}");
        Assert.Equal("Hello World", Text(Assert.IsType<Paragraph>(Assert.Single(doc.Blocks))));

        var doc2 = RtfDocumentFormatter.Parse(@"{\rtf1\ansi{\header\pard{\*\pn\pnlvlblt}Header\par}\pard Body\par}");
        var p = Assert.IsType<Paragraph>(Assert.Single(doc2.Blocks));
        Assert.Equal("Body", Text(p));
        Assert.Equal(ListKind.None, p.ListType);
    }
    // ---- #119: Run.Tag is runtime host data, never written; HTML only READS data-are-tag ----

    [Fact]
    public void RunTag_IsNeverWritten_ToJsonFlowOrHtml()
    {
        var doc = Doc(Para(new Run { Text = "tagged", Tag = "entry:42" }, new Run { Text = " plain" }));
        string json = DocumentSerializer.Serialize(doc);
        Assert.DoesNotContain("entry:42", json);
        Assert.DoesNotContain("\"Tag\"", json);

        using var ms = new MemoryStream();
        DocumentPackage.Save(doc, ms);
        using (var zip = new ZipArchive(new MemoryStream(ms.ToArray()), ZipArchiveMode.Read))
            foreach (var e in zip.Entries)
            {
                using var r = new StreamReader(e.Open());
                Assert.DoesNotContain("entry:42", r.ReadToEnd());
            }

        string html = HtmlDocumentFormatter.ToHtml(doc);
        Assert.DoesNotContain("entry:42", html);
        Assert.DoesNotContain("data-are-tag", html);

        // An in-app copy (Clone) keeps it: it is host data for the life of the document.
        Assert.Equal("entry:42", ((Run)((Paragraph)doc.Clone().Blocks[0]).Inlines[0]).Tag);
    }

    [Fact]
    public void Html_DataAreTag_IsRead_IncludingByTheSeparatorBetweenTwoInlines()
    {
        var doc = HtmlDocumentFormatter.ParseHtml("<p><span data-are-tag=\"k1\"><b>a</b> <i>b</i></span> c</p>");
        var runs = doc.Blocks.OfType<Paragraph>().Single().Inlines.OfType<Run>().ToList();
        Assert.Equal("a b c", string.Concat(runs.Select(r => r.Text)));
        Assert.Equal(new[] { "k1", "k1", "k1" }, runs.Take(3).Select(r => r.Tag));
        Assert.Null(runs.Last().Tag);
    }

    // ---- #116/#117/#118: remote pictures only from public http(s) hosts, checked again at connect ----

    [Theory]
    [InlineData("http://127.0.0.1/a.png")]
    [InlineData("http://localhost/a.png")]
    [InlineData("http://sub.localhost/a.png")]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://10.0.0.1/img.png")]
    [InlineData("http://172.16.5.4/img.png")]
    [InlineData("http://192.168.1.10/img.png")]
    [InlineData("http://100.64.0.1/img.png")]
    [InlineData("http://[::1]/img.png")]
    [InlineData("http://[::ffff:127.0.0.1]/img.png")]
    [InlineData("http://[fe80::1]/img.png")]
    [InlineData("http://[fc00::1]/img.png")]
    [InlineData("http://user:pass@example.com/img.png")]
    [InlineData("ftp://example.com/img.png")]
    [InlineData("http://[::1%251]/img.png")]
    [InlineData("http://localhost./img.png")]
    [InlineData("http://metadata.google.internal./img.png")]
    [InlineData("http://[64:ff9b::127.0.0.1]/img.png")]
    [InlineData("http://[2002:7f00:0001::]/img.png")]
    [InlineData("http://[100::1]/img.png")]
    public void IsSafeRemoteUri_RejectsPrivateLocalAndNonHttp(string url)
        => Assert.False(HtmlDocumentFormatter.IsSafeRemoteUri(new Uri(url)));

    [Theory]
    [InlineData("https://8.8.8.8/img.png")]
    [InlineData("https://example.com/img.png")]
    [InlineData("http://1.1.1.1/img.png")]
    public void IsSafeRemoteUri_AllowsPublicHttpAndHttps(string url)
        => Assert.True(HtmlDocumentFormatter.IsSafeRemoteUri(new Uri(url)));

    [Fact]
    public void RemoteImageHandler_ChecksTheImageHostItself_NoProxyNoRedirectsNoCookies()
    {
        Assert.True(HtmlDocumentFormatter.IsPrivateOrRestrictedAddress(System.Net.IPAddress.Parse("::1%1")));
        var h = HtmlDocumentFormatter.RemoteImageHandler;
        Assert.False(h.UseProxy);          // through a proxy ConnectCallback would see the proxy, not the host
        Assert.NotNull(h.ConnectCallback);
        Assert.False(h.AllowAutoRedirect); // each redirect target is checked by the prefetch loop
        Assert.False(h.UseCookies);
    }

    [Fact]
    public void IsTempPath_AcceptsInsideTemp_RejectsTraversal()
    {
        string tempDir = Path.GetTempPath();
        Assert.True(HtmlDocumentFormatter.IsTempPath(Path.Combine(tempDir, "probe-" + Guid.NewGuid().ToString("N") + ".png")));
        Assert.False(HtmlDocumentFormatter.IsTempPath(Path.Combine(tempDir, "..", "outside.png")));
    }

    [Fact]
    public async System.Threading.Tasks.Task Html_RemoteImage_FromAPrivateHost_IsNotFetched()
    {
        // Allowed remote images, but the host is loopback: no picture, and no request (the test would hang on one).
        var doc = await HtmlDocumentFormatter.ParseHtmlAsync("<p>x<img src=\"http://127.0.0.1:9/a.png\"></p>",
            allowLocalFileImages: false, allowRemoteImages: true, allowTempFileImages: false);
        Assert.Empty(doc.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines).OfType<InlineImage>());
    }
}
