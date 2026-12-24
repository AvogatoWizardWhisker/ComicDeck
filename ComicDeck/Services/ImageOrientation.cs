using System;
using System.Collections.Generic;
using System.Text;
using Windows.Graphics.Imaging;

namespace ComicDeck.Services;

public static class ImageOrientation
{
    /// <summary>True for Exif orientations 5 to 8, which turn the image by 90 degrees.</summary>
    public static async Task<bool> IsQuarterTurnAsync(BitmapDecoder decoder)
    {
        try
        {
            var props = await decoder.BitmapProperties.GetPropertiesAsync(new[] { "System.Photo.Orientation" });
            return props.TryGetValue("System.Photo.Orientation", out var value) && value.Value is ushort o and >= 5 and <= 8;
        }
        catch (Exception)
        {
            return false;   // PNG, many WebP and other formats carry no orientation
        }
    }
}
