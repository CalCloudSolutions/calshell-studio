using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using CalShell.App.Services;

namespace CalShell.App;

public partial class MainWindow
{
    private Process? _administratorWindow;

    private void InitializeAdministratorMode()
    {
        if (_isElevated)
        {
            AdministratorButton.Content = "Close administrator window";
            AdministratorButton.ToolTip = "Close this administrator window to return to your standard session.";
            PermissionStatusText.Text = "ADMINISTRATOR · scripts inherit elevation";
            PermissionStatusText.SetResourceReference(TextBlock.ForegroundProperty, "WarningForeground");
        }
        else PermissionStatusText.Text = "Standard user";
        RefreshWindowTitle();
        Closed += (_, _) => _administratorWindow?.Dispose();
    }

    private async void Administrator_Click(object sender, RoutedEventArgs e)
    {
        if (_isElevated)
        {
            Close();
            return;
        }
        if (!AdministratorButton.IsEnabled || _closingInProgress || _closingApproved) return;
        AdministratorButton.IsEnabled = false;
        try
        {
            if (_administratorWindow is { HasExited: false })
            {
                StatusText.Text = "An administrator window is already open.";
                return;
            }
            _administratorWindow?.Dispose();
            _administratorWindow = null;
            var process = await Task.Run(WindowsElevation.OpenAdministratorWindow);
            if (_closingApproved) process.Dispose();
            else
            {
                _administratorWindow = process;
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
        finally { AdministratorButton.IsEnabled = true; }
    }
}
