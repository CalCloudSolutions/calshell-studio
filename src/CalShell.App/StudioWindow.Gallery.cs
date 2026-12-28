using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CalShell.App;

public partial class StudioWindow
{
    private bool _syncScripts;
    private string _previousLayout = "Studio";

    internal void ShowEditor()
    {
        CloseReview();
        CloseOverview();
        RestoreConsoles();
    }

    internal void Review(ClientWorkspace client, Views.CodeReviewWindow control, Action approve)
    {
        ShowEditor();
        if (client != Active || _closing) return;
        client.SetNavigation(client.ReviewNav);
        Workspaces.Visibility = Visibility.Collapsed;
        ReviewStage.Content = control;
        ReviewStage.Visibility = Visibility.Visible;
        UpdateFooter();
        control.Decided += accepted =>
        {
            if (ReviewStage.Content != control) return;
            CloseReview();
            if (accepted && Active == client && !_closing) approve();
        };
        control.Back.Focus();
    }

    private void CloseReview()
    {
        if (ReviewStage.Content == null) return;
        ReviewStage.Content = null;
        ReviewStage.Visibility = Visibility.Collapsed;
        UpdateFooter();
        Workspaces.Visibility = Visibility.Visible;
        Active?.SetNavigation(Active.StudioNav);
    }

    internal void ToggleFocus()
    {
        if (_settings.WorkspaceLayout == "Focus") ApplyLayout(_previousLayout, true);
        else
        {
            _previousLayout = _settings.WorkspaceLayout;
            ApplyLayout("Focus", true);
        }
    }

    internal void SyncScripts(ClientWorkspace client)
    {
        if (client != Active || _settings.WorkspaceLayout != "Client desk") return;
        _syncScripts = true;
        try
        {
            DeskScripts.ItemsSource = client.ScriptLinks().ToArray();
            DeskScripts.SelectedIndex = client.DocumentTabs.SelectedIndex;
            if (DeskScripts.SelectedItem != null) DeskScripts.ScrollIntoView(DeskScripts.SelectedItem);
        }
        finally { _syncScripts = false; }
    }

    private async void DeskScripts_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncScripts || Active is not { } client || DeskScripts.SelectedItem is not ClientWorkspace.ScriptLink link) return;
        if (link.TabIndex >= 0) client.SelectDocument(link.TabIndex);
        else if (link.FullPath != null)
        {
            await client.OpenLinkedScript(link.FullPath);
            SyncScripts(client);
        }
    }

    private void DeskOpen_Click(object sender, RoutedEventArgs e) => Active?.OpenScript();
    private void DeskAssist_Click(object sender, RoutedEventArgs e) => Active?.Assist();
    private void DeskHistory_Click(object sender, RoutedEventArgs e) => Active?.History_Click(sender,e);
    private void DeskVariables_Click(object sender, RoutedEventArgs e) => Active?.OpenVariables();

    internal void SessionHistory(string session, IEnumerable<string> actions)
    {
        var dialog = ToolWindow(session + " - Session history",600);
        dialog.Content = new TextBox { IsReadOnly = true, Margin = new Thickness(14), Padding = new Thickness(14),
            Text = string.Join(Environment.NewLine,actions.DefaultIfEmpty("No actions in this session.")),
            TextWrapping = TextWrapping.Wrap, MaxHeight = 400, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        dialog.ShowDialog();
    }

    private void SessionMenu_Click(object sender, RoutedEventArgs e)
    {
        if (Active == null) return;
        var menu = new ContextMenu { PlacementTarget = (Button)sender };
        void Add(string title, RoutedEventHandler handler, bool enabled = true)
        {
            var action = new MenuItem { Header = title, IsEnabled = enabled };
            action.Click += handler;
            menu.Items.Add(action);
        }
        Add("Rename", Rename_Click);
        Add("Colour", Colour_Click);
        Add("Connection", Connection_Click, !Active.Busy);
        if (Active.Profile.Connection != null)
            Add(Active.HasConnection ? "Disconnect" : "Connect", Connect_Click, !Active.Busy);
        Add("Close tab", CloseTab_Click);
        menu.IsOpen = true;
    }

    // Binding a workspace control directly makes WPF try to display its visual tree in the selector.
    private sealed record ComparisonOption(ClientWorkspace Client, string Name)
    {
        public override string ToString() => Name;
    }

    private bool _updatingCompare;
    private void SetComparison(ClientWorkspace first, ClientWorkspace? second)
    {
        _updatingCompare = true;
        try
        {
            var choices = _tabs.Keys.Where(c => c != first).Select(c => new ComparisonOption(c, c.Profile.Name)).ToArray();
            CompareChoice.ItemsSource = choices;
            CompareChoice.SelectedItem = choices.FirstOrDefault(option => option.Client == second);
            ConsoleTitle.TextAlignment = second == null ? TextAlignment.Left : TextAlignment.Right;
            CompareChoice.Visibility = second == null ? Visibility.Collapsed : Visibility.Visible;
        }
        finally { _updatingCompare = false; }
    }

    private void CompareChoice_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_updatingCompare && Active is { } first && CompareChoice.SelectedItem is ComparisonOption { Client: var second } && first != second)
            ShowConsoles(first,second);
    }

    private void UpdateFooter()
    {
        ViewFooter.Visibility = Overview.Visibility == Visibility.Visible || ConsoleStage.Visibility == Visibility.Visible ||
            ReviewStage.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        FooterTheme.Text = $"{_settings.Theme}  ·  {_settings.TextScale}%";
        FooterAccess.Text = Elevated ? "ADMINISTRATOR" : "Standard user";
        FooterContext.Text = Active == null ? "" : Active.Profile.Name + "   /   " + Active.TargetSummary;
    }

    private void ConsoleCompare_Click(object sender, RoutedEventArgs e)
    {
        if (Active is not { } current) return;
        if (_captions.Count == 2) ShowConsoles(current);
        else Dashboard(true);
    }

    private ClientWorkspace? _shelfOwner;
    private void HideShelf()
    {
        Shelf.Visibility = Visibility.Collapsed;
        ShelfItems.Children.Clear();
        _shelfOwner = null;
    }

    private void Shelf_Click(object sender, RoutedEventArgs e)
    {
        if (_shelfOwner != null) HideShelf();
        else if (Active != null) CommandShelf(Active);
    }

    private void CommandShelf(ClientWorkspace client)
    {
        if (!_captions.ContainsKey(client)) return;
        HideShelf();
        _shelfOwner = client;
        var header = new DockPanel();
        var close = new Button { Content = "×", ToolTip = "Close shelf", Style = (Style)FindResource("QuietAction") };
        close.Click += (_,_) => HideShelf();
        DockPanel.SetDock(close,Dock.Right);
        header.Children.Add(close);
        header.Children.Add(new TextBlock { Text = "COMMAND SHELF", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        ShelfItems.Children.Add(header);
        var hint = new TextBlock { Text = $"Insert into {client.Profile.Name}. Review before running.", Margin = new Thickness(2,10,2,14), TextWrapping = TextWrapping.Wrap };
        ShelfItems.Children.Add(hint);
        foreach (var (description,code) in new[] {
            ("Verify Azure target", @"Az.Accounts\Get-AzContext"),
            ("List resource groups", @"Az.Resources\Get-AzResourceGroup"),
            ("Local time", "Get-Date"),
            ("Test input window", "Read-Host 'Change reference'"),
            ("PowerShell version", "$PSVersionTable.PSVersion"),
            ("Working folder", "Get-Location"),
            ("Files", "Get-ChildItem -Name"),
            ("Loaded modules", "Get-Module | Select-Object Name, Version"),
            ("Graph context", @"Microsoft.Graph.Authentication\Get-MgContext") })
        {
            var body = new StackPanel();
            var label = new TextBlock { Text = description, Margin = new Thickness(0,0,0,6) };
            label.SetResourceReference(ForegroundProperty,"MutedForeground");
            body.Children.Add(label);
            body.Children.Add(new TextBlock { Text = code, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas") });
            var item = new Button { Tag = code, Content = body, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(12), Margin = new Thickness(0,5,0,5) };
            item.SetResourceReference(BackgroundProperty,"EditorBackground");
            System.Windows.Automation.AutomationProperties.SetName(item,description);
            item.Click += (_,_) =>
            {
                var box = client.ConsoleInputBox;
                if (client != _shelfOwner || !_captions.ContainsKey(client)) return;
                if (client.Busy || !box.IsEnabled || box.Text.Length != 0)
                {
                    hint.Text = $"{client.Profile.Name} needs an idle, empty command line.";
                    return;
                }
                box.Text = code;
                box.CaretIndex = box.Text.Length;
                hint.Text = $"Review the command in {client.Profile.Name} before pressing Enter.";
                if (_captions.Count > 1) HideShelf();
                box.Focus();
            };
            ShelfItems.Children.Add(item);
        }
        Shelf.Width = _captions.Count == 2 ? Math.Clamp(ActualWidth - 828, 152,294) : 294;
        Shelf.Visibility = Visibility.Visible;
    }
}
