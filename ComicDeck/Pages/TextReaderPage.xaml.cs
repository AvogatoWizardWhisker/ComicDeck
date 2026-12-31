using System.ComponentModel;
using System.Globalization;
using ComicDeck.Core.Input;
using ComicDeck.Services;
using ComicDeck.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.System;

namespace ComicDeck.Pages;

public sealed partial class TextReaderPage : Page, IReaderHost
{
    public TextReaderViewModel ViewModel { get; } = App.GetService<TextReaderViewModel>();

    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromSeconds(3.5) };
    private ReaderRequest? _launch;
    private bool _opened;
    private bool _syncingControls;
    private bool _syncingSlider;
    private bool _overBars;
    private bool _flyoutOpen;
    private bool _noteOpen;
    private bool _helpOpen;
    private bool _gamepadOverlayPinned;
    private CancellationTokenSource? _renderCts;

    public TextReaderPage()
    {
        InitializeComponent();
        Loaded += TextReaderPage_Loaded;

        ViewModel.ChapterChanged += OnChapterChanged;
        ViewModel.AppearanceChanged += OnAppearanceChanged;
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;

        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); HideOverlay(); };

        RootPage.AddHandler(UIElement.KeyDownEvent,
            new KeyEventHandler(RootPage_KeyDown), handledEventsToo: true);

        InitAppearanceControls();
        ApplyTheme();
    }

    public Task CloseAsync() => ViewModel.CloseAsync();

    private MainWindow? Shell => App.CurrentWindow as MainWindow;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        _launch = e.Parameter as ReaderRequest;
        Shell?.SetReaderMode(true);
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _hideTimer.Stop();
        _renderCts?.Cancel();
        _renderCts?.Dispose();
        _renderCts = null;

        ViewModel.ChapterChanged -= OnChapterChanged;
        ViewModel.AppearanceChanged -= OnAppearanceChanged;
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;

        Shell?.SetReaderMode(false);
        _ = ViewModel.CloseAsync();
    }

    private async void TextReaderPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (_launch is null || _opened) return;
        _opened = true;

        await ViewModel.OpenAsync(_launch.Path, _launch.ComicId);
        SyncSlider();
        RestartHideTimer();
    }

    private void InitAppearanceControls()
    {
        _syncingControls = true;
        try
        {
            FontFamilyBox.ItemsSource = TextReaderSettings.FontFamilies;
            FontFamilyBox.SelectedItem = TextReaderSettings.FontFamilies.Contains(ViewModel.FontFamily)
                ? ViewModel.FontFamily
                : TextReaderSettings.DefaultFontFamily;

            SelectByTag(LineSpacingBox, ViewModel.LineHeightMultiplier.ToString("0.0", CultureInfo.InvariantCulture));
            SelectByTag(ColumnWidthBox, ViewModel.ColumnWidth.ToString());
            SelectByTag(ThemeBox, ViewModel.ReadingTheme.ToString());
        }
        finally
        {
            _syncingControls = false;
        }
    }

    private static void SelectByTag(ComboBox box, string tag)
    {
        foreach (var item in box.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag as string, tag, StringComparison.OrdinalIgnoreCase))
            {
                box.SelectedItem = item;
                return;
            }
        }
        if (box.Items.Count > 0) box.SelectedIndex = 0;
    }

    private TextReaderPalette CurrentPalette()
    {
        var appTheme = Shell?.Content is FrameworkElement fe ? fe.ActualTheme : ActualTheme;
        return TextBlockRenderer.ResolvePalette(ViewModel.ReadingTheme, appTheme);
    }

    private void ApplyTheme()
    {
        var palette = CurrentPalette();
        RootPage.RequestedTheme = palette.RequestedTheme;
        RootPage.Background = new SolidColorBrush(palette.Background);
    }

    private void OnChapterChanged(object? sender, EventArgs e)
    {
        SyncSlider();
        RenderCurrentChapter(resetScroll: true);
    }

    private void OnAppearanceChanged(object? sender, EventArgs e)
    {
        ApplyTheme();
        var ratio = Scroller.ScrollableHeight > 0
            ? Scroller.VerticalOffset / Scroller.ScrollableHeight
            : 0.0;
        RenderCurrentChapter(resetScroll: false, preserveScrollRatio: ratio);
    }

    private void RenderCurrentChapter(bool resetScroll, double? preserveScrollRatio = null)
    {
        var chapter = ViewModel.CurrentChapter;
        if (chapter is null)
        {
            ChapterHost.Content = null;
            return;
        }

        _renderCts?.Cancel();
        _renderCts?.Dispose();
        var cts = _renderCts = new CancellationTokenSource();

        var palette = CurrentPalette();
        var options = new TextRenderOptions(
            ViewModel.FontSize,
            ViewModel.FontFamily,
            ViewModel.LineHeightMultiplier,
            (double)ViewModel.ColumnWidth,
            palette);

        ChapterHost.Content = TextBlockRenderer.RenderChapter(
            chapter,
            options,
            ViewModel.OpenResourceAsync,
            HandleLinkClicked,
            cts.Token);

        if (resetScroll)
        {
            Scroller.ChangeView(null, 0, null, disableAnimation: true);
        }
        else if (preserveScrollRatio is double r && r > 0)
        {
            Scroller.DispatcherQueue.TryEnqueue(() =>
            {
                if (Scroller.ScrollableHeight > 0)
                    Scroller.ChangeView(null, Scroller.ScrollableHeight * r, null, disableAnimation: true);
            });
        }
    }

    private async void HandleLinkClicked(string href)
    {
        if (await ViewModel.TryOpenInternalLinkAsync(href))
            return;

        if (Uri.TryCreate(href, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https")
        {
            try { await Launcher.LaunchUriAsync(uri); }
            catch (Exception) { }
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(TextReaderViewModel.CurrentIndex) or nameof(TextReaderViewModel.ChapterCount))
            SyncSlider();
    }

    private void SyncSlider()
    {
        _syncingSlider = true;
        try
        {
            ChapterSlider.IsEnabled = ViewModel.ChapterCount > 1;
            ChapterSlider.Maximum = Math.Max(ViewModel.ChapterCount, 2);
            ChapterSlider.Value = Math.Clamp(ViewModel.CurrentIndex + 1, 1, ChapterSlider.Maximum);
        }
        finally
        {
            _syncingSlider = false;
        }
    }

    // Navigation & HUD actions

    private void Back_Click(object sender, RoutedEventArgs e) => GoBack();

    private void GoBack()
    {
        if (Frame.CanGoBack) Frame.GoBack();
    }

    private void Fullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

    private void ToggleFullscreen() => Shell?.SetFullScreen(!(Shell?.IsFullScreen ?? false));

    private async void PrevChapter_Click(object sender, RoutedEventArgs e) => await ViewModel.PreviousChapterAsync();
    private async void NextChapter_Click(object sender, RoutedEventArgs e) => await ViewModel.NextChapterAsync();

    private async void ChapterSlider_ValueChanged(object sender, Microsoft.UI.Xaml.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_syncingSlider) return;
        await ViewModel.GoToChapterAsync((int)Math.Round(e.NewValue) - 1);
    }

    private async void TocItem_Click(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not TextTocEntry entry) return;
        TocFlyout.Hide();
        await ViewModel.GoToChapterAsync(entry.ChapterIndex);
    }

    // Appearance controls

    private void FontSmaller_Click(object sender, RoutedEventArgs e) => ViewModel.AdjustFontSize(-1);
    private void FontLarger_Click(object sender, RoutedEventArgs e) => ViewModel.AdjustFontSize(1);

    private void FontFamily_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingControls) return;
        if (FontFamilyBox.SelectedItem is string family)
            ViewModel.SetFontFamily(family);
    }

    private void LineSpacing_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingControls) return;
        if (LineSpacingBox.SelectedItem is ComboBoxItem { Tag: string tag }
            && double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            ViewModel.SetLineHeightMultiplier(value);
        }
    }

    private void ColumnWidth_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingControls) return;
        if (ColumnWidthBox.SelectedItem is ComboBoxItem { Tag: string tag }
            && Enum.TryParse<TextColumnWidth>(tag, out var width))
        {
            ViewModel.SetColumnWidth(width);
        }
    }

    private void Theme_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingControls) return;
        if (ThemeBox.SelectedItem is ComboBoxItem { Tag: string tag }
            && Enum.TryParse<TextReaderTheme>(tag, out var theme))
        {
            ViewModel.SetReadingTheme(theme);
        }
    }

    // Bookmarks & notes

    private async void Bookmark_Click(object sender, RoutedEventArgs e) => await ViewModel.ToggleBookmarkAsync();

    private async void Bookmark_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not BookmarkItem item) return;
        BookmarksFlyout.Hide();
        await ViewModel.GoToChapterAsync(item.PageIndex);
    }

    private async void AddNote_Click(object sender, RoutedEventArgs e)
    {
        BookmarksFlyout.Hide();
        await EditNoteAsync(ViewModel.CurrentIndex);
    }

    private async void EditNote_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not BookmarkItem item) return;
        BookmarksFlyout.Hide();
        await EditNoteAsync(item.PageIndex);
    }

    private async void DeleteBookmark_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is BookmarkItem item)
            await ViewModel.DeleteBookmarkAsync(item);
    }

    private async Task EditNoteAsync(int chapterIndex)
    {
        if (_noteOpen) return;
        _noteOpen = true;
        try
        {
            var existing = ViewModel.HasBookmarkAt(chapterIndex);
            var box = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MaxLength = 500,
                MinHeight = 100,
                PlaceholderText = "Write a note for this chapter",
                Text = ViewModel.NoteAt(chapterIndex) ?? string.Empty
            };

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = $"Note for chapter {chapterIndex + 1}",
                Content = box,
                PrimaryButtonText = "Save",
                SecondaryButtonText = existing ? "Remove note" : string.Empty,
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary
            };

            ShowOverlay();
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary && (existing || !string.IsNullOrWhiteSpace(box.Text)))
                await ViewModel.SetNoteAsync(chapterIndex, box.Text);
            else if (result == ContentDialogResult.Secondary)
                await ViewModel.SetNoteAsync(chapterIndex, null);
        }
        finally
        {
            _noteOpen = false;
        }
    }

    // Help

    private async void Help_Click(object sender, RoutedEventArgs e) => await ShowHelpAsync();

    private async Task ShowHelpAsync()
    {
        if (_helpOpen) return;
        _helpOpen = true;
        try
        {
            var rows = new (string Keys, string Action)[]
            {
                ("Up / Down / Wheel",   "Scroll, then previous / next chapter at the edge"),
                ("Space, Page Down",    "Scroll a screen, then next chapter"),
                ("Page Up",             "Scroll back, then previous chapter"),
                ("Left / Right",        "Previous / next chapter"),
                ("Home / End",          "First / last chapter"),
                ("T",                   "Table of contents"),
                ("Ctrl + / Ctrl −",     "Increase / decrease font size"),
                ("Ctrl + 0",            "Reset font size"),
                ("B",                   "Bookmark this chapter"),
                ("N",                   "Add or edit a note on this chapter"),
                ("F11",                 "Fullscreen"),
                ("Esc",                 "Leave fullscreen, then back to library"),
                ("? or F1",             "This help"),
            };

            var grid = new Grid { ColumnSpacing = 24, RowSpacing = 6 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            for (var i = 0; i < rows.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var key = new TextBlock { Text = rows[i].Keys, FontFamily = new FontFamily("Cascadia Code") };
                var action = new TextBlock { Text = rows[i].Action, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };
                Grid.SetRow(key, i);
                Grid.SetRow(action, i);
                Grid.SetColumn(action, 1);
                grid.Children.Add(key);
                grid.Children.Add(action);
            }

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Text reader shortcuts",
                CloseButtonText = "Close",
                DefaultButton = ContentDialogButton.Close,
                Content = new ScrollViewer { MaxHeight = 440, Content = grid }
            };

            ShowOverlay();
            await dialog.ShowAsync();
        }
        finally
        {
            _helpOpen = false;
        }
    }

    // Keyboard & scroll

    private async void OnAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (_noteOpen || FocusManager.GetFocusedElement(XamlRoot) is TextBox) return;
        args.Handled = true;

        switch (sender.Key)
        {
            case VirtualKey.Down:
                await AdvanceAsync(forward: true, fraction: 0.15);
                break;
            case VirtualKey.Up:
                await AdvanceAsync(forward: false, fraction: 0.15);
                break;
            case VirtualKey.Space:
            case VirtualKey.PageDown:
                await AdvanceAsync(forward: true);
                break;
            case VirtualKey.PageUp:
                await AdvanceAsync(forward: false);
                break;
            case VirtualKey.Left:
                await ViewModel.PreviousChapterAsync();
                break;
            case VirtualKey.Right:
                await ViewModel.NextChapterAsync();
                break;
            case VirtualKey.Home:
                await ViewModel.FirstChapterAsync();
                break;
            case VirtualKey.End:
                await ViewModel.LastChapterAsync();
                break;
            case VirtualKey.T:
                ShowOverlay();
                TocFlyout.ShowAt(TocButton);
                break;
            case VirtualKey.B:
                await ViewModel.ToggleBookmarkAsync();
                ShowOverlay();
                break;
            case VirtualKey.N:
                await EditNoteAsync(ViewModel.CurrentIndex);
                break;
            case VirtualKey.Add:
                ViewModel.AdjustFontSize(1);
                break;
            case VirtualKey.Subtract:
                ViewModel.AdjustFontSize(-1);
                break;
            case VirtualKey.Number0:
                ViewModel.SetFontSize(TextReaderSettings.DefaultFontSize);
                break;
            case VirtualKey.F11:
                ToggleFullscreen();
                break;
            case VirtualKey.F1:
                await ShowHelpAsync();
                break;
            case VirtualKey.Escape:
                if (Shell?.IsFullScreen == true) Shell.SetFullScreen(false);
                else GoBack();
                break;
        }
    }

    private async void RootPage_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_noteOpen || FocusManager.GetFocusedElement(XamlRoot) is TextBox) return;
        if ((int)e.Key != 191) return;

        var shift = InputKeyboardSource
            .GetKeyStateForCurrentThread(VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (!shift) return;

        e.Handled = true;
        await ShowHelpAsync();
    }

    private long _lastWheelTurn;

    private async void Scroller_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control))
        {
            var delta = e.GetCurrentPoint(Scroller).Properties.MouseWheelDelta;
            if (delta != 0)
            {
                e.Handled = true;
                ViewModel.AdjustFontSize(delta > 0 ? 1 : -1);
            }
            return;
        }

        var props = e.GetCurrentPoint(Scroller).Properties;
        if (props.MouseWheelDelta == 0) return;

        const double edge = 2;
        var forward = props.MouseWheelDelta < 0;
        var atEdge = forward
            ? Scroller.ScrollableHeight - Scroller.VerticalOffset <= edge
            : Scroller.VerticalOffset <= edge;

        if (!atEdge) return;

        if (Environment.TickCount64 - _lastWheelTurn < 500) return;
        _lastWheelTurn = Environment.TickCount64;

        e.Handled = true;
        if (forward) await ViewModel.NextChapterAsync();
        else await ViewModel.PreviousChapterAsync();
    }

    private async Task AdvanceAsync(bool forward, double fraction = 0.85)
    {
        const double edge = 4;
        var step = Math.Max(48, Scroller.ViewportHeight * fraction);

        if (forward)
        {
            if (Scroller.ScrollableHeight - Scroller.VerticalOffset > edge)
            {
                Scroller.ChangeView(null, Math.Min(Scroller.VerticalOffset + step, Scroller.ScrollableHeight), null);
                return;
            }
            await ViewModel.NextChapterAsync();
        }
        else
        {
            if (Scroller.VerticalOffset > edge)
            {
                Scroller.ChangeView(null, Math.Max(Scroller.VerticalOffset - step, 0), null);
                return;
            }
            await ViewModel.PreviousChapterAsync();
        }
    }

    // Gamepad

    private bool IsModalOpen =>
        _noteOpen || _helpOpen || _flyoutOpen || GamepadUiNavigator.HasOpenPopup(XamlRoot);

    private bool IsOverlayActive =>
        _gamepadOverlayPinned && TopBar.Visibility == Visibility.Visible;

    public void HandleGamepadDirection(GamepadDirection direction, bool fromDpad)
    {
        if (IsModalOpen)
        {
            GamepadUiNavigator.MoveFocus(XamlRoot, direction);
            return;
        }

        if (IsOverlayActive)
        {
            GamepadUiNavigator.MoveFocus(XamlRoot, direction);
            RestartHideTimer();
            return;
        }

        if (!fromDpad) return;

        _ = direction switch
        {
            GamepadDirection.Down => AdvanceAsync(forward: true, fraction: 0.15),
            GamepadDirection.Up => AdvanceAsync(forward: false, fraction: 0.15),
            GamepadDirection.Right => ViewModel.NextChapterAsync(),
            GamepadDirection.Left => ViewModel.PreviousChapterAsync(),
            _ => Task.CompletedTask
        };
    }

    public async void HandleGamepadButton(GamepadButton button)
    {
        if (IsModalOpen)
        {
            if (button == GamepadButton.A) GamepadUiNavigator.ActivateFocused(XamlRoot);
            else if (button == GamepadButton.B) GamepadUiNavigator.CloseTopPopup(XamlRoot);
            return;
        }

        if (IsOverlayActive && button == GamepadButton.A)
        {
            GamepadUiNavigator.ActivateFocused(XamlRoot);
            RestartHideTimer();
            return;
        }

        switch (button)
        {
            case GamepadButton.A:
                await AdvanceAsync(forward: true);
                break;
            case GamepadButton.B:
                if (Shell?.IsFullScreen == true) Shell.SetFullScreen(false);
                else if (TopBar.Visibility == Visibility.Visible)
                {
                    _gamepadOverlayPinned = false;
                    _hideTimer.Stop();
                    SetOverlayVisible(false);
                }
                else GoBack();
                break;
            case GamepadButton.X:
                await ViewModel.ToggleBookmarkAsync();
                ShowOverlay();
                break;
            case GamepadButton.LeftShoulder:
                await ViewModel.PreviousChapterAsync();
                break;
            case GamepadButton.RightShoulder:
                await ViewModel.NextChapterAsync();
                break;
            case GamepadButton.View:
                if (TopBar.Visibility == Visibility.Visible && _gamepadOverlayPinned)
                {
                    _gamepadOverlayPinned = false;
                    _hideTimer.Stop();
                    SetOverlayVisible(false);
                }
                else
                {
                    _gamepadOverlayPinned = true;
                    ShowOverlay();
                    GamepadUiNavigator.FocusFirst(TopBar);
                }
                break;
            case GamepadButton.Menu:
                ToggleFullscreen();
                break;
        }
    }

    public void HandleGamepadAxes(GamepadSnapshot snapshot, double deltaSeconds)
    {
        if (IsModalOpen || IsOverlayActive)
        {
            if (snapshot.RightX != 0 || snapshot.RightY != 0)
            {
                const double uiScrollSpeed = 900.0;
                GamepadUiNavigator.ScrollActive(
                    XamlRoot,
                    snapshot.RightX * uiScrollSpeed * deltaSeconds,
                    -snapshot.RightY * uiScrollSpeed * deltaSeconds);
            }
            return;
        }

        var panY = Math.Abs(snapshot.LeftY) >= Math.Abs(snapshot.RightY) ? snapshot.LeftY : snapshot.RightY;
        if (panY != 0 && Scroller.ScrollableHeight > 0)
        {
            const double scrollSpeed = 850.0;
            var targetY = Math.Clamp(Scroller.VerticalOffset - panY * scrollSpeed * deltaSeconds, 0, Scroller.ScrollableHeight);
            Scroller.ChangeView(null, targetY, null, disableAnimation: true);
        }
    }

    // Overlay visibility

    private void Scroller_Tapped(object sender, TappedRoutedEventArgs e)
    {
        // Avoid toggling HUD if the user is clicking inside a hyperlink or selecting text.
        if (e.OriginalSource is RichTextBlock rtb && !string.IsNullOrEmpty(rtb.SelectedText))
            return;

        if (TopBar.Visibility == Visibility.Visible)
            HideOverlay();
        else
            ShowOverlay();
    }

    private void Bars_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _overBars = true;
        _hideTimer.Stop();
    }

    private void Bars_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _overBars = false;
        RestartHideTimer();
    }

    private void Flyout_Opened(object sender, object e)
    {
        _flyoutOpen = true;
        _hideTimer.Stop();
    }

    private void Flyout_Closed(object sender, object e)
    {
        _flyoutOpen = false;
        RestartHideTimer();
    }

    private void ShowOverlay()
    {
        SetOverlayVisible(true);
        RestartHideTimer();
    }

    private void HideOverlay()
    {
        if (_overBars || _flyoutOpen || _noteOpen || _helpOpen || _gamepadOverlayPinned) return;
        SetOverlayVisible(false);
    }

    private void SetOverlayVisible(bool visible)
    {
        var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        TopBar.Visibility = visibility;
        BottomBar.Visibility = visibility;
    }

    private void RestartHideTimer()
    {
        _hideTimer.Stop();
        if (!_overBars && !_flyoutOpen && !_noteOpen && !_helpOpen && !_gamepadOverlayPinned)
            _hideTimer.Start();
    }
}
