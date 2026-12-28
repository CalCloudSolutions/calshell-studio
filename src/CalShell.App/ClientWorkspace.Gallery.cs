using System.Windows;
using System.Windows.Controls;
using CalShell.App.Models;
using ICSharpCode.AvalonEdit.Search;

namespace CalShell.App;

public partial class ClientWorkspace
{
    private readonly Dictionary<ScriptDocument, SearchPanel> _searchPanels = new();
    private readonly Queue<string> _history = new();

    private string? _latestAction;
    internal string LatestAction => _latestAction ?? StatusText.Text;

    internal void RefreshConsolePreview()
    {
        ConsoleOutputBox.ContentSnapshot = SelectedEngine is { } engine && _consoleBuffers.TryGetValue(engine.Id, out var buffer)
            ? buffer.Read() : null;
    }

    private void UpdateTrail()
    {
        if (DocumentTabs == null) return;
        var doc = CurrentDocument;
        string? folder = doc?.FilePath == null ? null : System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(doc.FilePath));
        DocumentTabs.SetValue(BreadcrumbProperty, Profile.Name + "   ›   " +
            (string.IsNullOrEmpty(folder) || string.Equals(folder, Profile.Name, StringComparison.OrdinalIgnoreCase) ? "" : folder + "   ›   ") + doc?.DisplayName);
    }

    public static readonly DependencyProperty BreadcrumbProperty = DependencyProperty.RegisterAttached(
        "Breadcrumb", typeof(string), typeof(ClientWorkspace), new PropertyMetadata(""));
    public static string GetBreadcrumb(DependencyObject target) => (string)target.GetValue(BreadcrumbProperty);
    public static void SetBreadcrumb(DependencyObject target, string value) => target.SetValue(BreadcrumbProperty,value);

    private void RememberAction(string description)
    {
        // Store labels only. Console commands, prompt replies and output may contain credentials.
        _latestAction = description;
        if (_history.Count >= 50) _history.Dequeue();
        _history.Enqueue($"{DateTime.Now:HH:mm:ss}    {SelectedEngine?.Name}    {description}");
    }

    internal void History_Click(object sender, RoutedEventArgs e)
        => _host.SessionHistory(Profile.Name, _history.Reverse());

    internal sealed record ScriptLink(string DisplayName, string? FullPath, int TabIndex);
    internal IEnumerable<ScriptLink> ScriptLinks()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < DocumentTabs.Items.Count; i++)
        {
            if (DocumentTabs.Items[i] is not TabItem { Tag: ScriptDocument doc }) continue;
            if (doc.FilePath != null) seen.Add(doc.FilePath);
            yield return new ScriptLink(doc.DisplayName,doc.FilePath,i);
        }
        // Reuse the Explorer's filtered, already loaded files. Never scan the disk on tab changes.
        if (ExplorerTree.Items.Count == 0 || ExplorerTree.Items[0] is not TreeViewItem root) yield break;
        foreach (var row in root.Items.OfType<TreeViewItem>())
            if (row.Tag is ExplorerNode { IsDirectory: false } file && seen.Add(file.Path))
                yield return new ScriptLink(file.Entry.Name,file.Path,-1);
    }
    internal Task OpenLinkedScript(string path) => OpenDocumentAsync(path);
    internal void OpenScript() => OpenFile_Click(this, new RoutedEventArgs());
    internal void Assist() => ShowAi_Click(this, new RoutedEventArgs());
    internal void SelectDocument(int index)
    {
        if (index >= 0 && index < DocumentTabs.Items.Count) DocumentTabs.SelectedIndex = index;
        CurrentDocument?.Editor.Focus();
    }

    private void Search_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentDocument is not { } doc || !_searchPanels.TryGetValue(doc,out var panel)) return;
        doc.Editor.Focus();
        panel.Open();
        panel.Reactivate();
    }

    private void View_Opened(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, ViewMenu)) _host.ShowEditor();
    }

    private void Focus_Click(object sender, RoutedEventArgs e) => _host.ToggleFocus();
    private void Reply_Click(object sender, RoutedEventArgs e) => PresentInput();
    private void ThemeShortcut_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        foreach (var name in Services.ThemeManager.Preferences)
        {
            var item = new MenuItem { Header = name, IsChecked = name == _settings.Theme };
            item.Click += (_,_) => SelectTheme(name);
            menu.Items.Add(item);
        }
        menu.PlacementTarget = ThemeShortcut;
        menu.IsOpen = true;
    }

    internal void SetNavigation(Button active)
    {
        foreach (var button in NavGroup.Children.OfType<Button>())
            button.Style = (Style)FindResource(button == active ? "NavActive" : "QuietAction");
        RunMenu.IsEnabled = FileMenu.IsEnabled = active == StudioNav;
    }

    private void Header_SizeChanged(object sender, SizeChangedEventArgs e) => HeaderSpacing();
    private void HeaderSpacing()
    {
        double width = WorkspaceHeader.ActualWidth * 100 / _settings.TextScale;
        bool compact = width < 1100;
        ThemeShortcut.Visibility = HelpShortcut.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        BrandText.Visibility = width < 900 ? Visibility.Collapsed : Visibility.Visible;
        LayoutButton.Content = width < 900 ? "▾" : "Layouts  ▾";
        foreach (var nav in NavGroup.Children.OfType<Button>())
        {
            nav.Padding = new Thickness(compact ? 4 : 13,5,compact ? 4 : 13,5);
            if (nav.Content is StackPanel panel)
                panel.Children[0].Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void RefreshSpacing()
    {
        HeaderSpacing();
        ToolbarSpacing();
        foreach (var doc in _documents.Values) SpaceEditor(doc);
    }

    private void SpaceEditor(ScriptDocument doc)
    {
        bool focus = _settings.WorkspaceLayout == "Focus";
        doc.Editor.Padding = new Thickness(focus ? 80 : 15,focus ? 20 : 8,12,6);
        var margins = doc.Editor.TextArea.LeftMargins;
        if (margins.Count > 0 && margins[^1] is FrameworkElement separator) separator.Margin = new Thickness(6,0,12,0);
    }

    private void ConfigureToolbar(bool focus)
    {
        // Move the real command controls so the trust and execution gates are shared.
        if (focus && CommandBar.Child != null)
        {
            CommandBar.Child = null;
            DockPanel.SetDock(ToolbarBody,Dock.Right);
            EditorTools.Children.Add(ToolbarBody);
        }
        else if (!focus && CommandBar.Child == null)
        {
            EditorTools.Children.Remove(ToolbarBody);
            CommandBar.Child = ToolbarBody;
        }
        CommandBar.Visibility = focus ? Visibility.Collapsed : Visibility.Visible;
        BarTools.Visibility = EditorAi.Visibility = focus ? Visibility.Collapsed : Visibility.Visible;
        ToolbarBody.Width = focus ? Math.Clamp(ActualWidth * .47, 405, 610) : double.NaN;
        AccessLabel.Text = _isElevated ? "ADMINISTRATOR" : "Standard";
        AccessLabel.SetResourceReference(ForegroundProperty, _isElevated ? "WarningForeground" : "ReadyBrush");
    }

    private void Toolbar_SizeChanged(object sender, SizeChangedEventArgs e) => ToolbarSpacing();

    private void ToolbarSpacing()
    {
        bool studio = _settings.WorkspaceLayout == "Studio";
        double width = ToolbarBody.ActualWidth * 100 / _settings.TextScale;
        SelectionShortcut.Visibility = studio && width > 880 && !Busy ? Visibility.Visible : Visibility.Collapsed;
        AccessLabel.Visibility = (_isElevated || studio && width > 1100) ? Visibility.Visible : Visibility.Collapsed;
        StatusHints.Visibility = ActualWidth > 1080 * _settings.TextScale / 100d ? Visibility.Visible : Visibility.Collapsed;
        StatusHints.Text = $"Alt + 1-4   Switch views      Ctrl + K   Commands       {_settings.Theme}  ·  {_settings.TextScale}%";
        SessionLinks.Visibility = WorkArea.ActualHeight > 415 * _settings.TextScale / 100d ? Visibility.Visible : Visibility.Collapsed;
    }
}
