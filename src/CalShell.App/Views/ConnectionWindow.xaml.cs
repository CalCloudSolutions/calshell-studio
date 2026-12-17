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
        Azure.IsChecked = client.Connection?.Subscription is not null;
        Graph.IsChecked = client.Connection?.Graph == true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (Azure.IsChecked == true || Graph.IsChecked == true)
        {
            if (!Guid.TryParse(Tenant.Text.Trim(), out var tenant) || tenant == Guid.Empty)
            {
                ErrorLabel.Text = "Enter the Microsoft Entra tenant ID as a GUID.";
                Tenant.Focus();
                return;
            }
            Guid subscription = default;
            if (Azure.IsChecked == true && (!Guid.TryParse(Subscription.Text.Trim(), out subscription) || subscription == Guid.Empty))
            {
                ErrorLabel.Text = "Enter the Azure subscription ID as a GUID.";
                Subscription.Focus();
                return;
            }
            Target = new ClientConnection(tenant, Azure.IsChecked == true ? subscription : null, Graph.IsChecked == true);
        }
        DialogResult = true;
    }
}
