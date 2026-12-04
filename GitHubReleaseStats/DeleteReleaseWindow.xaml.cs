using System.Windows;

namespace GitHubReleaseStats;

/// <summary>Confirms deleting a release and asks whether to keep its git tag.</summary>
public partial class DeleteReleaseWindow : Window
{
    public DeleteReleaseWindow(string repoFullName, ReleaseStats release)
    {
        InitializeComponent();
        HeadingText.Text = $"Delete the release {release.DisplayName} from {repoFullName}?";
        DetailText.Text = $"The release and its {release.AssetCount} asset(s), with {release.AllDownloads:N0} recorded downloads, are deleted on GitHub.";
        bool tagged = release.Tag != "(untagged)";
        KeepTagText.Text = tagged ? $"Keep the git tag {release.Tag}" : "This draft has no git tag";
        KeepTagBox.IsEnabled = tagged;
    }

    /// <summary>True when the git tag should be left in place.</summary>
    public bool KeepTag => KeepTagBox.IsChecked == true;

    private void Delete_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
