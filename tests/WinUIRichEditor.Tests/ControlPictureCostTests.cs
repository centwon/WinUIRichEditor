using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.Graphics.Canvas;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>What a picture may cost: how large a source is tried, how large a bitmap is made of it, and how long a printed
/// one stays (2026-12-25).</summary>
[Collection(UiTests.Collection)]
public class ControlPictureCostTests
{
    private const BindingFlags NP = BindingFlags.NonPublic | BindingFlags.Instance;

    private static readonly Lazy<RichEditor> Shared = new(() =>
    {
        var ed = UiThread.Run(() => new RichEditor { Document = new FlowDocument(), PageSize = RichEditorPageSize.A4 });
        UiThread.Host(ed);
        return ed;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static ImageCache Cache(RichEditor ed) => (ImageCache)typeof(RichEditor).GetField("_images", NP)!.GetValue(ed)!;
    private static byte[] Bmp(int w, int h, byte r, byte g, byte b) => ControlImageDecodeTests.SolidBmp(w, h, r, g, b);
    private static uint Px(CanvasBitmap b) => b.SizeInPixels.Width;

    // A black JPEG with every coefficient zero: a real file of any size that takes a bit or two for each 8 x 8 block.
    private static byte[] Jpeg(int w, int h, bool progressive, bool oneScan = true)
    {
        using var o = new MemoryStream();
        void B(params int[] v) { foreach (int x in v) o.WriteByte((byte)x); }
        B(0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 0xFF, 0xDA); // an application segment whose content looks like a scan
        B(0xFF, 0xDB, 0, 67, 0); for (int i = 0; i < 64; i++) B(1);
        B(0xFF, progressive ? 0xC2 : 0xC0, 0, 17, 8, h >> 8, h, w >> 8, w, 3, 1, 0x11, 0, 2, 0x11, 0, 3, 0x11, 0);
        foreach (int table in new[] { 0x00, 0x10 }) { B(0xFF, 0xC4, 0, 20, table, 1); for (int i = 0; i < 16; i++) B(0); }
        if (oneScan) B(0xFF, 0xDA, 0, 12, 3, 1, 0, 2, 0, 3, 0, 0, progressive ? 0 : 63, 0);
        else B(0xFF, 0xDA, 0, 8, 1, 1, 0, 0, progressive ? 0 : 63, 0);
        long blocks = (long)((w + 7) / 8) * ((h + 7) / 8) * (oneScan ? 3 : 1);
        o.Write(new byte[(blocks * (progressive ? 1 : 2) + 7) / 8]);
        B(0xFF, 0xD9);
        return o.ToArray();
    }

    private static byte[] PngHeader(int interlace)
    {
        var b = new byte[40];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52 }.CopyTo(b, 0);
        b[28] = (byte)interlace;
        return b;
    }

    // 1.5 MB that would have taken 1.5 GB: 6 bytes for every pixel, whatever size it is drawn at.
    [Fact]
    public void AProgressiveJpegOfAQuarterOfAGigapixel_IsNotUnpacked()
    {
        var bytes = Jpeg(16000, 16000, progressive: true);
        Assert.True(bytes.Length < 2_000_000, $"{bytes.Length}");
        using var me = System.Diagnostics.Process.GetCurrentProcess();
        long before = me.PeakPagedMemorySize64;
        Assert.Null(ImageDecoder.Decode(bytes, 100, 100));
        me.Refresh();
        Assert.InRange(me.PeakPagedMemorySize64 - before, 0, 300L << 20);
    }

    [Fact]
    public void AnOrdinaryPicture_IsStillDecoded_WhateverItsKind()
    {
        foreach (var bytes in new[] { Jpeg(1600, 1200, true), Jpeg(1600, 1200, false) })
        {
            var d = ImageDecoder.Decode(bytes, 100, 75)!.Value;
            Assert.Equal((100, 75, 1600, 1200), (d.Width, d.Height, d.NaturalWidth, d.NaturalHeight));
        }
    }

    [Fact]
    public void WhatHasToBeUnpackedWhole_HasTheLowerLimit()
    {
        Assert.True(ImageDecoder.ComesRowByRow(Jpeg(16, 16, false)));
        Assert.False(ImageDecoder.ComesRowByRow(Jpeg(16, 16, true)));
        Assert.False(ImageDecoder.ComesRowByRow(Jpeg(16, 16, false, oneScan: false))); // a scan for each colour: held until the last one
        Assert.True(ImageDecoder.ComesRowByRow(PngHeader(0)));
        Assert.False(ImageDecoder.ComesRowByRow(PngHeader(1)));
        Assert.False(ImageDecoder.ComesRowByRow(Bmp(2, 2, 1, 2, 3)));
        Assert.False(ImageDecoder.ComesRowByRow([0xFF, 0xD8, 0xFF, 0xC0]));  // cut off
        Assert.False(ImageDecoder.ComesRowByRow([0xFF, 0xD8, 0xFF, 0xE0, 0, 0, 0xFF, 0xDA, 0, 0])); // a length of nothing

        Assert.False(ImageDecoder.TooLarge(PngHeader(1), 10_000, 10_000));
        Assert.True(ImageDecoder.TooLarge(PngHeader(1), 10_001, 10_000));
        Assert.False(ImageDecoder.TooLarge(PngHeader(0), 20_000, 20_000)); // a phone's 200 megapixels, and twice that
        Assert.True(ImageDecoder.TooLarge(PngHeader(0), uint.MaxValue, uint.MaxValue));
    }

    // The largest bitmap was 16,384 x 16,384: 1 GB, and as much again on its way there.
    [Fact]
    public void NoBitmapIsLargerThan256Megabytes()
    {
        var (w, h) = ImageDecoder.CoverBox(20_000, 20_000, int.MaxValue, int.MaxValue);
        Assert.Equal((8192, 8192), (w, h));
        Assert.Equal((410, 16384), ImageDecoder.CoverBox(1000, 40_000, int.MaxValue, int.MaxValue)); // Control: the side's own limit
        Assert.Equal((8000, 6000), ImageDecoder.CoverBox(8000, 6000, int.MaxValue, int.MaxValue));

        // The largest there is to get: seen as too small, it would be decoded again by every draw.
        var full = typeof(ImageCache).GetMethod("NoMoreToGet", BindingFlags.NonPublic | BindingFlags.Static)!;
        bool NoMore(int dw, int dh, int nw, int nh) => (bool)full.Invoke(null, [(Array.Empty<byte>(), dw, dh, nw, nh)])!;
        Assert.True(NoMore(8192, 8192, 20_000, 20_000));
        Assert.True(NoMore(410, 16384, 1000, 40_000));
        Assert.True(NoMore(640, 480, 640, 480));
        Assert.False(NoMore(320, 240, 640, 480));
    }

    // ---- printing -----------------------------------------------------------------------------------------

    [Fact]
    public void BetweenPages_ThePrintedPicturesUsedLongestAgo_AreLetGo() => UiThread.Run(() =>
    {
        var cache = new ImageCache();
        byte[] a = Bmp(100, 100, 1, 0, 0), b = Bmp(100, 100, 2, 0, 0), c = Bmp(100, 100, 3, 0, 0); // 40,000 bytes each, decoded
        var first = cache.GetForPrint(a, a, null, 100, 100)!;
        var second = cache.GetForPrint(b, b, null, 100, 100)!;
        cache.GetForPrint(c, c, null, 100, 100);
        Assert.Same(first, cache.GetForPrint(a, a, null, 100, 100)); // on the last page too

        cache.TrimPrint(120_000);
        Assert.Equal(3, cache.PrintCount); // Control: within the budget
        cache.TrimPrint(80_000);
        Assert.Equal(2, cache.PrintCount);
        Assert.Throws<ObjectDisposedException>(() => Px(second));
        Assert.Equal(100u, Px(first));

        Assert.Equal(100u, Px(cache.GetForPrint(b, b, null, 100, 100)!)); // wanted again: decoded again
        cache.TrimPrint(0);
        Assert.Equal(0, cache.PrintCount);
        cache.EndPrint();
    });

    // One picture on each page, the same logo before each of them, and a buffer that a large picture leaves longer than the next one needs.
    [Fact]
    public void EveryPageOfAPrint_HasItsPictures_WithLittleKeptBetweenThem()
    {
        var ed = Shared.Value;
        UiThread.Run(() =>
        {
            var doc = new FlowDocument();
            var logo = Bmp(64, 32, 0, 0, 255);
            (byte r, byte g)[] colours = [(255, 0), (0, 255), (255, 0), (0, 255), (255, 0)];
            for (int i = 0; i < colours.Length; i++)
            {
                doc.Blocks.Add(Picture(logo, 64, 32));
                int w = 1500 - i * 230; // each one smaller than the one before
                doc.Blocks.Add(Picture(Bmp(w, w + i, colours[i].r, colours[i].g, 0), 400, 860));
            }
            ed.Document = doc;
            var cache = Cache(ed);
            long keep = ed.PrintKeepBytes;
            int most = 0, logos = 0;
            try
            {
                ed.PrintKeepBytes = 100_000;
                ed.WithPrintPages((count, draw) =>
                {
                    Assert.Equal(colours.Length, count);
                    for (int i = 0; i < count; i++)
                    {
                        using var rt = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 800, 1130, 96);
                        using (var ds = rt.CreateDrawingSession()) { ds.Clear(Microsoft.UI.Colors.White); draw(ds, i); }
                        var px = rt.GetPixelBytes();
                        int red = 0, green = 0, blue = 0;
                        for (int o = 0; o < px.Length; o += 4)
                        {
                            if (px[o + 2] > 200 && px[o + 1] < 60 && px[o] < 60) red++;
                            if (px[o + 1] > 200 && px[o + 2] < 60 && px[o] < 60) green++;
                            if (px[o] > 200 && px[o + 1] < 60 && px[o + 2] < 60) blue++;
                        }
                        logos += blue;
                        Assert.InRange(colours[i].r > 0 ? red : green, 340_000, 346_000);
                        Assert.Equal(0, colours[i].r > 0 ? green : red);
                        most = Math.Max(most, cache.PrintCount);
                    }
                });
                Assert.InRange(logos, 5 * 1900, 5 * 2100);
                Assert.InRange(most, 1, 3); // this page's two and the logo from before, not the ten of the document
                Assert.Equal(0, cache.PrintCount);
            }
            finally { ed.PrintKeepBytes = keep; ed.Document = new FlowDocument(); }
        });

        static ImageBlock Picture(byte[] bytes, double w, double h)
        {
            var img = new ImageBlock { Width = w, Height = h };
            img.SetImageData(bytes, "image/bmp");
            return img;
        }
    }
}
