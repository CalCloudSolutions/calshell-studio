using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using CalShell.App.Services;
using CalShell.App.Views;
using CalShell.Core.PowerShell;

namespace CalShell.App;

public partial class ClientWorkspace
{
    private async void UpdatePowerShell_Click(object sender, RoutedEventArgs e) =>
        await _host.CheckPowerShellAsync(manual: true);
}

public partial class StudioWindow
{
    private bool _checking, _manualCheck;

    private readonly DispatcherTimer _installTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
    private readonly CancellationTokenSource _installLifetime = new();
    private PowerShellInstallMonitor? _installMonitor;
    private Version? _pendingVersion, _notifiedVersion;
    private string PowerShellMenuLabel => _pendingVersion == null ? "Update PowerShell 7..." : "Restart CalShell...";

    private bool CanPrompt => IsActive && IsEnabled && !_closing && !_approved && !LaunchingAdmin
        && !_tabs.Keys.Any(c => c.Busy);

    private async void InstallTimer_Tick(object? sender, EventArgs e)
    {
        if (CanPrompt && !_checking) await CheckPowerShellAsync(manual: false, localOnly: true);
    }

    private async Task OfferRestartAsync(Version version)
    {
        _notifiedVersion = version;
        if (_readOnlyLayout)
        {
            MessageBox.Show(this, $"PowerShell {version} is installed. Your temporary tabs cannot be restored. Save your work and reopen CalShell manually.", "PowerShell 7");
            return;
        }
        var dialog = new RestartWindow(version) { Owner = this };
        if (dialog.ShowDialog() == true && !_closing && !_approved)
            await CloseClientsAsync(null, restart: true);
    }

    private void Relaunch(string executable)
    {
        try
        {
            // Restart this app at the current privilege level. Never use PATH or pass workspace data.
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                WorkingDirectory = AppContext.BaseDirectory
            };
            using var replacement = Process.Start(start) ?? throw new InvalidOperationException("Windows did not start CalShell.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Sessions have closed, but CalShell could not restart. Reopen CalShell Studio manually.\n\n" + ex.Message,
                "Restart CalShell", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    internal async Task CheckPowerShellAsync(bool manual, bool localOnly = false)
    {
        if (_closing || _approved || !IsVisible) return;
        _manualCheck |= manual;
        if (_checking) return;
        _checking = true;
        try
        {
            var current = _engines.Where(e => !e.IsLegacy).Select(e => Version.Parse(e.Version)).Max();
            if ((localOnly || manual) && _installMonitor is { } monitor)
            {
                var token = _installLifetime.Token;
                var installed = await Task.Run(() => monitor.FindUpgradeAsync(current, token), token);
                if (_closing || _approved || !IsVisible) return;
                if (_pendingVersion != installed)
                {
                    _pendingVersion = installed;
                    if (Active != null) Active.PowerShellUpdateMenu.Header = PowerShellMenuLabel;
                }
                if (installed != null)
                {
                    if (_manualCheck || (CanPrompt && installed != _notifiedVersion))
                        await OfferRestartAsync(installed);
                    return;
                }
            }
            // The periodic check never contacts the release feed or downloads an update.
            if (localOnly && !_manualCheck) return;
            PowerShellRelease release;
            try { release = await PowerShellUpdates.LatestAsync(); }
            catch (Exception)
            {
                if (_manualCheck && IsVisible && !_closing)
                    MessageBox.Show(this, "Could not check Microsoft's PowerShell releases on GitHub. Try again later.", "PowerShell 7");
                return;
            }
            if (!IsVisible || _closing || _approved) return;
            var latest = release.Version;
            if (current == null)
            {
                if (_manualCheck) OfferRelease(release, "No supported PowerShell 7 installation was detected.");
                return;
            }
            if (!PowerShellUpdates.ShouldOffer(current, latest, _settings.IgnoredPowerShellVersion, _manualCheck))
            {
                if (_manualCheck) MessageBox.Show(this, $"PowerShell {current} is up to date.", "PowerShell 7");
                return;
            }

            if (_tabs.Keys.Any(c => c.Busy))
            {
                if (_manualCheck) MessageBox.Show(this, "Finish running commands first, then select Help > Update PowerShell 7.", "PowerShell 7");
                return;
            }
            var dialog = new UpdateWindow(current, release, Elevated, _engines.Any(EngineDiscovery.IsPackaged)) { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                if (dialog.Ignore)
                {
                    _settings.IgnoredPowerShellVersion = latest.ToString();
                    _settings.Save();
                }
                return;
            }
            if (dialog.VerifiedFile is not { } bundle) { OpenRelease(release); return; }
            try
            {
                // Windows App Installer verifies the package signature and asks the user to install.
                Process.Start(new ProcessStartInfo(bundle) { UseShellExecute = true, Verb = "open" })?.Dispose();
            }
            catch (System.ComponentModel.Win32Exception)
            {
                OfferRelease(release, "Windows could not open the verified bundle. Check that App Installer is available on this PC.");
            }
        }
        catch (Exception ex)
        {
            if ((!localOnly || _manualCheck) && IsVisible && !_closing && !_approved)
                MessageBox.Show(this, ex.Message, "PowerShell 7 update");
        }
        finally { _checking = _manualCheck = false; }
    }

    private void OfferRelease(PowerShellRelease release, string message)
    {
        if (MessageBox.Show(this, message + "\n\nOpen Microsoft's PowerShell release page?", "PowerShell 7",
            MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.No) == MessageBoxResult.Yes) OpenRelease(release);
    }

    private static void OpenRelease(PowerShellRelease release) =>
        Process.Start(new ProcessStartInfo(release.Page.AbsoluteUri) { UseShellExecute = true })?.Dispose();
}
