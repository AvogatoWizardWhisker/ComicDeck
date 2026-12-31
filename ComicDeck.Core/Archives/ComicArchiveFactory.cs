using ComicDeck.Core.Models;
using VersOne.Epub;

namespace ComicDeck.Core.Archives
{
    public sealed class ComicArchiveFactory : IComicArchiveFactory
    {
        public IComicArchive Open(string filePath)
        {
            if (!File.Exists(filePath))
                throw new ArchiveException(ArchiveErrorKind.NotFound, $"File not found: {filePath}");

            var format = ArchiveFormatDetector.DetectFromFile(filePath);

            return format switch
            {
                ArchiveFormat.Zip => ZipComicArchive.Open(filePath),

                ArchiveFormat.Rar or ArchiveFormat.SevenZip or ArchiveFormat.Tar =>
                SharpCompressComicArchive.Open(filePath, format),

                ArchiveFormat.Epub => OpenEpub(filePath),

                _ => throw new ArchiveException(ArchiveErrorKind.Unsupported, $"Not recongnised comic archive format.")
            };
        }

        private static IComicArchive OpenEpub(string filePath)
        {
            EpubBookRef? book = null;
            try
            {
                book = EpubSupport.OpenBookRef(filePath);
                return EpubClassifier.Classify(book) switch
                {
                    EpubContentKind.ImageComic => EpubComicArchive.Open(filePath, book),
                    EpubContentKind.ReflowableText => EpubTextArchive.Open(filePath, book),
                    _ => throw new ArchiveException(
                        ArchiveErrorKind.Empty,
                        "This EPUB contains no readable pages or text.")
                };
            }
            catch (ArchiveException)
            {
                book?.Dispose();
                throw;
            }
            catch (Exception ex) when (ex is EpubReaderException or InvalidDataException or EndOfStreamException or FormatException)
            {
                book?.Dispose();
                throw new ArchiveException(ArchiveErrorKind.Corrupt, $"Invalid or corrupt EPUB archive: {filePath}", ex);
            }
            catch
            {
                book?.Dispose();
                throw;
            }
        }
    }
}
