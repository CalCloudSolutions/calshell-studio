using System.Windows;
using CalShell.App.Views;
using CalShell.Core.PowerShell;

namespace CalShell.App;

public partial class MainWindow
{
    private void Variables_Click(object sender, RoutedEventArgs e)
    {
        if (_closingInProgress || _closingApproved) return;
        if (_executionInProgress || _runPreparation || _gitBusy)
        {
            ShowInfo("Wait for the current operation before changing session variables.");
            return;
        }
        if (SelectedEngine is not { } engine)
        {
            ShowInfo("Select a PowerShell engine first.");
            return;
        }
        if (!EnsureTrusted()) return;

        new SessionVariablesWindow(engine.Name, ChangeSessionVariableAsync) { Owner = this }.ShowDialog();
    }

    private async Task<ExecutionResult> ChangeSessionVariableAsync(string name, string? value)
    {
        if (!await _executionGate.WaitAsync(0))
            return new ExecutionResult(false, false, "Wait for the current command before changing a session variable.");
        _executionInProgress = true;
        try
        {
            var session = await GetSessionAsync();
            _activeExecutionSession = session;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            return value is null
                ? await session.RemoveVariableAsync(name, deadline.Token)
                : await session.SetVariableAsync(name, value, deadline.Token);
        }
        finally
        {
            _activeExecutionSession = null;
            _executionInProgress = false;
            _executionGate.Release();
            RefreshSessionStatus();
        }
    }
}
