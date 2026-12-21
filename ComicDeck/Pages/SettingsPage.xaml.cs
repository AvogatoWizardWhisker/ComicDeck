using ComicDeck.Core.Models;
using ComicDeck.ViewModels;
using ComicDeck.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel;

namespace ComicDeck.Pages
{
    public sealed partial class SettingsPage : Page
    {
        public SettingsViewModel ViewModel { get; } = App.GetService<SettingsViewModel>();

        private bool _loadingReader;

        private bool _loadingTheme;

        public SettingsPage()
        {
            InitializeComponent();

            _loadingTheme = true;   // selecting the saved option must not count as a user change
            ThemeBox.SelectedIndex = ViewModel.Theme switch
            {
                ElementTheme.Light => 0,
                ElementTheme.Dark => 1,
                _ => 2
            };
            _loadingTheme = false;

            Loaded += async (_, _) =>
            {
                ViewModel.SubscribeGamepad();
                await ViewModel.LoadAsync();
            };
            Unloaded += (_, _) => ViewModel.UnsubscribeGamepad();

            _loadingReader = true;  // selecting the saved values must not count as user changes
            FitDefaultBox.SelectedIndex = (int)ViewModel.DefaultFit;
            DoubleDefaultSwitch.IsOn = ViewModel.DefaultDoublePage;
            GamepadSwitch.IsOn = ViewModel.GamepadEnabled;
            _loadingReader = false;
        }

        private void Theme_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingTheme) return;
            if (ThemeBox.SelectedItem is ComboBoxItem { Tag: string tag } && Enum.TryParse<ElementTheme>(tag, out var theme))
                ViewModel.SetTheme(theme);
        }

        private async void RemoveFolder_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.Tag is not LibraryFolder folder) return;

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Remove this folder?",
                Content = $"{folder.Path}\n\nIts comics will leave your library, with their reading progress and favorites. The files stay on your disk.",
                PrimaryButtonText = "Remove",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close
            };

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                await ViewModel.RemoveFolderAsync(folder);
        }

        private async void AddFolder_Click(object sender, RoutedEventArgs e)
        {
            var path = await FilePickers.PickFolderAsync();
            if (path is not null)
                await ViewModel.AddFolderAsync(path);
        }

        public string Copyright => $"© {DateTime.Now.Year} Solus Gameolus";

        public string VersionText
        {
            get
            {
                var v = Package.Current.Id.Version;
                return $"Version {v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
            }
        }

        private async void ThirdPartyNotices_Click(object sender, RoutedEventArgs e)
        {
            string text;
            try
            {
                var path = Path.Combine(Package.Current.InstalledLocation.Path, "Assets", "THIRD-PARTY-NOTICES.md");
                text = await File.ReadAllTextAsync(path);
            }
            catch (Exception)
            {
                text = "The notice file couldn't be loaded. See THIRD-PARTY-NOTICES.md in the project repository";
            }

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Third-party notices",
                CloseButtonText = "Close",
                DefaultButton = ContentDialogButton.Close,
                Content = new ScrollViewer
                {
                    MaxHeight = 480,
                    MaxWidth = 900,
                    Content = new TextBlock
                    {
                        Text = text,
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true,
                        FontFamily = new Microsoft.UI.Xaml.Media.FontFamily("Consolas"),
                        FontSize = 12
                    }
                }
            };

            await dialog.ShowAsync();
        }

        private async void ClearRecent_Click(object sender, RoutedEventArgs e)
        {
            await ViewModel.ClearRecentAsync();

            ClearedTip.IsOpen = true;
            await Task.Delay(3000);     // close automatically after 3 seconds
            ClearedTip.IsOpen = false;
        }
            
        private void FitDefault_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingReader || FitDefaultBox.SelectedIndex < 0) return;
            ViewModel.SetDefaultFit((FitMode)FitDefaultBox.SelectedIndex);
        }

        private void DoubleDefault_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loadingReader) return;
            ViewModel.SetDefaultDoublePage(DoubleDefaultSwitch.IsOn);
        }

        private void Gamepad_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loadingReader) return;
            ViewModel.SetGamepadEnabled(GamepadSwitch.IsOn);
        }
    }
}
