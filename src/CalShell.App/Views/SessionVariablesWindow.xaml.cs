using System.ComponentModel;
using System.Windows;
using CalShell.App.Services;
using CalShell.Core.PowerShell;

namespace CalShell.App.Views;

internal sealed partial class SessionVariablesWindow : Window
{
    private readonly Func<string, string?, Task<ExecutionResult>> _changeVariable;
    private bool _busy;

    public SessionVariablesWindow(string engineName, Func<string, string?, Task<ExecutionResult>> changeVariable)
    {
        InitializeComponent();
        SessionHeading.Text = engineName;
        _changeVariable = changeVariable;
        Loaded += (_, _) => NameBox.Focus();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ThemeManager.ApplyTitleBar(this);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_busy) e.Cancel = true;
    }

    private async void Set_Click(object sender, RoutedEventArgs e) => await ApplyAsync(ValueBox.Text);
    private async void Remove_Click(object sender, RoutedEventArgs e) => await ApplyAsync(null);

    private async Task ApplyAsync(string? value)
    {
        if (_busy) return;
        string name;
        try { name = PowerShellSession.NormalizeVariableName(NameBox.Text); }
        catch (ArgumentException ex)
        {
            ChangeStatus.Text = ex.Message;
            NameBox.Focus();
            return;
        }

        SetBusy(true);
        ChangeStatus.Text = "Updating the PowerShell session…";
        try
        {
            var result = await _changeVariable(name, value);
            if (!result.Success)
                ChangeStatus.Text = result.Error ?? "The variable change did not complete.";
            else
            {
                ValueBox.Clear();
                ChangeStatus.Text = value is null
                    ? "Removed $" + name + " from this session."
                    : "$" + name + " is set for this session.";
            }
        }
        catch (Exception ex)
        {
            ChangeStatus.Text = ex.Message;
        }
        finally { SetBusy(false); }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        NameBox.IsEnabled = ValueBox.IsEnabled = SetButton.IsEnabled = RemoveButton.IsEnabled = CloseButton.IsEnabled = !busy;
    }
}
