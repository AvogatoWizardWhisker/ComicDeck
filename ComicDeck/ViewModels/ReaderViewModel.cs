using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using ComicDeck.Core.Archives;
using ComicDeck.Core.Library;
using ComicDeck.Core.Metadata;
using ComicDeck.Core.Models;
using ComicDeck.Core.Utilities;
using ComicDeck.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace ComicDeck.ViewModels;

public sealed partial class ReaderViewModel : ObservableObject, IDisposable
{
    private bool CoverAlone => !IsPairingShifted;
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1.5);

    private readonly IComicArchiveFactory _archiveFactory;
    private readonly PageImageLoader _loader;
    private readonly IComicRepository _comics;
    private readonly TimeProvider _time;
    private readonly IMetadataService _metadata;
    private readonly ReaderSettings _settings;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly SemaphoreSlim _navGate = new(1, 1);
    private readonly Dictionary<int, bool> _landscape = new();

    private readonly IRecentFileRepository _recents;
    private RecentFile? _recent;    // set when the comic is not in the library

    private IComicArchive? _archive;
    private PageCache? _cache;
    private DecodeRequest _request;
    private SpreadView _view;
    private int _loadVersion;

    private ReadingProgress? _progress;   // null when the comic isn't in the library
    private bool _dirty;
    private CancellationTokenSource? _saveDelay;

    private readonly IReaderPrefsRepository _prefsRepo;
    private readonly SemaphoreSlim _prefsGate = new (1, 1);
    private ReaderPrefs? _prefs;
    private int _prefsComicId;
    private string _prefsPath = string.Empty;
    private bool _metadataRightToLeft;

    public bool HasCustomPrefs => _prefs is { IsEmpty: false };

    private readonly IBookmarkRepository _bookmarkRepo;
    private readonly SemaphoreSlim _bookmarkGate = new(1, 1);

    public ObservableCollection<BookmarkItem> Bookmarks { get; } = new();

    public bool IsPageBookmarked => FindBookmarkInView() is not null;
    public string BookmarkGlyph => IsPageBookmarked ? "\uE735" : "\uE734";   // filled / outline star
    public int BookmarkCount => Bookmarks.Count;
    public bool HasBookmarks => Bookmarks.Count > 0;
    public bool HasNoBookmarks => Bookmarks.Count == 0;

    ///<summary> The page a bookmark actuin applies to: an existing bookmark in the view, else in the first page. </summary>
    public int BookmarkTargetPage => FindBookmarkInView()?.PageIndex ?? CurrentIndex;

    public string? NoteAt(int page) => Bookmarks.FirstOrDefault(b => b.PageIndex == page)?.Note;
    public bool HasBookmarkAt(int page) => Bookmarks.Any(b => b.PageIndex == page);

    public ReaderViewModel(
        IComicArchiveFactory archiveFactory,
        PageImageLoader loader,
        IComicRepository comics,
        TimeProvider time,
        IMetadataService metadata,
        ReaderSettings settings,
        IRecentFileRepository recents,
        IReaderPrefsRepository prefsRepo,
        IBookmarkRepository bookmarkRepo)
    {
        _archiveFactory = archiveFactory;
        _loader = loader;
        _comics = comics;
        _time = time;
        _metadata = metadata;
        _settings = settings;
        _recents = recents;
        _prefsRepo = prefsRepo;
        _bookmarkRepo = bookmarkRepo;

        Title = string.Empty;
        FitMode = settings.FitMode;
        IsDoublePage = settings.DoublePage;
    }

    /// <summary>Raised on the UI thread after the displayed images changed.</summary>
    public event EventHandler? DisplayChanged;

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    public partial ImageSource? LeftImage { get; set; }

    [ObservableProperty]
    public partial ImageSource? RightImage { get; set; }

    /// <summary> True when two pages are on screen </summary>
    [ObservableProperty]
    public partial bool IsSpread { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BookmarkGlyph))]
    [NotifyPropertyChangedFor(nameof(IsPageBookmarked))]
    [NotifyPropertyChangedFor(nameof(PageText))]
    public partial int CurrentIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BookmarkGlyph))]
    [NotifyPropertyChangedFor(nameof(IsPageBookmarked))]
    [NotifyPropertyChangedFor(nameof(PageText))]
    public partial int ViewSize { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PageText))]
    public partial int PageCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial FitMode FitMode { get; set; }

    [ObservableProperty]
    public partial bool IsDoublePage { get; set; }

    [ObservableProperty]
    public partial bool IsPairingShifted { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DirectionText))]
    [NotifyPropertyChangedFor(nameof(DirectionGlyph))]
    public partial bool IsRightToLeft { get; set; }

    public bool HasError => ErrorMessage is not null;
    public string DirectionText => IsRightToLeft ? "Right to left" : "Left to right";
    public string DirectionGlyph => IsRightToLeft ? "\uE72B" : "\uE72A";

    public string PageText =>
        PageCount == 0 ? string.Empty
        : ViewSize == 2 ? $"{CurrentIndex + 1} – {CurrentIndex + 2} / {PageCount}"
        : $"{CurrentIndex + 1} / {PageCount}";

    // opening

    public async Task OpenAsync(string path, int? comicId, Func<FitMode, DecodeRequest> requestFor)
    {
        Dispose();
        var token = _loadVersion;   // changes if the reader is closed while we are still opening

        ErrorMessage = null;
        Title = Path.GetFileNameWithoutExtension(path);

        IComicArchive archive;
        try
        {
            archive = await Task.Run(() => _archiveFactory.Open(path));
        }
        catch (ArchiveException ex)
        {
            ErrorMessage = ex.Message;
            return;
        }

        if (token != _loadVersion)
        {
            archive.Dispose();
            return;
        }

        _archive = archive;
        PageCount = archive.Pages.Count;

        // Settings must be known before the cache is built, since two_page mode changes its size
        _prefsComicId = comicId ?? 0;
        _prefsPath = comicId is null ? path : string.Empty;

        _metadataRightToLeft = await ReadIsRightToLeftAsync(archive);
        if (token != _loadVersion) return;

        _prefs = await LoadPrefsAsync();
        if (token != _loadVersion) return;

        await LoadBookmarksAsync();
        if (token != _loadVersion) return;

        var options = ReaderPrefsResolver.Resolve(
            _prefs, _settings.FitMode, _settings.DoublePage, _metadataRightToLeft);

        FitMode = options.Fit;
        IsDoublePage = options.DoublePage;
        IsPairingShifted = options.Shifted;
        IsRightToLeft = options.RightToLeft;
        _request = requestFor(options.Fit);
        OnPropertyChanged(nameof(HasCustomPrefs));

        RebuildCache();

        var start = 0;
        if (comicId is int id)
        {
            var progress = await LoadProgressAsync(id);
            if (token != _loadVersion) return;

            _progress = progress;
            if (progress.Status == ReadStatus.InProgress)
                start = Math.Clamp(progress.CurrentPage, 0, PageCount - 1);
        }
        else
        {
            var recent = await LoadRecentAsync(path, archive.Pages.Count);
            if (token != _loadVersion) return;

            _recent = recent;
            _progress = new ReadingProgress
            {
                CurrentPage = recent.CurrentPage,
                Status = recent.Status,
                LastReadUtc = recent.LastReadUtc
            };
            if (recent.Status == ReadStatus.InProgress)
                start = Math.Clamp(recent.CurrentPage, 0, PageCount - 1);
        }

        await NavigateAsync(() => PlanAtAsync(start), track: false);
    }

    private async Task<RecentFile> LoadRecentAsync(string path, int pageCount)
    {
        RecentFile recent;
        try { recent = await _recents.GetByPathAsync(path) ?? new RecentFile { FilePath = path }; }
        catch (Exception) { recent = new RecentFile { FilePath = path }; }  // never block opening

        try
        {
            var info = new FileInfo(path);
            recent.FileSize = info.Length;
            recent.FileModifiedUtc = info.LastWriteTimeUtc;
        }
        catch (Exception) { }

        recent.PageCount = pageCount;
        return recent;
    }

    private async Task<bool> ReadIsRightToLeftAsync(IComicArchive archive)
    {
        try
        {
            var meta = await Task.Run(() => _metadata.ReadAsync(archive));
            return meta.ReadingDirection == ReadingDirection.RightToLeft;
        }
        catch (Exception)
        {
            return false;   // bad metadata must never stop a comic from opening
        }
    }

    private async Task<ReadingProgress> LoadProgressAsync(int comicId)
    {
        try
        {
            return await _comics.GetProgressAsync(comicId) ?? new ReadingProgress { ComicId = comicId };
        }
        catch (Exception)
        {
            return new ReadingProgress { ComicId = comicId };
        }
    }

    private async Task<ReaderPrefs?> LoadPrefsAsync()
    {
        try { return await _prefsRepo.GetAsync(_prefsComicId, _prefsPath); }
        catch (Exception) { return null; }  // never block opening
    }

    /// <summary> Applies a change to this comic's overrides and saves it. An empty row is deleted</summary>
    private async Task UpdatePrefsAsync(Action<ReaderPrefs> change)
    {
        await _prefsGate.WaitAsync();
        try
        {
            var prefs = _prefs ??= new ReaderPrefs { ComicId = _prefsComicId, FilePath = _prefsPath };
            change(prefs);

            if (prefs.IsEmpty)
            {
                if (prefs.Id != 0) await _prefsRepo.DeleteAsync(prefs.Id);
                prefs.Id = 0;
            }
            else
            {
                await _prefsRepo.SaveAsync(prefs);
            }
        }
        catch (Exception) { }   // preferences are best effort
        finally
        {
            _prefsGate.Release();
            OnPropertyChanged(nameof(HasCustomPrefs));
        }
    }

    private void RebuildCache()
    {
        _cache?.Dispose();
        // Two pages on screen need a slightly wider window around the current one.
        _cache = _archive is null ? null : new PageCache(_archive, _loader, IsDoublePage ? 3 : 2);
    }

    // bookmarks

    private BookmarkItem? FindBookmarkInView() =>
        Bookmarks.FirstOrDefault(b => b.PageIndex >= CurrentIndex
        && b.PageIndex < CurrentIndex + Math.Max(ViewSize, 1));

    private void NotifyBookmarksChanged()
    {
        OnPropertyChanged(nameof(BookmarkGlyph));
        OnPropertyChanged(nameof(IsPageBookmarked));
        OnPropertyChanged(nameof(BookmarkCount));
        OnPropertyChanged(nameof(HasBookmarks));
        OnPropertyChanged(nameof(HasNoBookmarks));
    }

    private async Task LoadBookmarksAsync()
    {
        Bookmarks.Clear();
        try
        {
            var rows = await _bookmarkRepo.GetAsync(_prefsComicId, _prefsPath);
            foreach (var row in rows.Where(r => r.PageIndex < PageCount).OrderBy(r => r.PageIndex))
                Bookmarks.Add(new BookmarkItem(row));   // pages beyond the file's length are ignored
        }
        catch (Exception) { }   // never block opening
        NotifyBookmarksChanged();
    }

    private void InsertSorted(BookmarkItem item)
    {
        var i = 0;
        while (i < Bookmarks.Count && Bookmarks[i].PageIndex < item.PageIndex) i++;
        Bookmarks.Insert(i, item);
    }

    private async Task AddCoreAsync(int page, string? note)
    {
        var bookmark = new Bookmark
        {
            ComicId = _prefsComicId,
            FilePath = _prefsPath,
            PageIndex = page,
            Note = note,
            CreatedUtc = _time.GetUtcNow().UtcDateTime
        };
        await _bookmarkRepo.SaveAsync(bookmark);
        InsertSorted(new BookmarkItem(bookmark));
    }

    ///<summary> Adds a bookmark on the current view, or removes the one that is there. </summary>
    public async Task ToggleBookmarkAsync()
    {
        if (_cache is null) return;

        await _bookmarkGate.WaitAsync();
        try
        {
            if (FindBookmarkInView() is { } existing)
            {
                await _bookmarkRepo.DeleteAsync(existing.Id);
                Bookmarks.Remove(existing);
            }
            else
            {
                await AddCoreAsync(CurrentIndex, null);
            }
        }
        catch (Exception) { }   // bookmarks are best effort
        finally
        {
            _bookmarkGate.Release();
            NotifyBookmarksChanged();
        }
    }

    ///<summary> sets the note for a page, creating the bookmark if needed, Empty text clears the note and keeps the bookmark. </summary>
    public async Task SetNoteAsync(int page, string? note)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();

        await _bookmarkGate.WaitAsync();
        try
        {
            var existing = Bookmarks.FirstOrDefault(b => b.PageIndex == page);
            if (existing is null)
            {
                await AddCoreAsync(page, note);
            }
            else
            {
                existing.Model.Note = note;
                await _bookmarkRepo.SaveAsync(existing.Model);
                Bookmarks[Bookmarks.IndexOf(existing)] = new BookmarkItem(existing.Model);
            }
        }
        catch (Exception) { }
        finally
        {
            _bookmarkGate.Release();
            NotifyBookmarksChanged();
        }
    }

    public async Task DeleteBookmarkAsync(BookmarkItem item)
    {
        await _bookmarkGate.WaitAsync();
        try
        {
            await _bookmarkRepo.DeleteAsync(item.Id);
            Bookmarks.Remove(item);
        }
        catch (Exception) { }
        finally
        {
            _bookmarkGate.Release();
            NotifyBookmarksChanged();
        }
    }

    // commands

    public Task NextAsync() => NavigateAsync(PlanNextAsync);
    public Task PreviousAsync() => NavigateAsync(() => PlanBeforeAsync(_view.Start));
    public Task FirstAsync() => NavigateAsync(() => PlanAtAsync(0));
    public Task LastAsync() => NavigateAsync(() => PlanBeforeAsync(PageCount));
    public Task GoToAsync(int index) => NavigateAsync(() => PlanAtAsync(index));

    /// <summary>Arrow keys and click zones are visual, so right means "previous" in right-to-left comics.</summary>
    public Task StepRightAsync() => IsRightToLeft ? PreviousAsync() : NextAsync();
    public Task StepLeftAsync() => IsRightToLeft ? NextAsync() : PreviousAsync();

    public async Task UpdateRequestAsync(DecodeRequest request)
    {
        if (request == _request) return;
        _request = request;
        if (_cache is not null)
            await RedisplayAsync();   // a resize isn't reading progress
    }

    public async Task SetFitModeAsync(FitMode fit, DecodeRequest request)
    {
        FitMode = fit;
        _request = request;
        await UpdatePrefsAsync(p => p.FitMode = fit);
        if (_cache is not null)
            await RedisplayAsync();
    }

    public async Task SetDoublePageAsync(bool on)
    {
        if (on == IsDoublePage) return;
        IsDoublePage = on;
        await UpdatePrefsAsync(p => p.DoublePage = on);

        if (_cache is null) return;
        RebuildCache();
        await NavigateAsync(() => PlanAtAsync(_view.Start), track: false);
    }

    public async Task SetPairingShiftAsync(bool shifted)
    {
        if (shifted == IsPairingShifted) return;
        IsPairingShifted = shifted;
        await UpdatePrefsAsync(p => p.PairingShifted = shifted);

        if (_cache is null || !IsDoublePage) return;
        await NavigateAsync(() => PlanBeforeAsync(_view.Start + 1), track: false);
    }

    public async Task ToggleDirectionAsync()
    {
        IsRightToLeft = !IsRightToLeft;
        var rtl = IsRightToLeft;
        await UpdatePrefsAsync(p => p.RightToLeft = rtl);

        if (_cache is not null)
            await RedisplayAsync();
    }

    private Task RedisplayAsync() =>
        NavigateAsync(() => Task.FromResult(_view.Count == 0 ? (SpreadView?)null : _view), track: false);

    // reset

    ///<summary> Forgets this comic's overrides and goes back to the defaults.</summary>
    public async Task ResetPrefsAsync(Func<FitMode, DecodeRequest> requestFor)
    {
        await _prefsGate.WaitAsync();
        try
        {
            if (_prefs is { Id: not 0 } saved) await _prefsRepo.DeleteAsync(saved.Id);
            _prefs = null;
        }
        catch (Exception) { }
        finally { _prefsGate.Release(); }

        var o = ReaderPrefsResolver.Resolve(null, _settings.FitMode, _settings.DoublePage, _metadataRightToLeft);
        var doubleChanged = o.DoublePage != IsDoublePage;

        FitMode = o.Fit;
        IsRightToLeft = o.RightToLeft;
        IsPairingShifted = o.Shifted;
        IsDoublePage = o.DoublePage;
        _request = requestFor(o.Fit);
        OnPropertyChanged(nameof(HasCustomPrefs));

        if (_cache is null) return;
        if (doubleChanged) RebuildCache();
        await NavigateAsync(() => PlanAtAsync(_view.Start), track: false);
    }

    // planning: decide which pages form the next view

    private Task<SpreadView?> PlanNextAsync()
    {
        var next = _view.Start + _view.Count;
        return next >= PageCount ? Task.FromResult<SpreadView?>(null) : ViewAtAsync(next);
    }

    private Task<SpreadView?> PlanAtAsync(int index) =>
        ViewAtAsync(Math.Clamp(index, 0, Math.Max(PageCount - 1, 0)));

    private async Task<SpreadView?> ViewAtAsync(int start)
    {
        if (IsDoublePage && !await EnsureShapesAsync(start, start + 1)) return null;
        return SpreadPlanner.ViewAt(start, PageCount, IsDoublePage, CoverAlone, IsLandscape);
    }

    private async Task<SpreadView?> PlanBeforeAsync(int start)
    {
        if (start <= 0) return null;
        if (IsDoublePage && !await EnsureShapesAsync(start - 1, start - 2)) return null;
        return SpreadPlanner.ViewBefore(start, PageCount, IsDoublePage, CoverAlone, IsLandscape);
    }

    private bool IsLandscape(int index) => _landscape.TryGetValue(index, out var wide) && wide;

    /// <summary> Makes sure we know whether each page is landscape. Returns false if the reader closed meanwhile. </summary>
    private async Task<bool> EnsureShapesAsync(params int[] indices)
    {
        var token = _loadVersion;
        try
        {
            foreach (var index in indices)
            {
                if (index < 0 || index >= PageCount || _landscape.ContainsKey(index)) continue;

                var cache = _cache;
                if (cache is null) return false;

                try
                {
                    var page = await cache.GetAsync(index, _request);
                    if (token != _loadVersion) return false;
                    _landscape[index] = page.IsLandscape;
                }
                catch (Exception ex) when (ex is ArchiveException or PageLoadException)
                {
                    _landscape[index] = false;   // the display step will report the error
                }
            }
            return token == _loadVersion && _cache is not null;
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            return false;
        }
    }

    // showing a view

    private async Task NavigateAsync(Func<Task<SpreadView?>> plan, bool track = true)
    {
        SpreadView view;
        int version;

        // Plans run one at a time, so each builds on the latest view even when keys repeat quickly.
        await _navGate.WaitAsync();
        try
        {
            if (_cache is null || PageCount == 0) return;

            if (await plan() is not { } planned) return;
            view = planned;

            _view = view;
            CurrentIndex = view.Start;
            ViewSize = view.Count;
            if (track) RecordProgress();

            version = ++_loadVersion;
            IsLoading = true;
            ErrorMessage = null;
        }
        finally
        {
            _navGate.Release();
        }

        await DisplayAsync(view, version);
    }

    private async Task DisplayAsync(SpreadView view, int version)
    {
        var cache = _cache;
        if (cache is null) return;

        try
        {
            var loads = new Task<LoadedPage>[view.Count];
            for (var i = 0; i < view.Count; i++)
                loads[i] = cache.GetAsync(view.Start + i, _request);

            var pages = await Task.WhenAll(loads);
            if (version != _loadVersion) return;   // the reader moved on while this was loading

            foreach (var page in pages)
                _landscape[page.Index] = page.IsLandscape;

            if (pages.Length == 1)
            {
                LeftImage = pages[0].Image;
                RightImage = null;
                IsSpread = false;
            }
            else
            {
                // The first page in reading order sits on the right in right-to-left comics.
                LeftImage = IsRightToLeft ? pages[1].Image : pages[0].Image;
                RightImage = IsRightToLeft ? pages[0].Image : pages[1].Image;
                IsSpread = true;
            }

            DisplayChanged?.Invoke(this, EventArgs.Empty);

            // Evicted bitmaps free their native memory only when the Garbage Collector finalizes them,
            // and the GC can't see that memory, so prompt it now and then
            if(++_turnsSinceCollect >= 8)
            {
                _turnsSinceCollect = 0;
                _ = Task.Run(() => GC.Collect(2, GCCollectionMode.Forced, blocking: false));
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded or closed.
        }
        catch (ObjectDisposedException)
        {
            // Closed while loading.
        }
        catch (Exception ex) when (ex is ArchiveException or PageLoadException)
        {
            if (version != _loadVersion) return;
            LeftImage = null;
            RightImage = null;
            IsSpread = false;
            ErrorMessage = ex.Message;
        }
        finally
        {
            if (version == _loadVersion) IsLoading = false;
        }
    }

    // progress saving

    private void RecordProgress()
    {
        if (_progress is null) return;

        // A view that contains the last page counts as finished; otherwise remember where it starts
        var lastVisible = _view.Start + _view.Count - 1;
        var page = lastVisible >= PageCount - 1 ? PageCount - 1 : _view.Start;

        _progress.UpdatePage(page, PageCount, _time.GetUtcNow().UtcDateTime);
        _dirty = true;

        _saveDelay?.Cancel();
        var cts = _saveDelay = new CancellationTokenSource();
        _ = SaveAfterDelayAsync(cts.Token);
    }

    private async Task SaveAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(SaveDelay, token);
            await SaveNowAsync();
        }
        catch (OperationCanceledException)
        {
            // Another page turn restarted the timer, or the reader closed (which saves itself)
        }
    }

    private async Task SaveNowAsync()
    {
        var progress = _progress;
        if (progress is null || !_dirty) return;

        await _saveGate.WaitAsync();
        try
        {
            if (!_dirty) return;
            _dirty = false;

            var now = _time.GetUtcNow().UtcDateTime;

            if (_recent is { } recent)
            {
                // File outside the library: save to the RecentFile table.
                var copy = new RecentFile
                {
                    Id = recent.Id,
                    FilePath = recent.FilePath,
                    FileSize = recent.FileSize,
                    FileModifiedUtc = recent.FileModifiedUtc,
                    PageCount = recent.PageCount,
                    CurrentPage = progress.CurrentPage,
                    Status = progress.Status,
                    LastReadUtc = progress.LastReadUtc ?? now
                };

                await _recents.SaveAsync(copy);
                recent.Id = copy.Id;   // the next save updates instead of inserting
            }
            else
            {
                // Library comic: unchanged from before.
                var snapshot = new ReadingProgress
                {
                    Id = progress.Id,
                    ComicId = progress.ComicId,
                    CurrentPage = progress.CurrentPage,
                    Status = progress.Status,
                    LastReadUtc = progress.LastReadUtc,
                    CompletedUtc = progress.CompletedUtc
                };

                await _comics.SaveProgressAsync(snapshot);
                progress.Id = snapshot.Id;
            }
        }
        catch (Exception)
        {
            _dirty = true;   // best effort; the next page turn tries again
        }
        finally
        {
            _saveGate.Release();
        }
    }

    /// <summary> Saves any pending progress, then releases everything. Call this when leaving the reader </summary>
    public async Task CloseAsync()
    {
        _saveDelay?.Cancel();
        await SaveNowAsync();
        Dispose();
    }

    public void Dispose()
    {
        _loadVersion++;
        _saveDelay?.Cancel();
        _saveDelay = null;
        _progress = null;
        _prefs = null;
        _recent = null;
        _dirty = false;

        _cache?.Dispose();       // the cache first,
        _cache = null;
        _archive?.Dispose();     // then the archive
        _archive = null;

        _landscape.Clear();
        Bookmarks.Clear();
        NotifyBookmarksChanged();
        _view = default;
        LeftImage = null;
        RightImage = null;
        IsSpread = false;
        IsPairingShifted = false;
        PageCount = 0;
        CurrentIndex = 0;
        ViewSize = 1;
    }

    private int _turnsSinceCollect;
}
