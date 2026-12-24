using System;
using System.Collections.Generic;
using System.Text;
using ComicDeck.Core.Archives;

namespace ComicDeck.Core.Tests;

public class ImageFormatDetectorTests
{
    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, ImageKind.Jpeg)]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A }, ImageKind.Png)]
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }, ImageKind.Gif)]
    [InlineData(new byte[] { 0x00, 0x01, 0x01 }, ImageKind.Unknown)]
    public void Detects_common_formats(byte[] header, ImageKind expected) =>
        Assert.Equal(expected, ImageFormatDetector.Detect(header));

    [Fact]
    public void Detects_webp()
    {
        var h = "RIFF\0\0\0\0WEBPVP8 "u8.ToArray();
        Assert.Equal(ImageKind.WebP, ImageFormatDetector.Detect(h));
    }

    [Fact]
    public void Detects_avif_by_brand()
    {
        var h = new byte[] {0, 0, 0, 0x1C }
        .Concat("ftypavif"u8.ToArray())
        .Concat(new byte[16]).ToArray();
        Assert.Equal(ImageKind.Avif, ImageFormatDetector.Detect(h));
    }

    [Fact]
    public void Heic_is_not_avif()
    {
        var h = new byte[] { 0, 0, 0, 0x18 }
        .Concat("ftypheic"u8.ToArray())
        .Concat(new byte[16]).ToArray();
        Assert.Equal(ImageKind.Unknown, ImageFormatDetector.Detect(h));
    }

    [Fact]
    public void Only_webp_and_avif_need_an_extension()
    {
        Assert.True(ImageFormatDetector.NeedsExtension(ImageKind.WebP));
        Assert.True(ImageFormatDetector.NeedsExtension(ImageKind.Avif));
        Assert.False(ImageFormatDetector.NeedsExtension(ImageKind.Jpeg));
    }
}
