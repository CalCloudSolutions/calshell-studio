using CalShell.Core.PowerShell;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using CalShell.App.Services;

namespace CalShell.App.Views;

public partial class SessionInputWindow : Window
{
    private readonly bool _device;
    internal string? Answer { get; private set; }

    internal SessionInputWindow(string session, string message, bool device, bool secret,
        SubscriptionChoice[]? options = null, Guid? tenant = null)
    {
        InitializeComponent();
        MaxHeight = Math.Max(330, SystemParameters.WorkArea.Height - 80);
        _device = device;
        Title = session + (device ? " - Microsoft sign-in" : " - PowerShell input");
        Heading.Text = device ? "Complete Microsoft sign-in" : secret ? "Enter a protected response" : "Input needed";
        Message.Text = message.Trim();
        Secret.Visibility = secret ? Visibility.Visible : Visibility.Collapsed;
        Response.Visibility = secret || device ? Visibility.Collapsed : Visibility.Visible;
        Send.IsDefault = !device;
        if (!secret && !device && options is { Length: > 0 })
        {
            Heading.Text = "Choose an Azure subscription";
            Title = session + " / Azure subscription";
            Identity.Visibility = Later.Visibility = LaterHint.Visibility = Visibility.Visible;
            SessionName.Text = session;
            Initial.Text = string.IsNullOrEmpty(session) ? "?" : System.Globalization.StringInfo.GetNextTextElement(session);
            Authority.Text = WindowsElevation.IsAdministrator() ? "Administrator" : "Standard user";
            TenantLabel.Text = tenant.HasValue ? $"Tenant {tenant:D}" : "No tenant specified";
            TenantLabel.Visibility = Visibility.Visible;
            Message.Visibility = Response.Visibility = Visibility.Collapsed;
            Subscriptions.ItemsSource = options;
            Subscriptions.Visibility = Visibility.Visible;
            Send.Content = "Confirm subscription";
            Send.IsEnabled = false;
            Subscriptions.SelectionChanged += (_, _) => Send.IsEnabled = Subscriptions.SelectedItem != null;
            Subscriptions.SelectedItem = options.FirstOrDefault(o => o.Default);
        }
        if (device)
        {
            Cancel.Content = "Stop sign-in";
            Send.Content = "Open Microsoft sign-in";
        }
        SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(this);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; if (Subscriptions.IsVisible) Hide(); else Close(); }
        };
    }

    internal void Present()
    {
        Show();
        Activate();
        if (_device) Message.Focus();
        else if (Secret.IsVisible) Secret.Focus();
        else if (Subscriptions.IsVisible) Subscriptions.Focus();
        else Response.Focus();
    }

    private void Later_Click(object sender, RoutedEventArgs e) => Hide();
    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Send_Click(object sender, RoutedEventArgs e)
    {
        if (_device)
        {
            try { Process.Start(new ProcessStartInfo("https://microsoft.com/devicelogin") { UseShellExecute = true }); }
            catch (Exception) { MessageBox.Show(this, "Open https://microsoft.com/devicelogin in your browser."); }
            return;
        }
        if (Subscriptions.IsVisible)
        {
            if (Subscriptions.SelectedItem is not SubscriptionChoice choice) return;
            Answer = choice.Number;
        }
        else Answer = Secret.IsVisible ? Secret.Password : Response.Text;
        Close();
    }

    protected override void OnClosed(EventArgs e)
    {
        Secret.Clear();
        Response.Clear();
        Message.Clear();
        base.OnClosed(e);
        Answer = null;
    }
}
