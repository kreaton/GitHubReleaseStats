using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Navigation;
using Microsoft.Win32;

namespace GitHubReleaseStats;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;

        _vm.TokenDiscovered += token => TokenBox.Password = token;
        _vm.ConfirmDelete = (repo, release) =>
        {
            var dlg = new DeleteReleaseWindow(repo.FullName, release) { Owner = this };
            return dlg.ShowDialog() == true ? dlg.KeepTag : null;
        };
        _vm.ShowError = (title, message) =>
            MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        _vm.RequestExportPath = () =>
        {
            var dlg = new SaveFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv",
                FileName = $"{_vm.Account.Trim()}-release-stats-{DateTime.Now:yyyyMMdd}.csv",
            };
            return dlg.ShowDialog(this) == true ? dlg.FileName : null;
        };

        // Command-line: GitHubReleaseStats.exe <account> [--fetch]
        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        var account = args.FirstOrDefault(a => !a.StartsWith("--"));
        if (account is not null) _vm.Account = account;
        if (args.Contains("--gh-token")) _vm.DetectTokenCommand.Execute(null);

        Title = $"GitHub Release Stats {Updater.CurrentVersion}";

        Loaded += async (_, _) =>
        {
            AccountBox.Focus();
            AccountBox.SelectAll();
            if (args.Contains("--fetch") && _vm.FetchCommand.CanExecute(null)) _vm.FetchCommand.Execute(null);
            else _vm.TryLoadCache(); // show the last result straight away, without API calls
            await ShowUpdateWhenReadyAsync();
        };
    }

    /// <summary>When the background update has downloaded, tells the user it installs on close and offers a restart.</summary>
    private async Task ShowUpdateWhenReadyAsync()
    {
        try
        {
            if (await Updater.DownloadLatestAsync() is not { } update) return;
            ShowUpdateReady(update.Version.ToString());
        }
        catch (Exception)
        {
            // Offline or GitHub unreachable: the next start tries again
        }
    }

    private void ShowUpdateReady(string version)
    {
        UpdateText.Text = $"Version {version} is ready and installs when you close the app. ";
        UpdateNotice.Visibility = Visibility.Visible;
    }

    private void About_Click(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

    private void RestartNow_Click(object sender, RoutedEventArgs e)
    {
        if (Updater.IsAnotherCopyRunning())
            MessageBox.Show(this, "The update installs when you close all open copies of the app.", "Update ready", MessageBoxButton.OK, MessageBoxImage.Information);
        else
            Updater.CloseAndInstall(this);
    }

    private void TokenBox_PasswordChanged(object sender, RoutedEventArgs e) => _vm.Token = TokenBox.Password;

    private static void OpenUrl(string? url)
    {
        if (string.IsNullOrEmpty(url)) return;
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void Hyperlink_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        OpenUrl(e.Uri?.AbsoluteUri);
        e.Handled = true;
    }

    private void Repos_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: RepoStats repo }) OpenUrl(repo.HtmlUrl);
    }

    /// <summary>Selects the row under the mouse so the context menu acts on the release that was right-clicked.</summary>
    private void Releases_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement((DataGrid)sender, d) is DataGridRow row)
            row.IsSelected = true;
    }

    private void OpenRelease_Click(object sender, RoutedEventArgs e) => OpenUrl(_vm.SelectedRelease?.HtmlUrl);

    private void CopyDeleteCommand_Click(object sender, RoutedEventArgs e) => CopyDeleteCommand(deleteTag: false);

    private void CopyDeleteCommandWithTag_Click(object sender, RoutedEventArgs e) => CopyDeleteCommand(deleteTag: true);

    private void CopyDeleteCommand(bool deleteTag)
    {
        if (_vm.SelectedRelease is not { } rel) return;
        Clipboard.SetText(_vm.GhDeleteCommand(rel, deleteTag));
    }

    private async void DeleteRelease_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedRelease is { } rel) await _vm.DeleteReleaseAsync(rel);
    }

    private void Releases_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: ReleaseStats rel }) OpenUrl(rel.HtmlUrl);
    }
}
