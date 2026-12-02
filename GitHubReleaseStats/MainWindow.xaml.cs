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

        Title = $"GitHub Release Stats {BackgroundUpdate.CurrentVersion}";

        Loaded += async (_, _) =>
        {
            AccountBox.Focus();
            AccountBox.SelectAll();
            if (args.Contains("--fetch") && _vm.FetchCommand.CanExecute(null)) _vm.FetchCommand.Execute(null);
            await ShowUpdateWhenReadyAsync();
        };
    }

    /// <summary>When the background update has downloaded, tells the user it installs on close and offers a restart.</summary>
    private async Task ShowUpdateWhenReadyAsync()
    {
        if (BackgroundUpdate.Download is not { } download) return;
        var update = await download;
        if (update is null) return;
        UpdateText.Text = $"Version {update.TargetFullRelease.Version} is ready and installs when you close the app. ";
        UpdateNotice.Visibility = Visibility.Visible;
    }

    private void About_Click(object sender, RoutedEventArgs e) => new AboutWindow { Owner = this }.ShowDialog();

    private void RestartNow_Click(object sender, RoutedEventArgs e) => BackgroundUpdate.RestartNow();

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

    private void Releases_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: ReleaseStats rel }) OpenUrl(rel.HtmlUrl);
    }
}
