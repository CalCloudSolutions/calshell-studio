using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using CalShell.App.Services;

namespace CalShell.App;

public partial class ClientWorkspace
{
    private void InitializeAdministratorMode()
    {
        if (_isElevated)
        {
            System.Windows.Automation.AutomationProperties.SetName(AdministratorButton, "Close administrator window");
            AdministratorButton.ToolTip = "Close this administrator window to return to your standard session.";
            PermissionStatusText.Text = "ADMINISTRATOR · scripts inherit elevation";
            PermissionStatusText.SetResourceReference(TextBlock.ForegroundProperty, "WarningForeground");
        }
        else PermissionStatusText.Text = "Standard user";
        RefreshWindowTitle();
    }

    private async void Administrator_Click(object sender, RoutedEventArgs e)
    {
        if (_isElevated)
        {
            _host.Close();
            return;
        }
        if (_host.LaunchingAdmin || !AdministratorButton.IsEnabled || _closingInProgress || _closingApproved) return;
        _host.LaunchingAdmin = true;
        AdministratorButton.IsEnabled = false;
        try
        {
            if (_host.AdministratorWindow is { HasExited: false })
            {
                StatusText.Text = "An administrator window is already open.";
                return;
            }
            _host.AdministratorWindow?.Dispose();
            _host.AdministratorWindow = null;
            var process = await Task.Run(WindowsElevation.OpenAdministratorWindow);
            if (_closingApproved) process.Dispose();
            else
            {
                _host.AdministratorWindow = process;
                StatusText.Text = "Administrator window requested. This window is still running as a standard user.";
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            StatusText.Text = "Administrator launch canceled.";
        }
        catch (NotSupportedException ex) { ShowInfo(ex.Message); }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or XmlException or InvalidOperationException)
        {
            ShowError("Open administrator window", ex);
        }
        finally { _host.LaunchingAdmin = false; AdministratorButton.IsEnabled = true; }
    }
}
