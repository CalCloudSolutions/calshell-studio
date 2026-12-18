using System.Diagnostics;
using System.Windows;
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

    internal async Task CheckPowerShellAsync(bool manual)
    {
        _manualCheck |= manual;
        if (_checking) return;
        _checking = true;
        try
        {
            var current = _engines.Where(e => !e.IsLegacy).Select(e => Version.Parse(e.Version)).Max();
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
            if (IsVisible && !_closing) MessageBox.Show(this, ex.Message, "PowerShell 7 update");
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
