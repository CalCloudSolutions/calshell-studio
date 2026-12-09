using System.Windows;
using CalShell.App.Services;

namespace CalShell.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Contains(WindowsElevation.AdministratorWindowArgument, StringComparer.Ordinal) && !WindowsElevation.IsAdministrator())
        {
            MessageBox.Show("Windows did not grant administrator permissions. Your standard CalShell window is still available.",
                "CalShell Studio", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(1);
            return;
        }
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        base.OnStartup(e);
    }
}
