using ComicDeck.Pages;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ComicDeck.Core.Archives;
using ComicDeck.Core.Input;
using ComicDeck.Core.Library;
using ComicDeck.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace ComicDeck
{
    public sealed partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
            AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
            AppWindow.SetIcon("Assets/AppIcon.ico");
            AppWindow.Closing += async (_, args) =>
            {
                if (_closeHandled || NavFrame.Content is not ReaderPage reader) return;

                args.Cancel = true;     // hold the close until the save finishes
                _closeHandled = true;
                try { await reader.ViewModel.CloseAsync(); }
                catch (Exception) { }   // a failed save must never trap the window open
                Close();
            };

            new WindowStateService().Attach(AppWindow);
        }

        private void TitleBar_PaneToggleRequested(TitleBar sender, object args)
        {
            NavView.IsPaneOpen = !NavView.IsPaneOpen;
        }

        private void TitleBar_BackRequested(TitleBar sender, object args)
        {
            NavFrame.GoBack();
        }

        private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            if (args.IsSettingsSelected)
            {
                NavFrame.Navigate(typeof(SettingsPage));
            }
            else if (args.SelectedItem is NavigationViewItem item)
            {
                switch (item.Tag)
                {
                    case "home":
                        NavFrame.Navigate(typeof(HomePage));
                        break;
                    case "library":
                        NavFrame.Navigate(typeof(LibraryPage));
                        break;
                    case "series":
                        NavFrame.Navigate(typeof(SeriesPage));
                        break;
                    default:
                        throw new InvalidOperationException($"Unknown navigation item tag: {item.Tag}");
                }
            }
        }

        public bool IsFullScreen => AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;

        /// <summary> the reader hides the navigation pan while it is open</summary>
        public void SetReaderMode(bool on)
        {
            NavView.IsPaneVisible = !on;
            AppTitleBar.IsPaneToggleButtonVisible = !on;

            if (on) NavView.IsPaneOpen = false; // so it isn't left open when the reader closes
            else SetFullScreen(false);
        }

        public void SetFullScreen(bool on)
        {
            if (on != IsFullScreen)
                AppWindow.SetPresenter(on ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Default);

            AppTitleBar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
            TitleRow.Height = new GridLength(on ? 0 : 40);
        }

        public async Task OpenComicAsync(string path)
        {
            if (!ComicFileTypes.IsComic(path)) return;

            int? id = null;
            try
            {
                var repo = App.GetService<IComicRepository>();
                var found = await App.GetService<IComicRepository>().FindComicIdAsync(path);
                if (found == 0)
                {
                    var size = new FileInfo(path).Length;
                    found = await repo.FindComicIdByFileAsync(Path.GetFileName(path), size);
                }
                if (found != 0) id = found;
            }
            catch (Exception)
            {
                // a database problem must not stop the comic from opening
            }

            NavFrame.Navigate(typeof(ReaderPage), new ReaderRequest(path, id));
        }

        private void Root_DragOver(object sender, DragEventArgs e)
        {
            var ok = e.DataView.Contains(StandardDataFormats.StorageItems);
            e.AcceptedOperation = ok ? DataPackageOperation.Copy : DataPackageOperation.None;
            if (ok) e.DragUIOverride.Caption = "Open comic"; 
        }

        private async void Root_Drop(object sender, DragEventArgs e)
        {
            if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;

            var items = await e.DataView.GetStorageItemsAsync();
            var path = items.OfType<StorageFile>().Select(f => f.Path).FirstOrDefault(ComicFileTypes.IsComic);
            if (path is not null) await OpenComicAsync(path);
        }

        private bool _closeHandled;
        private bool _gamepadHelpOpen;
        private GamepadService? _gamepad;

        public void AttachGamepad(GamepadService gamepad)
        {
            if (_gamepad is not null) return;
            _gamepad = gamepad;
            _gamepad.ButtonPressed += OnGamepadButtonPressed;
            _gamepad.DirectionPressed += OnGamepadDirectionPressed;
            _gamepad.AxesUpdated += OnGamepadAxesUpdated;
            AppWindow.Closing += (_, _) => DetachGamepad();
        }

        private void DetachGamepad()
        {
            if (_gamepad is null) return;
            _gamepad.ButtonPressed -= OnGamepadButtonPressed;
            _gamepad.DirectionPressed -= OnGamepadDirectionPressed;
            _gamepad.AxesUpdated -= OnGamepadAxesUpdated;
            _gamepad = null;
        }

        private void OnGamepadDirectionPressed(object? sender, GamepadDirectionEventArgs args)
        {
            if (NavFrame.Content is ReaderPage reader)
            {
                reader.HandleGamepadDirection(args.Direction, args.FromDpad);
                return;
            }

            GamepadUiNavigator.MoveFocus(Content.XamlRoot, args.Direction);
        }

        private void OnGamepadButtonPressed(object? sender, GamepadButton button)
        {
            if (NavFrame.Content is ReaderPage reader)
            {
                reader.HandleGamepadButton(button);
                return;
            }

            var xamlRoot = Content.XamlRoot;
            switch (button)
            {
                case GamepadButton.A:
                    GamepadUiNavigator.ActivateFocused(xamlRoot);
                    break;
                case GamepadButton.B:
                    if (GamepadUiNavigator.CloseTopPopup(xamlRoot)) return;
                    if (NavFrame.Content is LibraryPage library && library.TryCloseZoomedOutView()) return;
                    if (NavView.IsPaneOpen) { NavView.IsPaneOpen = false; return; }
                    if (NavFrame.CanGoBack) NavFrame.GoBack();
                    break;
                case GamepadButton.X:
                    if (!GamepadUiNavigator.HasOpenPopup(xamlRoot))
                        GamepadUiNavigator.OpenContextFlyout(xamlRoot);
                    break;
                case GamepadButton.Y:
                    if (!GamepadUiNavigator.HasOpenPopup(xamlRoot) && NavFrame.Content is LibraryPage lib)
                        lib.TryOpenZoomedOutView();
                    break;
                case GamepadButton.LeftShoulder:
                    if (!GamepadUiNavigator.HasOpenPopup(xamlRoot))
                        CycleNavItem(-1);
                    break;
                case GamepadButton.RightShoulder:
                    if (!GamepadUiNavigator.HasOpenPopup(xamlRoot))
                        CycleNavItem(1);
                    break;
                case GamepadButton.LeftTrigger:
                    GamepadUiNavigator.ScrollActive(xamlRoot, 0, -420, disableAnimation: false);
                    break;
                case GamepadButton.RightTrigger:
                    GamepadUiNavigator.ScrollActive(xamlRoot, 0, 420, disableAnimation: false);
                    break;
                case GamepadButton.View:
                    if (!GamepadUiNavigator.HasOpenPopup(xamlRoot))
                    {
                        NavView.IsPaneOpen = !NavView.IsPaneOpen;
                        if (NavView.IsPaneOpen)
                            GamepadUiNavigator.FocusFirst(NavView);
                    }
                    break;
                case GamepadButton.Menu:
                    if (!GamepadUiNavigator.HasOpenPopup(xamlRoot))
                        _ = ShowGamepadHelpAsync();
                    break;
            }
        }

        private void OnGamepadAxesUpdated(object? sender, GamepadAxisEventArgs args)
        {
            if (NavFrame.Content is ReaderPage reader)
            {
                reader.HandleGamepadAxes(args.Snapshot, args.DeltaSeconds);
                return;
            }

            const double scrollSpeed = 900.0; // pixels per second at full deflection
            var s = args.Snapshot;
            if (s.RightX != 0 || s.RightY != 0)
            {
                GamepadUiNavigator.ScrollActive(
                    Content.XamlRoot,
                    s.RightX * scrollSpeed * args.DeltaSeconds,
                    -s.RightY * scrollSpeed * args.DeltaSeconds);
            }
        }

        private void CycleNavItem(int delta)
        {
            var items = NavView.MenuItems.OfType<NavigationViewItem>().ToList();
            if (items.Count == 0) return;

            var current = NavView.SelectedItem is NavigationViewItem selected
                ? items.IndexOf(selected)
                : -1;
            var next = current < 0
                ? (delta > 0 ? 0 : items.Count - 1)
                : (current + delta + items.Count) % items.Count;

            NavView.SelectedItem = items[next];
        }

        private async Task ShowGamepadHelpAsync()
        {
            if (_gamepadHelpOpen || Content.XamlRoot is not { } xamlRoot) return;
            _gamepadHelpOpen = true;
            try
            {
                var rows = new (string Buttons, string Action)[]
                {
                    ("D-pad / Left stick", "Move focus"),
                    ("Right stick",        "Scroll list or page"),
                    ("A (Cross)",          "Select / open"),
                    ("B (Circle)",         "Back / close menu"),
                    ("X (Square)",         "Item menu (favorite, read status)"),
                    ("Y (Triangle)",       "Jump to letter (Library)"),
                    ("LB / RB",            "Previous / next tab"),
                    ("LT / RT",            "Page scroll up / down"),
                    ("View / Share",       "Toggle navigation menu"),
                    ("Menu / Options",     "This controller guide"),
                };

                var grid = new Grid { ColumnSpacing = 24, RowSpacing = 6 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                for (var i = 0; i < rows.Length; i++)
                {
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var key = new TextBlock { Text = rows[i].Buttons, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
                    var action = new TextBlock { Text = rows[i].Action, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };
                    Grid.SetRow(key, i);
                    Grid.SetRow(action, i);
                    Grid.SetColumn(action, 1);
                    grid.Children.Add(key);
                    grid.Children.Add(action);
                }

                var dialog = new ContentDialog
                {
                    XamlRoot = xamlRoot,
                    Title = "Controller controls",
                    CloseButtonText = "Close",
                    DefaultButton = ContentDialogButton.Close,
                    Content = new ScrollViewer { MaxHeight = 440, Content = grid }
                };

                await dialog.ShowAsync();
            }
            finally
            {
                _gamepadHelpOpen = false;
            }
        }

        public void BringToFront()
        {
            if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
                presenter.Restore();

            Activate();
            SetForegroundWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hwnd);
    }
}
