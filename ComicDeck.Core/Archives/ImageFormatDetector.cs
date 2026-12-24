using System;
using System.Collections.Generic;
using System.Text;

namespace ComicDeck.Core.Archives;

public enum ImageKind { Unknown, Jpeg, Png, Gif, Bmp, Tiff, WebP, Avif }

public static class ImageFormatDetector
{
    public static ImageKind Detect(ReadOnlySpan<byte> h)
    {
        if (h.Length >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF) return ImageKind.Jpeg;
        if (h.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47 })) return ImageKind.Png;
        if (h.StartsWith("GIF8"u8)) return ImageKind.Gif;
        if (h.StartsWith("BM"u8)) return ImageKind.Bmp;
        if (h.StartsWith("II*\0"u8) || h.StartsWith("MM\0*"u8)) return ImageKind.Tiff;

        // WebP: "RIFF" + 4 size bytes + "WEBP"
        if (h.Length >= 12 && h.StartsWith("RIFF"u8) && h.Slice(8, 4).SequenceEqual("WEBP"u8))
            return ImageKind.WebP;

        // AVIF: an "ftyp" box whose brand (or a compatible brand) is "avif" or "avis"
        if (h.Length >= 12 && h.Slice(4, 4).SequenceEqual("ftyp"u8))
        {
            var brands = h[8..Math.Min(h.Length, 32)];
            if (Contains(brands, "avif"u8) || Contains(brands, "avis"u8)) return ImageKind.Avif;
        }

        return ImageKind.Unknown;
    }

    private static bool Contains(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle) =>
        haystack.IndexOf(needle) >= 0;

    /// <summary>Formats that Windows can only decode with an optinal extension installed.</summary>
    public static bool NeedsExtension(ImageKind kind) => kind is ImageKind.WebP or ImageKind.Avif;
}
