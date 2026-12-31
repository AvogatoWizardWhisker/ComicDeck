using ComicDeck.Core.Models;

namespace ComicDeck.Core.Archives;

/// <summary>
/// Optional interface for archive formats (such as EPUB) that expose embedded metadata
/// beyond ComicInfo.xml.
/// </summary>
public interface IArchiveMetadataProvider
{
    ComicMetadata? ReadEmbeddedMetadata();
}
