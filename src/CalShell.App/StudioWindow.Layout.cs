using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CalShell.App.Services;
using CalShell.App.Views;
using CalShell.Core.PowerShell;

namespace CalShell.App;

public partial class StudioWindow
{
    private static readonly string[] LayoutNames = ["Studio", "Client desk", "Focus"];
    private static readonly (string Name, string Hex)[] Colours =
    [
        ("Turquoise", "#26B7AB"), ("Violet", "#A78BFA"), ("Amber", "#F4AA39"), ("Blue", "#5397F3"),
        ("Rose", "#EB7299"), ("Leaf", "#67B467"), ("Coral", "#EE805B"), ("Sky", "#6BC3E0")
    ];
    private static readonly Brush[] DarkSwatches = CreateSwatches(false);
    private static readonly Brush[] LightSwatches = CreateSwatches(true);
    private static Brush[] Swatches => ThemeManager.IsDark ? DarkSwatches : LightSwatches;

    private static Brush[] CreateSwatches(bool light) => Colours.Select(c =>
    {
        var colour = (Color)ColorConverter.ConvertFromString(c.Hex);
        // Session initials use the accent as text, including on pale selected tabs.
        if (light) colour = Color.FromRgb((byte)(colour.R * .46), (byte)(colour.G * .46), (byte)(colour.B * .46));
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        return (Brush)brush;
    }).ToArray();

    private static Brush ColourFor(ClientProfile profile) =>
        Swatches[(uint)profile.ColourIndex < Swatches.Length ? profile.ColourIndex : (int)((uint)profile.Id.GetHashCode() % Swatches.Length)];

    internal void ChooseLayout()
    {
        ShowEditor();
        var labels = new[] { "Studio    ·    Explorer, script and output", "Client desk    ·    Vertical sessions and side-by-side output",
            "Focus    ·    More space for the editor" };
        int choice = Choose("Workspace layout", labels, selected: Array.IndexOf(LayoutNames, _settings.WorkspaceLayout));
        if (choice >= 0) ApplyLayout(LayoutNames[choice], true);
    }

    private void ApplyLayout(string name, bool save)
    {
        ShowEditor();
        _settings.WorkspaceLayout = name;
        bool desk = name == "Client desk";
        ArrangeSessions(desk);
        if (!desk) DeskScripts.ItemsSource = null;
        else if (Active != null) SyncScripts(Active);
        foreach (var client in _tabs.Keys)
        {
            client.ArrangeWorkspace(name);
            UpdateTab(client);
        }
        if (save)
        {
            try { _settings.Save(); }
            catch (Exception ex) { MessageBox.Show(this, "Layout changed for this window only. " + ex.Message, "Layout"); }
        }
    }

    private void ArrangeSessions(bool desk)
    {
        DeskLinks.Visibility = DeskHeading.Visibility = desk ? Visibility.Visible : Visibility.Collapsed;
        SessionActions.Visibility = desk ? Visibility.Collapsed : Visibility.Visible;
        NewSessionTab.Visibility = SessionActions.Visibility;
        SessionTabs.HorizontalAlignment = desk ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        DockPanel.SetDock(ClientStrip, desk ? Dock.Left : Dock.Top);
        ClientStrip.Width = desk ? Math.Clamp(ActualWidth * .17, 205, 280) : double.NaN;
        ClientStrip.BorderThickness = desk ? new Thickness(0,0,1,0) : new Thickness(0,0,0,1);
        DockPanel.SetDock(SessionActions, desk ? Dock.Bottom : Dock.Right);
        SessionActions.MaxWidth = desk ? double.PositiveInfinity : Math.Max(480, ActualWidth * .64);
        Clients.ItemsPanel = (ItemsPanelTemplate)ClientStrip.FindResource(desk ? "VerticalTabs" : "HorizontalTabs");
        ScrollViewer.SetVerticalScrollBarVisibility(Clients, desk ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled);
        ScrollViewer.SetHorizontalScrollBarVisibility(Clients, desk ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
    }

    internal void EditTarget() => Connection_Click(this, new RoutedEventArgs());

    private void Colour_Click(object sender, RoutedEventArgs e)
    {
        if (Active is not { } client) return;
        int index = Choose("Session colour · " + client.Profile.Name, Colours.Select(c => c.Name).ToArray(),
            selected: Array.IndexOf(Swatches, ColourFor(client.Profile)), colours: Swatches);
        if (index >= 0) client.SetColour(index);
    }

    // Selection returns the original index even when the list is filtered.
    private int Choose(string title, string[] labels, bool search = false, int selected = 0, Brush[]? colours = null)
    {
        var window = ToolWindow(title, 600);
        var panel = new DockPanel { Margin = new Thickness(18) };
        var label = new TextBlock { Text = search ? "Find a command" : title, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0,0,0,12), TextWrapping = TextWrapping.Wrap };
        label.SetResourceReference(FontSizeProperty, "HeadingTextSize");
        DockPanel.SetDock(label, Dock.Top);
        panel.Children.Add(label);
        var input = new TextBox { Margin = new Thickness(0,0,0,10), Visibility = search ? Visibility.Visible : Visibility.Collapsed };
        System.Windows.Automation.AutomationProperties.SetName(input, "Filter commands");
        DockPanel.SetDock(input, Dock.Top);
        panel.Children.Add(input);
        var list = new ListBox { MaxHeight = 365, Height = search ? 365 : double.NaN, BorderThickness = new Thickness(0) };
        list.SetResourceReference(BackgroundProperty, "PanelBackground");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        void Filter()
        {
            list.Items.Clear();
            for (int i = 0; i < labels.Length; i++)
            {
                if (!labels[i].Contains(input.Text.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                var item = new ListBoxItem { Tag = i, Padding = new Thickness(9), Content = new TextBlock { Text = labels[i], TextWrapping = TextWrapping.Wrap } };
                if (colours != null)
                    item.Content = new Border { BorderBrush = colours[i], BorderThickness = new Thickness(12,0,0,0),
                        Padding = new Thickness(12,1,0,1), Child = new TextBlock { Text = labels[i] } };
                list.Items.Add(item);
            }
            list.SelectedIndex = list.Items.Count == 0 ? -1 : 0;
        }
        Filter();
        if (selected >= 0 && selected < list.Items.Count) list.SelectedIndex = selected;
        int result = -1;
        void Accept()
        {
            if (list.SelectedItem is not ListBoxItem item) return;
            result = (int)item.Tag;
            window.DialogResult = true;
        }
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) is ListBoxItem row)
            {
                list.SelectedItem = row;
                e.Handled = true;
                Accept();
            }
        };
        input.TextChanged += (_, _) => Filter();
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; Accept(); }
            else if (input.IsKeyboardFocused && list.Items.Count > 0 && e.Key is Key.Up or Key.Down)
            {
                e.Handled = true;
                list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, list.Items.Count - 1);
                list.ScrollIntoView(list.SelectedItem);
            }
        };
        panel.Children.Add(list);
        window.Content = panel;
        window.Loaded += (_, _) => { if (search) input.Focus(); else list.Focus(); };
        window.ShowDialog();
        return result;
    }

    private Window ToolWindow(string title, double width)
    {
        var window = new Window { Owner = this, Title = title, Width = width,
            SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            MaxHeight = Math.Min(ActualHeight - 36, SystemParameters.WorkArea.Height - 36), ShowInTaskbar = false };
        window.SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(window);
        window.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; window.Close(); } };
        return window;
    }

    internal void Palette()
    {
        ShowEditor();
        if (Active is not { } client || _closing) return;
        var commands = new List<(string Name, Action Invoke)>
        {
            ("Sessions   /   Dashboard", () => Dashboard()),
            ("Sessions   /   New session     Ctrl+T", () => New_Click(this, new RoutedEventArgs())),
            ("Sessions   /   Rename", () => Rename_Click(this, new RoutedEventArgs())),
            ("Sessions   /   Change colour", () => Colour_Click(this, new RoutedEventArgs())),
            ("Sessions   /   Connection settings", EditTarget),
            ("Console   /   Maximize     Ctrl+Shift+J", () => ShowConsoles(client)),
            ("Console   /   Compare sessions", () => Dashboard(true))
        };
        foreach (string name in LayoutNames) commands.Add(("Layout   /   " + name, () => ApplyLayout(name, true)));
        commands.AddRange(client.WorkspaceCommands());
        var i = Choose("Command palette · " + client.Profile.Name, commands.Select(c => c.Name).ToArray(), true);
        if (i >= 0 && client == Active && !_closing) commands[i].Invoke();
    }

    private readonly Dictionary<ClientWorkspace, TextBlock> _captions = new();
    private readonly Dictionary<ClientWorkspace, Button> _replies = new();
    private readonly Dictionary<ClientWorkspace, TextBlock> _cards = new();

    internal void Dashboard(bool compare = false)
    {
        if (Active is not { } current) return;
        CloseReview();
        RestoreConsoles();
        if (!compare) { ShowOverview(current); return; }
        ShowEditor();
        var window = ToolWindow("Compare with " + current.Profile.Name, 860);
        var panel = new StackPanel { Margin = new Thickness(20) };
        var heading = new TextBlock { Text = "Choose a second session",
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(2,0,0,14) };
        heading.SetResourceReference(FontSizeProperty, "TitleTextSize");
        panel.Children.Add(heading);
        Action? decision = null;
        Button ButtonFor(string text, Action action)
        {
            var button = new Button { Content = text, VerticalAlignment = VerticalAlignment.Center };
            button.Click += (_, _) => { decision = action; window.Close(); };
            return button;
        }
        foreach (var client in _tabs.Keys)
        {
            if (client == current) continue;
            var row = new DockPanel { Margin = new Thickness(14,12,12,12) };
            var commands = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(commands, Dock.Right);
            commands.Children.Add(ButtonFor("Compare", () => ShowConsoles(current, client)));
            row.Children.Add(commands);
            var title = new TextBlock { Text = client.Profile.Name + (client == current ? "    ·    Active" : ""),
                FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            title.SetResourceReference(FontSizeProperty, "HeadingTextSize");
            DockPanel.SetDock(title, Dock.Top);
            row.Children.Add(title);
            var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,6,10,0) };
            _cards[client] = status;
            UpdateConsoleCaption(client);
            row.Children.Add(status);
            var card = new Border { Child = row, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(5,0,0,0),
                BorderBrush = ColourFor(client.Profile), Margin = new Thickness(0,0,0,10) };
            card.SetResourceReference(BackgroundProperty, "PanelBackground");
            panel.Children.Add(card);
        }
        if (_tabs.Count == 1)
            panel.Children.Add(new TextBlock { Text = "Open another session before comparing consoles." });
        {
            var add = ButtonFor("+", () => New_Click(this, new RoutedEventArgs()));
            add.ToolTip = "New session";
            System.Windows.Automation.AutomationProperties.SetName(add, "New session");
            panel.Children.Add(add);
        }
        window.Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        try { window.ShowDialog(); }
        finally { _cards.Clear(); }
        decision?.Invoke();
    }

    private void UpdateConsoleCaption(ClientWorkspace client)
    {
        if (_replies.TryGetValue(client, out var reply))
            reply.Visibility = client.NeedsInput ? Visibility.Visible : Visibility.Collapsed;
        if (client == Active && ViewFooter.IsVisible) UpdateFooter();
        if (Overview.IsVisible) { _refreshOverview?.Invoke(); return; }
        if (_cards.TryGetValue(client, out var card))
        {
            card.Text = client.Activity + "   ·   " + client.EngineBox.Text + "   ·   " + client.TargetSummary +
                "\n" + client.WorkspaceSummary;
            card.SetResourceReference(ForegroundProperty, client.NeedsInput ? "WarningForeground" : "AppForeground");
        }
        if (_captions.TryGetValue(client, out var title))
            title.Text = client.Profile.Name + "   /   " + client.TargetSummary + "   ·   " + client.Activity;
    }

    internal void ShowConsoles(ClientWorkspace first, ClientWorkspace? second = null)
    {
        ShowEditor();
        if (_captions.Count > 0 || first == second || _closing) return;
        if (!first.IsEnabled || second is { IsEnabled: false })
        {
            MessageBox.Show(this, "Wait for the session to finish changing connections.", "Console");
            return;
        }
        Workspaces.Visibility = Visibility.Collapsed;
        ArrangeSessions(false);
        foreach (var c in _tabs.Keys) UpdateTab(c);
        first.SetNavigation(first.ConsoleNav);
        SetComparison(first,second);
        CompareButton.Content = second == null ? "Compare sessions" : "Single console";
        ConsoleTools.Visibility = ConsoleStage.Visibility = Visibility.Visible;
        ConsoleTitle.Text = second == null ? first.Profile.Name : "Compare with";
        UpdateFooter();
        var columns = ConsoleStage.ColumnDefinitions;
        columns[0].Width = new GridLength(1, GridUnitType.Star);
        columns[0].MinWidth = 390;
        columns[1].Width = new GridLength(second == null ? 0 : 6);
        columns[2].MinWidth = second == null ? 0 : 390;
        columns[2].Width = second == null ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        void Attach(ClientWorkspace client, int column)
        {
            var frame = new DockPanel();
            var bar = new DockPanel { Margin = new Thickness(10,2,10,2) };
            var stop = new Button { Content = "Stop", Style = (Style)FindResource("QuietAction") };
            stop.SetBinding(IsEnabledProperty, new System.Windows.Data.Binding("IsEnabled") { Source = client.StopButton });
            stop.Click += (_, _) => client.StopConsole();
            DockPanel.SetDock(stop, Dock.Right);
            bar.Children.Add(stop);
            var reply = new Button { Content = "Reply", Style = (Style)FindResource("PrimaryButton") };
            reply.Click += (_, _) => client.PresentInput();
            _replies[client] = reply;
            DockPanel.SetDock(reply, Dock.Right);
            bar.Children.Add(reply);
            var shelf = new Button { Style = (Style)FindResource("QuietAction"), Content = "Commands", ToolTip = "Insert a sample command for review" };
            shelf.SetBinding(IsEnabledProperty, new System.Windows.Data.Binding("IsEnabled") { Source = client.ConsoleInputBox });
            shelf.Click += (_, _) => CommandShelf(client);
            DockPanel.SetDock(shelf, Dock.Right);
            if (second != null) bar.Children.Add(shelf);
            var title = new TextBlock { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,0,5,0) };
            _captions.Add(client, title);
            UpdateConsoleCaption(client);
            bar.Children.Add(title);
            var accent = new Border { BorderBrush = ColourFor(client.Profile), BorderThickness = new Thickness(5,0,0,0), Child = bar };
            accent.SetResourceReference(BackgroundProperty, "ChromeBackground");
            DockPanel.SetDock(accent, Dock.Top);
            frame.Children.Add(accent);
            frame.Children.Add(client.TakeConsole());
            Grid.SetColumn(frame, column);
            ConsoleStage.Children.Add(frame);
        }
        Attach(first, 0);
        if (second != null) Attach(second, 2);
        first.ConsoleInputBox.Focus();
        first.PresentInput();
        if (!first.NeedsInput) second?.PresentInput();
    }

    private void Restore_Click(object sender, RoutedEventArgs e) => RestoreConsoles();

    private void RestoreConsoles()
    {
        if (_captions.Count == 0) return;
        HideShelf();
        foreach (var client in _captions.Keys)
        {
            client.ReturnConsole();
            client.SetNavigation(client.StudioNav);
        }
        _captions.Clear();
        _replies.Clear();
        ConsoleStage.Children.RemoveRange(1, ConsoleStage.Children.Count - 1);
        ConsoleStage.Visibility = ConsoleTools.Visibility = Visibility.Collapsed;
        CompareChoice.ItemsSource = null;
        UpdateFooter();
        HeaderHost.Visibility = ClientStrip.Visibility = Workspaces.Visibility = Visibility.Visible;
        ArrangeSessions(_settings.WorkspaceLayout == "Client desk");
        foreach (var client in _tabs.Keys) UpdateTab(client);
        Active?.PresentInput();
    }
}
