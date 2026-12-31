using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Input;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.ComponentModel;
using Windows.Foundation;
using Windows.Foundation.Collections;
using ComicDeck.Core.Input;
using ComicDeck.Core.Models;
using ComicDeck.Core.Utilities;
using ComicDeck.ViewModels;
using ComicDeck.Services;
using Windows.System;

namespace ComicDeck.Pages
{
    public sealed partial class ReaderPage : Page, IReaderHost
    {
        private const double ZoomHeadroom = 1.0;   // decode this much larger than the screen, so zoom stays sharp
        private const double DoubleTapZoom = 1.5;

        public ReaderViewModel ViewModel { get; } = App.GetService<ReaderViewModel>();

        private readonly DispatcherTimer _tapTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
        private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromSeconds(3) };

        private ReaderRequest? _launch;
        private bool _opened;
        private bool _syncingSlider;
        private bool _overBars, _flyoutOpen, _overlayArmed;
        private Point _lastPointer;

        private bool _noteOpen;
        private bool _gamepadOverlayPinned;
        public ReaderPage()
        {
            InitializeComponent();
            Loaded += ReaderPage_Loaded;

            ViewModel.DisplayChanged += OnDisplayChanged;
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;

            _tapTimer.Tick += (_, _) => { _tapTimer.Stop(); ToggleOverlay(); };
            _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); HideOverlay(); };

            RootPage.AddHandler(UIElement.PointerMovedEvent,
                new PointerEventHandler(RootPage_PointerMoved), handledEventsToo: true);

            RootPage.AddHandler(UIElement.KeyDownEvent,
                new KeyEventHandler(RootPage_KeyDown), handledEventsToo: true);

            UpdateFitChecks();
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
            _gamepadOverlayPinned = false;
            _tapTimer.Stop();
            _hideTimer.Stop();
            ViewModel.DisplayChanged -= OnDisplayChanged;
            ViewModel.PropertyChanged -= OnViewModelPropertyChanged;

            Shell?.SetReaderMode(false);
            _ = ViewModel.CloseAsync();
        }

        private async void ReaderPage_Loaded(object sender, RoutedEventArgs e)
        {
           if (_launch is null || _opened) return;
            _opened = true;
            
            await ViewModel.OpenAsync(_launch.Path, _launch.ComicId, fit => CurrentRequest(fit));
            UpdateFitChecks();

            _overlayArmed = true;   // page changes while opening must not hide the bars
            RestartHideTimer();
        }

        private async void ResetPrefs_Click(object sender, RoutedEventArgs e)
        {
            await ViewModel.ResetPrefsAsync(fit => CurrentRequest(fit));
            UpdateFitChecks();
        }

        // sizing and layout

        private DecodeRequest CurrentRequest(FitMode? fit = null) => DecodeRequest.ForFit(
            fit ?? ViewModel.FitMode,
            Scroller.ActualWidth,
            Scroller.ActualHeight,
            XamlRoot?.RasterizationScale ?? 1.0,
            ZoomHeadroom);

        private async void Scroller_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ApplyLayout(resetView: false);
            await ViewModel.UpdateRequestAsync(CurrentRequest());
        }

        private void OnDisplayChanged(object? sender, EventArgs e) => ApplyLayout(resetView: true);

        private void ApplyLayout(bool resetView)
        {
            var width = Scroller.ActualWidth;
            var height = Scroller.ActualHeight;
            if (width <= 0 || height <= 0) return;

            var count = ViewModel.IsSpread ? 2 : 1;

            // The host is at least as big as the viewport, so smaller pages stay centred.
            PageHost.MinWidth = width;
            PageHost.MinHeight = height;

            var maxWidth = double.PositiveInfinity;
            var maxHeight = double.PositiveInfinity;
            var stretch = Stretch.Uniform;

            switch (ViewModel.FitMode)
            {
                case FitMode.FitPage:
                    maxWidth = width / count;
                    maxHeight = height;
                    break;
                case FitMode.FitWidth:
                    maxWidth = width / count;
                    break;
                case FitMode.FitHeight:
                    maxHeight = height;
                    break;
                case FitMode.OriginalSize:
                    stretch = Stretch.None;
                    break;
            }

            foreach (var image in new[] { LeftPage, RightPage })
            {
                image.MaxWidth = maxWidth;
                image.MaxHeight = maxHeight;
                image.Stretch = stretch;
            }

            if (ViewModel.IsSpread)
            {
                // Pages touch in the middle.
                Grid.SetColumn(LeftPage, 1);
                Grid.SetColumnSpan(LeftPage, 1);
                LeftPage.HorizontalAlignment = HorizontalAlignment.Right;

                Grid.SetColumn(RightPage, 2);
                RightPage.HorizontalAlignment = HorizontalAlignment.Left;
                RightPage.Visibility = Visibility.Visible;
            }
            else
            {
                Grid.SetColumn(LeftPage, 1);
                Grid.SetColumnSpan(LeftPage, 2);
                LeftPage.HorizontalAlignment = HorizontalAlignment.Center;
                RightPage.Visibility = Visibility.Collapsed;
            }

            if (resetView)
            {
                Scroller.UpdateLayout();
                var x = ViewModel.IsRightToLeft ? Scroller.ScrollableWidth : 0;
                var y = _landAtBottom ? Scroller.ScrollableHeight : 0;
                Scroller.ChangeView(x, y, 1f, disableAnimation: true);
            }
        }

        // keyboard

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
                case VirtualKey.Right:
                    await AdvanceAsync(forward: !ViewModel.IsRightToLeft, fraction: 0.15);
                    break;
                case VirtualKey.Left:
                    await AdvanceAsync(forward: ViewModel.IsRightToLeft, fraction: 0.15);
                    break;
                case VirtualKey.Space:
                case VirtualKey.PageDown:
                    await AdvanceAsync(forward: true);
                    break;
                case VirtualKey.PageUp:
                    await AdvanceAsync(forward: false);
                    break;
                case VirtualKey.Home:
                    await ViewModel.FirstAsync();
                    break;
                case VirtualKey.End:
                    await ViewModel.LastAsync();
                    break;
                case VirtualKey.Escape:
                    if (Shell?.IsFullScreen == true) Shell.SetFullScreen(false);
                    else GoBack();
                    break;
                case VirtualKey.F11:
                    ToggleFullscreen();
                    break;
                case VirtualKey.D:
                    await ViewModel.SetDoublePageAsync(!ViewModel.IsDoublePage);
                    break;
                case VirtualKey.R:
                    await ViewModel.ToggleDirectionAsync();
                    break;
                case VirtualKey.F:
                    await SetFitAsync((FitMode)(((int)ViewModel.FitMode + 1) % 4));
                    break;
                case VirtualKey.S:
                    await ViewModel.SetPairingShiftAsync(!ViewModel.IsPairingShifted);
                    break;
                case VirtualKey.F1:
                    await ShowHelpAsync();
                    break;
                case VirtualKey.B:
                    await ViewModel.ToggleBookmarkAsync();
                    ShowOverlay();  // so the toggle state is visible
                    break;
                case VirtualKey.N:
                    await EditNoteAsync(ViewModel.BookmarkTargetPage);
                    break;
            }
        }

        // gamepad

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

            // Left stick drives smooth analog panning in HandleGamepadAxes; only D-pad steps pages.
            if (!fromDpad) return;

            _ = direction switch
            {
                GamepadDirection.Down => AdvanceAsync(forward: true, fraction: 0.15),
                GamepadDirection.Up => AdvanceAsync(forward: false, fraction: 0.15),
                GamepadDirection.Right => AdvanceAsync(forward: !ViewModel.IsRightToLeft, fraction: 0.15),
                GamepadDirection.Left => AdvanceAsync(forward: ViewModel.IsRightToLeft, fraction: 0.15),
                _ => Task.CompletedTask
            };
        }

        public async void HandleGamepadButton(GamepadButton button)
        {
            if (IsModalOpen)
            {
                switch (button)
                {
                    case GamepadButton.A:
                        GamepadUiNavigator.ActivateFocused(XamlRoot);
                        break;
                    case GamepadButton.B:
                        GamepadUiNavigator.CloseTopPopup(XamlRoot);
                        break;
                }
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
                case GamepadButton.Y:
                    await ViewModel.SetDoublePageAsync(!ViewModel.IsDoublePage);
                    break;
                case GamepadButton.LeftShoulder:
                    await ViewModel.PreviousAsync();
                    break;
                case GamepadButton.RightShoulder:
                    await ViewModel.NextAsync();
                    break;
                case GamepadButton.LeftThumbstick:
                    await SetFitAsync((FitMode)(((int)ViewModel.FitMode + 1) % 4));
                    break;
                case GamepadButton.RightThumbstick:
                    ToggleCenterZoom();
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

            // Smooth analog panning from either stick (supports one-handed couch reading).
            var panX = Math.Abs(snapshot.LeftX) >= Math.Abs(snapshot.RightX) ? snapshot.LeftX : snapshot.RightX;
            var panY = Math.Abs(snapshot.LeftY) >= Math.Abs(snapshot.RightY) ? snapshot.LeftY : snapshot.RightY;

            // Smooth exponential zoom from triggers (RT zooms in, LT zooms out), anchored at viewport center.
            var zoomAxis = snapshot.RightTrigger - snapshot.LeftTrigger;
            if (Math.Abs(zoomAxis) > 0.01 && Scroller.ViewportWidth > 0 && Scroller.ViewportHeight > 0)
            {
                const double zoomRate = 1.4;
                var currentZoom = Scroller.ZoomFactor;
                var targetZoom = (float)Math.Clamp(
                    currentZoom * Math.Exp(zoomAxis * zoomRate * deltaSeconds),
                    Scroller.MinZoomFactor,
                    Scroller.MaxZoomFactor);

                if (Math.Abs(targetZoom - currentZoom) > 0.001f)
                {
                    var centerX = Scroller.ViewportWidth / 2.0;
                    var centerY = Scroller.ViewportHeight / 2.0;
                    var contentX = (Scroller.HorizontalOffset + centerX) / currentZoom;
                    var contentY = (Scroller.VerticalOffset + centerY) / currentZoom;
                    Scroller.ChangeView(
                        contentX * targetZoom - centerX,
                        contentY * targetZoom - centerY,
                        targetZoom,
                        disableAnimation: true);
                }
            }

            if (panX != 0 || panY != 0)
            {
                const double panSpeed = 950.0;
                var targetX = Scroller.ScrollableWidth > 0
                    ? Math.Clamp(Scroller.HorizontalOffset + panX * panSpeed * deltaSeconds, 0, Scroller.ScrollableWidth)
                    : (double?)null;
                var targetY = Scroller.ScrollableHeight > 0
                    ? Math.Clamp(Scroller.VerticalOffset - panY * panSpeed * deltaSeconds, 0, Scroller.ScrollableHeight)
                    : (double?)null;

                if (targetX.HasValue || targetY.HasValue)
                    Scroller.ChangeView(targetX, targetY, null, disableAnimation: true);
            }
        }

        private void ToggleCenterZoom()
        {
            if (Scroller.ZoomFactor > 1.05f)
            {
                Scroller.ChangeView(null, null, 1f);
                return;
            }

            var centerX = Scroller.ViewportWidth / 2.0;
            var centerY = Scroller.ViewportHeight / 2.0;
            var zoom = (float)DoubleTapZoom;
            var contentX = (Scroller.HorizontalOffset + centerX) / Scroller.ZoomFactor;
            var contentY = (Scroller.VerticalOffset + centerY) / Scroller.ZoomFactor;
            Scroller.ChangeView(contentX * zoom - centerX, contentY * zoom - centerY, zoom);
        }

        private async void Bookmark_Click(object sender, RoutedEventArgs e) =>
            await ViewModel.ToggleBookmarkAsync();

        private async void Bookmark_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is not BookmarkItem bookmark) return;
            BookmarksFlyout.Hide();
                await ViewModel.GoToAsync(bookmark.PageIndex);
        }

        private async void AddNote_Click(object sender, RoutedEventArgs e)
        {
            BookmarksFlyout.Hide();
            await EditNoteAsync(ViewModel.BookmarkTargetPage);
        }

        private async void EditNote_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is not BookmarkItem bookmark) return;
            BookmarksFlyout.Hide();
            await EditNoteAsync(bookmark.PageIndex);
        }

        private async void DeleteBookmark_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is BookmarkItem bookmark)
                await ViewModel.DeleteBookmarkAsync(bookmark);
        }

        private async Task EditNoteAsync(int pageIndex)
        {
            if (_noteOpen) return;
            _noteOpen = true;
            try
            {
                var existing = ViewModel.HasBookmarkAt(pageIndex);
                var box = new TextBox
                {
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.Wrap,
                    MaxLength = 500,
                    MinHeight = 100,
                    PlaceholderText = "Write a note for this page",
                    Text = ViewModel.NoteAt(pageIndex) ?? string.Empty
                };

                var dialog = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = $"Note for page {pageIndex + 1}",
                    Content = box,
                    PrimaryButtonText = "Save",
                    SecondaryButtonText = existing ? "Remove note" : string.Empty,
                    CloseButtonText = "Cancel",
                    DefaultButton = ContentDialogButton.Primary
                };

                ShowOverlay();
                var result = await dialog.ShowAsync();

                if (result == ContentDialogResult.Primary)
                {
                    if (existing || !string.IsNullOrWhiteSpace(box.Text))   // empty text on a new page does nothing
                        await ViewModel.SetNoteAsync(pageIndex, box.Text);
                }
                else if (result == ContentDialogResult.Secondary)
                {
                    await ViewModel.SetNoteAsync(pageIndex, null);  // clears the note, keeps the bookmark
                }
            }
            finally
            {
                _noteOpen = false;
            }
        }

        private async void Shift_Click(object sender, RoutedEventArgs e) =>
            await ViewModel.SetPairingShiftAsync(ShiftToggle.IsChecked == true);

        private bool _helpOpen;

        private async void Help_Click(object sender, RoutedEventArgs e) => await ShowHelpAsync();

        private async Task ShowHelpAsync()
        {
            if (_helpOpen) return;
            _helpOpen = true;
            try
            {
                var rows = new (string Keys, string Action)[]
                {
                    ("Left / Right",            "Scroll, then turn the page (reversed for right-to-left)"),
                    ("Up / Down",               "Scroll, then previous / next page"),
                    ("Space, Page Down",        "Scroll a screen, then next page"),
                    ("Page Up",                 "Scroll back a screen, then previous page"),
                    ("Home / End",              "First / Last page"),
                    ("Mouse wheel",             "Scroll, then turn the page at the edge"),
                    ("Click left / right",      "Previous / next page"),
                    ("Double-click centre",     "Zoom in or out"),
                    ("Ctrl + wheel",            "Zoom"),
                    ("Drag",                    "Pan a zoomed page"),
                    ("D",                       "Two pages on / off"),
                    ("B",                       "Bookmark this page"),
                    ("N",                       "Add or edit a note on this page"),
                    ("S",                       "Shift page pairing"),
                    ("R",                       "Reading direction"),
                    ("F",                       "Cycle page fit"),
                    ("F11",                     "Fullscreen"),
                    ("Esc",                     "Leave fullscreen, then back to the library"),
                    ("? or F1",                 "This help"),
                };

                var grid = BuildShortcutGrid(rows);

                var controllerRows = new (string Keys, string Action)[]
                {
                    ("D-pad Left / Right",      "Scroll, then turn the page (reversed for right-to-left)"),
                    ("D-pad Up / Down",         "Scroll, then previous / next page"),
                    ("Left / Right stick",      "Smooth pan and scroll"),
                    ("LT / RT",                 "Zoom out / in"),
                    ("LB / RB",                 "Previous / next page"),
                    ("A (Cross)",               "Scroll a screen, then next page (or select toolbar button)"),
                    ("B (Circle)",              "Leave fullscreen, close toolbar, then back to library"),
                    ("X (Square)",              "Bookmark this page"),
                    ("Y (Triangle)",            "Two pages on / off"),
                    ("L3 / R3",                 "Cycle page fit / toggle zoom"),
                    ("View / Share",            "Show or hide toolbar"),
                    ("Menu / Options",          "Fullscreen"),
                };

                var panel = new StackPanel { Spacing = 16 };
                panel.Children.Add(grid);
                panel.Children.Add(new TextBlock
                {
                    Text = "Controller controls",
                    Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"]
                });
                panel.Children.Add(BuildShortcutGrid(controllerRows));

                var dialog = new ContentDialog
                {
                    XamlRoot = XamlRoot,
                    Title = "Keyboard & controller shortcuts",
                    CloseButtonText = "Close",
                    DefaultButton = ContentDialogButton.Close,
                    Content = new ScrollViewer { MaxHeight = 480, Content = panel }
                };

                ShowOverlay();  // keep the bars up while the dialog is open
                await dialog.ShowAsync();
            }
            finally
            {
                _helpOpen = false;
            }
        }

        private static Grid BuildShortcutGrid((string Keys, string Action)[] rows)
        {
            var grid = new Grid { ColumnSpacing = 24, RowSpacing = 6 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            for (var i = 0; i < rows.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var keys = new TextBlock
                {
                    Text = rows[i].Keys,
                    FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Cascadia Code"),
                    FontWeight = Microsoft.UI.Text.FontWeights.Normal
                };
                var action = new TextBlock { Text = rows[i].Action, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };

                Grid.SetRow(keys, i);
                Grid.SetRow(action, i);
                Grid.SetColumn(action, 1);
                grid.Children.Add(keys);
                grid.Children.Add(action);
            }

            return grid;
        }

        private async void RootPage_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (_noteOpen) return;

            //  191 is the "/" key on US layout, so Shift+/ gives "?"
            if ((int)e.Key != 191) return;

            var shift = InputKeyboardSource
                .GetKeyStateForCurrentThread(VirtualKey.Shift)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (!shift) return;

            e.Handled = true;
            await ShowHelpAsync();
        }

        // mouse

        private bool _landAtBottom; // set while going back, so the previous page opens at its bottom
        private long _lastWheelTurn;

        private async void Scroller_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
        {
            // Ctrl + wheel is zoom: leave both to the ScrollViewer.
            if (e.KeyModifiers.HasFlag(VirtualKeyModifiers.Control)) return;

            var props = e.GetCurrentPoint(Scroller).Properties;
            if (props.IsHorizontalMouseWheel || props.MouseWheelDelta == 0) return;

            // Shift + wheel: Scroll sideways. Only when the page is wider than the window (zoomed in)
            if (e.KeyModifiers.HasFlag(VirtualKeyModifiers.Shift))
            {
                e.Handled = true;
                if (Scroller.ScrollableWidth <= 0) return;  // nothing to scroll: ignore, never turn the page

                const double sidewaysPerNotch = 100;
                var sideways = props.MouseWheelDelta / 120.0 * sidewaysPerNotch;

                // Wheel down moves right, wheel up moves left.
                var targetX = Math.Clamp(Scroller.HorizontalOffset - sideways, 0, Scroller.ScrollableWidth);
                Scroller.ChangeView(targetX, null, null, disableAnimation: true);
                return;
            }

            e.Handled = true;   // the ScrollViewer must not scroll on its own

            const double edge = 2;           // pixels of tolerance at the very top or bottom
            const double pixelsPerNotch = 100;

            var forward = props.MouseWheelDelta < 0;
            var offset = Scroller.VerticalOffset;
            var atEdge = forward
                ? Scroller.ScrollableHeight - offset <= edge
                : offset <= edge;

            if (!atEdge)
            {
                var distance = Math.Abs(props.MouseWheelDelta) / 120.0 * pixelsPerNotch;
                var target = forward
                    ? Math.Min(offset + distance, Scroller.ScrollableHeight)
                    : Math.Max(offset - distance, 0);
                Scroller.ChangeView(null, target, null, disableAnimation: true);
                return;
            }

            // At the edge: turn the page, at most once per short interval.
            if (Environment.TickCount64 - _lastWheelTurn < 450) return;
            _lastWheelTurn = Environment.TickCount64;

            if (forward)
            {
                await ViewModel.NextAsync();
            }
            else
            {
                _landAtBottom = true;
                try { await ViewModel.PreviousAsync(); }
                finally { _landAtBottom = false; }
            }

            _lastWheelTurn = Environment.TickCount64;
        }

        /// <summary> Scrolls the page by <paramref name="fraction"/> of the viewport height. 
        /// At the top or bottom edge, turns the page instead. Going back lands at the bottom of the previous page.
        /// </summary>
        private async Task AdvanceAsync(bool forward, double fraction = 0.9)
        {
            const double edge = 4;   // pixels of tolerance at the very top or bottom
            var step = Scroller.ViewportHeight * fraction;

            if (forward)
            {
                if (Scroller.ScrollableHeight - Scroller.VerticalOffset > edge)
                {
                    Scroller.ChangeView(null, Math.Min(Scroller.VerticalOffset + step, Scroller.ScrollableHeight), null);
                    return;
                }
                await ViewModel.NextAsync();
            }
            else
            {
                if (Scroller.VerticalOffset > edge)
                {
                    Scroller.ChangeView(null, Math.Max(Scroller.VerticalOffset - step, 0), null);
                    return;
                }

                _landAtBottom = true;
                try { await ViewModel.PreviousAsync(); }
                finally { _landAtBottom = false; }
            }
        }

        // pointer: click zones and double-tap zoom

        private async void Scroller_Tapped(object sender, TappedRoutedEventArgs e)
        {
            if (_suppressTap) { _suppressTap = false; return; }

            var x = e.GetPosition(Scroller).X / Scroller.ActualWidth;

            if (x < 0.3)
            {
                await ViewModel.StepLeftAsync();
            }
            else if (x > 0.7)
            {
                await ViewModel.StepRightAsync();
            }
            else
            {
                // Wait briefly: a second tap means "zoom", not "toggle the overlay".
                _tapTimer.Stop();
                _tapTimer.Start();
            }
        }

        private void Scroller_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            var position = e.GetPosition(Scroller);
            var x = position.X / Scroller.ActualWidth;
            if (x is < 0.3 or > 0.7) return;   // the edges are page-turn zones

            _tapTimer.Stop();
            e.Handled = true;

            if (Scroller.ZoomFactor > 1.05f)
            {
                Scroller.ChangeView(null, null, 1f);
                return;
            }

            var zoom = (float)DoubleTapZoom;
            var contentX = (Scroller.HorizontalOffset + position.X) / Scroller.ZoomFactor;
            var contentY = (Scroller.VerticalOffset + position.Y) / Scroller.ZoomFactor;
            Scroller.ChangeView(contentX * zoom - position.X, contentY * zoom - position.Y, zoom);
        }

        private bool _panning, _dragged, _suppressTap;
        private Point _panStart;
        private double _panX, _panY;

        private void PageHost_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            var point = e.GetCurrentPoint(Scroller);
            if (point.PointerDeviceType != PointerDeviceType.Mouse || !point.Properties.IsLeftButtonPressed) return;
            if (Scroller.ScrollableWidth <= 0 && Scroller.ScrollableHeight <= 0) return;   // nothing to pan

            _suppressTap = false;
            _dragged = false;
            _panning = true;
            _panStart = point.Position;
            _panX = Scroller.HorizontalOffset;
            _panY = Scroller.VerticalOffset;
            PageHost.CapturePointer(e.Pointer);
        }

        private void PageHost_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_panning) return;

            var position = e.GetCurrentPoint(Scroller).Position;
            var dx = position.X - _panStart.X;
            var dy = position.Y - _panStart.Y;

            if (!_dragged && Math.Abs(dx) + Math.Abs(dy) < 6) return;   // a click, not a drag
            _dragged = true;

            Scroller.ChangeView(_panX - dx, _panY - dy, null, disableAnimation: true);
        }

        private void PageHost_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (!_panning) return;
            _panning = false;
            _suppressTap = _dragged;   // the release of a drag must not count as a click zone tap
            PageHost.ReleasePointerCaptures();
        }

        // overlay

        private void ToggleOverlay()
        {
            if (TopBar.Visibility == Visibility.Visible)
            {
                _gamepadOverlayPinned = false;
                _hideTimer.Stop();
                SetOverlayVisible(false);
            }
            else
            {
                ShowOverlay();
            }
        }

        private void SetOverlayVisible(bool visible)
        {
            var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            TopBar.Visibility = visibility;
            BottomBar.Visibility = visibility;
        }

        private void Back_Click(object sender, RoutedEventArgs e) => GoBack();

        private void GoBack()
        {
            if (Frame.CanGoBack) Frame.GoBack();
        }

        private void Fullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();

        private void ToggleFullscreen()
        {
            if (Shell is { } shell)
                shell.SetFullScreen(!shell.IsFullScreen);
        }

        private async void Double_Click(object sender, RoutedEventArgs e) =>
            await ViewModel.SetDoublePageAsync(DoubleToggle.IsChecked == true);

        private async void Direction_Click(object sender, RoutedEventArgs e) =>
            await ViewModel.ToggleDirectionAsync();

        private async void Fit_Click(object sender, RoutedEventArgs e)
        {
            if (sender is RadioMenuFlyoutItem { Tag: string tag } && Enum.TryParse<FitMode>(tag, out var fit))
                await SetFitAsync(fit);
        }

        private async Task SetFitAsync(FitMode fit)
        {
            await ViewModel.SetFitModeAsync(fit, CurrentRequest(fit));
            UpdateFitChecks();
        }

        private void UpdateFitChecks()
        {
            FitPageItem.IsChecked = ViewModel.FitMode == FitMode.FitPage;
            FitWidthItem.IsChecked = ViewModel.FitMode == FitMode.FitWidth;
            FitHeightItem.IsChecked = ViewModel.FitMode == FitMode.FitHeight;
            OriginalItem.IsChecked = ViewModel.FitMode == FitMode.OriginalSize;
        }

        private void RestartHideTimer()
        {
            _hideTimer.Stop();
            _hideTimer.Start();
        }

        private void ShowOverlay()
        {
            SetOverlayVisible(true);
            RestartHideTimer();
        }

        private void HideOverlay()
        {
            if (_overBars || _flyoutOpen || _gamepadOverlayPinned)
            {
                RestartHideTimer(); // still in use: check again later
                return;
            }
            _hideTimer.Stop();
            SetOverlayVisible(false);
        }

        private void RootPage_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (_panning) return;

            var p = e.GetCurrentPoint(RootPage).Position;
            if (Math.Abs(p.X - _lastPointer.X) + Math.Abs(p.Y - _lastPointer.Y) < 6) return;
            _lastPointer = p;

            ShowOverlay();
        }

        private void Bars_PointerEntered(object sender, PointerRoutedEventArgs e) => _overBars = true;

        private void Bars_PointerExited(object sender, PointerRoutedEventArgs e)
        {
            _overBars = false;
            RestartHideTimer();
        }

        private void KeyboardAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {

        }

        private void Flyout_Opened(object sender, object e) => _flyoutOpen = true;

        private void Flyout_Closed(object sender, object e)
        {
            _flyoutOpen = false;
            RestartHideTimer();
        }

        // page slider

        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if(e.PropertyName == nameof(ReaderViewModel.CurrentIndex) && _overlayArmed)
                HideOverlay();

            if (e.PropertyName is nameof(ReaderViewModel.CurrentIndex)
                or nameof(ReaderViewModel.PageCount)
                or nameof(ReaderViewModel.IsRightToLeft))
            {
                SyncSlider();
            }
        }

        private void SyncSlider()
        {
            _syncingSlider = true;   // setting the slider from code must not count as a user drag
            try
            {
                PageSlider.Maximum = Math.Max(ViewModel.PageCount, 2);
                PageSlider.IsEnabled = ViewModel.PageCount > 1;
                PageSlider.FlowDirection = ViewModel.IsRightToLeft
                    ? FlowDirection.RightToLeft
                    : FlowDirection.LeftToRight;
                PageSlider.Value = ViewModel.CurrentIndex + 1;
            }
            finally
            {
                _syncingSlider = false;
            }
        }

        private async void PageSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_syncingSlider) return;
            await ViewModel.GoToAsync((int)Math.Round(e.NewValue) - 1);
        }
    }
}