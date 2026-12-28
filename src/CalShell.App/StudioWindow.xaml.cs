using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CalShell.App.Services;
using CalShell.App.Views;
using CalShell.Core.PowerShell;

namespace CalShell.App;

public partial class StudioWindow : Window
{
    private readonly Dictionary<ClientWorkspace, ListBoxItem> _tabs = new();
    private readonly LocalSettings _settings;
    private readonly SecureLocalStore _store;
    private IReadOnlyList<PowerShellEngine> _engines = [];
    private bool _ready, _closing, _approved, _readOnlyLayout;
    internal ClientWorkspace? Active { get; private set; }
    internal bool Elevated { get; } = WindowsElevation.IsAdministrator();
    internal Process? AdministratorWindow { get; set; }
    internal bool LaunchingAdmin { get; set; }

    public StudioWindow()
    {
        _settings = LocalSettings.Load(Elevated);
        _store = new SecureLocalStore(Elevated);
        InitializeComponent();
        SizeChanged += (_,_) =>
        {
            DeskLinks.MaxHeight = Math.Max(140, ActualHeight * .44);
            if (_captions.Count > 1 && ActualWidth < 1140) HideShelf();
        };
        SourceInitialized += (_, _) => ThemeManager.Apply(_settings.Theme);
        Closed += (_, _) =>
        {
            _installTimer.Stop();
            _installLifetime.Cancel();
            _installLifetime.Dispose();
            AdministratorWindow?.Dispose();
        };
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ClientLayout? layout = null;
        try { layout = _store.ReadLayout()?.WithSessionNames(); }
        catch
        {
            _readOnlyLayout = true;
            MessageBox.Show(this, "Saved client profiles could not be read. This window will use temporary profiles to preserve your data.", "Client tabs");
        }
        try
        {
            (_installMonitor, _engines) = await Task.Run(async () =>
                (new PowerShellInstallMonitor(), await EngineDiscovery.DiscoverAsync()));
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "PowerShell discovery"); }
        if (_approved) return;
        Loading.Visibility = Visibility.Collapsed;
        // The first profile inherits the previous single-window draft recovery location.
        foreach (var profile in layout?.Tabs ?? [new ClientProfile(_readOnlyLayout ? Guid.NewGuid() : Guid.Empty, "Session_1")])
            AddClient(profile);
        Clients.SelectedItem = _tabs.First(t => layout is null || t.Key.Profile.Id == layout.Active).Value;
        Actions.IsEnabled = _ready = true;
        ApplyLayout(_settings.WorkspaceLayout, false);
        LayoutChanged();
        _installTimer.Tick += InstallTimer_Tick;
        _installTimer.Start();
#if !CALSHELL_LOCAL_PREVIEW
        _ = CheckPowerShellAsync(manual: false);
#endif
    }

    private ListBoxItem AddClient(ClientProfile profile)
    {
        if (profile.ColourIndex < 0 || profile.ColourIndex >= Swatches.Length)
        {
            var used = _tabs.Keys.Select(t => t.Profile.ColourIndex).ToHashSet();
            int index = Enumerable.Range(0, Swatches.Length).FirstOrDefault(i => !used.Contains(i), _tabs.Count % Swatches.Length);
            profile = profile with { ColourIndex = index };
        }
        var workspace = new ClientWorkspace(this, profile, _settings) { Visibility = Visibility.Collapsed };
        var tab = new ListBoxItem { Tag = workspace };
        tab.MouseDoubleClick += (_, e) => { e.Handled = true; if (Active == workspace) Rename_Click(this, e); };
        _tabs.Add(workspace, tab);
        Clients.Items.Add(tab);
        Workspaces.Children.Add(workspace);
        workspace.Initialize(_engines);
        workspace.ArrangeWorkspace(_settings.WorkspaceLayout);
        UpdateTab(workspace);
        return tab;
    }

    private void Client_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Clients.SelectedItem is not ListBoxItem { Tag: ClientWorkspace next } tab) return;
        ShowEditor();
        Active?.HideClient();
        Active = next;
        HeaderHost.Content = next.WorkspaceHeader;
        next.PowerShellUpdateMenu.Header = PowerShellMenuLabel;
        next.ShowClient();
        SyncScripts(next);
        UpdateTab(next);
        tab.BringIntoView();
        LayoutChanged();
    }

    private sealed record ClientLabel(string Name, string Activity, System.Windows.Media.Brush Colour,
        string Detail, Visibility DetailVisibility)
    {
        public string Initial => System.Globalization.StringInfo.GetNextTextElement(Name);
    }

    private void Clients_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (Clients.SelectedItem is ListBoxItem tab) tab.BringIntoView();
    }

    internal void UpdateTab(ClientWorkspace client)
    {
        if (!_tabs.TryGetValue(client, out var tab)) return;
        var profile = client.Profile;
        var label = new ClientLabel(profile.Name, client.Activity, ColourFor(profile), client.TargetSummary,
            DeskHeading.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed);
        client.UpdateIdentity(label.Colour);
        UpdateConsoleCaption(client);
        if (!Equals(tab.Content, label))
        {
            tab.Content = label;
            System.Windows.Automation.AutomationProperties.SetName(tab, label.Name + " - " + label.Activity);
            if (client == Active) tab.BringIntoView();
        }
        tab.ToolTip = label.Name + " - " + label.Activity + "\n" + (profile.Folder ?? "No workspace") +
            (profile.Connection is { } t ? "\nTenant " + t.Tenant : "") + "\nDouble-click to rename";
        if (client != Active) return;
        TargetButton.IsEnabled = !client.Busy;
        ConnectButton.Visibility = profile.Connection is null ? Visibility.Collapsed : Visibility.Visible;
        ConnectButton.IsEnabled = !client.Busy;
        ConnectButton.Content = client.HasConnection ? "Disconnect" : "Connect";
        ConnectButton.ToolTip = profile.Connection is { } target ? $"Microsoft tenant {target.Tenant:D}" : null;
    }

    internal void RefreshAppearance()
    {
        ThemeManager.Apply(_settings.Theme);
        foreach (var workspace in _tabs.Keys)
        {
            workspace.RefreshAppearance();
            UpdateTab(workspace);
        }
        UpdateFooter();
    }

    internal void ClearKeys()
    {
        foreach (var workspace in _tabs.Keys)
        {
            workspace.ApiKeyBox.Clear();
            workspace.KeyStatusText.Text = "Saved key removed from this PC.";
        }
    }

    private string? AskName(ClientWorkspace client)
    {
        var dialog = new TextEntryWindow("Rename session",
            "Choose a unique session name (1-48 characters). Renaming keeps the current tenant and sign-in.",
            initialValue: client.Profile.Name, acceptLabel: "Rename") { Owner = this };
        if (dialog.ShowDialog() != true) return null;
        var name = dialog.Response.Trim();
        if (ClientProfile.ValidName(name) && !_tabs.Keys.Any(t => t != client &&
            string.Equals(name, t.Profile.Name, StringComparison.OrdinalIgnoreCase))) return name;
        MessageBox.Show(this, "Choose a unique, non-empty session name with up to 48 visible characters.", "Session name");
        return null;
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        bool inConsole = ConsoleStage.IsVisible;
        var names = _tabs.Keys.Select(t => t.Profile.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var n = 1;
        while (names.Contains("Session_" + n)) n++;
        Clients.SelectedItem = AddClient(new ClientProfile(Guid.NewGuid(), "Session_" + n));
        if (inConsole && Active is { } created) ShowConsoles(created);
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (Active is { } client && AskName(client) is { } name) client.Rename(name);
    }

    private async void Connection_Click(object sender, RoutedEventArgs e)
    {
        if (Active is not { Busy: false } client) return;
        var dialog = new ConnectionWindow(client.Profile) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        await client.ChangeTargetAsync(dialog.Target);
        if (dialog.Target != null && client.Profile.Connection == dialog.Target && client == Active && !client.HasConnection)
            await client.ConnectAsync();
    }

    private async void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (Active is not { Busy: false } client) return;
        if (client.HasConnection) await client.DisconnectAsync();
        else await client.ConnectAsync();
    }

    internal async void LayoutChanged()
    {
        if (!_ready || _closing || Active is null) return;
        UpdateTab(Active);
        await SaveLayoutAsync();
    }

    private async Task<bool> SaveLayoutAsync()
    {
        if (_readOnlyLayout || Active is null) return false;
        try
        {
            var profiles = Clients.Items.Cast<ListBoxItem>().Select(t => ((ClientWorkspace)t.Tag).Profile).ToArray();
            await _store.SaveLayoutAsync(new ClientLayout(Active.Profile.Id, profiles) { NamingVersion = 1 });
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Your session tabs could not be saved. " + ex.Message, "Client profiles");
            return false;
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_ready || _closing || Active is null) return;
        if (Keyboard.Modifiers == ModifierKeys.Alt && e.SystemKey is >= Key.D1 and <= Key.D4)
        {
            e.Handled = true;
            switch (e.SystemKey)
            {
                case Key.D1: ShowEditor(); break;
                case Key.D2: if (!Overview.IsVisible) Dashboard(); break;
                case Key.D3: if (!ConsoleStage.IsVisible) ShowConsoles(Active); break;
                case Key.D4: ShowEditor(); Active.ReviewWorkspace(); break;
            }
            return;
        }
        var keys = Keyboard.Modifiers;
        if ((keys == ModifierKeys.Control && e.Key == Key.K) ||
            (keys == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.P))
        { e.Handled = true; Palette(); return; }
        if (ConsoleStage.IsVisible)
        {
            if (keys == ModifierKeys.Control && e.Key == Key.T) { e.Handled = true; New_Click(sender, e); }
            if (e.Key == Key.Escape) { e.Handled = true; RestoreConsoles(); }
            return;
        }
        if (ReviewStage.IsVisible)
        {
            if (e.Key == Key.Escape) { e.Handled = true; CloseReview(); }
            return;
        }
        if (Overview.IsVisible)
        {
            if (e.Key == Key.Escape) CloseOverview();
            if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.T) { CloseOverview(); New_Click(sender,e); }
            return;
        }
        if (keys == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.J)
        { e.Handled = true; ShowConsoles(Active); return; }
        if (keys == ModifierKeys.Control && e.Key == Key.T) { e.Handled = true; New_Click(sender, e); }
        else if (keys == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.W) { e.Handled = true; CloseTab_Click(sender, e); }
        else if (e.Key == Key.Tab && (keys == ModifierKeys.Control || keys == (ModifierKeys.Control | ModifierKeys.Shift)))
        {
            e.Handled = true;
            int count = Clients.Items.Count;
            Clients.SelectedIndex = (Clients.SelectedIndex + (keys == ModifierKeys.Control ? 1 : -1) + count) % count;
        }
        else Active.HandleKey(sender, e);
    }

    private async void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (_closing || Active is not { } client) return;
        if (MessageBox.Show(this, $"End {client.Profile.Name} and forget its saved tab? Close the application instead to keep this profile.",
            "Close session tab", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await CloseClientsAsync(client);
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_approved) return;
        if (!_ready) { _approved = true; return; }
        e.Cancel = true;
        if (!_closing) await CloseClientsAsync(null);
    }

    private async Task CloseClientsAsync(ClientWorkspace? single, bool restart = false)
    {
        ShowEditor();
        _closing = true;
        IsEnabled = false;
        ClientWorkspace[] closing = single is null ? _tabs.Keys.ToArray() : [single];
        try
        {
            // Collect all decisions first. A later Cancel must leave the other session tabs intact.
            foreach (var client in closing)
                if (!await client.ConfirmCloseAsync()) return;
            if (single is null)
            {
                var saved = await SaveLayoutAsync();
                if (restart && !saved) return;
            }
            // Check the executable while we can still leave the current sessions intact.
            var restartPath = restart ? WindowsElevation.GetCalShellPath() : null;
            await Task.WhenAll(closing.Select(client => client.ShutdownAsync()));
            if (single is null)
            {
                _approved = true;
                // Shutdown has finished writing recovery data. The replacement can safely read it.
                if (restartPath != null) Relaunch(restartPath);
                await Dispatcher.InvokeAsync(Close, DispatcherPriority.Background);
                return;
            }
            var index = Clients.SelectedIndex;
            Active = null;
            Clients.Items.Remove(_tabs[single]);
            _tabs.Remove(single);
            Workspaces.Children.Remove(single);
            if (_tabs.Count == 0) AddClient(new ClientProfile(Guid.NewGuid(), "Session_1"));
            Clients.SelectedIndex = Math.Min(index, Clients.Items.Count - 1);
            await SaveLayoutAsync();
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Closing client sessions"); }
        finally
        {
            _closing = false;
            if (!_approved) IsEnabled = true;
        }
    }
}
