using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CalShell.App.Services;
using Microsoft.Win32;

namespace CalShell.App;

public partial class ClientWorkspace
{
    private static string BuildVersion => typeof(App).Assembly.GetName().Version!.ToString(4);

    private void InitializeAppearance()
    {
        WorkspaceHeader.SetBinding(IsEnabledProperty, new System.Windows.Data.Binding(nameof(IsEnabled)) { Source = this });
        VersionText.Text = BuildVersion;
        foreach (var theme in ThemeManager.Preferences)
        {
            var item = new MenuItem { Header = theme, IsCheckable = true };
            item.Click += (_, _) => SelectTheme(theme);
            ThemeMenu.Items.Add(item);
        }
        SyncThemeSelection();
    }

    private void SelectTheme(string theme)
    {
        if (_settings.Theme == theme)
        {
            SyncThemeSelection();
            return;
        }
        _settings.Theme = theme;
        _host.RefreshAppearance();
        TrySaveSettings();
    }

    private void SyncThemeSelection()
    {
        foreach (var item in ThemeMenu.Items.OfType<MenuItem>()) item.IsChecked = Equals(item.Header, _settings.Theme);
    }

    internal void RefreshAppearance()
    {
        SyncThemeSelection();
        ApplyTextScale();
        ConsoleOutputBox.TextArea.TextView.Redraw();
        foreach (var doc in _documents.Values) ApplyEditorTheme(doc);
    }

    private void SystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (Dispatcher.HasShutdownStarted) return;
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsCurrent) return;
            if (_settings.Theme == "System") _host.RefreshAppearance();
            else if (e.Category == UserPreferenceCategory.Accessibility)
                foreach (Window window in Application.Current.Windows) ThemeManager.ApplyTitleBar(window);
        });
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetTextScale(_settings.TextScale + 10);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetTextScale(_settings.TextScale - 10);
    private void ZoomReset_Click(object sender, RoutedEventArgs e) => ResetTextScale();

    private void ResetTextScale()
    {
        _settings.EditorFontSize = 14;
        SetTextScale(100);
    }

    private void SetTextScale(int percent)
    {
        _settings.TextScale = Math.Clamp(percent, 80, 150);
        _host.RefreshAppearance();
        TrySaveSettings();
    }

    private void ApplyTextScale()
    {
        var scale = _settings.TextScale / 100d;
        var sizes = Application.Current.Resources;
        sizes["SmallTextSize"] = 11 * scale;
        sizes["CaptionTextSize"] = 12 * scale;
        sizes["BodyTextSize"] = 13 * scale;
        sizes["EditorTextSize"] = _settings.EditorFontSize * scale;
        sizes["HeadingTextSize"] = 16 * scale;
        sizes["TitleTextSize"] = 20 * scale;
        RefreshSpacing();
        TextSizeMenu.Header = $"Text size ({_settings.TextScale}%)";
        ZoomInMenu.IsEnabled = _settings.TextScale < 150;
        ZoomOutMenu.IsEnabled = _settings.TextScale > 80;
    }

    private bool TryHandleTextZoom(KeyEventArgs e)
    {
        var control = Keyboard.Modifiers == ModifierKeys.Control;
        var controlShift = Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift);
        if ((control || controlShift) && e.Key is (Key.OemPlus or Key.Add)) SetTextScale(_settings.TextScale + 10);
        else if (control && e.Key is (Key.OemMinus or Key.Subtract)) SetTextScale(_settings.TextScale - 10);
        else if (control && e.Key is (Key.D0 or Key.NumPad0)) ResetTextScale();
        else return false;
        e.Handled = true;
        return true;
    }

    private GridLength _sidebarWidth;
    private GridLength _consoleHeight;

    private void ToggleSidebar_Click(object sender, RoutedEventArgs e)
    {
        if (SidebarSplitter.Visibility == Visibility.Collapsed)
        {
            SidebarColumn.Width = _sidebarWidth;
            SidebarColumn.MinWidth = 210;
            SidebarGap.Width = new GridLength(5);
            ExplorerContainer.Visibility = SidebarSplitter.Visibility = Visibility.Visible;
            SidebarMenu.Header = "Hide sidebar";
        }
        else
        {
            if (VariablesPane.Visibility == Visibility.Visible) Variables_Click(sender, e);
            _sidebarWidth = SidebarColumn.Width;
            SidebarColumn.MinWidth = 0;
            SidebarColumn.Width = SidebarGap.Width = new GridLength(0);
            ExplorerContainer.Visibility = SidebarSplitter.Visibility = Visibility.Collapsed;
            SidebarMenu.Header = "Show sidebar";
            CurrentDocument?.Editor.Focus();
        }
    }

    private void ToggleConsole_Click(object sender, RoutedEventArgs e)
    {
        if (ConsolePanel.Visibility == Visibility.Collapsed)
        {
            ConsoleRow.Height = _consoleHeight;
            ConsoleRow.MinHeight = 120;
            ConsoleGap.Height = new GridLength(5);
            ConsolePanel.Visibility = ConsoleSplitter.Visibility = Visibility.Visible;
            ConsoleMenu.Header = "Hide console";
        }
        else
        {
            _consoleHeight = _horizontal ? _bottomHeight : ConsoleRow.Height;
            ConsoleRow.MinHeight = 0;
            ConsoleRow.Height = ConsoleGap.Height = new GridLength(0);
            ConsolePanel.Visibility = ConsoleSplitter.Visibility = Visibility.Collapsed;
            ConsoleMenu.Header = "Show console";
            CurrentDocument?.Editor.Focus();
        }
        PositionConsole();
    }

    private void About_Click(object sender, RoutedEventArgs e) => CreateAboutWindow().ShowDialog();

    private Window CreateAboutWindow()
    {
        var dialog = new Window
        {
            Title = "About CalShell Studio", Width = 540, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = _host, ShowInTaskbar = false
        };
        dialog.SourceInitialized += (_, _) => ThemeManager.ApplyTitleBar(dialog);
        var layout = new StackPanel { Margin = new Thickness(22) };
        var title = new TextBlock { Text = "CalShell Studio", FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.FontSizeProperty, "TitleTextSize");
        layout.Children.Add(title);
        layout.Children.Add(new TextBlock { Text = $"Version {BuildVersion} · CalCloud" });
        layout.Children.Add(new TextBlock
        {
            Text = "Independent client tabs (Ctrl+T) with PowerShell 7 and Windows PowerShell 5.1, Git, and optional Script Assist.\n\n" +
                   "Press Ctrl+Space for PowerShell 7 suggestions. Scripts run with your Windows permissions.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 12)
        });
        var close = new Button { Content = "Close", IsDefault = true, IsCancel = true, MinWidth = 84, HorizontalAlignment = HorizontalAlignment.Right };
        close.Click += (_, _) => dialog.Close();
        layout.Children.Add(close);
        dialog.Content = layout;
        return dialog;
    }
}
