using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using Velopack;
using Velopack.Sources;

namespace GitHubReleaseStats;

public partial class AboutWindow : Window
{
    private readonly UpdateManager _updateManager = new(new GithubSource(Program.RepoUrl, accessToken: null, prerelease: false));

    public AboutWindow()
    {
        InitializeComponent();

        // An .ico holds several sizes; take the largest so the icon stays sharp at 64 px
        var decoder = BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/app.ico"),
            BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        AppIcon.Source = decoder.Frames.MaxBy(f => f.PixelWidth);

        VersionText.Text = $"Version {BackgroundUpdate.CurrentVersion}" + (_updateManager.IsInstalled ? "" : " (development build)");
        RepoLink.NavigateUri = new Uri(Program.RepoUrl);
        RepoLinkText.Text = Program.RepoUrl.Replace("https://", "");
    }

    private void OnLink(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
        e.Handled = true;
    }

    private async void OnCheckForUpdates(object sender, RoutedEventArgs e)
    {
        const string caption = "Check for updates";
        if (!_updateManager.IsInstalled)
        {
            MessageBox.Show(this, "Updates are only available in the installed app.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "Checking…";
        try
        {
            var newVersion = await _updateManager.CheckForUpdatesAsync();
            if (newVersion is null)
            {
                MessageBox.Show(this, $"You have the latest version ({BackgroundUpdate.CurrentVersion}).", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var confirm = MessageBox.Show(this,
                $"Version {newVersion.TargetFullRelease.Version} is available. Download and install it now? The app restarts when it's done.",
                caption, MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
                return;

            UpdateButton.Content = "Downloading…";
            await _updateManager.DownloadUpdatesAsync(newVersion);
            _updateManager.ApplyUpdatesAndRestart(newVersion);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Update failed: {ex.Message}", caption, MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            UpdateButton.IsEnabled = true;
            UpdateButton.Content = "Check for updates";
        }
    }
}
