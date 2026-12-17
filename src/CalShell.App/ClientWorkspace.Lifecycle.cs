using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CalShell.Core.PowerShell;
using Microsoft.Win32;

namespace CalShell.App;

public partial class ClientWorkspace
{
    private readonly Dictionary<PowerShellSession, MicrosoftServices> _connections = [];
    private (PowerShellSession Session, PromptRequest Request)? _prompt;
    private bool _stopRequested;
    internal bool HasConnection => SelectedEngine is { } engine && _sessions.TryGetValue(engine.Id, out var session)
        && session.IsRunning && _connections.ContainsKey(session);

    private void UpdateTarget()
    {
        var target = Profile.Connection;
        TargetPanel.Visibility = target is null ? Visibility.Collapsed : Visibility.Visible;
        if (target is null) return;
        TargetStatus.Text = HasConnection ? "Connected · " + _connections[_sessions[SelectedEngine!.Id]] : "Sign-in required";
        TargetTenant.Text = "Tenant " + target.Tenant.ToString("D");
        TargetPanel.ToolTip = TargetTenant.Text + (target.Subscription is { } sub ? "\nSubscription " + sub.ToString("D") : "");
    }

    internal void ShowClient()
    {
        Visibility = Visibility.Visible;
        RefreshWindowTitle();
        UpdateTarget();
        if (_workspace is null && Profile.Folder is { } path)
        {
            // Only restore local folders. A saved network path may trigger Windows authentication.
            try
            {
                if (Path.IsPathFullyQualified(path) && path.Length >= 3 && path[1] == ':' && new DriveInfo(path).DriveType == DriveType.Fixed
                    && Directory.Exists(path)) _ = SetWorkspaceAsync(path);
                else StatusText.Text = "Reopen this client's folder manually: " + path;
            }
            catch (Exception) { StatusText.Text = "Open this client's folder manually."; }
        }
        if (SelectedEngine is { } engine && _consoleBuffers.TryGetValue(engine.Id, out var buffer))
        {
            ConsoleOutputBox.Text = buffer.ToString();
            ConsoleOutputBox.ScrollToEnd();
        }
        Dispatcher.InvokeAsync(() =>
        {
            if (!IsCurrent) return;
            if (_prompt is { } pending) FocusPrompt(pending.Request);
            else CurrentDocument?.Editor.Focus();
        }, DispatcherPriority.Input);
    }

    internal void HideClient()
    {
        CloseEditorCompletion();
        Visibility = Visibility.Collapsed;
    }

    internal void Rename(string name)
    {
        Profile = Profile with { Name = name };
        RefreshWindowTitle();
        _host.UpdateTab(this);
        _host.LayoutChanged();
    }

    internal async Task ChangeTargetAsync(ClientConnection? target)
    {
        if (Busy || Profile.Connection == target) return;
        if (_sessions.Count > 0 && MessageBox.Show(_host,
            $"Changing the connection ends all PowerShell sessions for {Profile.Name}, including their variables. Continue?",
            "Change connection", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        _closingInProgress = true;
        IsEnabled = false;
        _host.UpdateTab(this);
        try
        {
            await WaitForVariableReadAsync();
            await CloseSessionsAsync();
            Profile = Profile with { Connection = target };
            _workspaceTrusted = false;
            TrustButton.Content = target is null ? "Trust workspace" : "Trust and connect";
            TrustButton.IsEnabled = true;
            if (_workspace is not null) WorkspaceText.Text = "Untrusted workspace: " + _workspace;
            StatusText.Text = target is null ? "Manual sign-in" : $"Select Connect for tenant {target.Tenant:D}.";
            _host.LayoutChanged();
        }
        finally
        {
            _closingInProgress = false;
            IsEnabled = true;
            RefreshSessionStatus();
        }
    }

    internal async Task DisconnectAsync()
    {
        if (Busy || !HasConnection) return;
        if (MessageBox.Show(_host,
            $"Disconnect {Profile.Name}? This ends this tab's PowerShell processes and clears its variables and console. The tenant settings and open scripts are kept. Other tabs stay connected.",
            "Disconnect session", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        await EndConnectionAsync();
    }

    private async Task EndConnectionAsync()
    {
        // Retire only this tab's workers. Provider-wide sign-out can affect other tabs.
        _closingInProgress = true;
        IsEnabled = false;
        _host.UpdateTab(this);
        try
        {
            await WaitForVariableReadAsync();
            await CloseSessionsAsync();
            StatusText.Text = "Disconnected. Select Connect to sign in again.";
        }
        finally
        {
            _closingInProgress = false;
            IsEnabled = true;
            RefreshSessionStatus();
        }
    }

    internal async Task ConnectAsync()
    {
        if (Busy || HasConnection || Profile.Connection is null) return;
        if (_workspace is null)
        {
            var dialog = new OpenFolderDialog { Title = $"Choose a workspace for {Profile.Name} before signing in" };
            if (dialog.ShowDialog(_host) != true || !await SetWorkspaceAsync(dialog.FolderName)) return;
        }
        if (IsCurrent && !Busy) await ExecuteAsync("", connect: true);
    }

    private void ShowPrompt(PowerShellSession session, PromptRequest request)
    {
        if (_closingInProgress || _stopRequested || session != _activeExecutionSession || !session.IsBusy) return;
        _prompt = (session, request);
        PromptLabel.Text = request.Message;
        PromptLabel.ToolTip = request.Message;
        PromptInput.Visibility = request.IsSecret ? Visibility.Collapsed : Visibility.Visible;
        PromptPassword.Visibility = request.IsSecret ? Visibility.Visible : Visibility.Collapsed;
        PromptPanel.Visibility = Visibility.Visible;
        _host.UpdateTab(this);
        if (IsCurrent) FocusPrompt(request);
    }

    private void FocusPrompt(PromptRequest request)
    {
        if (request.IsSecret) PromptPassword.Focus();
        else PromptInput.Focus();
    }

    private void ClearPrompt()
    {
        _prompt = null;
        PromptPassword.Clear();
        PromptInput.Clear();
        PromptLabel.ToolTip = null;
        PromptLabel.Text = "";
        PromptPanel.Visibility = Visibility.Collapsed;
        _host.UpdateTab(this);
    }

    private async void Prompt_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        await AnswerAsync(e.Key == Key.Escape);
    }

    private async void SendPrompt_Click(object sender, RoutedEventArgs e) => await AnswerAsync(false);
    private async void CancelPrompt_Click(object sender, RoutedEventArgs e) => await AnswerAsync(true);

    private async Task AnswerAsync(bool cancel)
    {
        if (!IsCurrent || _prompt is not { } pending) return;
        var text = cancel ? "" : pending.Request.IsSecret ? PromptPassword.Password : PromptInput.Text;
        ClearPrompt();
        try { await pending.Session.SendInputAsync(pending.Request.Id, text, cancel); }
        catch (Exception ex) { AppendOutput(pending.Session.Engine.Id, "Error", ex.Message); }
    }

    internal async Task<bool> ConfirmCloseAsync()
    {
        if (_gitBusy || _closingInProgress || (_runPreparation && !_executionInProgress) || _openingDocuments.Count != 0)
        {
            ShowInfo("Wait for the current file, connection or Git operation to finish.");
            return false;
        }
        if (_executionInProgress && MessageBox.Show(_host,
            $"PowerShell is running in {Profile.Name}. Closing ends this session and cannot undo completed changes. Continue?",
            "Execution in progress", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
        foreach (var doc in _documents.Values.Where(document => document.IsDirty).ToArray())
        {
            var answer = MessageBox.Show(_host, $"Save changes to {doc.DisplayName} in {Profile.Name}?",
                "Unsaved script", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel || (answer == MessageBoxResult.Yes && !await SaveDocumentAsync(doc))) return false;
        }
        return true;
    }

    internal async Task ShutdownAsync()
    {
        _closingInProgress = _closingApproved = _stopRequested = true;
        _recoveryTimer.Stop();
        ClearAiPreview();
        CloseEditorCompletion();
        SelectCompletionEngine(null);
        SystemEvents.UserPreferenceChanged -= SystemPreferenceChanged;
        if (_activeExecutionSession is { } running) await running.StopAsync();
        await _executionGate.WaitAsync();
        try
        {
            await CloseSessionsAsync();
            _outputTimer.Stop();
            _assistant.Dispose();
            TrySaveSettings();
            try { await _secureStore.SaveRecoveryAsync([]); }
            catch (Exception ex) { ShowError("Clear recovered drafts", ex); }
        }
        finally { _executionGate.Release(); }
    }
}
