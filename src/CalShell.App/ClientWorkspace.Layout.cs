using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CalShell.Core.PowerShell;

namespace CalShell.App;

public partial class ClientWorkspace
{
    private readonly StringBuilder _loginOutput = new();
    private bool _horizontal, _savedHidden;
    private GridLength _bottomHeight = new(265);
    internal void OpenVariables()
    {
        if (VariablesPane.Visibility != Visibility.Visible || !ExplorerContainer.IsVisible)
            Variables_Click(this, new RoutedEventArgs());
    }
    internal string OpenFileLabel => CurrentDocument?.DisplayName ?? "None";
    internal void ReviewWorkspace()
    {
        if (_suggestedCode != null && ApplyAiButton.IsEnabled && ApplyAiButton.Visibility == Visibility.Visible)
            ApplyAi_Click(this, new RoutedEventArgs());
        else ShowAi_Click(this, new RoutedEventArgs());
    }
    internal void Studio_Click(object sender, RoutedEventArgs e) => _host.ShowEditor();
    internal void Review_Click(object sender, RoutedEventArgs e) { _host.ShowEditor(); ReviewWorkspace(); }
    internal bool Detached { get; private set; }
    private string WorkspaceMode => _workspaceTrusted ? "Trusted" : _workspace == null || _localFolder ? "Local" : "Untrusted";
    internal string WorkspaceSummary => WorkspaceMode + "   ·   " + (_workspace ?? "No folder");
    internal string TargetSummary => Profile.Connection is { } target
        ? (HasConnection ? "Connected" : "Sign-in required") + " · " +
            (target.Subscription is { } sub ? $"Sub …{sub.ToString()[^8..]}" : $"Tenant …{target.Tenant.ToString()[^8..]}")
        : "Local / manual sign-in";

    private void TargetPanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        TargetStatus.Visibility = TargetTenant.Visibility =
            e.NewSize.Width < 200 * _settings.TextScale / 100d ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void SetColour(int index)
    {
        Profile = Profile with { ColourIndex = index };
        _host.LayoutChanged();
    }

    internal void UpdateIdentity(Brush colour)
    {
        TargetAccent.Background = colour;
        ToolbarSpacing();
        ReplyShortcut.Visibility = NeedsInput ? Visibility.Visible : Visibility.Collapsed;
        RunButton.Visibility = NeedsInput ? Visibility.Collapsed : Visibility.Visible;
        StopButton.Visibility = _executionInProgress ? Visibility.Visible : Visibility.Collapsed;
        RunTargetLabel.Text = Profile.Name + "   /   " + TargetSummary;
        RunTarget.ToolTip = Profile.Name + "\n" + (Profile.Connection is { } t
            ? $"Tenant: {t.Tenant}\nSubscription: {t.Subscription?.ToString() ?? "Selected at sign-in"}"
            : "Configure Microsoft connection") + "\n" + WorkspaceSummary;
        CommandPrefix.Text = Detached ? Profile.Name + "  ›" : "PS >";
        RefreshTrust();
    }

    private void RefreshTrust()
    {
        TrustBanner.Visibility = _workspace != null && !_workspaceTrusted && !_localFolder ? Visibility.Visible : Visibility.Collapsed;
        TrustStatus.Text = _workspaceTrusted ? "✓  Trusted" : WorkspaceMode;
        TrustStatus.ToolTip = ExecutionFolder;
    }

    internal void ArrangeWorkspace(string layout)
    {
        LayoutButton.Content = "Layouts  ▾";
        LayoutButton.ToolTip = "Current layout: " + layout;
        bool studio = layout == "Studio";
        ActivityRail.Visibility = studio ? Visibility.Visible : Visibility.Collapsed;
        ConfigureToolbar(layout == "Focus");
        RefreshSpacing();
        if ((SidebarSplitter.Visibility == Visibility.Visible) != studio) ToggleSidebar_Click(this, new RoutedEventArgs());
        PositionConsole();
    }

    private void PositionConsole()
    {
        if (Detached) return;
        bool side = _settings.WorkspaceLayout == "Client desk" && EditorArea.ActualWidth >= 740 * _settings.TextScale / 100d &&
            ConsolePanel.Visibility == Visibility.Visible;
        if (_horizontal == side) return;
        _horizontal = side;
        var columns = EditorArea.ColumnDefinitions;
        bool visible = ConsolePanel.Visibility == Visibility.Visible;
        if (side && ConsoleRow.Height.Value > 0) _bottomHeight = ConsoleRow.Height;
        columns[0].Width = new GridLength(1, GridUnitType.Star);
        columns[0].MinWidth = side ? 300 : 0;
        columns[1].Width = new GridLength(side ? 5 : 0);
        columns[2].MinWidth = side ? 330 : 0;
        columns[2].Width = side ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        ConsoleRow.MinHeight = side || !visible ? 0 : 120;
        ConsoleRow.Height = side || !visible ? new GridLength(0) : _bottomHeight;
        ConsoleGap.Height = new GridLength(side || !visible ? 0 : 5);
        Grid.SetRow(ConsolePanel, side ? 0 : 2);
        Grid.SetColumn(ConsolePanel, side ? 2 : 0);
        Grid.SetRow(ConsoleSplitter, side ? 0 : 1);
        Grid.SetColumn(ConsoleSplitter, side ? 1 : 0);
        ConsoleSplitter.ResizeDirection = side ? GridResizeDirection.Columns : GridResizeDirection.Rows;
        ConsoleSplitter.ResizeBehavior = GridResizeBehavior.PreviousAndNext;
        ConsoleSplitter.Height = side ? double.NaN : 5;
        ConsoleSplitter.Width = side ? 5 : double.NaN;
        ConsoleSplitter.VerticalAlignment = VerticalAlignment.Stretch;
    }

    internal Grid TakeConsole()
    {
        Detached = true;
        CommandPrefix.Text = Profile.Name + "  ›";
        CommandPrefix.ToolTip = Profile.Name;
        _savedHidden = ConsolePanel.Visibility != Visibility.Visible;
        EditorArea.Children.Remove(ConsolePanel);
        ConsolePanel.Visibility = Visibility.Visible;
        ExpandConsole.Visibility = Visibility.Collapsed;
        if (SelectedEngine is { } engine && _consoleBuffers.TryGetValue(engine.Id, out var buffer))
            ConsoleOutputBox.ContentSnapshot = buffer.Read();
        ConsoleOutputBox.ScrollToEnd();
        return ConsolePanel;
    }

    internal void ReturnConsole()
    {
        ((DockPanel)ConsolePanel.Parent).Children.Remove(ConsolePanel);
        Detached = false;
        CommandPrefix.Text = "PS >";
        CommandPrefix.ToolTip = null;
        ExpandConsole.Visibility = Visibility.Visible;
        if (_savedHidden) ConsolePanel.Visibility = Visibility.Collapsed;
        EditorArea.Children.Add(ConsolePanel);
        if (!IsCurrent) _inputWindow?.Hide();
        PositionConsole();
    }

    internal void PresentInput() => _inputWindow?.Present();
    internal bool NeedsInput => _inputWindow != null;
    internal void StopConsole() => Stop_Click(this, new RoutedEventArgs());
    private void Palette_Click(object sender, RoutedEventArgs e) => _host.Palette();
    private void Layout_Click(object sender, RoutedEventArgs e) => _host.ChooseLayout();
    private void Dashboard_Click(object sender, RoutedEventArgs e) => _host.Dashboard();
    private void Compare_Click(object sender, RoutedEventArgs e) => _host.Dashboard(true);
    private void Maximize_Click(object sender, RoutedEventArgs e) => _host.ShowConsoles(this);
    private void Target_Click(object sender, RoutedEventArgs e) => _host.EditTarget();
    private void ExplorerRail_Click(object sender, RoutedEventArgs e)
    {
        if (VariablesPane.Visibility == Visibility.Visible) Variables_Click(sender, e);
        else ToggleSidebar_Click(sender, e);
    }

    internal IEnumerable<(string Name, Action Invoke)> WorkspaceCommands()
    {
        foreach (var (name, handler) in new (string, RoutedEventHandler)[]
        {
            ("File   /   New script", New_Click), ("File   /   Open script", OpenFile_Click),
            ("File   /   Open folder", OpenFolder_Click), ("File   /   Save", Save_Click),
            ("View   /   Toggle Explorer", ExplorerRail_Click), ("View   /   Toggle console", ToggleConsole_Click),
            ("View   /   Variables", Variables_Click), ("View   /   Git", ShowGit_Click),
            ("View   /   Script Assist", ShowAi_Click), ("View   /   Close inspector", CloseInspector_Click),
            ("PowerShell   /   Stop current command", Stop_Click), ("PowerShell   /   Restart engine", Restart_Click),
            ("PowerShell   /   Native terminal", Terminal_Click), ("Help   /   About", About_Click)
        }) yield return (name, () => handler(this, new RoutedEventArgs()));
        foreach (var theme in Services.ThemeManager.Preferences)
            yield return ("Theme   /   " + theme, () => SelectTheme(theme));
    }
}
