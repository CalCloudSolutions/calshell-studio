using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CalShell.App;

public partial class StudioWindow
{
    private Action? _refreshOverview;
    internal ClientWorkspace? PreviewClient { get; private set; }
    internal void CloseOverview()
    {
        if (Overview.Visibility != Visibility.Visible) return;
        Active?.SetNavigation(Active.StudioNav);
        PreviewClient = null;
        _refreshOverview = null;
        _cards.Clear();

        Overview.Content = null;
        Overview.Visibility = Visibility.Collapsed;
        UpdateFooter();
        ClientStrip.Visibility = Workspaces.Visibility = Visibility.Visible;
    }

    private void ShowOverview(ClientWorkspace current)
    {
        if (Overview.IsVisible) { CloseOverview(); return; }
        current.SetNavigation(current.SessionNav);
        var selected = current;
        var root = new StackPanel { Margin = new Thickness(20) };
        TextBlock Label(string text, bool bold = false)
        {
            var label = new TextBlock { Text = text, Margin = new Thickness(2,4,2,4),
                TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
            label.ToolTip = text;
            return label;
        }
        Border PanelBox(UIElement child)
        {
            var border = new Border { Child = child, CornerRadius = new CornerRadius(10), Padding = new Thickness(14),
                BorderThickness = new Thickness(1), Margin = new Thickness(5) };
            border.SetResourceReference(Border.BackgroundProperty,"PanelBackground");
            border.SetResourceReference(Border.BorderBrushProperty,"AppBorder");
            return border;
        }
        Button ActionButton(string text, Action action)
        {
            var button = new Button { Content = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3), MinHeight = 30 };
            button.Click += (_,_) => action();
            return button;
        }
        void Open(ClientWorkspace client)
        {
            CloseOverview();
            Clients.SelectedItem = _tabs[client];
            client.PresentInput();
        }
        var head = new DockPanel { Margin = new Thickness(4,6,4,10) };
        var add = ActionButton("+", () => { CloseOverview(); New_Click(this,new RoutedEventArgs()); });
        add.ToolTip = "New session (Ctrl+T)";
        System.Windows.Automation.AutomationProperties.SetName(add, "New session");
        add.Style = (Style)FindResource("PrimaryButton");
        var compare = ActionButton("Compare output", () => { Open(selected); Dashboard(true); });
        foreach (var b in new[]{add,compare}) { DockPanel.SetDock(b,Dock.Right); head.Children.Add(b); }
        var heading = Label("Client sessions", true);
        heading.SetResourceReference(FontSizeProperty,"TitleTextSize");
        DockPanel.SetDock(heading,Dock.Top);
        head.Children.Add(heading);
        var counts = Label("");
        head.Children.Add(counts);
        root.Children.Add(head);
        var tiles = new UniformGrid { Columns = 3 };
        tiles.SizeChanged += (_,_) => tiles.Columns = Math.Clamp((int)(tiles.ActualWidth / (340 * _settings.TextScale / 100d)),1,3);
        root.Children.Add(tiles);
        var bottom = new Grid();
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.8,GridUnitType.Star) });
        bottom.ColumnDefinitions.Add(new ColumnDefinition());
        root.Children.Add(bottom);
        var output = new DockPanel();
        var console = ActionButton("Console", () => { Open(selected); ShowConsoles(selected); });
        var outputTitle = Label("",true);
        var outputBar = new DockPanel();
        DockPanel.SetDock(console,Dock.Right);
        outputBar.Children.Add(console);
        outputBar.Children.Add(outputTitle);
        DockPanel.SetDock(outputBar,Dock.Top);
        output.Children.Add(outputBar);
        var preview = new ConsoleView { FontFamily = new FontFamily("Consolas"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Height = 225, Padding = new Thickness(10) };
        preview.TextChanged += (_,_) => preview.ScrollToEnd();
        output.Children.Add(preview);
        bottom.Children.Add(PanelBox(output));
        var controls = new StackPanel();
        controls.Children.Add(Label("Session controls",true));
        var target = Label("",true);
        var trust = Label("");
        controls.Children.Add(target);
        controls.Children.Add(trust);
        controls.Children.Add(ActionButton("Check target", () => MessageBox.Show(this,selected.Profile.Name + "\n" +
            (selected.Profile.Connection is { } t ? $"Tenant {t.Tenant}\nSubscription {t.Subscription?.ToString() ?? "Selected at sign-in"}" : "Local / manual sign-in") +
            "\n" + selected.WorkspaceSummary + "\nConfigured target only. Verify the live context before making changes.", "Session target")));
        controls.Children.Add(ActionButton("Session variables", () => { Open(selected); selected.OpenVariables(); }));
        controls.Children.Add(ActionButton("Open editor", () => Open(selected)));
        var side = PanelBox(controls);
        Grid.SetColumn(side,1);
        bottom.Children.Add(side);
        var updates = new List<Action>();
        void Select(ClientWorkspace client)
        {
            selected = client;
            PreviewClient = client;
            client.RefreshConsolePreview();
            preview.SetBinding(ConsoleView.ContentSnapshotProperty,new System.Windows.Data.Binding { Path = new PropertyPath(ConsoleView.ContentSnapshotProperty), Source = client.ConsoleOutputBox, Mode = System.Windows.Data.BindingMode.OneWay });
            preview.ScrollToEnd();
            _refreshOverview?.Invoke();
        }
        foreach (var client in _tabs.Keys)
        {
            var stack = new StackPanel();
            var tile = PanelBox(stack);
            tiles.Children.Add(tile);
            var line = new DockPanel();
            var state = Label("",true);
            state.VerticalAlignment = VerticalAlignment.Center;
            state.Padding = new Thickness(7,3,7,3);
            _cards[client] = state;
            DockPanel.SetDock(state,Dock.Right);
            line.Children.Add(state);
            var avatar = Label(System.Globalization.StringInfo.GetNextTextElement(client.Profile.Name),true);
            avatar.Foreground = ColourFor(client.Profile);
            avatar.Margin = new Thickness(8,8,16,8);
            avatar.SetResourceReference(FontSizeProperty,"TitleTextSize");
            DockPanel.SetDock(avatar,Dock.Left);
            var badge = new Border { Child = avatar, CornerRadius = new CornerRadius(8), Margin = new Thickness(0,2,8,2) };
            avatar.Margin = new Thickness(10,6,10,6);
            var tint = ColourFor(client.Profile).Clone();
            tint.Opacity = 0.16;
            badge.Background = tint;
            line.Children.Add(badge);
            var info = new StackPanel();
            info.Children.Add(Label(client.Profile.Name,true));
            info.Children.Add(Label(client.EngineBox.Text));
            line.Children.Add(info);
            stack.Children.Add(line);
            TextBlock Field(string name)
            {
                var row = new DockPanel();
                row.Children.Add(Label(name));
                var value = Label("");
                value.TextAlignment = TextAlignment.Right;
                row.Children.Add(value);
                stack.Children.Add(row);
                return value;
            }
            var sub = Field("Subscription");
            var file = Field("Open file");
            var last = Field("Last action");
            stack.Children.Add(new Border { Height=1, Background=(Brush)FindResource("AppBorder"), Margin = new Thickness(0,8,0,6) });
            var actions = new DockPanel();
            var open = ActionButton("Open", () => Open(client));

            DockPanel.SetDock(open,Dock.Right);
            actions.Children.Add(open);
            var view = ActionButton("View output", () => Select(client));
            view.Style = (Style)FindResource("QuietAction");
            view.HorizontalAlignment = HorizontalAlignment.Left;
            actions.Children.Add(view);
            stack.Children.Add(actions);
            updates.Add(() => {
                bool active = selected == client;
                tile.SetResourceReference(Border.BorderBrushProperty,active ? "AccentBrush" : "AppBorder");
                state.Text = "●  " + client.Activity;
                state.SetResourceReference(ForegroundProperty,client.NeedsInput ? "WarningForeground" : client.Activity == "Ready" ? "ReadyBrush" : "MutedForeground");
                state.SetResourceReference(BackgroundProperty,client.NeedsInput ? "WarningBackground" : client.Activity == "Ready" ? "AddedBackground" : "PanelBackground");
                open.Content = client.NeedsInput ? "Reply" : "Open";
                open.Style = (Style)FindResource(client.NeedsInput ? (object)"PrimaryButton" : typeof(Button));
                view.Content = active ? "Viewing output" : "View output";
                sub.Text = client.Profile.Connection is { } t ? t.Subscription?.ToString() ?? "Selected at sign-in" : "Local / manual";
                file.Text = client.OpenFileLabel;
                last.Text = client.LatestAction;
                foreach (var field in new[]{sub,file,last,state}) field.ToolTip = field.Text;
            });
        }
        _refreshOverview = () => {
            counts.Text = $"{_tabs.Count} open   ·   {_tabs.Keys.Count(c => c.NeedsInput)} awaiting input   ·   {_tabs.Keys.Count(c => c.Busy && !c.NeedsInput)} running";
            outputTitle.Text = selected.Profile.Name + "   /   Output";
            target.Text = selected.Profile.Name + "   /   " + selected.TargetSummary;
            trust.Text = (Elevated ? "Administrator" : "Standard user") + "   ·   " + selected.WorkspaceSummary;
            trust.ToolTip = trust.Text;
            foreach (var update in updates) update();
        };
        Overview.Content = root;
        ClientStrip.Visibility = Workspaces.Visibility = Visibility.Collapsed;
        Overview.Visibility = Visibility.Visible;
        UpdateFooter();
        Select(current);
    }
}
