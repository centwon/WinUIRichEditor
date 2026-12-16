namespace WinUIRichEditor.Documents;

// Sniffs the MIME type of encoded image bytes from their magic numbers.
// Covers the common formats Win2D's CanvasBitmap can decode; anything unrecognized falls back to image/png.
internal static class ImageMime
{
    public static string Detect(byte[]? b)
    {
        if (b == null) return "image/png";
        if (b.Length >= 4 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 3 && b[0] == (byte)'G' && b[1] == (byte)'I' && b[2] == (byte)'F') return "image/gif";
        if (b.Length >= 2 && b[0] == (byte)'B' && b[1] == (byte)'M') return "image/bmp";
        if (b.Length >= 12 && b[0] == (byte)'R' && b[1] == (byte)'I' && b[2] == (byte)'F' && b[3] == (byte)'F'
            && b[8] == (byte)'W' && b[9] == (byte)'E' && b[10] == (byte)'B' && b[11] == (byte)'P') return "image/webp";
        return "image/png";
    }

    // `mime` when it is one of the raster types allowed here, else what the bytes say. A picture's type is written
    // verbatim into exported and clipboard HTML (the data: URI of its <img src>), and a JSON or .flow file states it —
    // so "image/png\" onerror=\"…" in a file came out as an attribute of that <img> (upstream round 35), and an active
    // type such as image/svg+xml would go out as one (upstream #115 narrowed the old "any image/ token" rule to this
    // list, #119 added the two icon spellings). An ABSENT type is the caller's to default: legacy JSON without one
    // means PNG. Both editors keep the same list, so a file's stated type survives either one unchanged.
    public static string Safe(string? mime, byte[]? bytes) => mime != null && IsPlainImageType(mime) ? mime : Detect(bytes);

    private static bool IsPlainImageType(string m)
        => m.Equals("image/png", System.StringComparison.OrdinalIgnoreCase)
        || m.Equals("image/jpeg", System.StringComparison.OrdinalIgnoreCase)
        || m.Equals("image/jpg", System.StringComparison.OrdinalIgnoreCase)
        || m.Equals("image/gif", System.StringComparison.OrdinalIgnoreCase)
        || m.Equals("image/bmp", System.StringComparison.OrdinalIgnoreCase)
        || m.Equals("image/webp", System.StringComparison.OrdinalIgnoreCase)
        || m.Equals("image/x-icon", System.StringComparison.OrdinalIgnoreCase)
        || m.Equals("image/vnd.microsoft.icon", System.StringComparison.OrdinalIgnoreCase);
}
