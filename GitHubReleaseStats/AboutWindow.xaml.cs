using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;

namespace GitHubReleaseStats;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();

        // An .ico holds several sizes; take the largest so the icon stays sharp at 64 px
        var decoder = BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/app.ico"),
            BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        AppIcon.Source = decoder.Frames.MaxBy(f => f.PixelWidth);

        VersionText.Text = $"Version {Updater.CurrentVersion}" + (Updater.IsAvailable ? "" : " (development build)");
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
        if (!Updater.IsAvailable)
        {
            MessageBox.Show(this, "Updates are only available in the installed app.", caption, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // This window can be closed while it waits for GitHub, so it holds on to the main window.
        Window mainWindow = Owner;
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "Checking…";
        try
        {
            if (await Updater.DownloadLatestAsync() is not { } update)
            {
                MessageBox.Show(this, $"You have the latest version ({Updater.CurrentVersion}).", caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (Updater.IsAnotherCopyRunning())
            {
                MessageBox.Show(this,
                    $"Version {update.Version} is ready. It installs when you close all open copies of the app.",
                    caption, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var confirm = MessageBox.Show(this,
                $"Version {update.Version} is ready. Do you want to restart the app and install it now?\n\nIf you choose No, it installs when you close the app.",
                caption, MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirm == MessageBoxResult.Yes)
                Updater.CloseAndInstall(mainWindow);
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
