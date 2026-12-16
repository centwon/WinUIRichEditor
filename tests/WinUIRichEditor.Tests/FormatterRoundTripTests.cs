using System.IO;
using System.Linq;
using Windows.UI;
using Windows.UI.Text;
using Microsoft.UI.Xaml;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

public class FormatterRoundTripTests
{
    // Plain struct values so tests construct without activating the WinUI runtime (no WinRT statics).
    private static readonly FontWeight Bold = new() { Weight = 700 };
    private static readonly Color Red = new() { A = 255, R = 255, G = 0, B = 0 };

    private static FlowDocument Sample()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph
        {
            HeadingLevel = 1,
            Inlines = { new Run { Text = "Title" } },
        });
        doc.Blocks.Add(new Paragraph
        {
            TextAlignment = TextAlignment.Center,
            Inlines =
            {
                new Run { Text = "Hello ", FontWeight = Bold },
                new Run { Text = "world", FontStyle = FontStyle.Italic, Foreground = Red },
            },
        });
        return doc;
    }

    private static string Plain(Paragraph p) => string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text));

    [Fact]
    public void Json_RoundTrips_TextHeadingAlignmentAndRuns()
    {
        var json = DocumentSerializer.Serialize(Sample());
        var back = DocumentSerializer.Deserialize(json);

        Assert.Equal(2, back.Blocks.Count);
        var title = Assert.IsType<Paragraph>(back.Blocks[0]);
        Assert.Equal(1, title.HeadingLevel);
        Assert.Equal("Title", Plain(title));

        var body = Assert.IsType<Paragraph>(back.Blocks[1]);
        Assert.Equal(TextAlignment.Center, body.TextAlignment);
        Assert.Equal("Hello world", Plain(body));
        var runs = body.Inlines.OfType<Run>().ToList();
        Assert.True(runs[0].FontWeight.IsBold());
        Assert.Equal(FontStyle.Italic, runs[1].FontStyle);
        Assert.Equal(Red, runs[1].Foreground);
    }

    [Fact]
    public void Html_RoundTrips_PlainTextAndBold()
    {
        var html = HtmlDocumentFormatter.ToHtml(Sample());
        var back = HtmlDocumentFormatter.ParseHtml(html);

        Assert.NotEmpty(back.Blocks);
        var allText = string.Concat(back.Blocks.OfType<Paragraph>().Select(Plain));
        Assert.Contains("Title", allText);
        Assert.Contains("Hello world", allText);
        // Some run in the document must be bold after the HTML round-trip.
        Assert.Contains(back.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>()),
            r => r.FontWeight.IsBold());
    }

    [Fact]
    public void Rtf_LooksLikeRtf_And_RoundTripsText()
    {
        var rtf = RtfDocumentFormatter.Write(Sample());
        Assert.True(RtfDocumentFormatter.LooksLikeRtf(rtf));
        Assert.False(RtfDocumentFormatter.LooksLikeRtf("plain text"));

        var back = RtfDocumentFormatter.Parse(rtf);
        var allText = string.Concat(back.Blocks.OfType<Paragraph>().Select(Plain));
        Assert.Contains("Title", allText);
        Assert.Contains("world", allText);
    }

    // A 2×1 table whose cells each hold two paragraphs — the reported copy/paste scenario. Verifies the
    // clipboard formats a fall-through paste might use (HTML, RTF) keep BOTH rows.
    private static TableBlock TwoRowSingleColumn()
    {
        var tb = new TableBlock(2, 1);
        for (int r = 0; r < 2; r++)
        {
            tb.Cells[r][0].Blocks.Clear();
            tb.Cells[r][0].Blocks.Add(new Paragraph { Inlines = { new Run { Text = $"top-r{r}" } } });
            tb.Cells[r][0].Blocks.Add(new Paragraph { Inlines = { new Run { Text = $"bot-r{r}" } } });
        }
        return tb;
    }

    [Fact]
    public void Html_RoundTrips_TwoRowSingleColumnTable()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(TwoRowSingleColumn());
        var back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var tb = back.Blocks.OfType<TableBlock>().Single();
        Assert.Equal(2, tb.Rows);
        Assert.Equal(1, tb.Columns);
        var r0 = string.Concat(tb.Cells[0][0].Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>()).Select(x => x.Text));
        var r1 = string.Concat(tb.Cells[1][0].Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>()).Select(x => x.Text));
        Assert.Contains("top-r0", r0);
        Assert.Contains("top-r1", r1);
    }

    [Fact]
    public void Rtf_RoundTrips_TwoRowSingleColumnTable()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(TwoRowSingleColumn());
        var back = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(doc));
        var tb = back.Blocks.OfType<TableBlock>().Single();
        Assert.Equal(2, tb.Rows);
        Assert.Equal(1, tb.Columns);
    }

    [Fact]
    public void FlowPackage_RoundTrips()
    {
        using var ms = new MemoryStream();
        DocumentPackage.Save(Sample(), ms);
        ms.Position = 0;
        var back = DocumentPackage.Load(ms);

        Assert.Equal(2, back.Blocks.Count);
        Assert.Equal("Hello world", Plain((Paragraph)back.Blocks[1]));
    }

    [Fact]
    public void Json_RoundTrips_EmptyDocument()
    {
        var json = DocumentSerializer.Serialize(new FlowDocument());
        var back = DocumentSerializer.Deserialize(json);
        Assert.NotNull(back);
    }

    [Fact]
    public void Json_RoundTrips_PageSetup()
    {
        var doc = Sample();
        doc.PageSetup = new PageSetup
        {
            PageSize = RichEditorPageSize.A4,
            Orientation = RichEditorPageOrientation.Landscape,
            ShowPageBoundaries = true,
            Header = "My header",
            Footer = "My footer",
            ShowPageNumbers = true,
        };

        var back = DocumentSerializer.Deserialize(DocumentSerializer.Serialize(doc));

        Assert.NotNull(back.PageSetup);
        Assert.Equal(RichEditorPageSize.A4, back.PageSetup!.PageSize);
        Assert.Equal(RichEditorPageOrientation.Landscape, back.PageSetup.Orientation);
        Assert.True(back.PageSetup.ShowPageBoundaries);
        Assert.Equal("My header", back.PageSetup.Header);
        Assert.Equal("My footer", back.PageSetup.Footer);
        Assert.True(back.PageSetup.ShowPageNumbers);
    }

    [Fact]
    public void Json_PlainDocument_OmitsPageSetup()
    {
        // A Continuous (default) document carries no page info → no "PageSetup" key, null on read.
        var json = DocumentSerializer.Serialize(Sample());
        Assert.DoesNotContain("PageSetup", json);
        Assert.Null(DocumentSerializer.Deserialize(json).PageSetup);
    }

    [Fact]
    public void FlowPackage_RoundTrips_PageSetup()
    {
        var doc = Sample();
        doc.PageSetup = new PageSetup { PageSize = RichEditorPageSize.Letter };

        using var ms = new MemoryStream();
        DocumentPackage.Save(doc, ms);
        ms.Position = 0;
        var back = DocumentPackage.Load(ms);

        Assert.NotNull(back.PageSetup);
        Assert.Equal(RichEditorPageSize.Letter, back.PageSetup!.PageSize);
    }

    [Fact]
    public void Rtf_RoundTrips_FontFamily()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph
        {
            Inlines =
            {
                new Run { Text = "Alpha", FontFamily = "Batang" },
                new Run { Text = "Beta" }, // no family -> stays default on the way back
            },
        });
        var rtf = RtfDocumentFormatter.Write(doc);
        var back = RtfDocumentFormatter.Parse(rtf);

        var runs = back.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>()).ToList();
        Assert.Contains(runs, r => r.FontFamily == "Batang" && (r.Text ?? "").Contains("Alpha"));
        Assert.Contains(runs, r => string.IsNullOrEmpty(r.FontFamily) && (r.Text ?? "").Contains("Beta"));
    }

    [Fact]
    public void Rtf_Parses_FontTable_WithCp949NameAndBody()
    {
        // Korean font name AND body as \'hh bytes under \fcharset129 (cp949): "굴림" / "안녕". The
        // per-font charset must win over the document's \ansicpg1252 for both.
        string rtf = @"{\rtf1\ansi\ansicpg1252{\fonttbl{\f0\fnil Arial;}{\f1\fnil\fcharset129 \'b1\'bc\'b8\'b2;}}{\f1 \'be\'c8\'b3\'e7}}";
        var back = RtfDocumentFormatter.Parse(rtf);

        var run = back.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>()).First();
        Assert.Equal("굴림", run.FontFamily);
        Assert.Equal("안녕", run.Text);
    }

    [Fact]
    public void Rtf_RoundTrips_Hyperlink()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph
        {
            Inlines =
            {
                new Run { Text = "see " },
                new Run { Text = "here", NavigateUri = "https://example.com/a" },
                new Run { Text = " end" },
            },
        });
        var rtf = RtfDocumentFormatter.Write(doc);
        Assert.Contains("HYPERLINK", rtf); // emitted as a real \field, not just underline

        var back = RtfDocumentFormatter.Parse(rtf);
        var runs = back.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines.OfType<Run>()).ToList();
        Assert.Contains(runs, r => r.NavigateUri == "https://example.com/a" && (r.Text ?? "").Contains("here"));
        Assert.Contains(runs, r => string.IsNullOrEmpty(r.NavigateUri) && (r.Text ?? "").Contains("see"));
        Assert.Contains(runs, r => string.IsNullOrEmpty(r.NavigateUri) && (r.Text ?? "").Contains("end"));
    }

    // A sub-bullet must stay UNDER the item it belongs to. Our writer emits a deeper level as a <ul>
    // that is a SIBLING of the previous <li>, not a child of it, so the reader has to keep <li> and
    // <ul> in document order — reading all sublists first (which a fix for a different shape once did)
    // lifts every nested item above its parent, and an ordinary two-level list comes back scrambled.
    [Fact]
    public void Html_RoundTrips_NestedListItems_InDocumentOrder()
    {
        static Paragraph Bullet(string text, int level)
        {
            var p = new Paragraph { ListType = ListKind.Bullet, ListLevel = level };
            p.Inlines.Add(new Run { Text = text });
            return p;
        }

        var doc = new FlowDocument();
        doc.Blocks.Add(Bullet("A", 0));
        doc.Blocks.Add(Bullet("B", 1));
        doc.Blocks.Add(Bullet("C", 0));

        var back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var items = back.Blocks.OfType<Paragraph>().ToList();

        Assert.Equal(new[] { "A", "B", "C" }, items.Select(Plain));
        Assert.Equal(new[] { 0, 1, 0 }, items.Select(p => p.ListLevel));
    }

    // The shape that motivated the two-pass version: a document whose ONLY list item is indented, so
    // the export nests <ul><ul><li> with no <li> at the outer level. Its items must still arrive (they
    // used to vanish, and a document made only of them fell through to the raw-markup fallback).
    [Fact]
    public void Html_RoundTrips_ListWhoseOnlyItemIsIndented()
    {
        var doc = new FlowDocument();
        var only = new Paragraph { ListType = ListKind.Bullet, ListLevel = 2 };
        only.Inlines.Add(new Run { Text = "deep" });
        doc.Blocks.Add(only);

        var back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var item = Assert.Single(back.Blocks.OfType<Paragraph>());
        Assert.Equal("deep", Plain(item));
        Assert.Equal(2, item.ListLevel);
        Assert.Equal(ListKind.Bullet, item.ListType);
    }

    // Whitespace BETWEEN inline siblings is a word separator and has to survive; the same whitespace
    // before the closing tag is padding and must NOT turn into content. Both directions in one test,
    // because fixing either one alone is what broke the other twice.
    // These are the BLOCK walk (bare inline content with no <p> wrapper) — the path a table cell's
    // contents take, and the one the merged-cell space was lost on. Content inside a <p> takes the
    // inline path instead, which has always kept a trailing space; that is bounded (it never adds a
    // second) and is left as it is, because <p> whitespace is tuned against browser copy and Word paste.
    [Theory]
    [InlineData("<span>a</span> <span>b</span>", "a b")]
    [InlineData("<span>a</span>\n<span>b</span>", "a b")]
    [InlineData("<span>a</span>   <span>b</span>", "a b")]  // collapses to one
    [InlineData("<span>a</span> ", "a")]                     // trailing: padding, not content
    [InlineData("<span>a</span> <span></span>", "a")]        // separator with nothing after it
    [InlineData("<span>a</span> <br/>", "a\n")]              // bare space before a break is padding
    [InlineData("<span>a</span>&nbsp;<br/>", "a \n")]        // one we meant to keep is written &nbsp;
    public void Html_WhitespaceBetweenInlineSiblings_IsASeparatorButNeverTrailingContent(string html, string expected)
    {
        var back = HtmlDocumentFormatter.ParseHtml(html);
        Assert.Equal(expected, string.Concat(back.Blocks.OfType<Paragraph>().Select(Plain)));
    }

    // The defect that motivated the separator: MergeCells joins the covered cell's text with a space,
    // the writer emits that as whitespace between two <span>s, and the block walk used to drop it — so
    // a merged cell lost the word boundary on the SECOND round trip (the first still had one run).
    [Fact]
    public void Html_RoundTrips_MergedCellText_KeepsItsWordBoundary()
    {
        var doc = new FlowDocument();
        var tb = new TableBlock(1, 2);
        foreach (var (r, c, cell) in tb.LogicalCells())
            ((Run)cell.Para.Inlines[0]).Text = $"c{r}{c}";
        tb.MergeCells(0, 0, 0, 1);
        doc.Blocks.Add(tb);

        var once = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var twice = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(once));

        static string CellText(FlowDocument d) => string.Concat(
            d.Blocks.OfType<TableBlock>().SelectMany(t => t.LogicalCells())
             .SelectMany(x => x.cell.Blocks.OfType<Paragraph>()).Select(Plain));

        Assert.Equal("c00 c01", CellText(once));
        Assert.Equal(CellText(once), CellText(twice)); // and it does not grow either
    }

    // Saving an empty document as HTML and reopening it used to put the editor's own tags on screen as
    // body text: the export is `<p style="…"></p>`, the walk yields no block, and the "input was not
    // markup" fallback dumped the source. Plain text must still come through that fallback.
    [Fact]
    public void Html_EmptyDocument_RoundTripsEmpty_NotAsItsOwnMarkup()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph { HeadingLevel = 4, Indent = 40 });

        var back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        string text = string.Concat(back.Blocks.OfType<Paragraph>().Select(Plain));
        Assert.DoesNotContain("<", text);
        Assert.Equal("", text);
    }

    [Fact]
    public void Html_PlainTextInput_StillBecomesItsText()
    {
        var back = HtmlDocumentFormatter.ParseHtml("just some text");
        Assert.Equal("just some text", string.Concat(back.Blocks.OfType<Paragraph>().Select(Plain)));
    }

    // HTML folds a run of whitespace to one space, so the editor's own consecutive spaces used to be
    // gone on the FIRST save/load. They ride out as alternating space/&nbsp; (what Word emits); the
    // first space of each run stays collapsible so the line can still wrap there.
    [Theory]
    [InlineData("a  b")]
    [InlineData("a   b")]
    [InlineData("a     b")]
    [InlineData("  leading")]
    [InlineData("trailing  ")]
    [InlineData("a  b  c")]
    public void Html_RoundTrips_ConsecutiveSpaces(string text)
    {
        var doc = new FlowDocument();
        var p = new Paragraph();
        p.Inlines.Add(new Run { Text = text });
        doc.Blocks.Add(p);

        var once = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        Assert.Equal(text, string.Concat(once.Blocks.OfType<Paragraph>().Select(Plain)));

        // And it must not grow on the way back out either.
        var twice = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(once));
        Assert.Equal(text, string.Concat(twice.Blocks.OfType<Paragraph>().Select(Plain)));
    }

    // A run made only of spaces is authored content — MergeCells' join separator is exactly this shape.
    // It used to be indistinguishable from a pretty-printer's indentation once written, so the reader's
    // separator logic ate it: at a paragraph's start there was no previous inline to attach it to, and
    // after a run already ending in a space the de-duplication guard dropped it.
    [Theory]
    [InlineData(true)]   // the space run OPENS the paragraph
    [InlineData(false)]  // it follows a run that already ends in a space
    public void Html_RoundTrips_ARunOfNothingButSpaces(bool atStart)
    {
        var doc = new FlowDocument();
        var p = new Paragraph();
        if (!atStart) p.Inlines.Add(new Run { Text = "before " });
        p.Inlines.Add(new Run { Text = " " });
        p.Inlines.Add(new Run { Text = "after", Foreground = Red });
        doc.Blocks.Add(p);

        string expected = (atStart ? "" : "before ") + " after";
        var once = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        Assert.Equal(expected, string.Concat(once.Blocks.OfType<Paragraph>().Select(Plain)));

        var twice = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(once));
        Assert.Equal(expected, string.Concat(twice.Blocks.OfType<Paragraph>().Select(Plain)));
    }

    // The space right AFTER a soft break. `"\n "` went out as `<br/> `: a space at the start of a line, which
    // HTML collapses, and with nothing after it in the run a whitespace-only node behind the <br/>, which the
    // reader drops as a separator. A separate " " run survived the first trip as &nbsp;, came back coalesced
    // into `"\n "`, and was lost on the second — upstream's HTML fuzz at 20000 seeds (14192, 19657,
    // centwon/AvaloniaRichEditor#121); the port's fuzz never builds this shape, so it was checked by hand.
    [Theory]
    [InlineData(false)] // one run "\n " — lost on the first trip
    [InlineData(true)]  // "\n" then " " — lost on the second
    public void Html_RoundTrips_ASpaceAfterASoftBreak(bool splitRuns)
    {
        var doc = new FlowDocument();
        var p = new Paragraph();
        p.Inlines.Add(new Run { Text = "a", FontSize = 8 });
        if (splitRuns) { p.Inlines.Add(new Run { Text = "\n" }); p.Inlines.Add(new Run { Text = " " }); }
        else p.Inlines.Add(new Run { Text = "\n " });
        p.Inlines.Add(new Run { Text = "b", FontFamily = "Arial" });
        doc.Blocks.Add(p);

        var once = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        Assert.Equal("a\n b", string.Concat(once.Blocks.OfType<Paragraph>().Select(Plain)));

        var twice = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(once));
        Assert.Equal("a\n b", string.Concat(twice.Blocks.OfType<Paragraph>().Select(Plain)));
    }

    [Fact]
    public void Html_ForeignNbsp_IsContent_NotACollapsibleSeparator()
    {
        // A text node of nothing but &nbsp; is content: it must not be mistaken for layout whitespace.
        var back = HtmlDocumentFormatter.ParseHtml("<p>a<span>&nbsp;&nbsp;</span>b</p>");
        Assert.Equal("a  b", string.Concat(back.Blocks.OfType<Paragraph>().Select(Plain)));
    }

    // A link keeps the colour the DOCUMENT gave it; a foreign page's anchor colour still yields to the
    // blue rule, because that rule exists to stop dark/white site anchors disappearing in this editor.
    [Fact]
    public void Html_RoundTrips_HyperlinkColour_ButStillOverridesForeignAnchors()
    {
        var orange = new Color { A = 255, R = 0xEE, G = 0x80, B = 0x6B };
        var doc = new FlowDocument();
        var p = new Paragraph();
        p.Inlines.Add(new Run { Text = "link", NavigateUri = "https://example.com/1", Foreground = orange });
        doc.Blocks.Add(p);

        var back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var run = back.Blocks.OfType<Paragraph>().SelectMany(x => x.Inlines.OfType<Run>()).First(r => r.Text == "link");
        Assert.Equal(orange, run.Foreground);
        Assert.Equal("https://example.com/1", run.NavigateUri);

        var foreign = HtmlDocumentFormatter.ParseHtml(
            "<p><a href=\"https://example.com/2\"><span style=\"color:#FFFFFF\">btn</span></a></p>");
        var fr = foreign.Blocks.OfType<Paragraph>().SelectMany(x => x.Inlines.OfType<Run>()).First(r => r.Text == "btn");
        Assert.Equal(Microsoft.UI.Colors.Blue, fr.Foreground);
    }

    // A paragraph can be a list item AND a heading; <li> wins the tag, so the level rides a marker.
    [Fact]
    public void Html_RoundTrips_HeadingLevel_OnAListItem()
    {
        var doc = new FlowDocument();
        var p = new Paragraph { ListType = ListKind.Bullet, ListLevel = 1, HeadingLevel = 2 };
        p.Inlines.Add(new Run { Text = "heading item" });
        doc.Blocks.Add(p);

        var back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var item = Assert.Single(back.Blocks.OfType<Paragraph>());
        Assert.Equal(2, item.HeadingLevel);
        Assert.Equal(1, item.ListLevel);
        Assert.Equal(ListKind.Bullet, item.ListType);
        Assert.Equal("heading item", Plain(item));
    }

    // ---- images and dividers -----------------------------------------------------------------
    // The fuzz never generated either until 2026-08-06, so this whole axis went unexercised; every
    // test below pins something that was actually broken when it first ran.

    private static readonly byte[] TinyPng = System.Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAFElEQVR4nGP8//8/AzJgYkAD5AsAAP//A+8DTgn2rL0AAAAASUVORK5CYII=");

    private static ImageBlock Img(double w = 120, double h = 80)
    {
        var ib = new ImageBlock { Width = w, Height = h };
        ib.SetImageData(TinyPng, "image/png");
        return ib;
    }

    private static string Shape(FlowDocument d)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var b in d.Blocks)
            switch (b)
            {
                case Paragraph p:
                    sb.Append("P[").Append(string.Concat(p.Inlines.Select(i => i is Run r ? r.Text : "<IMG>"))).Append(']');
                    break;
                case ImageBlock: sb.Append("IMGBLK"); break;
                case DividerBlock: sb.Append("HR"); break;
                case TableBlock t: sb.Append($"T{t.Rows}x{t.Columns}"); break;
            }
        return sb.ToString();
    }

    // RTF spells a block picture as `\pard <pict>\par`. Reading that \par as content added a blank
    // paragraph under every image — and another on the next cycle, so a document saved and reopened a
    // few times grew a widening gap under each picture.
    [Fact]
    public void Rtf_BlockImage_DoesNotGrowABlankParagraph()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "a" } } });
        doc.Blocks.Add(Img());
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "b" } } });

        var once = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(doc));
        var twice = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(once));
        Assert.Equal("P[a]IMGBLKP[b]", Shape(once));
        Assert.Equal("P[a]IMGBLKP[b]", Shape(twice));
    }

    // A blank line the author typed still has to survive next to an image, so the \par that TERMINATES
    // the picture must not eat it: the writer gives the blank paragraph its own \pard\par.
    [Fact]
    public void Rtf_BlankLineAfterAnImage_Survives()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(Img());
        doc.Blocks.Add(new Paragraph());
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "b" } } });

        var back = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(doc));
        Assert.Equal("IMGBLKP[]P[b]", Shape(back));
    }

    // A table is only pending rows until FinalizeTable runs, so a picture after `\row` was appended
    // first and jumped ahead of the table it followed.
    [Fact]
    public void Rtf_ImageAfterATable_StaysAfterIt()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new TableBlock(1, 1));
        doc.Blocks.Add(Img());
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "b" } } });

        var back = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(doc));
        Assert.Equal("T1x1IMGBLKP[b]", Shape(back));
    }

    // RTF has no rule control word; Word (and this writer) spell one as an empty paragraph with a
    // bottom border. Only the writing half existed, so every divider came back as a blank line.
    [Fact]
    public void Rtf_RoundTrips_Dividers()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "a" } } });
        doc.Blocks.Add(new DividerBlock());
        doc.Blocks.Add(new DividerBlock());
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "b" } } });

        var back = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(doc));
        Assert.Equal("P[a]HRHRP[b]", Shape(back));
    }

    // A blank line is content; a foreign page's empty <p>/<div> is layout scaffolding. The marker is
    // what separates them — without it, keeping one means adding blank lines to every web paste.
    [Fact]
    public void Html_RoundTrips_BlankParagraph_ButStillDropsForeignEmptyElements()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "a" } } });
        doc.Blocks.Add(new Paragraph());
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "b" } } });

        var back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        Assert.Equal("P[a]P[]P[b]", Shape(back));

        var foreign = HtmlDocumentFormatter.ParseHtml("<p>a</p><p></p><div>  </div><p>b</p>");
        Assert.Equal("P[a]P[b]", Shape(foreign));
    }

    // The same marker on a list item. The writer put data-are-empty on an empty <li> too, but the list reader
    // dropped every empty item regardless — so a blank numbered item vanished on the first round trip, and
    // the items either side of it could then merge into one list and lose a marker on the second (fuzz seed
    // 8178 at 20000 seeds, 2026-09-24). Twice, as round trips are run here.
    [Fact]
    public void Html_RoundTrips_AnEmptyListItem_ButStillDropsForeignEmptyItems()
    {
        static Paragraph Item(string? text)
        {
            var p = new Paragraph { ListType = ListKind.Ordered };
            if (text != null) p.Inlines.Add(new Run { Text = text });
            return p;
        }
        var doc = new FlowDocument();
        doc.Blocks.Add(Item("a"));
        doc.Blocks.Add(Item(null));
        doc.Blocks.Add(Item("b"));

        var once = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var twice = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(once));

        foreach (var back in new[] { once, twice })
        {
            var items = back.Blocks.OfType<Paragraph>().Where(p => p.ListType == ListKind.Ordered).ToList();
            Assert.Equal(3, items.Count);
            Assert.DoesNotContain(items[1].Inlines.OfType<Run>(), r => !string.IsNullOrEmpty(r.Text));
        }

        var foreign = HtmlDocumentFormatter.ParseHtml("<ol><li>a</li><li></li><li>b</li></ol>");
        Assert.Equal(2, foreign.Blocks.OfType<Paragraph>().Count(p => p.ListType == ListKind.Ordered));
    }

    // A <p> holding nothing but an image is walked as a block (an <img> is block-or-media), so there is
    // no pending paragraph on import and the image used to rejoin the PRECEDING one — a picture on its
    // own line jumped up into the paragraph above it on every second round trip.
    [Fact]
    public void Html_ImageAloneInItsParagraph_KeepsItsOwnLine()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "above" } } });
        var p = new Paragraph();
        var im = new InlineImage { Width = 20, Height = 20 };
        im.SetImageData(TinyPng, "image/png");
        p.Inlines.Add(im);
        doc.Blocks.Add(p);
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "below" } } });

        var once = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var twice = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(once));
        Assert.Equal("P[above]P[<IMG>]P[below]", Shape(once));
        Assert.Equal("P[above]P[<IMG>]P[below]", Shape(twice));
    }

    // Truncation is the common damage — a half-copied file, a download cut short — and it does not
    // throw: the reader runs out of input and finalizes what it has, which looked like a clean parse of
    // a SHORTER document. TryParse is the entry point that must not let that replace an open one.
    [Theory]
    [InlineData(@"{\rtf1\ansi {\*\broken")]              // truncated inside a nested group
    [InlineData(@"{\rtf1\ansi hello there")]             // truncated after readable text
    [InlineData(@"{\rtf1\ansi\trowd\cellx1000 a\cell")]  // truncated mid-table
    [InlineData(@"{\rtf1\ansi\b bold text\par")]         // no closing brace at all
    public void Rtf_TryParse_ReportsTruncatedInput(string truncated)
    {
        Assert.False(RtfDocumentFormatter.TryParse(truncated, out var doc, out string? error));
        Assert.NotNull(error);
        Assert.Contains("truncated", error);
        Assert.Empty(doc.Blocks);
    }

    [Theory]
    [InlineData(@"{\rtf1\ansi hello\par}")]  // ordinary
    [InlineData(@"{\rtf1\ansi}")]            // genuinely empty is a SUCCESS, not damage
    [InlineData(@"{\rtf1\ansi hi\par}}}}")]  // trailing junk braces: tolerated, as before
    public void Rtf_TryParse_AcceptsWellFormedInput(string rtf)
    {
        Assert.True(RtfDocumentFormatter.TryParse(rtf, out _, out string? error));
        Assert.Null(error);
    }

    // Parse() is the PASTE path and stays lenient on purpose: for a clipboard fragment, whatever was
    // readable beats nothing. Only TryParse — which guards an open document — is strict.
    [Fact]
    public void Rtf_Parse_StaysLenient_OnTruncatedInput()
    {
        var doc = RtfDocumentFormatter.Parse(@"{\rtf1\ansi hello there");
        Assert.Contains("hello there", string.Concat(doc.Blocks.OfType<Paragraph>().Select(Plain)));
    }

    [Fact]
    public void Html_Pre_PreservesWhitespaceAndNewlines()
    {
        var back = HtmlDocumentFormatter.ParseHtml("<pre>if (a)\n    return  1;</pre>");
        string all = string.Concat(back.Blocks.OfType<Paragraph>().Select(Plain));
        Assert.Contains("if (a)\n    return  1;", all); // indentation + double space survive
    }

    [Fact]
    public void Html_Paste_ReadsMsClipboardFileImage_FromTemp_WithPtSize()
    {
        // HWP/Word CF_HTML reference copied pictures via %TEMP% files; the paste path's
        // HtmlFormatHelper.GetStaticFragment rewrites file:/// to ms-clipboard-file:///, and HWP uses
        // pt units in the width/height ATTRIBUTES. All three quirks must parse (even with local file
        // images blocked — temp paths are exempt), or every HWP image paste silently drops.
        var png = System.Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
        string path = Path.Combine(Path.GetTempPath(), "wre_paste_test.png");
        File.WriteAllBytes(path, png);
        try
        {
            string html = $"<p>before <img src=\"ms-clipboard-file:///{path}\" width=100pt height=75pt> after</p>";
            var doc = HtmlDocumentFormatter.ParseHtml(html, allowLocalFileImages: false);

            var img = Assert.Single(doc.Blocks.OfType<ImageBlock>()); // 100pt ≈ 133px > icon cutoff → block
            Assert.Equal(100 * 96.0 / 72.0, img.Width, 1);
            Assert.Equal(75 * 96.0 / 72.0, img.Height, 1);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Html_RoundTrips_SoftLineBreak()
    {
        // Soft break (Shift+Enter, '\n' inside a run) must export as <br/> and parse back to '\n'.
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "one\ntwo" } } });

        var html = HtmlDocumentFormatter.ToHtml(doc);
        Assert.Contains("<br/>", html);

        var back = HtmlDocumentFormatter.ParseHtml(html);
        string all = string.Concat(back.Blocks.OfType<Paragraph>().Select(Plain));
        Assert.Contains("one", all);
        Assert.Contains("two", all);
        Assert.Contains('\n', all);
    }

    // Paragraph-level formatting inside a table cell, out through HTML and back. The writer used to emit
    // a cell's paragraphs as BARE INLINES separated by <br>, and bare inlines can carry nothing
    // paragraph-level — so a bulleted, centred, indented, shaded or heading cell paragraph lost all of it
    // on export, including into the clipboard's HTML flavour (a bulleted cell pasted into Word as plain
    // lines). The READER could always do it: foreign Word tables with bulleted cells parse correctly, so
    // this was the writer alone.
    [Fact]
    public void Html_RoundTrips_ParagraphFormatting_InsideACell()
    {
        var doc = new FlowDocument();
        var tb = new TableBlock(1, 2);
        var c0 = tb.Cells[0][0];
        c0.Blocks.Clear();
        c0.Blocks.Add(new Paragraph { ListType = ListKind.Bullet, ListMarker = ListMarkerStyle.Square, Inlines = { new Run { Text = "one" } } });
        c0.Blocks.Add(new Paragraph { ListType = ListKind.Bullet, ListMarker = ListMarkerStyle.Square, ListLevel = 1, Inlines = { new Run { Text = "two" } } });
        var c1 = tb.Cells[0][1];
        c1.Blocks.Clear();
        c1.Blocks.Add(new Paragraph { HeadingLevel = 2, TextAlignment = TextAlignment.Center, Inlines = { new Run { Text = "head" } } });
        c1.Blocks.Add(new Paragraph { Indent = 40, LineSpacing = 2.0, Background = Red, Inlines = { new Run { Text = "body" } } });
        doc.Blocks.Add(tb);

        var back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var t = Assert.IsType<TableBlock>(back.Blocks.Single(b => b is TableBlock));

        var a = t.Cells[0][0].Blocks.OfType<Paragraph>().ToList();
        Assert.Equal(2, a.Count);
        Assert.All(a, p => Assert.Equal(ListKind.Bullet, p.ListType));
        Assert.All(a, p => Assert.Equal(ListMarkerStyle.Square, p.ListMarker));
        Assert.Equal(0, a[0].ListLevel);
        Assert.Equal(1, a[1].ListLevel);

        var b2 = t.Cells[0][1].Blocks.OfType<Paragraph>().ToList();
        Assert.Equal(2, b2.Count);
        Assert.Equal(2, b2[0].HeadingLevel);
        Assert.Equal(TextAlignment.Center, b2[0].TextAlignment);
        Assert.Equal(40, b2[1].Indent);
        Assert.Equal(2.0, b2[1].LineSpacing);
        Assert.Equal(Red, b2[1].Background);
    }

    // How a marker glyph appears in the RTF: ASCII stays itself, anything above it goes out as the \uN
    // escape the writer emits. Only the leading character is checked, which is enough to tell "the marker
    // is in the text stream" from "the marker is gone".
    private static string EscapedForRtf(string marker)
        => marker[0] < 128 ? marker[..1] : @"\u" + (int)marker[0];

    // A list item needs a real hanging indent, not a marker plus a bare \tab. Without one the tab lands on
    // the reader's next DEFAULT tab stop, which in HWP is far to the right — the marker sat alone at the
    // margin and the text was thrown across the line (reported from a paste).
    //
    // The gutter goes INTO \li, and \li is what this reader takes as the author's indent — so the level
    // tag lets it be subtracted back out. Two cycles, because getting that wrong makes the indent GROW by
    // the gutter every time, which one cycle would not show.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(0, 40)]   // an author indent on top of the gutter
    [InlineData(2, 20)]
    public void Rtf_ListItem_HasAHangingIndent_AndKeepsTheAuthorsOwn(int level, double indent)
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph
        {
            ListType = ListKind.Bullet, ListLevel = level, Indent = indent,
            Inlines = { new Run { Text = "항목" } },
        });

        string rtf = RtfDocumentFormatter.Write(doc);
        int gutter = 720 * (level + 1);
        Assert.Contains(@"\fi-360", rtf);                             // the marker hangs
        Assert.Contains($@"\li{(int)(indent * 15) + gutter}", rtf);    // text at the gutter (+ author indent)
        Assert.Contains($@"\tx{gutter}", rtf);                        // and the tab stops there, not at the default

        var cur = doc;
        for (int cycle = 1; cycle <= 2; cycle++)
        {
            cur = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(cur));
            var p = cur.Blocks.OfType<Paragraph>().First();
            Assert.Equal(ListKind.Bullet, p.ListType);
            Assert.Equal(level, p.ListLevel);   // RTF has no standard place for this; the tag carries it
            Assert.Equal(indent, p.Indent);     // the gutter came back out
            Assert.Equal("항목", Plain(p));
        }
    }

    // Three things a real Word/HWP paste showed missing, all in what the RTF says rather than in what the
    // model holds. Each is asserted on the WRITTEN bytes, because the consumer is what is being fixed —
    // a round trip through our own reader would pass on some of these even while Word saw nothing.
    [Fact]
    public void Rtf_TellsConsumers_TheFill_TheWidth_AndTheSpacing()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph { Background = Red, Inlines = { new Run { Text = "칠해짐" } } });
        doc.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "기본 간격" } } });
        doc.Blocks.Add(new TableBlock(1, 2) { ColumnWidths = { 120, 80 } });

        string rtf = RtfDocumentFormatter.Write(doc);

        // A paragraph fill reached no RTF consumer at all — nothing wrote it, while the HTML flavour
        // carried it correctly. \cbpat is the paragraph counterpart of the cell's \clcbpat.
        Assert.Matches(@"\\cbpat[1-9]", rtf);

        // Word stretched a pasted table to the full text column, because nothing said the width was
        // deliberate. \trautofit0 turns the fit-to-window default off; \trftsWidth3 says the width that
        // follows is absolute twips. 200px * 15 = 3000.
        Assert.Contains(@"\trautofit0", rtf);
        Assert.Contains(@"\trftsWidth3\trwWidth3000", rtf);

        // Saying nothing about spacing means "the reader's default" — Word's is single — while an unset
        // paragraph is drawn at the HWP default 160% here, so it is stated: 1.6 × 200 = \sl320 (Word's
        // multiple of the natural line ≈ HWP ratio ÷ 1.2). The tag next to it keeps OUR reader from turning
        // unset into an explicit 1.6, so the paragraph keeps following the default.
        Assert.Contains(@"\sl320\slmult1", rtf);
        Assert.Contains(@"{\*\arsl}", rtf);

        var back = RtfDocumentFormatter.Parse(rtf);
        var ps = back.Blocks.OfType<Paragraph>().ToList();
        Assert.Equal(Red, ps[0].Background);                 // and it comes back
        Assert.True(double.IsNaN(ps[1].LineSpacing));        // still unset, not 1.0
        Assert.True(double.IsNaN(ps[1].LineHeight));
    }

    // A list item is a paragraph, so it carries paragraph formatting — and HTML's reader read only the
    // line height off an `<li>`, dropping the fill, indent, alignment and spacing the WRITER had put
    // there. Found by the 1.1 NuGet consumer smoke test, which combined "is a list item" with "has a
    // fill"; the unit tests had checked those two separately and never together, and the fuzz could not
    // see it at all because the loss is IDEMPOTENT — cycle 2 loses exactly what cycle 1 lost.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Html_ListItem_KeepsItsParagraphFormatting(bool inCell)
    {
        var item = new Paragraph
        {
            ListType = ListKind.Bullet,
            Background = Red,
            Indent = 40,
            TextAlignment = TextAlignment.Center,
            LineSpacing = 2.0,
            Inlines = { new Run { Text = "item" } },
        };

        var doc = new FlowDocument();
        if (inCell)
        {
            var tb = new TableBlock(1, 1);
            tb.Cells[0][0].Blocks.Clear();
            tb.Cells[0][0].Blocks.Add(item);
            doc.Blocks.Add(tb);
        }
        else doc.Blocks.Add(item);

        var back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var p = inCell
            ? Assert.IsType<TableBlock>(back.Blocks.Single(b => b is TableBlock)).Cells[0][0].Blocks.OfType<Paragraph>().First()
            : back.Blocks.OfType<Paragraph>().First();

        Assert.Equal(ListKind.Bullet, p.ListType);
        Assert.Equal(Red, p.Background);
        Assert.Equal(40, p.Indent);
        Assert.Equal(TextAlignment.Center, p.TextAlignment);
        Assert.Equal(2.0, p.LineSpacing);
        Assert.Equal("item", Plain(p));
    }

    // A cell paragraph's own alignment / indent / line spacing, through RTF. The cell writer opened every
    // cell with `\pard\intbl\itapN\ql` — a HARDCODED left — and never wrote the paragraph's properties, so
    // a centred or indented paragraph inside a table exported as neither, while the identical paragraph at
    // the top level exported correctly. Reported from a Word and HWP paste ("문단 정렬이 들어오지 않음");
    // the attribute matrix had recorded the loss and mis-filed it as an RTF limitation, because comparing
    // RTF against RTF showed both directions equally lossy and hid that the top level was fine.
    [Fact]
    public void Rtf_CellParagraph_KeepsItsOwnAlignmentAndIndent()
    {
        var doc = new FlowDocument();
        var tb = new TableBlock(1, 2);
        tb.Cells[0][0].Blocks.Clear();
        tb.Cells[0][0].Blocks.Add(new Paragraph { TextAlignment = TextAlignment.Center, Inlines = { new Run { Text = "가운데" } } });
        tb.Cells[0][1].Blocks.Clear();
        tb.Cells[0][1].Blocks.Add(new Paragraph { TextAlignment = TextAlignment.Right, Indent = 40, LineSpacing = 2.0, Inlines = { new Run { Text = "오른쪽" } } });
        doc.Blocks.Add(tb);

        var back = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(doc));
        var t = Assert.IsType<TableBlock>(back.Blocks.Single(b => b is TableBlock));
        var a = t.Cells[0][0].Blocks.OfType<Paragraph>().First();
        var b2 = t.Cells[0][1].Blocks.OfType<Paragraph>().First();

        Assert.Equal(TextAlignment.Center, a.TextAlignment);
        Assert.Equal("가운데", Plain(a));          // and no stray delimiter space became content
        Assert.Equal(TextAlignment.Right, b2.TextAlignment);
        Assert.Equal(40, b2.Indent);
        Assert.Equal(2.0, b2.LineSpacing);
        Assert.Equal("오른쪽", Plain(b2));
    }

    // A list marker must not become part of the text. RTF has no list element, so the marker went out as
    // BARE TEXT + \tab — and came back as content: a bulleted item reopened as the plain text "•\t항목",
    // the list gone and the glyph now part of what the user typed. Saving as .rtf and reopening grew a
    // "•<tab>" prefix on every list item.
    //
    // No round-trip fuzz could see it, and the reason is the point: the result is PERFECTLY IDEMPOTENT.
    // Cycle 2 reads back exactly what cycle 1 wrote, because the marker is only emitted for a paragraph
    // that still has a ListType and this one no longer does. Three cycles here for the same reason — the
    // corruption to guard against is stable, not accumulating.
    [Theory]
    [InlineData(ListKind.Bullet, ListMarkerStyle.Default)]
    [InlineData(ListKind.Bullet, ListMarkerStyle.Square)]
    [InlineData(ListKind.Ordered, ListMarkerStyle.Default)]
    [InlineData(ListKind.Ordered, ListMarkerStyle.LowerRoman)]
    [InlineData(ListKind.Ordered, ListMarkerStyle.DecimalParen)]
    public void Rtf_ListMarker_IsStructure_NotText(ListKind kind, ListMarkerStyle marker)
    {
        FlowDocument doc = new();
        doc.Blocks.Add(new Paragraph { ListType = kind, ListMarker = marker, Inlines = { new Run { Text = "항목" } } });
        // The same shape inside a cell, which the writer emits through its own path.
        var tb = new TableBlock(1, 1);
        tb.Cells[0][0].Blocks.Clear();
        tb.Cells[0][0].Blocks.Add(new Paragraph { ListType = kind, ListMarker = marker, Inlines = { new Run { Text = "셀 항목" } } });
        doc.Blocks.Add(tb);

        // The marker must ALSO still be literal text in the output, or readers that do not implement RTF
        // lists show no marker at all. That is not hypothetical: an earlier version of this fix used the
        // standard {\pntext …}{\*\pn …} pair, and HWP — which skips both — lost every bullet and number
        // (seen in a real paste). The tag makes the text structure to US; it must stay text to everyone else.
        string rtfOnce = RtfDocumentFormatter.Write(doc);
        string glyph = ListMarkers.Text(kind, marker, 1);
        Assert.Contains(kind == ListKind.Bullet ? @"{\*\armkb" : @"{\*\armkn", rtfOnce);
        Assert.Contains(EscapedForRtf(glyph), rtfOnce);

        var cur = doc;
        for (int cycle = 1; cycle <= 3; cycle++)
        {
            cur = RtfDocumentFormatter.Parse(RtfDocumentFormatter.Write(cur));

            var top = cur.Blocks.OfType<Paragraph>().First(p => Plain(p).Contains("항목"));
            var cell = Assert.IsType<TableBlock>(cur.Blocks.Single(b => b is TableBlock)).Cells[0][0]
                          .Blocks.OfType<Paragraph>().First();

            foreach (var (p, want) in new[] { (top, "항목"), (cell, "셀 항목") })
            {
                // The text is the text: no glyph, no tab.
                Assert.Equal(want, Plain(p));
                // And the list is still a list, which is what the marker was standing in for.
                Assert.Equal(kind, p.ListType);
            }
            // An ordered list's number format rides along in the {\*\pn} definition. A bullet's specific
            // glyph does not: it lives only in the skipped fallback text, so it comes back as Default —
            // a real remaining loss, pinned here so it is not mistaken for a regression.
            if (kind == ListKind.Ordered)
                Assert.Equal(marker, top.ListMarker);
        }
    }

    // Paragraph spacing survives HTML, and only from this library's own marker. The context menu's margin
    // submenu sets all three values and the export carried none of them, so every HTML save reset a
    // paragraph's spacing to the defaults. Foreign CSS margins stay unread on purpose — reading them would
    // give every web paste that page's vertical rhythm.
    [Fact]
    public void Html_RoundTrips_ParagraphMargins_ButIgnoresForeignOnes()
    {
        var doc = new FlowDocument();
        doc.Blocks.Add(new Paragraph { MarginTop = 24, MarginBottom = 3, MarginRight = 30, Inlines = { new Run { Text = "spaced" } } });
        var tb = new TableBlock(1, 1);
        tb.Cells[0][0].Blocks.Clear();
        tb.Cells[0][0].Blocks.Add(new Paragraph { MarginTop = 7, MarginBottom = 2, MarginRight = 5, Inlines = { new Run { Text = "in a cell" } } });
        doc.Blocks.Add(tb);

        var back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var top = back.Blocks.OfType<Paragraph>().First();
        Assert.Equal(24, top.MarginTop);
        Assert.Equal(3, top.MarginBottom);
        Assert.Equal(30, top.MarginRight);
        var inCell = Assert.IsType<TableBlock>(back.Blocks.Single(b => b is TableBlock)).Cells[0][0].Blocks.OfType<Paragraph>().First();
        Assert.Equal(7, inCell.MarginTop);
        Assert.Equal(2, inCell.MarginBottom);
        Assert.Equal(5, inCell.MarginRight);

        // A page's own margins are not this document's.
        var foreign = HtmlDocumentFormatter.ParseHtml("<p style=\"margin-top:80px;margin-bottom:80px;margin-right:80px\">web</p>");
        var fp = foreign.Blocks.OfType<Paragraph>().First();
        Assert.Equal(0, fp.MarginTop);
        Assert.Equal(0, fp.MarginBottom); // a paragraph's default (0, as in HWP), untouched
        Assert.Equal(0, fp.MarginRight);
    }

    // Two paragraphs in a cell stay two. They were joined with <br>, which the reader has never read as a
    // paragraph boundary — it comes back as a newline inside ONE paragraph — so every HTML cycle collapsed
    // a multi-paragraph cell. The round-trip fuzz could not see it: once collapsed it stays collapsed, so
    // cycle 2 matches cycle 1 and the loss is perfectly idempotent.
    [Fact]
    public void Html_RoundTrips_TwoParagraphsInACell_AsTwo()
    {
        var doc = new FlowDocument();
        var tb = new TableBlock(1, 1);
        var cell = tb.Cells[0][0];
        cell.Blocks.Clear();
        cell.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "first" } } });
        cell.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "second" } } });
        doc.Blocks.Add(tb);

        var back = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var cellBack = Assert.IsType<TableBlock>(back.Blocks.Single(b => b is TableBlock)).Cells[0][0];
        var ps = cellBack.Blocks.OfType<Paragraph>().ToList();
        Assert.Equal(2, ps.Count);
        Assert.Equal("first", Plain(ps[0]));
        Assert.Equal("second", Plain(ps[1]));
        // A soft break inside ONE cell paragraph is still a newline, not a split — the two must not be
        // confused now that <br> no longer separates paragraphs here.
        Assert.DoesNotContain('\n', Plain(ps[0]));
    }

    // A nested block table inside a cell must not leave a space glued to the text after it. This is a
    // GUARD, not proof of a fix: it passes with or without EmitTable honouring `tight`, because the
    // reader ignores that whitespace while no paragraph is pending. It pins the property the writer's
    // cell handling now depends on.
    [Fact]
    public void Html_NestedTableInACell_DoesNotGrowASpaceAfterIt()
    {
        var doc = new FlowDocument();
        var outer = new TableBlock(1, 1);
        var cell = outer.Cells[0][0];
        cell.Blocks.Clear();
        var inner = new TableBlock(1, 1);
        ((Run)inner.Cells[0][0].Para.Inlines[0]).Text = "inner";
        cell.Blocks.Add(inner);
        cell.Blocks.Add(new Paragraph { Inlines = { new Run { Text = "after" } } });
        doc.Blocks.Add(outer);

        // Two cycles: this is the accumulating class, so one cycle is not the test.
        var once = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var twice = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(once));
        foreach (var d in new[] { once, twice })
        {
            var c = Assert.IsType<TableBlock>(d.Blocks.Single(b => b is TableBlock)).Cells[0][0];
            var text = string.Concat(c.Blocks.OfType<Paragraph>().Select(Plain));
            Assert.Equal("after", text);
        }
    }

    // A paragraph that holds a PICTURE keeps its own formatting on import. The walker's
    // "recurse into anything containing block-or-media" branch ran before the one that reads a
    // paragraph element's style, so an <img> anywhere in the paragraph turned <p style="…"> into a mere
    // container and every paragraph-level value was dropped — a captioned picture lost its centring on
    // every HTML load, at the top level as much as in a cell.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Html_ParagraphHoldingAnImage_KeepsItsOwnFormatting(bool inCell)
    {
        // 20x20 is below the icon threshold, so it lands as an inline image on a text line.
        const string img = "<img src=\"data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAFElEQVR4nGP8//8/AzJgYkAD5AsAAP//A+8DTgn2rL0AAAAASUVORK5CYII=\" width=\"20\" height=\"20\"/>";
        const string para = "<p style=\"text-align:center;margin-left:40px;line-height:200%;\">caption" + img + "</p>";
        string html = inCell ? $"<table><tr><td>{para}</td></tr></table>" : para;

        var doc = HtmlDocumentFormatter.ParseHtml(html);
        var p = inCell
            ? Assert.IsType<TableBlock>(doc.Blocks.Single(b => b is TableBlock)).Cells[0][0].Blocks.OfType<Paragraph>().First()
            : doc.Blocks.OfType<Paragraph>().First();

        Assert.Equal(TextAlignment.Center, p.TextAlignment);
        Assert.Equal(40, p.Indent);
        Assert.Equal(2.0, p.LineSpacing);
        Assert.Contains(p.Inlines, i => i is InlineImage); // the picture is still there
        Assert.Contains("caption", string.Concat(p.Inlines.OfType<Run>().Select(r => r.Text)));
    }

    // The narrowing that keeps the fix from changing foreign HTML: a <div> that wraps real block
    // children is still walked as a container, and its styling does NOT descend onto them. Only an
    // element whose sole block-or-media content is media counts as "a paragraph holding a picture".
    [Fact]
    public void Html_ContainerWrappingBlocks_DoesNotPushItsStyleOntoThem()
    {
        var doc = HtmlDocumentFormatter.ParseHtml(
            "<div style=\"text-align:center;margin-left:60px\"><p>a</p><p>b</p></div>");
        var ps = doc.Blocks.OfType<Paragraph>().ToList();
        Assert.Equal(2, ps.Count);
        Assert.All(ps, p => Assert.Equal(TextAlignment.Left, p.TextAlignment));
        Assert.All(ps, p => Assert.Equal(0, p.Indent));
    }

    // A paragraph fill inside a table cell, through the two NATIVE save formats — which have to be
    // lossless. The legacy one-paragraph cell encoding shares a single Background field between the
    // cell's fill and the paragraph's, and the cell's assignment came last: with no cell fill the
    // paragraph's was overwritten with null and gone. Both cases are pinned, because the second (fills
    // on both) is the one that still reads as "the cell kept its colour" while the paragraph's is lost.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativeFormats_KeepAParagraphFillInsideACell(bool cellFilledToo)
    {
        var cellFill = new Color { A = 255, R = 0, G = 0, B = 255 };
        FlowDocument Build()
        {
            var doc = new FlowDocument();
            var tb = new TableBlock(1, 1);
            var cell = tb.Cells[0][0];
            cell.Blocks.Clear();
            cell.Blocks.Add(new Paragraph { Background = Red, Inlines = { new Run { Text = "filled" } } });
            if (cellFilledToo) cell.Background = cellFill;
            doc.Blocks.Add(tb);
            return doc;
        }

        static Paragraph FirstCellParagraph(FlowDocument d)
            => Assert.IsType<Paragraph>(Assert.IsType<TableBlock>(d.Blocks[0]).Cells[0][0].Blocks[0]);

        var viaJson = DocumentSerializer.Deserialize(DocumentSerializer.Serialize(Build()));
        Assert.Equal(Red, FirstCellParagraph(viaJson).Background);

        using var ms = new MemoryStream();
        DocumentPackage.Save(Build(), ms);
        ms.Position = 0;
        var viaFlow = DocumentPackage.Load(ms);
        Assert.Equal(Red, FirstCellParagraph(viaFlow).Background);

        // The cell's own fill still round-trips — the two are separate values, not one.
        var cellAfter = Assert.IsType<TableBlock>(viaFlow.Blocks[0]).Cells[0][0];
        Assert.Equal(cellFilledToo ? cellFill : (Color?)null, cellAfter.Background);
    }
    // Two adjacent items at the same level and of the same kind but with DIFFERENT number shapes ("a." then
    // "1.") went out inside ONE <ol style="list-style-type:lower-alpha">: the writer reopened a list only when
    // the level or the kind changed, so the second item's own shape was never written and it came back as the
    // first one's. A blank paragraph between them hid it on the first trip (two lists), and the round trip
    // dropped that blank, so the second trip changed the shape — fuzz seed 13779 at 20000 seeds, 2026-12-17.
    // The same writer serves table cells, so both are checked.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Html_AdjacentListItemsWithDifferentMarkers_KeepEachMarker(bool inCell)
    {
        var doc = new FlowDocument();
        var blocks = doc.Blocks;
        if (inCell)
        {
            var tb = new TableBlock(1, 1);
            doc.Blocks.Add(tb);
            blocks = tb.Cells[0][0].Blocks;
            blocks.Clear();
        }
        Paragraph Item(string text, ListMarkerStyle marker)
        {
            var p = new Paragraph { ListType = ListKind.Ordered, ListLevel = 1, ListMarker = marker, Inlines = { new Run { Text = text } } };
            return p;
        }
        blocks.Add(Item("a", ListMarkerStyle.LowerAlpha));
        blocks.Add(Item("b", ListMarkerStyle.Default));
        blocks.Add(Item("c", ListMarkerStyle.LowerRoman));

        static System.Collections.Generic.List<ListMarkerStyle> Markers(FlowDocument d) =>
            d.Blocks.OfType<Paragraph>()
             .Concat(d.Blocks.OfType<TableBlock>().SelectMany(t => t.LogicalCells()).SelectMany(x => x.cell.Blocks.OfType<Paragraph>()))
             .Where(p => p.IsListItem).Select(p => p.ListMarker).ToList();

        var once = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(doc));
        var twice = HtmlDocumentFormatter.ParseHtml(HtmlDocumentFormatter.ToHtml(once));
        var expected = new System.Collections.Generic.List<ListMarkerStyle> { ListMarkerStyle.LowerAlpha, ListMarkerStyle.Default, ListMarkerStyle.LowerRoman };
        Assert.Equal(expected, Markers(once));
        Assert.Equal(expected, Markers(twice));
    }
}
