using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CalShell.App.Models;
using CalShell.App.Views;
using IconPath = System.Windows.Shapes.Path;

namespace CalShell.App;

public partial class ClientWorkspace
{
    private const int ExplorerFolderLimit = 1000;
    private static readonly HashSet<string> IgnoredExplorerFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", "bin", "obj"
    };

    private static readonly HashSet<string> ExplorerTextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".json", ".jsonc", ".xml", ".yaml", ".yml", ".toml", ".ini", ".config",
        ".csv", ".log", ".azcli", ".cmd", ".bat", ".sh", ".js", ".ts", ".py", ".cs", ".sql", ".html", ".css"
    };

    private static readonly HashSet<string> ExplorerTextNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ".editorconfig", ".gitignore", ".gitattributes", "README", "LICENSE", "Dockerfile", "Makefile"
    };

    private sealed record ExplorerNode(FileSystemInfo Entry)
    {
        public string Path => Entry.FullName;
        public bool IsDirectory => Entry is DirectoryInfo;
    }

    private ExplorerNode? SelectedExplorerNode => (ExplorerTree.SelectedItem as TreeViewItem)?.Tag as ExplorerNode;

    private string? SelectedExplorerFolder => SelectedExplorerNode switch
    {
        { IsDirectory: true } folder => folder.Path,
        { } file => Path.GetDirectoryName(file.Path),
        _ => _workspace
    };

    private void RefreshWorkspaceExplorer(bool preserveState = true)
    {
        var expandedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var selectedPath = preserveState ? SelectedExplorerNode?.Path : null;
        if (preserveState)
        {
            foreach (var row in ExplorerRows(ExplorerTree))
            {
                if (row is { IsExpanded: true, Tag: ExplorerNode node }) expandedPaths.Add(node.Path);
            }
        }

        ExplorerTree.Items.Clear();
        ExplorerTree.Visibility = _workspace is null ? Visibility.Collapsed : Visibility.Visible;
        ExplorerEmpty.Visibility = _workspace is null ? Visibility.Visible : Visibility.Collapsed;
        if (_workspace is not { } workspace) { _host.SyncScripts(this); return; }

        var root = CreateExplorerRow(new DirectoryInfo(workspace));
        ExplorerTree.Items.Add(root);
        root.IsExpanded = true;
        _host.SyncScripts(this);
        foreach (var row in ExplorerRows(ExplorerTree))
        {
            if (row.Tag is not ExplorerNode node) continue;
            if (expandedPaths.Contains(node.Path)) row.IsExpanded = true;
            if (string.Equals(selectedPath, node.Path, StringComparison.OrdinalIgnoreCase)) row.IsSelected = true;
        }
    }

    private static IEnumerable<TreeViewItem> ExplorerRows(ItemsControl container)
    {
        foreach (var row in container.Items.OfType<TreeViewItem>())
        {
            yield return row;
            foreach (var child in ExplorerRows(row)) yield return child;
        }
    }

    private TreeViewItem CreateExplorerRow(FileSystemInfo entry)
    {
        var node = new ExplorerNode(entry);
        var label = new DockPanel();
        var icon = new IconPath
        {
            Data = (Geometry)FindResource(node.IsDirectory ? "ExplorerFolderIcon" : "ExplorerFileIcon"),
            Stretch = Stretch.Uniform,
            Width = 12,
            Height = 12,
            Margin = new Thickness(0, 0, 6, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        var iconBrush = node.IsDirectory ? "FolderForeground" : ScriptDocument.IsPowerShellPath(node.Path) ? "AccentBrush" : "MutedForeground";
        icon.SetResourceReference(IconPath.StrokeProperty, iconBrush);
        DockPanel.SetDock(icon, Dock.Left);
        label.Children.Add(icon);
        label.Children.Add(new TextBlock { Text = entry.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        var row = new TreeViewItem { Header = label, Tag = node, ToolTip = node.Path, Style = (Style)FindResource("ExplorerTreeRow") };
        AutomationProperties.SetName(row, entry.Name);
        if (node.IsDirectory)
        {
            row.Items.Add(new TreeViewItem { Header = "Loading…", IsEnabled = false, Style = row.Style });
            row.Expanded += Explorer_Expanded;
        }
        return row;
    }

    private void Explorer_Expanded(object sender, RoutedEventArgs e)
    {
        if (sender is not TreeViewItem row || !ReferenceEquals(e.OriginalSource, row) || row.Tag is not ExplorerNode { Entry: DirectoryInfo folder }) return;
        row.Expanded -= Explorer_Expanded;
        row.Items.Clear();
        try
        {
            var entries = folder.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint })
                .Take(ExplorerFolderLimit + 1).ToArray();
            foreach (var entry in entries.Take(ExplorerFolderLimit).Where(IsExplorerEntryVisible)
                         .OrderBy(entry => entry is not DirectoryInfo).ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase))
            {
                row.Items.Add(CreateExplorerRow(entry));
            }
            if (entries.Length > ExplorerFolderLimit)
            {
                row.Items.Add(new TreeViewItem { Header = "First 1,000 entries shown", IsEnabled = false, Style = row.Style });
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            row.Items.Add(new TreeViewItem { Header = "Folder unavailable", ToolTip = ex.Message, IsEnabled = false, Style = row.Style });
        }
    }

    private static bool IsExplorerEntryVisible(FileSystemInfo entry) => entry is DirectoryInfo
        ? !IgnoredExplorerFolders.Contains(entry.Name)
        : ScriptDocument.IsPowerShellPath(entry.Name) || ExplorerTextExtensions.Contains(entry.Extension) || ExplorerTextNames.Contains(entry.Name);

    private static TreeViewItem? FindExplorerRow(object origin)
    {
        for (var element = origin as DependencyObject; element is not null;)
        {
            if (element is TreeViewItem row) return row;
            element = element is Visual ? VisualTreeHelper.GetParent(element) : (element as FrameworkContentElement)?.Parent;
        }
        return null;
    }

    private async void Explorer_OpenFile(object sender, MouseButtonEventArgs e)
    {
        if (FindExplorerRow(e.OriginalSource)?.Tag is ExplorerNode { IsDirectory: false } file) await OpenDocumentAsync(file.Path);
    }

    private void Explorer_SelectContextItem(object sender, MouseButtonEventArgs e)
    {
        if (FindExplorerRow(e.OriginalSource) is { Tag: ExplorerNode } row)
        {
            row.IsSelected = true;
            row.Focus();
        }
    }

    private void Explorer_ContextMenuOpening(object sender, ContextMenuEventArgs e) => e.Handled = SelectedExplorerNode is null;

    private async void Explorer_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || ExplorerTree.SelectedItem is not TreeViewItem { Tag: ExplorerNode node } row) return;
        e.Handled = true;
        if (node.IsDirectory) row.IsExpanded = !row.IsExpanded;
        else await OpenDocumentAsync(node.Path);
    }

    private void ExplorerRefresh_Click(object sender, RoutedEventArgs e) => RefreshWorkspaceExplorer();

    private void ExplorerCollapse_Click(object sender, RoutedEventArgs e)
    {
        if (ExplorerTree.Items.Count == 0 || ExplorerTree.Items[0] is not TreeViewItem root) return;
        foreach (var row in ExplorerRows(root)) row.IsExpanded = false;
        root.IsSelected = true;
    }

    private void ExplorerReveal_Click(object sender, RoutedEventArgs e) => RevealExplorerPath(CurrentDocument?.FilePath);

    private void RevealExplorerPath(string? path)
    {
        if (path is null || _workspace is null || ExplorerTree.Items.Count == 0 || ExplorerTree.Items[0] is not TreeViewItem root) return;
        var relativePath = Path.GetRelativePath(_workspace, path);
        var parts = relativePath.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (Path.IsPathRooted(relativePath) || parts[0] == "..") return;

        var row = root;
        foreach (var part in parts)
        {
            if (part == ".") continue;
            if (row.Tag is not ExplorerNode { IsDirectory: true }) return;
            row.IsExpanded = true;
            var child = row.Items.OfType<TreeViewItem>().FirstOrDefault(candidate =>
                candidate.Tag is ExplorerNode node && string.Equals(node.Entry.Name, part, StringComparison.OrdinalIgnoreCase));
            if (child is null) return;
            row = child;
        }

        row.IsSelected = true;
        row.BringIntoView();
    }

    private void ExplorerNewFolder_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedExplorerFolder is not { } parent) return;
        var dialog = new TextEntryWindow("New folder", $"Create a folder in {parent}.", acceptLabel: "Create folder") { Owner = _host };
        if (dialog.ShowDialog() != true) return;
        var name = dialog.Response.Trim();
        if (name.Length == 0 || name.EndsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || IgnoredExplorerFolders.Contains(name))
        {
            ShowInfo("Enter a folder name that can be shown in the workspace tree.");
            return;
        }

        try
        {
            if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("The selected folder is unavailable. Refresh the workspace and try again.");
            var path = Path.Combine(parent, name);
            if (Directory.Exists(path) || File.Exists(path)) { ShowInfo("A file or folder with that name already exists."); return; }
            Directory.CreateDirectory(path);
            RefreshWorkspaceExplorer();
            RevealExplorerPath(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError("Create folder", ex);
        }
    }

    private void ExplorerCopyPath_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedExplorerNode is not { } node) return;
        try { Clipboard.SetText(node.Path); }
        catch (ExternalException ex) { ShowError("Copy path", ex); }
    }

    private void ExplorerOpenFolderLocation_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedExplorerFolder is not { } folder) return;
        try { using var explorer = Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { ShowError("Open folder in File Explorer", ex); }
    }

    private void OpenEditors_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, OpenEditorsList) && OpenEditorsList.SelectedItem is TabItem tab && _documents.ContainsKey(tab))
        {
            DocumentTabs.SelectedItem = tab;
        }
    }

    private async void OpenEditorsClose_Click(object sender, RoutedEventArgs e)
    {
        if (OpenEditorsList.SelectedItem is TabItem tab) await CloseDocumentAsync(tab);
    }
}
