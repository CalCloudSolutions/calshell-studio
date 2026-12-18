using System.Windows;
using CalShell.App.Services;

namespace CalShell.App.Views;

public partial class RestartWindow : Window
{
    internal RestartWindow(Version version)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Heading.Text = $"PowerShell {version} is installed";
    }

    private void Restart_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
