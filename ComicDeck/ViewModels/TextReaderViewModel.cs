using Microsoft.UI.Xaml;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using ComicDeck.Core.Archives;
using ComicDeck.Core.Epub;
using ComicDeck.Core.Library;
using ComicDeck.Core.Models;
using ComicDeck.Services;

namespace ComicDeck.ViewModels;

public sealed class TextTocEntry
{
    public TextTocEntry(string title, int chapterIndex, int depth, bool isCurrent)
    {
        Title = title;
        ChapterIndex = chapterIndex;
        Depth = depth;
        IsCurrent = isCurrent;
    }

    public string Title { get; }
    public int ChapterIndex { get; }
    public int Depth { get; }
    public bool IsCurrent { get; }
    public Thickness IndentMargin => new(Depth * 16.0, 0, 0, 0);
}

public sealed partial class TextReaderViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1.5);

    private readonly IComicRepository _comics;
    private readonly IRecentFileRepository _recents;
    private readonly IBookmarkRepository _bookmarkRepo;
    private readonly TextReaderSettings _settings;
    private readonly TimeProvider _time;

    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly SemaphoreSlim _bookmarkGate = new(1, 1);
    private readonly object _chapterLoadSync = new();

    private EpubTextDocument? _document;
    private ReadingProgress? _progress;
    private RecentFile? _recent;
    private int _comicId;
    private string _prefsPath = string.Empty;
    private int _loadVersion;
    private bool _dirty;
    private CancellationTokenSource? _saveDelay;
    private CancellationTokenSource? _chapterLoadCts;

    public ObservableCollection<BookmarkItem> Bookmarks { get; } = new();
    public ObservableCollection<TextTocEntry> TocItems { get; } = new();

    public event EventHandler? ChapterChanged;
    public event EventHandler? AppearanceChanged;

    public TextReaderViewModel(
        IComicRepository comics,
        IRecentFileRepository recents,
        IBookmarkRepository bookmarkRepo,
        TextReaderSettings settings,
        TimeProvider time)
    {
        _comics = comics;
        _recents = recents;
        _bookmarkRepo = bookmarkRepo;
        _settings = settings;
        _time = time;

        Title = string.Empty;
        ChapterTitle = string.Empty;
        FontSize = settings.FontSize;
        FontFamily = settings.FontFamily;
        LineHeightMultiplier = settings.LineHeightMultiplier;
        ColumnWidth = settings.ColumnWidth;
        ReadingTheme = settings.Theme;
    }

    [ObservableProperty]
    public partial string Title { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChapterStatusText))]
    public partial string ChapterTitle { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChapterStatusText))]
    [NotifyPropertyChangedFor(nameof(BookmarkGlyph))]
    [NotifyPropertyChangedFor(nameof(IsChapterBookmarked))]
    public partial int CurrentIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChapterStatusText))]
    public partial int ChapterCount { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FontSizeText))]
    public partial double FontSize { get; set; }

    [ObservableProperty]
    public partial string FontFamily { get; set; }

    [ObservableProperty]
    public partial double LineHeightMultiplier { get; set; }

    [ObservableProperty]
    public partial TextColumnWidth ColumnWidth { get; set; }

    [ObservableProperty]
    public partial TextReaderTheme ReadingTheme { get; set; }

    public EpubChapter? CurrentChapter { get; private set; }
    public bool HasError => ErrorMessage is not null;
    public string FontSizeText => $"{Math.Round(FontSize)} pt";

    public string ChapterStatusText =>
        ChapterCount == 0 ? string.Empty
        : string.IsNullOrWhiteSpace(ChapterTitle) ? $"Chapter {CurrentIndex + 1} / {ChapterCount}"
        : $"{CurrentIndex + 1} / {ChapterCount} · {ChapterTitle}";

    public bool IsChapterBookmarked => Bookmarks.Any(b => b.PageIndex == CurrentIndex);
    public string BookmarkGlyph => IsChapterBookmarked ? "\uE735" : "\uE734";
    public int BookmarkCount => Bookmarks.Count;
    public bool HasBookmarks => Bookmarks.Count > 0;
    public bool HasNoBookmarks => Bookmarks.Count == 0;
    public bool HasBookmarkAt(int chapter) => Bookmarks.Any(b => b.PageIndex == chapter);
    public string? NoteAt(int chapter) => Bookmarks.FirstOrDefault(b => b.PageIndex == chapter)?.Note;

    public async Task OpenAsync(string path, int? comicId)
    {
        Dispose();
        var token = _loadVersion;

        ErrorMessage = null;
        IsLoading = true;
        Title = Path.GetFileNameWithoutExtension(path);

        EpubTextDocument doc;
        try
        {
            doc = await Task.Run(() => EpubTextDocument.Open(path));
        }
        catch (ArchiveException ex)
        {
            ErrorMessage = ex.Message;
            IsLoading = false;
            return;
        }

        if (token != _loadVersion)
        {
            doc.Dispose();
            return;
        }

        _document = doc;
        if (!string.IsNullOrWhiteSpace(doc.Metadata.Title))
            Title = doc.Metadata.Title;

        ChapterCount = doc.Chapters.Count;
        _comicId = comicId ?? 0;
        _prefsPath = comicId is null ? path : string.Empty;

        await LoadBookmarksAsync();
        if (token != _loadVersion) return;

        var start = 0;
        if (comicId is int id)
        {
            var progress = await LoadProgressAsync(id);
            if (token != _loadVersion) return;
            _progress = progress;
            if (progress.Status == ReadStatus.InProgress)
                start = Math.Clamp(progress.CurrentPage, 0, Math.Max(ChapterCount - 1, 0));
        }
        else
        {
            var recent = await LoadRecentAsync(path, ChapterCount);
            if (token != _loadVersion) return;
            _recent = recent;
            _progress = new ReadingProgress
            {
                CurrentPage = recent.CurrentPage,
                Status = recent.Status,
                LastReadUtc = recent.LastReadUtc
            };
            if (recent.Status == ReadStatus.InProgress)
                start = Math.Clamp(recent.CurrentPage, 0, Math.Max(ChapterCount - 1, 0));
        }

        RebuildToc(start);
        await GoToChapterAsync(start, track: false);
    }

    public Task<Stream?> OpenResourceAsync(string archivePath, CancellationToken cancellationToken) =>
        _document is null ? Task.FromResult<Stream?>(null) : _document.OpenResourceAsync(archivePath, cancellationToken);

    public Task NextChapterAsync() =>
        CurrentIndex + 1 < ChapterCount ? GoToChapterAsync(CurrentIndex + 1) : Task.CompletedTask;

    public Task PreviousChapterAsync() =>
        CurrentIndex - 1 >= 0 ? GoToChapterAsync(CurrentIndex - 1) : Task.CompletedTask;

    public Task FirstChapterAsync() => ChapterCount > 0 ? GoToChapterAsync(0) : Task.CompletedTask;
    public Task LastChapterAsync() => ChapterCount > 0 ? GoToChapterAsync(ChapterCount - 1) : Task.CompletedTask;

    public async Task GoToChapterAsync(int index, bool track = true)
    {
        var doc = _document;
        if (doc is null || ChapterCount == 0) return;

        var target = Math.Clamp(index, 0, ChapterCount - 1);
        int version;
        CancellationTokenSource chapterLoadCts;
        lock (_chapterLoadSync)
        {
            version = ++_loadVersion;
            var previousChapterLoadCts = _chapterLoadCts;
            chapterLoadCts = _chapterLoadCts = new CancellationTokenSource();
            previousChapterLoadCts?.Cancel();
        }
        IsLoading = true;
        ErrorMessage = null;

        try
        {
            var chapter = await doc.LoadChapterAsync(target, chapterLoadCts.Token);
            if (version != _loadVersion) return;

            CurrentIndex = target;
            CurrentChapter = chapter;
            ChapterTitle = chapter.Title ?? $"Chapter {target + 1}";
            RebuildToc(target);

            if (track)
                RecordProgress();

            ChapterChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (ArchiveException ex)
        {
            if (version != _loadVersion) return;
            ErrorMessage = ex.Message;
        }
        catch (OperationCanceledException) when (version != _loadVersion || chapterLoadCts.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (version != _loadVersion)
        {
        }
        finally
        {
            if (version == _loadVersion)
                IsLoading = false;

            lock (_chapterLoadSync)
            {
                if (ReferenceEquals(_chapterLoadCts, chapterLoadCts))
                    _chapterLoadCts = null;

                chapterLoadCts.Dispose();
            }
        }
    }

    public async Task<bool> TryOpenInternalLinkAsync(string href)
    {
        if (_document is null || CurrentChapter is null) return false;
        var resolved = _document.ResolveLink(CurrentChapter.ArchivePath, href);
        if (resolved is null) return false;

        await GoToChapterAsync(resolved.Value.ChapterIndex);
        return true;
    }

    // Appearance settings

    public void AdjustFontSize(double delta) => SetFontSize(FontSize + delta);

    public void SetFontSize(double value)
    {
        var clamped = Math.Clamp(value, TextReaderSettings.MinFontSize, TextReaderSettings.MaxFontSize);
        if (Math.Abs(clamped - FontSize) < 0.01) return;
        FontSize = clamped;
        _settings.FontSize = clamped;
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetFontFamily(string family)
    {
        if (string.IsNullOrWhiteSpace(family) || family == FontFamily) return;
        FontFamily = family;
        _settings.FontFamily = family;
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetLineHeightMultiplier(double value)
    {
        if (Math.Abs(value - LineHeightMultiplier) < 0.01) return;
        LineHeightMultiplier = value;
        _settings.LineHeightMultiplier = value;
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetColumnWidth(TextColumnWidth width)
    {
        if (width == ColumnWidth) return;
        ColumnWidth = width;
        _settings.ColumnWidth = width;
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetReadingTheme(TextReaderTheme theme)
    {
        if (theme == ReadingTheme) return;
        ReadingTheme = theme;
        _settings.Theme = theme;
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
    }

    // Bookmarks

    private void NotifyBookmarksChanged()
    {
        OnPropertyChanged(nameof(BookmarkGlyph));
        OnPropertyChanged(nameof(IsChapterBookmarked));
        OnPropertyChanged(nameof(BookmarkCount));
        OnPropertyChanged(nameof(HasBookmarks));
        OnPropertyChanged(nameof(HasNoBookmarks));
    }

    private async Task LoadBookmarksAsync()
    {
        Bookmarks.Clear();
        try
        {
            var rows = await _bookmarkRepo.GetAsync(_comicId, _prefsPath);
            foreach (var row in rows.Where(r => r.PageIndex < ChapterCount).OrderBy(r => r.PageIndex))
                Bookmarks.Add(new BookmarkItem(row));
        }
        catch (Exception) { }
        NotifyBookmarksChanged();
    }

    public async Task ToggleBookmarkAsync()
    {
        if (_document is null) return;
        await _bookmarkGate.WaitAsync();
        try
        {
            var existing = Bookmarks.FirstOrDefault(b => b.PageIndex == CurrentIndex);
            if (existing is not null)
            {
                await _bookmarkRepo.DeleteAsync(existing.Id);
                Bookmarks.Remove(existing);
            }
            else
            {
                await AddBookmarkCoreAsync(CurrentIndex, null);
            }
        }
        catch (Exception) { }
        finally
        {
            _bookmarkGate.Release();
            NotifyBookmarksChanged();
        }
    }

    public async Task SetNoteAsync(int chapterIndex, string? note)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        await _bookmarkGate.WaitAsync();
        try
        {
            var existing = Bookmarks.FirstOrDefault(b => b.PageIndex == chapterIndex);
            if (existing is null)
            {
                await AddBookmarkCoreAsync(chapterIndex, note);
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

    private async Task AddBookmarkCoreAsync(int chapterIndex, string? note)
    {
        var bookmark = new Bookmark
        {
            ComicId = _comicId,
            FilePath = _prefsPath,
            PageIndex = chapterIndex,
            Note = note,
            CreatedUtc = _time.GetUtcNow().UtcDateTime
        };
        await _bookmarkRepo.SaveAsync(bookmark);

        var i = 0;
        while (i < Bookmarks.Count && Bookmarks[i].PageIndex < chapterIndex) i++;
        Bookmarks.Insert(i, new BookmarkItem(bookmark));
    }

    // TOC

    private void RebuildToc(int currentChapter)
    {
        TocItems.Clear();
        if (_document is null) return;
        FlattenToc(_document.TableOfContents, 0, currentChapter);
    }

    private void FlattenToc(IReadOnlyList<EpubTocItem> items, int depth, int currentChapter)
    {
        foreach (var item in items)
        {
            TocItems.Add(new TextTocEntry(item.Title, item.ChapterIndex, depth, item.ChapterIndex == currentChapter));
            if (item.Children.Count > 0)
                FlattenToc(item.Children, Math.Min(depth + 1, 4), currentChapter);
        }
    }

    // Progress

    private async Task<ReadingProgress> LoadProgressAsync(int comicId)
    {
        try { return await _comics.GetProgressAsync(comicId) ?? new ReadingProgress { ComicId = comicId }; }
        catch (Exception) { return new ReadingProgress { ComicId = comicId }; }
    }

    private async Task<RecentFile> LoadRecentAsync(string path, int chapterCount)
    {
        RecentFile recent;
        try { recent = await _recents.GetByPathAsync(path) ?? new RecentFile { FilePath = path }; }
        catch (Exception) { recent = new RecentFile { FilePath = path }; }

        try
        {
            var info = new FileInfo(path);
            recent.FileSize = info.Length;
            recent.FileModifiedUtc = info.LastWriteTimeUtc;
        }
        catch (Exception) { }

        recent.PageCount = chapterCount;
        return recent;
    }

    private void RecordProgress()
    {
        if (_progress is null) return;
        _progress.UpdatePage(CurrentIndex, ChapterCount, _time.GetUtcNow().UtcDateTime);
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
        catch (OperationCanceledException) { }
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
                recent.Id = copy.Id;
            }
            else
            {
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
            _dirty = true;
        }
        finally
        {
            _saveGate.Release();
        }
    }

    public async Task CloseAsync()
    {
        _saveDelay?.Cancel();
        await SaveNowAsync();
        Dispose();
    }

    public void Dispose()
    {
        lock (_chapterLoadSync)
        {
            _loadVersion++;
            var chapterLoadCts = _chapterLoadCts;
            _chapterLoadCts = null;
            chapterLoadCts?.Cancel();
        }
        _saveDelay?.Cancel();
        _saveDelay = null;
        _progress = null;
        _recent = null;
        _dirty = false;

        _document?.Dispose();
        _document = null;
        CurrentChapter = null;

        TocItems.Clear();
        Bookmarks.Clear();
        NotifyBookmarksChanged();
        ChapterCount = 0;
        CurrentIndex = 0;
        ChapterTitle = string.Empty;
    }
}
