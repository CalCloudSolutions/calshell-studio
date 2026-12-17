using System.Windows;
using System.Windows.Controls;
using CalShell.App.Services;

namespace CalShell.App.Views;

internal sealed class TextEntryWindow : Window
{
    private readonly TextBox _text = new();
    private readonly PasswordBox _password = new();
    private readonly bool _secret;
    public string Response => _secret ? _password.Password : _text.Text;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ThemeManager.ApplyTitleBar(this);
    }

    public TextEntryWindow(string title, string message, bool secret = false, string initialValue = "", string acceptLabel = "Continue")
    {
        SetResourceReference(StyleProperty, typeof(Window));
        Title = title; Width = 520; MinWidth = 360; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; _secret = secret;
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        // WPF's legacy selection adorner can obscure glyphs under an opaque brush.
        _text.SelectionOpacity = 0.32;
        _text.SetResourceReference(TextBox.SelectionBrushProperty, "AccentBrush");
        _text.Text = initialValue;
        panel.Children.Add(secret ? _password : _text);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 85 };
        var ok = new Button { Content = acceptLabel, IsDefault = true, MinWidth = 85 };
        ok.Click += (_, _) => { DialogResult = true; Close(); };
        buttons.Children.Add(cancel); buttons.Children.Add(ok); panel.Children.Add(buttons); Content = panel;
        Loaded += (_, _) => { if (secret) _password.Focus(); else { _text.Focus(); _text.SelectAll(); } };
    }
}
