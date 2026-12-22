# GitHub Release Stats

[![Release](https://img.shields.io/github/v/release/kreaton/GitHubReleaseStats)](https://github.com/kreaton/GitHubReleaseStats/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-lightgrey)
![.NET 10](https://img.shields.io/badge/.NET-10-lightgrey)
[![GitHub stars](https://img.shields.io/github/stars/kreaton/GitHubReleaseStats?style=flat&logo=github&color=yellow)](https://github.com/kreaton/GitHubReleaseStats/stargazers)

⭐ If GitHub Release Stats earns a place on your machine, [star it on GitHub](https://github.com/kreaton/GitHubReleaseStats) — it's free, made by one developer, and stars are how other people find it. I'd also be grateful if you <a href="https://www.buymeacoffee.com/phejndorf"><img src="https://img.shields.io/badge/buy%20me%20a%20coffee-FFDD00?style=flat&logo=buymeacoffee&logoColor=black" alt="buy me a coffee ☕" align="top"></a> to show your appreciation.

⬇️ **[Download the installer](https://github.com/kreaton/GitHubReleaseStats/releases/latest/download/GitHubReleaseStats-win-Setup.exe)** · [How to install](#install)

<img src="images/icon.png" alt="GitHub Release Stats icon" width="96" align="right">

**Download statistics for every release in every repository of a GitHub account, in one window.**

Type a GitHub user or organization name and press **Fetch**. The app lists all of the account's repositories with their total downloads, number of releases and latest release. Select a repository to see a chart of downloads per release, every release, and the download count of each file in a release.

The result is saved per account, so reopening the app or pressing **Fetch** again shows it without any API calls. Press **Refresh** to query GitHub again.

It's built with WPF on .NET 10 and talks directly to the GitHub REST API. Nothing is sent anywhere else.

![GitHub Release Stats showing the public repositories of an account: summary cards, repositories by downloads, a chart of downloads per release, the releases and the files in the selected release](images/screenshot.png)

## Features

| Feature | Detail |
|---|---|
| **Whole account at once** | Every repository of a user or organization, fetched in parallel |
| **Summary** | Total downloads, repositories, releases, assets and the most downloaded repository |
| **Per repository** | Downloads, releases, latest tag and date, stars, and private / fork / archived flags |
| **Per release** | Bar chart of downloads per release, plus a sortable release table |
| **Per asset** | File name, kind, size, upload date and downloads |
| **Installers only** | Leaves auto-update and metadata files out of every count: Velopack/Squirrel `RELEASES`, `releases.*.json` and `.nupkg`, electron-updater `latest*.yml` and `.blockmap`, checksums and signatures. Those are mostly fetched by existing installs checking for updates, not by new users |
| **Filters** | Name/description filter, include forks, include private, include pre-releases, hide repositories without releases |
| **CSV export** | One row per asset |
| **Private repositories** | Included when the token belongs to the account you look up; untick **Include private** to hide them, e.g. for a screenshot |
| **About** | The ⓘ button shows the version, license and links, and checks for updates |
| **Rate limit** | Remaining GitHub API requests shown in the status bar. Results are cached in `%LocalAppData%\GitHubReleaseStats\cache` until you press **Refresh** |
| **Delete releases** | Right-click a release to delete it on GitHub through the REST API, choosing whether to keep its git tag (needs a token with write access), or to copy the matching `gh release delete` command |
| **Automatic updates** | Checks for a new version at start, downloads it in the background and installs it when you close the app (or click **Restart now**) |

## Install

**[Download the installer](https://github.com/kreaton/GitHubReleaseStats/releases/latest/download/GitHubReleaseStats-win-Setup.exe)** and run it. If your PC doesn't have the .NET 10 Desktop Runtime yet, the installer adds it.

The installer isn't code-signed and not many people have downloaded it yet, so expect warnings along the way.

The [illustrated install guide](https://kreaton.github.io/WindowsApps/#install) shows each step, and also covers [other blockers](https://kreaton.github.io/WindowsApps/#blocked) such as Smart App Control, antivirus and work PCs.

**You only need to install it once: the app updates itself.** It checks for a newer version each time it starts, downloads it in the background and installs it when you close the app.

A portable zip is also attached to each [release](https://github.com/kreaton/GitHubReleaseStats/releases/latest).

## Token

Without a token GitHub allows 60 API requests an hour, which is enough for a small account. With a token you get 5,000 an hour, and your own private repositories are included.

- Paste a [personal access token](https://github.com/settings/tokens) into the **Token** box, or
- click **Use gh / env token** to use `GITHUB_TOKEN` / `GH_TOKEN` or the [GitHub CLI](https://cli.github.com/) login (`gh auth token`).

The token is never saved. The account name and checkbox settings are saved to `%APPDATA%\GitHubReleaseStats\settings.json`.

## Command line

```batch
GitHubReleaseStats.exe <account> [--gh-token] [--fetch]
```

`--gh-token` loads the token from the environment or GitHub CLI, and `--fetch` shows the cached result right away, or fetches it if there is none.

## Building and running

Requires Windows 10 or 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). From the repository root:

```batch
dotnet build GitHubReleaseStats.slnx -c Release
dotnet run --project GitHubReleaseStats
```

## Releases

Every push to `main` runs [`BuildRelease.ps1`](GitHubReleaseStats/BuildRelease.ps1) in GitHub Actions. It bumps the patch version from the latest release, packs the app with [Velopack](https://velopack.io/) and publishes a GitHub release. Installed copies pick it up at their next start.

## Inspiration

- [LuqP2/github-release-analytics](https://github.com/LuqP2/github-release-analytics)
- [RamiAwar/gh-release-stats](https://github.com/RamiAwar/gh-release-stats)
- [tooomm/github-release-stats](https://github.com/tooomm/github-release-stats)

## Changelog

See [CHANGELOG.md](https://github.com/kreaton/GitHubReleaseStats/blob/changelog/CHANGELOG.md) for what changed in each release. It is rebuilt from the commit history after every release (`.github/workflows/changelog.yml`).

## License

[MIT](LICENSE). See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for third-party components.

GitHub is a trademark of GitHub, Inc. This project is not affiliated with or endorsed by GitHub.
