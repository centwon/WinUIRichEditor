using System;
using System.Runtime.InteropServices;

namespace WinUIRichEditor.Controls;

// Decodes encoded image bytes straight to a target pixel size with WIC, synchronously and off any particular
// thread. Two things CanvasBitmap.LoadAsync cannot do, and both are why this exists:
//
//  · It decodes at SOURCE size. A 12 MP photo shown 240 px wide held a 46 MB bitmap (measured 2026-09-16,
//    MemBaseline images mode). WIC's scaler asks a JPEG decoder for a reduced-size DCT decode where it can,
//    so the full-size pixels are often never materialised at all.
//  · It is async only. Printing draws synchronously, so a picture not yet decoded for the screen printed as
//    the "loading" placeholder — any page never scrolled into view, or a file printed right after opening.
//
// Output is premultiplied BGRA (Win2D's own format for loaded bitmaps). The first frame only, as LoadAsync does, and no
// EXIF rotation, which LoadAsync has: a photo is turned as it comes in (Upright).
//
// Called through COM vtables with function pointers, like WindowsPdfPrinter: the projection-free route that
// Native AOT compiles. WIC's factory is free-threaded, so this runs on a pool thread or the UI thread.
internal static unsafe class ImageDecoder
{
    private static readonly Guid CLSID_WICImagingFactory = new("CACAF262-9370-4615-A13B-9F5539DA4C0A");
    private static readonly Guid IID_IWICImagingFactory = new("EC5EC8A9-C395-4314-9C77-54D7A935FF70");
    private static readonly Guid GUID_WICPixelFormat32bppPBGRA = new("6FDDC324-4E03-4BFE-B185-3D77768DC910");

    private const int WICDecodeMetadataCacheOnDemand = 0;
    private const int WICBitmapInterpolationModeHighQualityCubic = 4;
    private const int WICBitmapDitherTypeNone = 0, WICBitmapPaletteTypeCustom = 0;

    /// <summary>Decodes <paramref name="encoded"/> to the smallest size that covers <paramref name="boxWidth"/> ×
    /// <paramref name="boxHeight"/> pixels, keeping the aspect ratio and never enlarging (see <see cref="CoverBox"/>),
    /// within <see cref="MaxBitmapSide"/>.
    /// Returns null for bytes WIC can't decode, and for a picture too large to try (<see cref="TooLarge"/>).
    /// <c>Natural</c> is the source size, so a caller knows whether a bigger request could ever get more detail.
    /// <para><paramref name="buffer"/>, where the caller gives one for the size asked for, may be longer than that.</para></summary>
    public static (byte[] Pixels, int Width, int Height, int NaturalWidth, int NaturalHeight)? Decode(
        byte[] encoded, int boxWidth, int boxHeight, Func<int, byte[]>? buffer = null)
    {
        nint factory = 0, stream = 0, decoder = 0, frame = 0, scaler = 0, converter = 0;
        try
        {
            fixed (byte* data = encoded) // WIC's memory stream does not copy: keep the bytes pinned throughout
            {
                if (!OpenFrame(encoded, data, ref factory, ref stream, ref decoder, ref frame)) return null;
                uint natW, natH;
                if (GetSize(frame, &natW, &natH) < 0 || natW == 0 || natH == 0) return null;
                if (TooLarge(encoded, natW, natH)) return null; // nothing but the header is read yet

                var (w, h) = CoverBox((int)natW, (int)natH, boxWidth, boxHeight);
                nint source = frame;
                bool scaleFirst = IsJpeg(encoded); // no alpha: scaling first keeps the decoder's reduced-size DCT path
                if (!scaleFirst) source = Convert(factory, source, ref converter);
                if (source == 0) return null;
                if (w != natW || h != natH)
                {
                    if (Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(factory)[11])(factory, &scaler)) // CreateBitmapScaler
                        || Check(((delegate* unmanaged[Stdcall]<nint, nint, uint, uint, int, int>)Vtbl(scaler)[8])(
                            scaler, source, (uint)w, (uint)h, WICBitmapInterpolationModeHighQualityCubic))) // IWICBitmapScaler::Initialize
                        return null;
                    source = scaler;
                }
                // Straight alpha scaled as straight alpha would drag transparent black into the edges, which is
                // why non-JPEG sources are premultiplied BEFORE the scaler above.
                if (scaleFirst) source = Convert(factory, source, ref converter);
                if (source == 0) return null;

                int size = checked(w * h * 4);
                var pixels = buffer?.Invoke(size) ?? new byte[size];
                fixed (byte* buf = pixels)
                {
                    if (Check(((delegate* unmanaged[Stdcall]<nint, void*, uint, uint, byte*, int>)Vtbl(source)[7])(
                        source, null, (uint)(w * 4), (uint)size, buf))) // IWICBitmapSource::CopyPixels(whole)
                        return null;
                }
                return (pixels, w, h, (int)natW, (int)natH);
            }
        }
        finally
        {
            Release(converter); Release(scaler); Release(frame); Release(decoder); Release(stream); Release(factory);
        }
    }

    /// <summary>The picture as it is to be seen: a photo whose camera wrote it lying and says how to turn it is turned and
    /// encoded again; any other is the array given. For a picture that comes in: everything after that shows the bytes as they
    /// are, and so does Word with the pictures of an RTF.</summary>
    internal static byte[] Upright(byte[] encoded)
    {
        int turn = Documents.ImageInfo.Orientation(encoded);
        if (turn == 1) return encoded;
        try
        {
            if (Decode(encoded, int.MaxValue, int.MaxValue) is not { } d || d.Width != d.NaturalWidth || d.Height != d.NaturalHeight)
                return encoded; // not to be read, or too large to be read whole
            int w = d.Width, h = d.Height;
            bool stands = turn >= 5;                                                   // 5 to 8 stand on a side
            bool right = turn is 2 or 3 or 6 or 7, bottom = turn is 3 or 4 or 7 or 8;  // where the columns and the rows begin
            int newW = stands ? h : w, newH = stands ? w : h;
            var upright = new byte[d.Width * d.Height * 3]; // as it goes into the file: blue, green, red
            var from = MemoryMarshal.Cast<byte, uint>(d.Pixels.AsSpan(0, w * h * 4));
            int at = 0;
            for (int y = 0; y < newH; y++)
                for (int x = 0; x < newW; x++, at += 3)
                {
                    int across = right ? newW - 1 - x : x, down = bottom ? newH - 1 - y : y;
                    uint pixel = stands ? from[across * w + down] : from[down * w + across];
                    upright[at] = (byte)pixel;
                    upright[at + 1] = (byte)(pixel >> 8);
                    upright[at + 2] = (byte)(pixel >> 16);
                }
            return EncodeJpeg(upright, newW, newH) is { } file ? WithColorProfile(file, encoded) : encoded;
        }
        catch (Exception ex) { RichEditorDiagnostics.Report(ex); return encoded; }
    }

    private static readonly Guid GUID_ContainerFormatJpeg = new("19E4A5AA-5662-4FC5-A0C0-1758028E1057");
    private static readonly Guid GUID_WICPixelFormat24bppBGR = new("6FDDC324-4E03-4BFE-B185-3D77768DC90C");

    [StructLayout(LayoutKind.Sequential)]
    private struct PropBag2 { public uint Type; public ushort Vt, CfType; public uint Hint; public char* Name; public Guid Clsid; }
    [StructLayout(LayoutKind.Sequential)]
    private struct FloatVariant { public ushort Vt; private ushort _r1, _r2, _r3; public float Value; private nint _rest; }

    private static byte[]? EncodeJpeg(byte[] bgr, int width, int height)
    {
        nint factory = 0, stream = 0, encoder = 0, frame = 0, options = 0;
        try
        {
            Guid clsid = CLSID_WICImagingFactory, iid = IID_IWICImagingFactory, jpeg = GUID_ContainerFormatJpeg, format = GUID_WICPixelFormat24bppBGR;
            if (Check(CoCreateInstance(&clsid, 0, 1, &iid, &factory))
                || Check(CreateStreamOnHGlobal(0, 1, &stream))
                || Check(((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, nint*, int>)Vtbl(factory)[8])(factory, &jpeg, null, &encoder)) // CreateEncoder
                || Check(((delegate* unmanaged[Stdcall]<nint, nint, int, int>)Vtbl(encoder)[3])(encoder, stream, 2 /* no cache */))
                || Check(((delegate* unmanaged[Stdcall]<nint, nint*, nint*, int>)Vtbl(encoder)[10])(encoder, &frame, &options))) return null; // CreateNewFrame
            fixed (char* name = "ImageQuality")
            {
                var which = new PropBag2 { Name = name };
                var quality = new FloatVariant { Vt = 4 /* VT_R4 */, Value = 0.95f };
                if (Check(((delegate* unmanaged[Stdcall]<nint, uint, PropBag2*, FloatVariant*, int>)Vtbl(options)[4])(options, 1, &which, &quality))) return null; // Write
            }
            if (Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Vtbl(frame)[3])(frame, options)) // IWICBitmapFrameEncode::Initialize
                || Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, int>)Vtbl(frame)[4])(frame, (uint)width, (uint)height))
                || Check(((delegate* unmanaged[Stdcall]<nint, Guid*, int>)Vtbl(frame)[6])(frame, &format)) || format != GUID_WICPixelFormat24bppBGR) return null;
            fixed (byte* pixels = bgr)
                if (Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, uint, byte*, int>)Vtbl(frame)[10])( // WritePixels
                    frame, (uint)height, (uint)(width * 3), (uint)bgr.Length, pixels))) return null;
            if (Check(((delegate* unmanaged[Stdcall]<nint, int>)Vtbl(frame)[12])(frame)) // Commit, the frame's and the file's
                || Check(((delegate* unmanaged[Stdcall]<nint, int>)Vtbl(encoder)[11])(encoder))) return null;

            ulong size;
            if (Check(((delegate* unmanaged[Stdcall]<nint, long, uint, ulong*, int>)Vtbl(stream)[5])(stream, 0, 2 /* from the end */, &size)) // Seek
                || Check(((delegate* unmanaged[Stdcall]<nint, long, uint, ulong*, int>)Vtbl(stream)[5])(stream, 0, 0, null))) return null;
            var file = new byte[checked((int)size)];
            uint read;
            fixed (byte* to = file)
                if (Check(((delegate* unmanaged[Stdcall]<nint, byte*, uint, uint*, int>)Vtbl(stream)[3])(stream, to, (uint)file.Length, &read)) || read != file.Length) return null;
            return file;
        }
        finally { Release(options); Release(frame); Release(encoder); Release(stream); Release(factory); }
    }

    // A phone's colors are wider than the usual ones, and the file says which they are: without that another program shows them
    // paler. The profile of a picture of other than three colors (printing inks, gray) is not that of what was written here.
    private static byte[] WithColorProfile(byte[] file, byte[] original)
    {
        using var profile = new System.IO.MemoryStream();
        bool threeColors = false;
        for (int i = 2; i + 4 <= original.Length && original[i] == 0xFF;)
        {
            int marker = original[i + 1], length = 2 + (original[i + 2] << 8 | original[i + 3]);
            if (marker == 0xFF) { i++; continue; }
            if (marker is 0xDA or 0xD9 || length < 4 || i + length > original.Length) break;
            if (marker == 0xE2 && length > 18 && original.AsSpan(i + 4, 12).SequenceEqual("ICC_PROFILE\0"u8)) profile.Write(original, i, length);
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC && length > 9) threeColors = original[i + 9] == 3;
            i += length;
        }
        if (!threeColors || profile.Length == 0) return file;
        int behind = file[3] == 0xE0 ? 4 + (file[4] << 8 | file[5]) : 2; // the JFIF segment comes first
        return [.. file.AsSpan(0, behind), .. profile.ToArray(), .. file.AsSpan(behind)];
    }

    /// <summary>The longest side a Direct2D bitmap can have (feature level 11, the software device included). Above it
    /// CreateFromBytes throws, and a long scroll capture stayed a "loading" box for good.</summary>
    internal const int MaxBitmapSide = 16384;

    /// <summary>The most pixels a picture is decoded to (256 MB): more than eight 4K screens, or four A3 pages at 300 DPI. A
    /// picture drawn larger than that is drawn a little softer. Up to <see cref="MaxBitmapSide"/> squared it was 1 GB, twice.</summary>
    internal const long MaxBitmapPixels = 64L * 1024 * 1024;

    // The largest source that is tried. What it costs is not what is drawn: a progressive JPEG has to be unpacked whole
    // before the first pixel comes out of it, 6 bytes for each one, so a file of 570 KB took 574 MB and one of 2.3 MB took
    // 2.3 GB to show 250 pixels (measured 2026-12-25) — a document could end the app with one picture. An ordinary JPEG or
    // PNG comes row by row and costs time only, several seconds for the most allowed here.
    internal const long MaxWholePixels = 100_000_000, MaxStreamedPixels = 1_000_000_000;

    internal static bool TooLarge(byte[] encoded, uint width, uint height)
        => (ulong)width * height > (ulong)(ComesRowByRow(encoded) ? MaxStreamedPixels : MaxWholePixels);

    // A PNG that is not interlaced, or a JPEG with everything in one scan.
    internal static bool ComesRowByRow(byte[] b)
    {
        if (b.Length > 28 && b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G') return b[28] == 0;
        if (!IsJpeg(b)) return false;
        int components = 0;
        for (int i = 2; i + 4 < b.Length;)
        {
            if (b[i] != 0xFF) return false;
            int marker = b[i + 1];
            if (marker == 0xFF) { i++; continue; }                                                 // a fill byte
            if (marker is 0x01 or (>= 0xD0 and <= 0xD7)) { i += 2; continue; }                     // no length
            int length = b[i + 2] << 8 | b[i + 3];
            if (length < 2) return false;
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)              // the frame
            {
                if (marker > 0xC1 || i + 9 >= b.Length) return false;                              // progressive, lossless, …
                components = b[i + 9];
            }
            else if (marker == 0xDA) return components > 0 && b[i + 4] == components;              // the first scan
            i += 2 + length;
        }
        return false;
    }

    /// <summary>The smallest size with the source's aspect ratio that covers the box on BOTH axes, never above
    /// the source. A picture is drawn stretched into its rect, which need not have the source's proportions (a
    /// resize handle, an <c>&lt;img width height&gt;</c>); fitting INSIDE the box left one axis short, and the
    /// cache, seeing it short, re-decoded the same size on every draw. One uniform scale per request also keeps
    /// requests totally ordered, so pictures sharing a decode at different proportions can't ping-pong.</summary>
    internal static (int Width, int Height) CoverBox(int natW, int natH, int boxW, int boxH)
    {
        boxW = Math.Max(1, boxW);
        boxH = Math.Max(1, boxH);
        double s = Math.Max((double)boxW / natW, (double)boxH / natH);
        s = Math.Min(s, (double)MaxBitmapSide / Math.Max(natW, natH));
        s = Math.Min(s, Math.Sqrt((double)MaxBitmapPixels / ((double)natW * natH)));
        if (s >= 1) return (natW, natH);
        // Ceiling: rounding down would land a pixel short of the box and read as "needs more" again. The
        // epsilon keeps an exact fit (200/4000 × 4000) from rounding up past it on floating-point noise.
        static int Up(double v) => Math.Max(1, (int)Math.Ceiling(v - 1e-9));
        return (Math.Min(natW, Up(natW * s)), Math.Min(natH, Up(natH * s)));
    }

    private static bool IsJpeg(byte[] b) => b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;

    private static bool OpenFrame(byte[] encoded, byte* data, ref nint factory, ref nint stream, ref nint decoder, ref nint frame)
    {
        if (encoded.Length == 0) return false;
        Guid clsid = CLSID_WICImagingFactory, iid = IID_IWICImagingFactory;
        nint f = 0, s = 0, d = 0, fr = 0;
        try
        {
            if (Check(CoCreateInstance(&clsid, 0, 1 /* CLSCTX_INPROC_SERVER */, &iid, &f))) return false;
            if (Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(f)[14])(f, &s))) return false; // CreateStream
            if (Check(((delegate* unmanaged[Stdcall]<nint, byte*, uint, int>)Vtbl(s)[16])(s, data, (uint)encoded.Length))) return false; // InitializeFromMemory
            if (Check(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, int, nint*, int>)Vtbl(f)[4])(
                f, s, null, WICDecodeMetadataCacheOnDemand, &d))) return false; // CreateDecoderFromStream
            if (Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Vtbl(d)[13])(d, 0, &fr))) return false; // GetFrame(0)
            return true;
        }
        finally { factory = f; stream = s; decoder = d; frame = fr; }
    }

    // A premultiplied-BGRA view of `source` (the converter is owned by the caller), or 0 on failure.
    private static nint Convert(nint factory, nint source, ref nint converter)
    {
        nint c = 0;
        if (Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Vtbl(factory)[10])(factory, &c))) { converter = c; return 0; } // CreateFormatConverter
        converter = c;
        Guid format = GUID_WICPixelFormat32bppPBGRA;
        if (Check(((delegate* unmanaged[Stdcall]<nint, nint, Guid*, int, nint, double, int, int>)Vtbl(c)[8])(
            c, source, &format, WICBitmapDitherTypeNone, 0, 0.0, WICBitmapPaletteTypeCustom))) return 0; // IWICFormatConverter::Initialize
        return c;
    }

    private static int GetSize(nint source, uint* w, uint* h)
        => ((delegate* unmanaged[Stdcall]<nint, uint*, uint*, int>)Vtbl(source)[3])(source, w, h); // IWICBitmapSource::GetSize

    private static bool Check(int hr) => hr < 0;

    private static nint* Vtbl(nint unknown) => *(nint**)unknown;

    private static void Release(nint unknown)
    {
        if (unknown != 0) ((delegate* unmanaged[Stdcall]<nint, uint>)Vtbl(unknown)[2])(unknown);
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, nint* obj);

    [DllImport("ole32.dll")]
    private static extern int CreateStreamOnHGlobal(nint global, int deleteOnRelease, nint* stream);
}
