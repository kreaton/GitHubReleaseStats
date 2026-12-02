using System.Reflection;
using Velopack;
using Velopack.Sources;

namespace GitHubReleaseStats;

/// <summary>
/// Checks GitHub for a newer release when the app starts and downloads it in the background,
/// then installs it after the app has closed, so the next start runs the new version.
/// The window can also restart into the update right away.
/// </summary>
internal static class BackgroundUpdate
{
    private static UpdateManager? _manager;
    private static Task<UpdateInfo?>? _download;

    /// <summary>The download task, or null when the app isn't installed (run from a build folder).</summary>
    public static Task<UpdateInfo?>? Download => _download;

    /// <summary>Version of the running app (installed version, or the assembly version in a dev build).</summary>
    public static string CurrentVersion =>
        _manager?.CurrentVersion?.ToString()
        ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)
        ?? "dev";

    /// <summary>Starts the check and download without waiting. Call after VelopackApp.Build().Run().</summary>
    public static void Start(string releasesUrl, bool prerelease = false)
    {
        var manager = new UpdateManager(new GithubSource(releasesUrl, accessToken: null, prerelease: prerelease));
        if (!manager.IsInstalled)
            return; // run from Visual Studio or a build folder: nothing to update

        _manager = manager;
        _download = Task.Run(async () =>
        {
            try
            {
                var update = await manager.CheckForUpdatesAsync();
                if (update is not null)
                    await manager.DownloadUpdatesAsync(update);
                return update;
            }
            catch
            {
                return null; // offline or GitHub unreachable: try again next start
            }
        });
    }

    /// <summary>Installs a downloaded update now and restarts the app.</summary>
    public static void RestartNow()
    {
        if (_manager is null || _download is not { IsCompletedSuccessfully: true, Result: { } update })
            return;
        _manager.ApplyUpdatesAndRestart(update.TargetFullRelease);
    }

    /// <summary>
    /// Call when the app has closed. If a download finished, hands it to Velopack's updater, which waits
    /// for this process to exit and installs it silently without restarting the app.
    /// A download that hasn't finished is dropped and starts over at the next start.
    /// </summary>
    public static void ApplyOnExit()
    {
        if (_manager is null || _download is not { IsCompletedSuccessfully: true, Result: { } update })
            return;

        try
        {
            _manager.WaitExitThenApplyUpdates(update.TargetFullRelease, silent: true, restart: false);
        }
        catch
        {
            // Never stop the app from closing over an update
        }
    }
}
