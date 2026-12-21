using System.Windows;
using System.Windows.Input;
using KeyBridge.Models;
using KeyBridge.Services;

namespace KeyBridge.Views
{
    public partial class UpdateDialog : Window
    {
        private readonly string _releaseUrl;

        public UpdateDialog(ReleaseCheckResult result)
        {
            InitializeComponent();

            _releaseUrl = result?.ReleaseUrl ?? UpdateService.ReleasesPageUrl;
            CurrentVerText.Text = "v" + (result?.CurrentVersion ?? UpdateService.GetCurrentVersionString());
            LatestVerText.Text = "v" + (result?.LatestVersion ?? "Latest");
            ReleaseDateText.Text = string.IsNullOrWhiteSpace(result?.PublishedAt)
                ? $"仓库：{UpdateService.GitHubOwner}/{UpdateService.GitHubRepo}"
                : $"发布时间：{result.PublishedAt}";
            ReleaseNotesText.Text = string.IsNullOrWhiteSpace(result?.ReleaseNotes)
                ? "点击下方按钮前往 GitHub Release 页面查看详情并下载最新版本。"
                : result.ReleaseNotes;
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        private void GoToReleaseButton_Click(object sender, RoutedEventArgs e)
        {
            UpdateService.OpenReleasesPage(_releaseUrl);
            Close();
        }

        private void LaterButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
