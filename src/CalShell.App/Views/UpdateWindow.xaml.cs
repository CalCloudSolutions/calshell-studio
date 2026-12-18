using System.Windows;
using CalShell.App.Services;
using CalShell.Core.PowerShell;

namespace CalShell.App.Views;

public partial class UpdateWindow : Window
{
    private readonly PowerShellRelease _release;
    private CancellationTokenSource? _download;
    private bool _manual;
    internal bool Ignore { get; private set; }
    internal string? VerifiedFile { get; private set; }

    internal UpdateWindow(Version current, PowerShellRelease release, bool elevated, bool hasMsix)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Closed += (_, _) => _download?.Cancel();
        _release = release;
        _manual = elevated || release.Sha256 == null;
        Heading.Text = $"PowerShell {release.Version} is available";
        Detail.Text = $"You have PowerShell {current}. " + (_manual
            ? "Open the Microsoft PowerShell release page to update manually?"
            : $"Download Microsoft's MSIX bundle ({release.Bytes / 1_000_000d:0} MB), verify it and open Windows App Installer?" +
                (hasMsix ? "" : " This installs alongside your current PowerShell."));
        Approve.Content = _manual ? "Open release" : "Update";
    }

    private void Ignore_Click(object sender, RoutedEventArgs e) { Ignore = true; DialogResult = false; }

    private async void Approve_Click(object sender, RoutedEventArgs e)
    {
        if (_manual) { DialogResult = true; return; }
        using var cancellation = _download = new CancellationTokenSource();
        Skip.IsEnabled = Approve.IsEnabled = false;
        Defer.Content = "Cancel";
        DownloadProgress.Visibility = Visibility.Visible;
        Detail.Text = "Downloading PowerShell from Microsoft's GitHub release...";
        var progress = new Progress<int>(percent =>
        {
            if (_download == null) return;
            DownloadProgress.Value = percent;
            Detail.Text = percent == 100 ? "Verifying download..." : $"Downloading PowerShell · {percent}%";
        });
        try
        {
            var path = await PowerShellUpdates.DownloadAsync(_release, progress, cancellation.Token);
            if (cancellation.IsCancellationRequested) return;
            VerifiedFile = path;
            DialogResult = true;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!IsVisible) return;
            _manual = true;
            DownloadProgress.Visibility = Visibility.Collapsed;
            Detail.Text = "CalShell could not download and verify the package. No installer was opened. You can open Microsoft's release page or retry later from Help.";
            Skip.IsEnabled = Approve.IsEnabled = true;
            Defer.Content = "Later";
            Approve.Content = "Open release";
        }
        finally { _download = null; }
    }
}
