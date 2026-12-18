using System.Windows;
using CalShell.App.Services;
using CalShell.Core.PowerShell;

namespace CalShell.App.Views;

public partial class ConnectionWindow : Window
{
    internal ClientConnection? Target { get; private set; }

    internal ConnectionWindow(ClientProfile client)
    {
        InitializeComponent();
        Title = client.Name + " - Connection";
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        Tenant.Text = client.Connection?.Tenant.ToString("D") ?? "";
        Subscription.Text = client.Connection?.Subscription?.ToString("D") ?? "";
        ClearTarget.Visibility = client.Connection is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!Guid.TryParse(Tenant.Text.Trim(), out var tenant) || tenant == Guid.Empty)
        {
            ErrorLabel.Text = "Enter a valid Microsoft Entra tenant ID.";
            Tenant.Focus();
            return;
        }
        Guid? subscription = null;
        if (!string.IsNullOrWhiteSpace(Subscription.Text))
        {
            if (!Guid.TryParse(Subscription.Text.Trim(), out var id) || id == Guid.Empty)
            {
                ErrorLabel.Text = "Enter a valid subscription ID or leave it blank.";
                Subscription.Focus();
                return;
            }
            subscription = id;
        }
        Target = new ClientConnection(tenant, subscription);
        DialogResult = true;
    }
}
