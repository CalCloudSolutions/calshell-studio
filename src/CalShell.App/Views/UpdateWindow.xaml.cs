using System.Windows;
using CalShell.App.Services;

namespace CalShell.App.Views;

public partial class UpdateWindow : Window
{
    internal bool Ignore { get; private set; }

    internal UpdateWindow(Version current, Version latest, bool useWinGet, bool hasMsix = false)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Heading.Text = $"PowerShell {latest} is available";
        Detail.Text = $"You have PowerShell {current}. " + (useWinGet
            ? hasMsix ? "Update PowerShell 7 using Windows Package Manager (WinGet)?"
                : "Install the Microsoft MSIX release using WinGet alongside your current installation? Select the new engine after restarting."
            : "Open Microsoft's installation guide to update manually? Automatic updates require WinGet and a standard CalShell window.");
        Approve.Content = useWinGet ? "Update" : "Open guide";
    }

    private void Ignore_Click(object sender, RoutedEventArgs e) { Ignore = true; DialogResult = false; }
    private void Approve_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
