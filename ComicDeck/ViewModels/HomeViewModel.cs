using System;
using System.Collections.Generic;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using ComicDeck.Core.Library;
using ComicDeck.Services;

namespace ComicDeck.ViewModels
{
    public sealed partial class HomeViewModel : ObservableObject
    {
        private const int ShelfSize = 128;

        private readonly IComicRepository _comics;
        private readonly CoverThumbnailService _thumbnails;
        private readonly IRecentFileRepository _recents;

        public HomeViewModel(IComicRepository comics, CoverThumbnailService thumbnails, IRecentFileRepository recent)
        {
            _comics = comics;
            _thumbnails = thumbnails;
            ContinueReading = Array.Empty<ComicItemViewModel>();
            _recents = recent;
        }

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasContinueReading))]
        [NotifyPropertyChangedFor(nameof(ShowEmptyHint))]
        public partial IReadOnlyList<ComicItemViewModel> ContinueReading { get; set; }

        public bool HasContinueReading => ContinueReading.Count > 0;
        public bool ShowEmptyHint => ContinueReading.Count == 0;

        public async Task LoadAsync()
        {
            var library = await _comics.GetContinueReadingAsync(ShelfSize);
            var recents = await _recents.GetRecentAsync(ShelfSize);

            var merged = await Task.Run(() =>
                library
                    .Concat(recents.Where(r => File.Exists(r.FilePath)).Select(r => r.ToListItem()))
                    .OrderByDescending(i => i.LastReadUtc ?? DateTime.MinValue)
                    .Take(ShelfSize)
                    .Select(i => new ComicItemViewModel(i, _thumbnails))
                    .ToList());

            ContinueReading = merged;
        }

        public async Task ToggleFavoriteAsync(ComicItemViewModel comic)
        {
            var favorite = !comic.IsFavorite;
            await _comics.SetFavoriteAsync(comic.Id, favorite);
            comic.ApplyFavorite(favorite);
        }
    }
}
