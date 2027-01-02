using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas;
using Microsoft.UI;
using Windows.Storage.Streams;
using WinUIRichEditor.Controls;
using WinUIRichEditor.Documents;
using Xunit;

namespace WinUIRichEditor.Tests;

/// <summary>A camera held upright writes the picture lying and says how to turn it (EXIF). Nothing here read that, so a
/// phone's upright photos went in on their side, where a browser, Word and Hangul show them upright.</summary>
[Collection(UiTests.Collection)]
public class PhotoOrientationTests
{
    // 400 x 300 upright, or 300 x 400: red with a blue corner at the top left once it is turned as `orientation` says.
    private static async Task<byte[]> Photo(int orientation, byte[]? alsoInIt = null)
    {
        // The corner of the stored picture that ends at the top left.
        var (right, bottom) = orientation switch { 2 => (true, false), 3 => (true, true), 4 => (false, true), 6 => (false, true), 7 => (true, true), 8 => (true, false), _ => (false, false) };
        using var bmp = new CanvasRenderTarget(CanvasDevice.GetSharedDevice(), 400, 300, 96);
        using (var ds = bmp.CreateDrawingSession())
        {
            ds.Clear(Colors.Red);
            ds.FillRectangle(right ? 300 : 0, bottom ? 225 : 0, 100, 75, Colors.Blue);
        }
        using var file = new InMemoryRandomAccessStream();
        await bmp.SaveAsync(file, CanvasBitmapFileFormat.Jpeg);
        byte[] jpeg = new byte[file.Size];
        await file.GetInputStreamAt(0).ReadAsync(jpeg.AsBuffer(), (uint)jpeg.Length, InputStreamOptions.None);
        byte[] exif = { 0xFF, 0xE1, 0, 34, (byte)'E', (byte)'x', (byte)'i', (byte)'f', 0, 0, (byte)'M', (byte)'M', 0, 42, 0, 0, 0, 8,
            0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, (byte)orientation, 0, 0, 0, 0, 0, 0 };
        return jpeg.Take(2).Concat(exif).Concat(alsoInIt ?? Array.Empty<byte>()).Concat(jpeg.Skip(2)).ToArray();
    }

    private static void IsUpright(byte[]? bytes, int orientation)
    {
        // As the editor shows them. (CanvasBitmap.LoadAsync would turn a lying one by itself.)
        var bmp = ImageDecoder.Decode(bytes!, int.MaxValue, int.MaxValue)!.Value;
        int w = bmp.Width, h = bmp.Height;
        Assert.Equal(orientation >= 5 ? (300, 400) : (400, 300), (w, h));
        var px = bmp.Pixels;
        bool Blue(int x, int y) => px[(y * w + x) * 4] > 200 && px[(y * w + x) * 4 + 2] < 50;
        bool Red(int x, int y) => px[(y * w + x) * 4] < 50 && px[(y * w + x) * 4 + 2] > 200;
        Assert.True(Blue(30, 30) && Red(w - 30, 30) && Red(30, h - 30) && Red(w - 30, h - 30), $"orientation {orientation} is not upright");
        // The corner keeps its shape: 100 x 75 as it was stored.
        var (cw, ch) = orientation >= 5 ? (75, 100) : (100, 75);
        Assert.True(Blue(cw - 8, ch - 8) && Red(cw + 8, 30) && Red(30, ch + 8), $"orientation {orientation}: the corner is not {cw} x {ch}");
    }

    private static RichEditor Editor() => new() { Document = new FlowDocument() };
    private static ImageBlock Block(RichEditor ed) => Assert.Single(ed.Document!.Blocks.OfType<ImageBlock>());

    private static ImageBlock FromHtml(byte[] photo, string size)
    {
        var ed = Editor();
        ed.LoadHtml($"<p>a</p><img {size} src=\"data:image/jpeg;base64,{Convert.ToBase64String(photo)}\">");
        return Block(ed);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void APhotoGoesInUpright(int orientation) => UiThread.RunAsync(async () =>
    {
        bool stands = orientation >= 5;
        var photo = await Photo(orientation);
        var ed = Editor();
        ed.InsertImageBlock(photo, "image/jpeg");
        IsUpright(Block(ed).RawBytes, orientation);
        Assert.Equal(stands, Block(ed).Height > Block(ed).Width);
        Assert.Equal("image/jpeg", Block(ed).MimeType);

        ed = Editor();
        ed.InsertInlineImage(photo);
        var inline = Assert.Single(ed.Document!.Blocks.OfType<Paragraph>().SelectMany(p => p.Inlines).OfType<InlineImage>());
        IsUpright(inline.RawBytes, orientation);
        Assert.Equal(stands, inline.Height > inline.Width);

        ed = Editor();
        ed.InsertDroppedPictures(new[] { photo });
        IsUpright(Block(ed).RawBytes, orientation);

        var block = FromHtml(photo, "");
        IsUpright(block.RawBytes, orientation);
        block = FromHtml(photo, "width=\"200\"");
        Assert.Equal((200, stands ? 267 : 150), (block.Width, Math.Round(block.Height)));
    });

    // Ours, saved while photos lay on their side: the size with it is the lying one's, and turned it would be squashed into it.
    [Fact]
    public void AnHtmlPhotoStatedLying_IsLeftSo() => UiThread.RunAsync(async () =>
    {
        var photo = await Photo(6);
        Assert.Equal(photo, FromHtml(photo, "width=\"400\" height=\"300\"").RawBytes);
        IsUpright(FromHtml(photo, "width=\"300\" height=\"400\"").RawBytes, 6);
    });

    // The bytes of any other picture are kept as they are, and so are those of one that cannot be read.
    [Fact]
    public void APictureThatNeedsNoTurning_KeepsItsBytes() => UiThread.RunAsync(async () =>
    {
        var photo = await Photo(1);
        var ed = Editor();
        ed.InsertImageBytes(photo);
        Assert.Same(photo, Block(ed).RawBytes);

        var broken = (await Photo(6)).Take(300).ToArray();
        Assert.Equal(6, ImageInfo.Orientation(broken)); // precondition
        Assert.Same(broken, ImageDecoder.Upright(broken));
    });

    // Of any length, and with the numbers of the segment pointing anywhere.
    [Fact]
    public void ADamagedPhoto_ThrowsNothing() => UiThread.RunAsync(async () =>
    {
        var photo = (await Photo(6)).Take(60).ToArray();
        var random = new Random(7);
        for (int i = 0; i < 20_000; i++)
        {
            var b = photo.Take(random.Next(photo.Length + 1)).ToArray();
            for (int n = random.Next(4); n > 0 && b.Length > 0; n--) b[random.Next(b.Length)] = (byte)random.Next(256);
            Assert.InRange(ImageInfo.Orientation(b), 1, 8);
        }
    });

    // What a phone's colors are is in the file, and has to go with them.
    [Fact]
    public void TheColorProfile_GoesAlong() => UiThread.RunAsync(async () =>
    {
        // Two segments of a profile too large for one: what is in it does not matter here.
        byte[] profile = Enumerable.Range(1, 2).SelectMany(n =>
            new byte[] { 0xFF, 0xE2, 0, 46 }.Concat("ICC_PROFILE\0"u8.ToArray()).Concat(new byte[] { (byte)n, 2 }).Concat(Enumerable.Range(0, 30).Select(x => (byte)(x * n)))).ToArray();
        var turned = ImageDecoder.Upright(await Photo(6, profile));
        Assert.True(turned.AsSpan().IndexOf(profile) > 0, "the profile is gone");
        IsUpright(turned, 6);
        Assert.Equal(1, ImageInfo.Orientation(turned)); // not to be turned twice
    });
}
