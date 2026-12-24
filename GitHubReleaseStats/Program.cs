using Velopack;

namespace GitHubReleaseStats;

internal static class Program
{
    public const string RepoUrl = "https://github.com/kreaton/GitHubReleaseStats";

    [STAThread]
    private static void Main()
    {
        // Must be the first thing to run: handles Velopack's install/update/uninstall hooks
        // and may exit the process. Don't swallow exceptions here.
        // It installs an update that was downloaded earlier, but not while another copy is open: that would close it.
        VelopackApp.Build()
            .SetAutoApplyOnStartup(!Updater.IsAnotherCopyRunning())
            .Run();

        // Check GitHub for a newer version in the background; it installs after the app closes.
        Updater.Start(RepoUrl);

        var app = new App();
        app.InitializeComponent();
        app.Run();

        Updater.InstallOnExit();
    }
}
