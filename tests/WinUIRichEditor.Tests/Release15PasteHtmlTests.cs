using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Windows.ApplicationModel.DataTransfer;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using WinUIRichEditor.Formatters;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>What a paste reads from the HTML on the clipboard. It went through <c>HtmlFormatHelper.GetStaticFragment</c>, which
/// cleans what it returns: a picture written into the page (<c>data:</c>) lost its address, text the page hides lost the
/// <c>hidden</c> that says so, and a percent-encoded path came out garbled.</summary>
[Collection(UiTests.Collection)]
public class Release15PasteHtmlTests
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAFElEQVR4nGP8//8/AzJgYkAD5AsAAP//A+8DTgn2rL0AAAAASUVORK5CYII=";
    private const string Data = "data:image/png;base64," + Png;

    // The clipboard is shared with other programs: tried again until it was this page that was pasted.
    private static (string text, List<object> pictures, int faults) Paste(string html, string? rtf = null, Action<RichEditor>? set = null)
    {
        for (int attempt = 0; ; attempt++)
        {
            string text = ""; var pictures = new List<object>(); int faults = 0;
            UiThread.RunAsync(async () =>
            {
                void Count(object? sender, RichEditorFaultEventArgs e) => faults++;
                var doc = new FlowDocument(); doc.Blocks.Add(new Paragraph());
                var ed = new RichEditor { Document = doc };
                set?.Invoke(ed);
                var dp = new DataPackage();
                dp.SetHtmlFormat(HtmlFormatHelper.CreateHtmlFormat(html));
                if (rtf != null) dp.SetRtf(rtf);
                dp.SetText("the text beside it");
                RichEditorDiagnostics.Fault += Count;
                try
                {
                    Clipboard.SetContent(dp);
                    await ed.PasteAsync();
                }
                catch (Exception) when (attempt < 5) { return; }
                finally { RichEditorDiagnostics.Fault -= Count; }
                text = ed.GetPlainText().Replace("\uFFFC", "");
                foreach (var b in ed.Document!.Blocks)
                    if (b is ImageBlock) pictures.Add(b);
                    else if (b is Paragraph p) pictures.AddRange(p.Inlines.OfType<InlineImage>());
            });
            if (attempt >= 5 || (text.Length > 0 && !text.Contains("beside"))) return (text, pictures, faults);
        }
    }

    // CF_HTML around `html`, whose copied part is between [ and ]. Places are counted in bytes, or in letters as some
    // programs do; the two comments are there or not.
    private static string Clip(string html, bool comments = true, bool letters = false)
    {
        int a = html.IndexOf('['), b = html.LastIndexOf(']');
        string before = html[..a] + (comments ? "<!--StartFragment-->" : ""), part = html[(a + 1)..b], after = (comments ? "<!--EndFragment-->" : "") + html[(b + 1)..];
        int Size(string s) => letters ? s.Length : System.Text.Encoding.UTF8.GetByteCount(s);
        const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\nSourceURL:https://example.com/\r\n";
        int top = string.Format(header, 0, 0, 0, 0).Length, from = top + Size(before), to = from + Size(part);
        return string.Format(header, top, to + Size(after), from, to) + before + part + after;
    }

    [Theory]
    [InlineData("<html><body>[<p>one</p>]</body></html>", true, false)]
    [InlineData("<html><body>[<p>one</p>]</body></html>", false, false)]
    [InlineData("<html><body>가나 😀 é[<p>한글 😀 é</p>]다</body></html>", true, false)]
    [InlineData("<html><body>가나 😀 é[<p>한글 😀 é</p>]다</body></html>", false, false)]
    [InlineData("<html><body>가나다라마바사[<p>한글</p>]다</body></html>", true, true)] // letters counted for bytes: the comments say it
    [InlineData("<body>[<p>a</p><!--StartFragment--><p>b</p><!--EndFragment--><p>c</p>]</body>", true, false)] // the page's own
    [InlineData("<body>[<p>a</p><!--StartFragment--><p>b</p><!--EndFragment--><p>c</p>]</body>", false, false)]
    [InlineData("<table><col width=72>[ <tr><td>a</td></tr>]</table>", true, false)]
    [InlineData("<body>[]</body>", true, false)]
    public void TheCopiedPart_IsFound(string html, bool comments, bool letters)
        => Assert.Equal(html[(html.IndexOf('[') + 1)..html.LastIndexOf(']')], RichEditor.ExtractHtmlFragment(Clip(html, comments, letters)));

    [Theory]
    [InlineData("<p>no header</p>", "<p>no header</p>")]
    [InlineData("a<!--StartFragment--><p>x</p><!--EndFragment-->b", "<p>x</p>")]
    [InlineData("Version:0.9\r\nStartFragment:-1\r\nEndFragment:-1\r\n<p>x</p>", "<p>x</p>")]
    [InlineData("Version:0.9\r\nStartFragment:0000000005\r\nEndFragment:0000099999\r\n<p>x</p>", "<p>x</p>")]
    [InlineData("Version:0.9\r\nStartFragment:99999999999999999999\r\nEndFragment:x\r\n<p>x</p>", "<p>x</p>")]
    [InlineData("Version:0.9\r\n<p>x</p><!--EndFragment-->", "<p>x</p><!--EndFragment-->")]
    [InlineData("Version:0.9\r\n<!--StartFragment--><p>a</p><!--StartFragment--><p>b</p><!--EndFragment--><p>c</p><!--EndFragment-->", "<p>a</p><!--StartFragment--><p>b</p><!--EndFragment--><p>c</p>")]
    [InlineData("Version:0.9\r\nStartHTML:-1\r\n", "")]
    [InlineData("Version:0.9\r\n<p>x</p>\0\0", "<p>x</p>")]
    [InlineData("", "")]
    public void ADamagedHeader_LosesNothing(string raw, string part) => Assert.Equal(part, RichEditor.ExtractHtmlFragment(raw));

    [Fact]
    public void APictureWrittenIntoThePage_IsPasted()
    {
        var (text, pictures, faults) = Paste($"<p>one<img src=\"{Data}\" width=\"16\" height=\"16\">two</p><p><img src='{Data}' width=200 height=100 alt=big></p><p>three</p>");
        Assert.Contains("onetwo", text);
        Assert.Contains("three", text);
        Assert.Equal(2, pictures.Count);
        var small = Assert.IsType<InlineImage>(pictures[0]);
        Assert.Equal((16, 16), (small.Width, small.Height));
        var big = Assert.IsType<ImageBlock>(pictures[1]);
        Assert.Equal((200, 100, "big"), (big.Width, big.Height, big.AltText));
        Assert.Equal(Convert.FromBase64String(Png), big.RawBytes);
        Assert.Equal(0, faults);
    }

    // A "<tr" that is no row, in a page with no table: the whole page was put in a table for it, and read as nothing.
    [Theory]
    [InlineData("<p>one</p><!-- <tr><td> --><p>two</p>")]
    [InlineData("<!-- <tr> -->one <b>two</b>")]
    [InlineData("<p>one</p><script>var row = '<tr>';</script><p>two</p>")]
    [InlineData("<p>one</p><style>/* <tr> */</style><p>two</p>")]
    [InlineData("<p title=\"<tr>\">one</p><p>two</p>")]
    public void APageThatOnlyMentionsARow_IsRead(string html) => UiThread.Run(() =>
    {
        var doc = HtmlDocumentFormatter.ParseHtml(html);
        Assert.Equal("one two", string.Join(' ', doc.Blocks.Cast<Paragraph>().Select(p => string.Concat(p.Inlines.Cast<Run>().Select(r => r.Text)))));
    });

    // Excel's rows come without their table, and get one; what is written beside them stays.
    [Theory]
    [InlineData("<col width=72><tr><td>a</td><td>b</td></tr>\r\n <tr><td>c</td><td>d</td></tr>", "a,b;c,d")]
    [InlineData("<!--[if gte mso 9]><xml><table></xml><![endif]--><tr><td>a</td><td>b</td></tr><![if supportMisalignedColumns]><tr><td>c</td><td>d</td></tr><![endif]>", "a,b;c,d")]
    [InlineData("<thead><tr><th>a</th></tr></thead><tbody><tr><td>b</td></tr><tr><td>c</td></tr></tbody>", "a;b;c")]
    [InlineData("<p>one</p><tr><td>a</td></tr><p>two</p>", "one|a|two")]
    [InlineData("<tr><td>a</td></tr><tr></tr><tr><td>b</td></tr><tr>one</tr>", "a;;b|one")]
    [InlineData("<div>one<tr><td>a</td></tr>two</div><tr><td>b</td></tr>", "one|a|two|b")]
    [InlineData("<tr><td>a</td></tr><tr><script>x</script><style>y</style></tr><tr><td>b</td></tr>", "a;;b")] // no text: a row like the others
    [InlineData("<tr><title>x</title></tr><tr><td>a</td></tr>", "a")] // text that is not read, and no row for it
    [InlineData("<tr><td>a</td></tr><tr><b><i>x</i></b></tr><tr><td>b</td></tr>", "a|x|b")]
    public void RowsWithoutTheirTable_GetOne(string html, string expected) => UiThread.Run(() =>
    {
        static string Words(Paragraph p) => string.Concat(p.Inlines.Cast<Run>().Select(r => r.Text));
        var doc = HtmlDocumentFormatter.ParseHtml(html);
        Assert.Equal(expected, string.Join('|', doc.Blocks.Select(b => b is TableBlock t
            ? string.Join(';', t.Cells.Select(row => string.Join(',', row.Select(c => string.Concat(c.Blocks.Cast<Paragraph>().Select(Words))))))
            : Words((Paragraph)b)).Where(s => s.Length > 0)));
    });

    // Rows in rows: all the text inside was read again for each of them, 12 seconds for a paste of half this size.
    [Fact]
    public void LongTextAfterRowsInRows_IsReadOnce()
    {
        string html = string.Concat(Enumerable.Repeat("<tr><div><tr><td>a</td></tr>", 480)) + new string('x', 24_000_000);
        var (doc, took) = UiThread.Run(() =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            return (HtmlDocumentFormatter.ParseHtml(html), clock.Elapsed);
        });
        Assert.True(took < TimeSpan.FromSeconds(12), $"took {took}"); // 0.6 now
        Assert.Equal(24_000_000, doc!.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines).OfType<Run>().Sum(r => r.Text!.Count(c => c == 'x')));
    }

    // As Hangul writes it. The box that edits it holds one line and would cut the rest off.
    [Fact]
    public void AnAltTextOfSeveralLines_BecomesOne()
        => Assert.Equal("a picture its name: x.bmp", Assert.IsType<InlineImage>(Assert.Single(
            Paste($"<p>one<img src=\"{Data}\" width=16 height=16 alt=\"a picture\r\nits name: x.bmp\r\n\">two</p>").pictures)).AltText);

    [Fact]
    public void WithPicturesOff_ItIsLeftOut()
    {
        var (text, pictures, _) = Paste($"<p>one<img src=\"{Data}\" width=\"16\" height=\"16\">two</p>", set: ed => ed.AllowImages = false);
        Assert.Contains("onetwo", text);
        Assert.Empty(pictures);
    }

    // Word and Hangul put pictures in the RTF that nothing here decodes: the HTML beside it is taken for them.
    [Fact]
    public void BesideAnRtfWhosePictureCannotBeRead_ItIsFound()
    {
        var (_, pictures, _) = Paste($"<p>one<img src=\"{Data}\" width=\"16\" height=\"16\">two</p>",
            @"{\rtf1\ansi\pard one{\pict\wmetafile8\picw10\pich10\picwgoal100\pichgoal100 0100}two\par}");
        Assert.Single(pictures);
    }

    [Fact]
    public void TextThePageHides_IsNotPasted()
        => Assert.DoesNotContain("secret", Paste("<p>a<span hidden>secret</span>b</p><p hidden>secret</p>").text);

    [Fact]
    public void APictureOfTheCopyItself_IsFound_WhenItsPathIsWrittenInPercents()
    {
        string dir = Path.Combine(Path.GetTempPath(), "WinUIRichEditor.Tests"); Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "그림 1.png"); File.WriteAllBytes(path, Convert.FromBase64String(Png));
        try
        {
            string address = new Uri(path).AbsoluteUri;
            Assert.Contains("%", address);
            Assert.Single(Paste($"<p>one<img src=\"{address}\" width=\"16\" height=\"16\">two</p>").pictures);
        }
        finally { File.Delete(path); }
    }

    // A picture nothing here draws is left out without a word to the host: pages are full of these.
    [Theory]
    [InlineData("data:image/svg+xml;utf8,<svg xmlns='http://www.w3.org/2000/svg'/>")]
    [InlineData("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg'/%3E")]
    [InlineData("data:image/svg+xml;base64,PHN2ZyB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciLz4=")]
    public void ADrawingInThePage_IsLeftOut_AndIsNoFault(string source)
    {
        var (text, pictures, faults) = Paste($"<p>one<img src=\"{source}\" width=\"16\" height=\"16\">two</p>");
        Assert.Contains("onetwo", text);
        Assert.Empty(pictures);
        Assert.Equal(0, faults);
    }
}
