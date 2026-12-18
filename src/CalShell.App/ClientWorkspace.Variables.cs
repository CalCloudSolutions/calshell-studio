using System.Windows;
using System.Windows.Controls;
using CalShell.Core.PowerShell;

namespace CalShell.App;

public partial class ClientWorkspace
{
    private PowerShellSession? _displayedVariableSession;
    private string? _displayedVariableEngine;
    private Task? _variableReadTask;
    private bool _loadingVariables;
    private bool _refreshVariablesAgain;
    private bool _updatingVariableRows;

    private bool CanChangeVariables => !_closingInProgress && !_closingApproved
        && !_executionInProgress && !_runPreparation && !_gitBusy;

    private void Variables_Click(object sender, RoutedEventArgs e)
    {
        if (SidebarSplitter.Visibility == Visibility.Collapsed) ToggleSidebar_Click(sender, e);
        var opening = VariablesPane.Visibility != Visibility.Visible;
        ExplorerPane.Visibility = opening ? Visibility.Collapsed : Visibility.Visible;
        VariablesPane.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
        if (opening)
        {
            RefreshVariablesPane();
            VariableNameBox.Focus();
        }
        else
        {
            _displayedVariableSession = null;
            _displayedVariableEngine = null;
            SetVariableRows([]);
            ClearVariableFields();
        }
    }

    private void RefreshVariablesPane()
    {
        if (VariablesPane?.Visibility != Visibility.Visible) return;
        var engine = SelectedEngine;
        VariablesEngineText.Text = engine?.Name ?? "Select a PowerShell engine.";
        var session = engine is not null && _sessions.TryGetValue(engine.Id, out var running) && running.IsRunning
            ? running : null;
        if (!ReferenceEquals(_displayedVariableSession, session) || _displayedVariableEngine != engine?.Id)
        {
            if (_displayedVariableSession is not null || _displayedVariableEngine != engine?.Id)
                ClearVariableFields();
            _displayedVariableEngine = engine?.Id;
            _displayedVariableSession = session;
            SetVariableRows([]);
        }

        UpdateVariableEditor();
        if (!CanChangeVariables || session is null) return;
        if (_loadingVariables)
        {
            _refreshVariablesAgain = true;
            return;
        }
        if (!_executionGate.Wait(0)) return;
        _loadingVariables = true;
        UpdateVariableEditor();
        _variableReadTask = ReadVariableRowsAsync(session);
    }

    private async Task WaitForVariableReadAsync()
    {
        while (_variableReadTask is { IsCompleted: false } read)
            await read;
    }

    private async Task ReadVariableRowsAsync(PowerShellSession session)
    {
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var variables = await session.GetVariablesAsync(deadline.Token);
            if (ReferenceEquals(_displayedVariableSession, session) && session.IsRunning)
                SetVariableRows(variables);
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_displayedVariableSession, session))
                VariablesStatusText.Text = ex.Message;
        }
        finally
        {
            _executionGate.Release();
            _loadingVariables = false;
            UpdateVariableEditor();
            if (_refreshVariablesAgain)
            {
                _refreshVariablesAgain = false;
                RefreshVariablesPane();
            }
        }
    }

    private void SetVariableRows(IReadOnlyList<SessionVariable> rows)
    {
        var previous = SessionVariablesList.SelectedItem as SessionVariable;
        var selected = rows.FirstOrDefault(row =>
            string.Equals(row.Name, previous?.Name, StringComparison.OrdinalIgnoreCase));
        var updateValue = previous is not null && selected is not null && VariableNameBox.Text == previous.Name
            && VariableValueBox.Text == VariableEditText(previous);
        _updatingVariableRows = true;
        try
        {
            SessionVariablesList.ItemsSource = rows;
            SessionVariablesList.SelectedItem = selected;
        }
        finally { _updatingVariableRows = false; }
        if (updateValue) VariableValueBox.Text = VariableEditText(selected!);
        VariablesEmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateVariableEditor() =>
        VariablesEditor.IsEnabled = SelectedEngine is not null && CanChangeVariables && !_loadingVariables;

    private void ClearVariableFields()
    {
        VariableNameBox.Clear();
        VariableValueBox.Clear();
        VariablesStatusText.Text = "Changes apply to this session.";
    }

    private void SessionVariable_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingVariableRows || SessionVariablesList.SelectedItem is not SessionVariable variable) return;
        VariableNameBox.Text = variable.Name;
        VariableValueBox.Text = VariableEditText(variable);
        VariablesStatusText.Text = variable.IsPreview ? "Preview shown. Enter a new value to replace this variable."
            : variable.TextValue is null ? "This variable contains a non-text value." : "Changes apply to this session.";
    }

    private static string VariableEditText(SessionVariable variable) =>
        variable.IsPreview ? "" : variable.TextValue ?? "";

    private async void SetSessionVariable_Click(object sender, RoutedEventArgs e) =>
        await ChangeSessionVariableAsync(VariableValueBox.Text);

    private async void RemoveSessionVariable_Click(object sender, RoutedEventArgs e) =>
        await ChangeSessionVariableAsync(null);

    private async Task ChangeSessionVariableAsync(string? value)
    {
        if (!CanChangeVariables || SelectedEngine is null) return;
        string name;
        try { name = PowerShellSession.NormalizeVariableName(VariableNameBox.Text); }
        catch (ArgumentException ex)
        {
            VariablesStatusText.Text = ex.Message;
            VariableNameBox.Focus();
            return;
        }
        if (!EnsureTrusted()) return;
        if (!await _executionGate.WaitAsync(0))
        {
            VariablesStatusText.Text = "Wait for the current session operation to finish.";
            return;
        }

        _executionInProgress = true;
        EngineBox.IsEnabled = false;
        UpdateVariableEditor();
        VariablesStatusText.Text = "Updating the session…";
        try
        {
            var session = await GetSessionAsync();
            _activeExecutionSession = session;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var result = value is null
                ? await session.RemoveVariableAsync(name, deadline.Token)
                : await session.SetVariableAsync(name, value, deadline.Token);
            VariablesStatusText.Text = result.Success
                ? value is null ? "Removed $" + name + " from this session." : "$" + name + " is set for this session."
                : result.Error ?? "The variable change did not complete.";
            if (result.Success && value is null) VariableValueBox.Clear();
        }
        catch (Exception ex)
        {
            VariablesStatusText.Text = ex.Message;
        }
        finally
        {
            _activeExecutionSession = null;
            _executionInProgress = false;
            EngineBox.IsEnabled = true;
            _executionGate.Release();
            RefreshSessionStatus();
        }
    }
}
