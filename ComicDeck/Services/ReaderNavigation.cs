using ComicDeck.Core.Archives;
using ComicDeck.Core.Models;
using ComicDeck.Pages;
using Microsoft.UI.Xaml.Controls;

namespace ComicDeck.Services;

/// <summary>Routes comics and image-based EPUBs to ReaderPage, and reflowable text EPUBs to TextReaderPage.</summary>
public static class ReaderNavigation
{
    public static async Task OpenAsync(Frame frame, string path, int? comicId = null)
    {
        var isReflowableText = await Task.Run(() =>
        {
            if (!File.Exists(path)) return false;

            var format = ArchiveFormatDetector.DetectFromFile(path);
            if (format != ArchiveFormat.Epub) return false;

            return EpubClassifier.DetectFromFile(path) == EpubContentKind.ReflowableText;
        });

        var request = new ReaderRequest(path, comicId);
        frame.Navigate(isReflowableText ? typeof(TextReaderPage) : typeof(ReaderPage), request);
    }
}
