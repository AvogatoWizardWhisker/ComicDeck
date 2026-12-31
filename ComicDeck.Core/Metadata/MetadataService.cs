using System;
using System.Collections.Generic;
using System.Text;
using ComicDeck.Core.Archives;
using ComicDeck.Core.Models;

namespace ComicDeck.Core.Metadata;

public sealed class MetadataService : IMetadataService
{
    public const string ComicInfoEntryName = "ComicInfo.xml";

    public async Task<ComicMetadata> ReadAsync(IComicArchive archive, CancellationToken cancellationToken = default)
    {
        var fromName = FileNameParser.Parse(archive.FilePath);

        ComicMetadata? fromXml = null;
        try
        {
            await using var stream = await archive.OpenEntryAsync(ComicInfoEntryName, cancellationToken);
            if (stream is not null)
                fromXml = ComicInfoParser.Parse(stream);
        }
        catch (ArchiveException)
        {
            // A damaged metadata entry shouldn't stop the comic from opening.
        }

        var embedded = (archive as IArchiveMetadataProvider)?.ReadEmbeddedMetadata();
        var xml = fromXml;

        return new ComicMetadata
        {
            Title = xml?.Title ?? embedded?.Title ?? fromName.Title,
            Series = xml?.Series ?? embedded?.Series ?? fromName.Series,
            Number = xml?.Number ?? embedded?.Number ?? fromName.Number,
            Count = xml?.Count ?? embedded?.Count ?? fromName.Count,
            Volume = xml?.Volume ?? embedded?.Volume ?? fromName.Volume,
            Summary = xml?.Summary ?? embedded?.Summary,
            Year = xml?.Year ?? embedded?.Year ?? fromName.Year,
            Month = xml?.Month ?? embedded?.Month,
            Day = xml?.Day ?? embedded?.Day,
            Writer = xml?.Writer ?? embedded?.Writer,
            Penciller = xml?.Penciller ?? embedded?.Penciller,
            Inker = xml?.Inker ?? embedded?.Inker,
            Colorist = xml?.Colorist ?? embedded?.Colorist,
            Letterer = xml?.Letterer ?? embedded?.Letterer,
            CoverArtist = xml?.CoverArtist ?? embedded?.CoverArtist,
            Editor = xml?.Editor ?? embedded?.Editor,
            Publisher = xml?.Publisher ?? embedded?.Publisher,
            Imprint = xml?.Imprint ?? embedded?.Imprint,
            Genre = xml?.Genre ?? embedded?.Genre,
            Tags = xml?.Tags ?? embedded?.Tags,
            LanguageIsoCode = xml?.LanguageIsoCode ?? embedded?.LanguageIsoCode,
            AgeRating = xml?.AgeRating ?? embedded?.AgeRating,
            Web = xml?.Web ?? embedded?.Web,
            ReadingDirection = xml?.ReadingDirection ?? embedded?.ReadingDirection,
            PageCount = archive.Pages.Count   // trust the archive, not the metadata
        };
    }
}
