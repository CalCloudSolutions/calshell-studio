using System.Diagnostics;
using System.IO;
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
    private const string InstallGuide = "https://learn.microsoft.com/powershell/scripting/install/install-powershell-on-windows";
    private bool _checking, _manualCheck;

    internal async Task CheckPowerShellAsync(bool manual)
    {
        _manualCheck |= manual;
        if (_checking) return;
        _checking = true;
        try
        {
            var current = _engines.Where(e => !e.IsLegacy).Select(e => Version.Parse(e.Version)).Max();
            Version latest;
            try { latest = await PowerShellUpdates.LatestAsync(); }
            catch (Exception)
            {
                if (_manualCheck && IsVisible && !_closing)
                    MessageBox.Show(this, "Could not check Microsoft's PowerShell releases on GitHub. Try again later.", "PowerShell 7");
                return;
            }
            if (!IsVisible || _closing || _approved) return;
            if (current == null)
            {
                if (_manualCheck) OfferInstallGuide($"PowerShell {latest} is available. No supported PowerShell 7 installation was detected.");
                return;
            }
            if (!PowerShellUpdates.ShouldOffer(current, latest, _settings.IgnoredPowerShellVersion, _manualCheck))
            {
                if (_manualCheck) MessageBox.Show(this, $"PowerShell {current} is up to date.", "PowerShell 7");
                return;
            }

            // Never resolve an executable from a workspace or use a per-user alias elevated.
            var winget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Microsoft", "WindowsApps", "winget.exe");
            var canUpgrade = !Elevated && Path.IsPathFullyQualified(winget) && File.Exists(winget);
            var hasMsix = _engines.Any(EngineDiscovery.IsPackaged);
            var dialog = new UpdateWindow(current, latest, canUpgrade, hasMsix) { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                if (dialog.Ignore)
                {
                    _settings.IgnoredPowerShellVersion = latest.ToString();
                    _settings.Save();
                }
                return;
            }
            if (!canUpgrade) { OpenGuide(); return; }
            if (_tabs.Keys.Any(c => c.Busy))
            {
                MessageBox.Show(this, "Wait for all running commands to finish, then select Help > Update PowerShell 7.", "PowerShell 7");
                return;
            }
            // New stable releases use MSIX. Never uninstall or overwrite a separate MSI installation.
            var info = new ProcessStartInfo(winget)
            {
                UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory,
                ArgumentList = { hasMsix ? "upgrade" : "install", "--id", "Microsoft.PowerShell", "--exact", "--source", "winget",
                    "--installer-type", "msix", "--version", latest.ToString() + ".0", "--interactive" }
            };
            using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not start WinGet.");
            await process.WaitForExitAsync();
            if (!IsVisible || _closing) return;
            if (process.ExitCode == 0)
                MessageBox.Show(this, "WinGet completed. Restart CalShell and select the updated MSIX engine in any sessions pinned to another installation.", "PowerShell 7");
            else OfferInstallGuide($"WinGet could not complete the update (0x{process.ExitCode:X8}).");
        }
        catch (Exception ex)
        {
            if (IsVisible && !_closing) MessageBox.Show(this, ex.Message, "PowerShell 7 update");
        }
        finally { _checking = _manualCheck = false; }
    }

    private void OfferInstallGuide(string message)
    {
        if (MessageBox.Show(this, message + "\n\nOpen Microsoft's installation guide?", "PowerShell 7",
            MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.No) == MessageBoxResult.Yes) OpenGuide();
    }

    private static void OpenGuide() => Process.Start(new ProcessStartInfo(InstallGuide) { UseShellExecute = true })?.Dispose();
}
