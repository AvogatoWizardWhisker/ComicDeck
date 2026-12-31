namespace ComicDeck.Core.Archives;

public static class ComicFileTypes
{
    public static readonly IReadOnlyList<string> Extensions = [".cbz", ".cbr", ".cb7", ".cbt", ".epub"];

    public static bool IsComic(string? path) => path is not null && Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
}