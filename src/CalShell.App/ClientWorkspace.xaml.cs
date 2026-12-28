using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CalShell.App.Models;
using CalShell.App.Services;
using CalShell.App.Views;
using CalShell.Core.AI;
using CalShell.Core.Git;
using CalShell.Core.PowerShell;
using ICSharpCode.AvalonEdit.Search;
using Microsoft.Win32;

namespace CalShell.App;

// The window hosts the active client's menu above the shared client strip.
public class WorkspaceView : UserControl
{
    public Grid WorkspaceHeader { get; set; } = null!;
}

public partial class ClientWorkspace : WorkspaceView
{
    private const string ScriptAssistReportUrl = "https://calcloud.me/contact";

    private readonly LocalSettings _settings;
    private readonly SecureLocalStore _secureStore;
    private readonly GitService _git = new();
    private readonly OpenAiAssistant _assistant = new();
    private readonly Dictionary<TabItem, ScriptDocument> _documents = new();
    private readonly HashSet<string> _openingDocuments = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PowerShellSession> _sessions = new();
    private readonly Dictionary<string, ConsoleBuffer> _consoleBuffers = new();
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private readonly SemaphoreSlim _executionGate = new(1, 1);
    private readonly DispatcherTimer _recoveryTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _outputTimer = new() { Interval = TimeSpan.FromMilliseconds(75) };
    private readonly ConcurrentQueue<(string EngineId, string Stream, string Text)> _pendingOutput = new();
    private int _pendingOutputCount;
    private int _droppedOutput;
    private string? _workspace;
    private bool _workspaceTrusted;
    private bool _localFolder;
    private string ExecutionFolder => _workspace ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private bool _ready;
    private readonly bool _isElevated;
    private bool _closingApproved;
    private bool _closingInProgress;
    private bool _executionInProgress;
    private bool _connecting;
    private bool _runPreparation;
    private ScriptDocument? _preparedDocument;
    private bool _gitBusy;
    private bool _loadingGit;
    private int _diffGeneration;
    private int _untitledSequence;
    private PowerShellSession? _activeExecutionSession;
    private CancellationTokenSource? _aiCancellation;

    private ScriptDocument? CurrentDocument => DocumentTabs.SelectedItem is TabItem tab && _documents.TryGetValue(tab, out var doc) ? doc : null;
    private PowerShellEngine? SelectedEngine => EngineBox.SelectedItem as PowerShellEngine;
    private sealed record GitEntryView(GitStatusEntry Entry)
    {
        public string Display => $"{Entry.IndexStatus}{Entry.WorkTreeStatus}  {Entry.Path}";
    }

    private readonly StudioWindow _host;
    internal ClientProfile Profile { get; private set; }
    private bool IsCurrent => _host.Active == this;
    internal bool Busy => _executionInProgress || _runPreparation || _gitBusy || _closingInProgress;
    internal string Activity => _inputWindow is not null ? "Input needed" : _executionInProgress ? "Running"
        : SelectedEngine is { } engine && _sessions.TryGetValue(engine.Id, out var session) && session.IsRunning
            ? "Ready" : "Idle";

    internal ClientWorkspace(StudioWindow host, ClientProfile profile, LocalSettings settings)
    {
        _host = host;
        Profile = profile;
        _isElevated = host.Elevated;
        _settings = settings;
        _secureStore = new SecureLocalStore(_isElevated, profile.Id);
        InitializeComponent();
        WorkArea.SizeChanged += (_, _) => ToolbarSpacing();
        EditorArea.SizeChanged += (_, _) =>
        {
            ConsoleRow.MaxHeight = Math.Max(120, EditorArea.ActualHeight - 90);
            PositionConsole();
        };
        InitializeAppearance();
        InitializeAdministratorMode();
        _recoveryTimer.Tick += RecoveryTimer_Tick;
        _outputTimer.Tick += (_, _) => FlushOutput();
        _outputTimer.Start();
    }

    internal void Initialize(IReadOnlyList<PowerShellEngine> engines)
    {
        try
        {
            AiModelBox.Text = _settings.AiModel;
            try
            {
                ApiKeyBox.Password = _secureStore.ReadApiKey() ?? "";
                if (ApiKeyBox.Password.Length > 0) KeyStatusText.Text = "Saved key loaded for this Windows user.";
            }
            catch { KeyStatusText.Text = "The saved key could not be decrypted. Enter and save it again."; }

            RestoreDrafts();
            if (_documents.Count == 0) AddDocument(ScriptDocument.New(++_untitledSequence));
            RefreshWindowTitle();
            EngineBox.ItemsSource = engines;
            EngineBox.SelectedItem = Profile.EngineId is null ? engines.FirstOrDefault(engine => !engine.IsLegacy)
                : engines.FirstOrDefault(engine => engine.Id == Profile.EngineId);
            _ready = true;
            ApplyTextScale();
            SystemEvents.UserPreferenceChanged += SystemPreferenceChanged;
            RefreshSessionStatus();
            if (engines.Count == 0) StatusText.Text = "No supported PowerShell engine found. Install PowerShell 7 or enable Windows PowerShell 5.1.";
            else if (SelectedEngine is null) StatusText.Text = "Preferred engine unavailable. Choose an installed engine explicitly.";
            else StatusText.Text = "Ready · open a folder before execution · " + (_isElevated ? "administrator permissions" : "standard user");
        }
        catch (Exception ex) { ShowError("Startup", ex); }
    }

    private void RestoreDrafts()
    {
        try
        {
            var drafts = _secureStore.ReadRecovery();
            if (drafts.Count == 0) return;
            if (MessageBox.Show(_host, $"{Profile.Name} - Recover {drafts.Count} unsaved script draft(s) from the previous session? Recovery restores text only; no script runs or connections are resumed.", "Recover unsaved drafts", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                foreach (var draft in drafts.Take(40)) AddDocument(ScriptDocument.Recover(draft));
            }
            else _ = _secureStore.SaveRecoveryAsync([]);
        }
        catch (Exception ex) { StatusText.Text = "Draft recovery unavailable: " + ex.Message; }
    }

    private void AddDocument(ScriptDocument document)
    {
        ApplyEditorTheme(document);
        SpaceEditor(document);
        var search = SearchPanel.Install(document.Editor);
        _searchPanels[document] = search;
        search.SetResourceReference(BackgroundProperty, "ChromeBackground");
        search.SetResourceReference(ForegroundProperty, "AppForeground");
        search.SetResourceReference(SearchPanel.MarkerBrushProperty, "SelectionBrush");
        AttachEditorCompletion(document);
        var tab = new TabItem { Content = document.Editor, Tag = document };
        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var close = new Button { Content = "×", Style = (Style)FindResource("QuietAction"), Padding = new Thickness(5, 0, 5, 0), MinHeight = 22, Margin = new Thickness(7, 0, 0, 0), ToolTip = "Close script" };
        close.Click += async (_, args) => { args.Handled = true; await CloseDocumentAsync(tab); };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(title); header.Children.Add(close); tab.Header = header;
        _documents.Add(tab, document);
        DocumentTabs.Items.Add(tab);
        DocumentTabs.SelectedItem = tab;
        document.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(ScriptDocument.IsDirty) or nameof(ScriptDocument.DisplayName))
            {
                RefreshDocumentHeader(tab, document);
                if (ReferenceEquals(CurrentDocument, document)) RefreshWindowTitle();
            }
        };
        document.Editor.TextChanged += (_, _) =>
        {
            ScheduleRecovery();
            if (_aiPreview?.Selection?.Document == document) RefreshAiActions();
        };
        document.Editor.TextArea.Caret.PositionChanged += (_, _) =>
        {
            if (ReferenceEquals(CurrentDocument, document)) RefreshDocumentStatus();
        };
        RefreshDocumentHeader(tab, document);
        if (IsCurrent) document.Editor.Focus();
    }

    private void RefreshDocumentHeader(TabItem tab, ScriptDocument document)
    {
        if (tab.Header is StackPanel header && header.Children[0] is TextBlock title) title.Text = "›_    " + document.DisplayName + (document.IsDirty ? " •" : "");
        tab.ToolTip = document.FilePath ?? "Unsaved script";
        if (ReferenceEquals(CurrentDocument, document)) UpdateTrail();
        _host.SyncScripts(this);
    }

    private void ApplyEditorTheme(ScriptDocument document)
    {
        document.Editor.SetResourceReference(Control.BackgroundProperty, "EditorBackground");
        document.Editor.SetResourceReference(Control.ForegroundProperty, "AppForeground");
        document.Editor.LineNumbersForeground = (Brush)FindResource("MutedForeground");
        document.Editor.TextArea.SelectionBrush = (Brush)FindResource("SelectionBrush");
        document.Editor.TextArea.SelectionForeground = (Brush)FindResource("AppForeground");
        document.Editor.SyntaxHighlighting = document.IsPowerShell ? ThemeManager.CreatePowerShellHighlighting() : null;
        document.Editor.SetResourceReference(Control.FontSizeProperty, "EditorTextSize");
    }

    private void Document_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, DocumentTabs)) return;
        CloseEditorCompletion();
        RefreshDocumentStatus();
        RefreshWindowTitle();
        _host.SyncScripts(this);
        UpdateTrail();
        RevealExplorerPath(CurrentDocument?.FilePath);
    }

    private void RefreshDocumentStatus()
    {
        if (DocumentStatusText is null) return;
        var doc = CurrentDocument;
        DocumentStatusText.Text = doc is null ? "" : $"{doc.EncodingLabel} · Ln {doc.Editor.TextArea.Caret.Line}, Col {doc.Editor.TextArea.Caret.Column}";
    }

    private void RefreshWindowTitle()
    {
        var doc = CurrentDocument;
        if (IsCurrent) _host.Title = Profile.Name + " - " + (doc is null ? "CalShell Studio" : $"{doc.DisplayName}{(doc.IsDirty ? " *" : "")} - CalShell Studio") + (_isElevated ? " [Administrator]" : "");
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (_documents.Count + _openingDocuments.Count >= 40) { ShowInfo("This alpha supports up to 40 open documents."); return; }
        AddDocument(ScriptDocument.New(++_untitledSequence));
    }

    private async void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Open a script or text file", Filter = "PowerShell files|*.ps1;*.psm1;*.psd1;*.ps1xml|All files|*.*", Multiselect = false };
        if (dialog.ShowDialog(_host) == true) await OpenDocumentAsync(dialog.FileName);
    }

    private async Task OpenDocumentAsync(string path)
    {
        string? pendingPath = null;
        try
        {
            var fullPath = Path.GetFullPath(path);
            var existing = _documents.FirstOrDefault(pair => string.Equals(pair.Value.FilePath, fullPath, StringComparison.OrdinalIgnoreCase));
            if (existing.Key is not null) { DocumentTabs.SelectedItem = existing.Key; return; }
            if (_openingDocuments.Contains(fullPath)) return;
            if (_documents.Count + _openingDocuments.Count >= 40) { ShowInfo("Close a document before opening another. Each client supports 40 open documents."); return; }
            _openingDocuments.Add(fullPath);
            pendingPath = fullPath;
            var doc = await ScriptDocument.OpenAsync(fullPath);
            if (_closingInProgress || _closingApproved) return;
            AddDocument(doc);
            if (_workspace is null) await SetWorkspaceAsync(Path.GetDirectoryName(fullPath)!);
            StatusText.Text = "Opened " + doc.DisplayName;
        }
        catch (Exception ex) { ShowError("Open file", ex); }
        finally { if (pendingPath is not null) _openingDocuments.Remove(pendingPath); }
    }

    private async void Save_Click(object sender, RoutedEventArgs e) { if (!_runPreparation && CurrentDocument is { } doc) await SaveDocumentAsync(doc); }
    private async void SaveAs_Click(object sender, RoutedEventArgs e) { if (!_runPreparation && CurrentDocument is { } doc) await SaveDocumentAsync(doc, true); }

    private async void ReloadScript_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentDocument is not { FilePath: not null } doc) return;
        if (_runPreparation && ReferenceEquals(doc, _preparedDocument)) { ShowInfo("Wait for this script's execution to finish before reloading it."); return; }
        if (doc.IsDirty && MessageBox.Show(_host, "Discard unsaved editor changes and reload the saved file?", "Reload script", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            var replacement = await ScriptDocument.OpenAsync(doc.FilePath);
            var tab = _documents.First(pair => pair.Value == doc).Key;
            _searchPanels.Remove(doc);
            _documents.Remove(tab); DocumentTabs.Items.Remove(tab);
            _host.SyncScripts(this);
            if (_aiPreview?.Selection?.Document == doc) ClearAiPreview();
            AddDocument(replacement); await SaveRecoveryAsync();
            StatusText.Text = "Reloaded " + replacement.DisplayName + " from disk. Review before running.";
        }
        catch (Exception ex) { ShowError("Reload script", ex); }
    }

    private async Task<bool> SaveDocumentAsync(ScriptDocument doc, bool saveAs = false)
    {
        try
        {
            var priorPath = doc.FilePath;
            var path = doc.FilePath;
            if (saveAs || path is null)
            {
                var dialog = new SaveFileDialog { Title = "Save PowerShell script", FileName = doc.DisplayName, Filter = "PowerShell script|*.ps1|PowerShell module|*.psm1|PowerShell data|*.psd1|All files|*.*", DefaultExt = ".ps1", AddExtension = true, OverwritePrompt = true };
                if (SelectedExplorerFolder is { } folder) dialog.InitialDirectory = folder;
                if (dialog.ShowDialog(_host) != true) return false;
                path = dialog.FileName;
            }
            if (await doc.ChangedOnDiskAsync(path) && MessageBox.Show(_host, "This file changed or was removed outside CalShell. Overwrite the on-disk file with the editor content?", "External file change", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return false;
            await doc.SaveAsync(path);
            await SaveRecoveryAsync();
            StatusText.Text = "Saved " + doc.DisplayName + " · " + doc.EncodingLabel;
            if (_workspace is null) await SetWorkspaceAsync(Path.GetDirectoryName(path)!, true);
            else if (!string.Equals(priorPath, doc.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                ApplyEditorTheme(doc);
                RefreshWorkspaceExplorer();
                RevealExplorerPath(doc.FilePath);
            }
            return true;
        }
        catch (EncoderFallbackException) { ShowInfo("The existing file encoding cannot represent one or more new characters. The original file was preserved. Copy the content into a new UTF-8 script to save those characters."); return false; }
        catch (Exception ex) { ShowError("Save script", ex); return false; }
    }

    private async Task<bool> CloseDocumentAsync(TabItem tab)
    {
        if (!_documents.TryGetValue(tab, out var doc)) return true;
        if (_runPreparation && ReferenceEquals(doc, _preparedDocument)) { ShowInfo("Stop or finish this script's execution before closing its tab."); return false; }
        if (doc.IsDirty)
        {
            var answer = MessageBox.Show(_host, $"Save changes to {doc.DisplayName}?", "Unsaved script", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return false;
            if (answer == MessageBoxResult.Yes && !await SaveDocumentAsync(doc)) return false;
        }
        _searchPanels.Remove(doc);
        _documents.Remove(tab); DocumentTabs.Items.Remove(tab);
        _host.SyncScripts(this);
        if (_aiPreview?.Selection?.Document == doc) ClearAiPreview();
        await SaveRecoveryAsync();
        return true;
    }

    private async void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Open a script workspace" };
        if (dialog.ShowDialog(_host) == true) await SetWorkspaceAsync(dialog.FolderName);
    }

    private async Task<bool> SetWorkspaceAsync(string folder, bool initialWorkspaceForSave = false)
    {
        try
        {
            await WaitForVariableReadAsync();
            var full = Path.GetFullPath(folder);
            if (!Directory.Exists(full)) throw new DirectoryNotFoundException("The workspace folder does not exist.");
            if (string.Equals(full, _workspace, StringComparison.OrdinalIgnoreCase)) return true;
            if (_executionInProgress || (_runPreparation && !(initialWorkspaceForSave && _workspace is null)) || _gitBusy) { ShowInfo("Wait for the current execution or Git operation to finish before changing workspace."); return false; }
            if (_sessions.Count > 0 && MessageBox.Show(_host, "Changing workspace closes the current PowerShell sessions, including their variables, modules and sign-ins. Continue?", "Change workspace", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return false;
            await CloseSessionsAsync();
            _workspace = full; _workspaceTrusted = false;
            _localFolder = WorkspacePolicy.IsPlainLocalFolder(full);
            Profile = Profile with { Folder = full };
            _host.LayoutChanged();
            CloseEditorCompletion();
            WorkspaceText.Text = "Untrusted workspace: " + full;
            TrustButton.Content = Profile.Connection is null ? "Trust workspace" : "Trust and connect";
            TrustButton.IsEnabled = true;
            StatusText.Text = _localFolder ? "Local folder · ready for manual execution" : "Review the folder before trusting this client workspace.";
            GitRepositoryText.Text = "Refresh to inspect this repository after trusting the workspace.";
            _diffGeneration++; GitChangesList.ItemsSource = null; GitDiffBox.Clear(); GitOutputBox.Clear();
            ClearAiPreview();
            RefreshWorkspaceExplorer(preserveState: false);
            RevealExplorerPath(CurrentDocument?.FilePath);
            RefreshSessionStatus();
            return true;
        }
        catch (Exception ex) { ShowError("Open workspace", ex); return false; }
    }

    private bool EnsureTrusted(bool git = false, string? sourcePath = null)
    {
        if (_workspaceTrusted) return true;
        // Recheck on each explicit action in case a repository was initialized since opening.
        if (!git)
        {
            _localFolder = WorkspacePolicy.IsPlainLocalFolder(ExecutionFolder);
            RefreshTrust();
            if (_localFolder && (sourcePath == null || WorkspacePolicy.IsPlainLocalFolder(sourcePath, script: true))) return true;
        }
        if (_workspace is null) { ShowInfo("Open a workspace folder first."); return false; }
        var answer = MessageBox.Show(_host, $"Trust this workspace for {Profile.Name}?\n\n" + _workspace + "\n\nThis permits PowerShell execution and Git commands. Scripts run with your Windows permissions. Trust is not a sandbox and does not make downloaded code safe. Existing Windows security policies still apply.", "Trust workspace", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return false;
        _workspaceTrusted = true;
        RefreshTrust();
        WorkspaceText.Text = "Trusted for this client tab: " + _workspace;
        TrustButton.Content = "Trusted"; TrustButton.IsEnabled = false;
        StatusText.Text = "Workspace trusted · no scripts have been run automatically";
        return true;
    }

    private bool IsDocumentInWorkspace(ScriptDocument doc)
    {
        if (doc.FilePath is null) return true;
        if (_workspace is null) return false;
        var relative = Path.GetRelativePath(_workspace, doc.FilePath);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }

    private async void Trust_Click(object sender, RoutedEventArgs e)
    {
        if (Profile.Connection is null) EnsureTrusted();
        else await ConnectAsync();
    }

    private async void RunScript_Click(object sender, RoutedEventArgs e)
    {
        var doc = CurrentDocument;
        if (doc is null || _closingInProgress) return;
        if (_runPreparation || _executionInProgress || _gitBusy) { ShowInfo("Wait for the current execution or Git operation to finish."); return; }
        _runPreparation = true; _preparedDocument = doc;
        doc.Editor.IsReadOnly = true; EngineBox.IsEnabled = false; RunButton.IsEnabled = false;
        try
        {
            if ((doc.FilePath is null || doc.IsDirty) && !await SaveDocumentAsync(doc)) return;
            var path = doc.FilePath;
            if (path is null || !_documents.Values.Contains(doc) || doc.IsDirty) { ShowInfo("The document changed while being saved. Review it and run again."); return; }
            if (await doc.ChangedOnDiskAsync(path)) { ShowInfo("This script changed on disk after it was opened. Use File > Reload from disk to review the saved content before running it."); return; }
            if (doc.IsDirty || !string.Equals(path, doc.FilePath, StringComparison.OrdinalIgnoreCase)) { ShowInfo("The document changed while preparing execution. Review it and run again."); return; }
            if (!string.Equals(Path.GetExtension(path), ".ps1", StringComparison.OrdinalIgnoreCase)) { ShowInfo("F5 runs saved .ps1 scripts. Module and data files can be edited here; load them with an explicit command when required."); return; }
            if (!IsDocumentInWorkspace(doc)) { ShowInfo("Open this script's containing folder as the workspace before executing it. The current trust decision applies only to the open workspace."); return; }
            await ExecuteAsync(doc.Editor.Text, path, true);
        }
        catch (Exception ex) { ShowError("Prepare script execution", ex); }
        finally { doc.Editor.IsReadOnly = false; _preparedDocument = null; _runPreparation = false; EngineBox.IsEnabled = true; RefreshSessionStatus(); }
    }

    private async void RunSelection_Click(object sender, RoutedEventArgs e)
    {
        var doc = CurrentDocument;
        if (doc is null) return;
        if (!IsDocumentInWorkspace(doc)) { ShowInfo("Open this script's folder as the workspace before executing its content."); return; }
        var code = doc.Editor.SelectionLength > 0 ? doc.Editor.SelectedText : doc.Editor.Document.GetText(doc.Editor.Document.GetLineByOffset(doc.Editor.CaretOffset));
        if (!string.IsNullOrWhiteSpace(code)) await ExecuteAsync(code, selectionSource: doc.FilePath);
    }

    private async Task ExecuteAsync(string script, string? filePath = null, bool preparedScript = false, bool connect = false, string? selectionSource = null)
    {
        await WaitForVariableReadAsync();
        if (_closingInProgress) return;
        if (_gitBusy || (_runPreparation && !preparedScript)) { ShowInfo("Wait for the current Git operation or script preparation to finish."); return; }
        if (SelectedEngine is null) { ShowInfo("No supported PowerShell engine is selected."); return; }
        if (Profile.Connection is not null && !connect && !HasConnection)
        {
            ShowInfo("Select Connect to verify this client's Microsoft tenant before running code.");
            return;
        }
        if (!EnsureTrusted(sourcePath: filePath ?? selectionSource)) return;
        if (!await _executionGate.WaitAsync(0)) { ShowInfo("A command is already running. Stop it or wait for completion."); return; }
        _stopRequested = false;
        StopButton.IsEnabled = true;
        RememberAction(connect ? "Connect to tenant" : filePath != null ? "Run " + Path.GetFileName(filePath) : "Run command or selection");
        _executionInProgress = true;
        CommandInputBar.IsEnabled = false;
        RefreshSessionStatus();
        EngineBox.IsEnabled = false;
        try
        {
            var session = await GetSessionAsync();
            _activeExecutionSession = session;
            if (_closingInProgress || _stopRequested) return;
            if (Profile.Connection is { } target)
            {
                if (!connect && !HasConnection) { ShowInfo("Reconnect this session before running code."); return; }
                _connecting = connect;
                _loginOutput.Clear();
                if (connect) AppendOutput(session.Engine.Id, "Status", $"Connecting {Profile.Name} to tenant {target.Tenant:D}…");
                var services = connect ? await ClientConnection.DiscoverAsync(session) : _connections[session];
                if (_closingInProgress || _stopRequested) return;
                var check = await session.ExecuteAsync(target.Script(connect, services));
                FlushOutput();
                if (!check.Success || check.WasStopped)
                {
                    AppendOutput(session.Engine.Id, "Status", "Microsoft context check failed or stopped. No user command ran. Reconnect to try again.");
                    _connections.Remove(session);
                    _sessions.Remove(session.Engine.Id);
                    await session.DisposeAsync();
                    return;
                }
                if (connect)
                {
                    _connections.Add(session, services);
                    AppendOutput(session.Engine.Id, "Status", $"Verified {services} context for {target.Tenant:D}.");
                    return;
                }
                if (_closingInProgress || _stopRequested) return;
            }
            AppendOutput(session.Engine.Id, "Status", filePath is null ? "Running selection or console input." : "Running " + Path.GetFileName(filePath));
            RefreshSessionStatus();
            var result = await session.ExecuteAsync(script, filePath);
            if (result.WasStopped) AppendOutput(session.Engine.Id, "Status", "Execution stopped. Completed changes are not rolled back.");
            else if (!result.Success && !string.IsNullOrWhiteSpace(result.Error)) AppendOutput(session.Engine.Id, "Error", result.Error);
        }
        catch (Exception ex) { ShowError("PowerShell execution", ex); }
        finally
        {
            FlushOutput();
            _connecting = false;
            _loginOutput.Clear();
            ClearPrompt();
            CommandInputBar.IsEnabled = true;
            _activeExecutionSession = null; _executionInProgress = false;
            EngineBox.IsEnabled = true; StopButton.IsEnabled = false;
            _executionGate.Release(); RefreshSessionStatus();
        }
    }

    private async Task<PowerShellSession> GetSessionAsync()
    {
        var engine = SelectedEngine ?? throw new InvalidOperationException("Select an engine.");
        await _sessionGate.WaitAsync();
        try
        {
            if (_sessions.TryGetValue(engine.Id, out var existing))
            {
                if (existing.IsRunning) return existing;
                _connections.Remove(existing);
                _sessions.Remove(engine.Id);
                await existing.DisposeAsync();
            }
            var session = new PowerShellSession(engine);
            session.OutputReceived += output => QueueOutput(engine.Id, output.Stream, output.Text);
            session.PromptRequested += request =>
            {
                if (!Dispatcher.HasShutdownStarted) Dispatcher.InvokeAsync(() => ShowPrompt(session, request));
            };
            try { await session.StartAsync(ExecutionFolder); }
            catch { await session.DisposeAsync(); throw; }
            _sessions.Add(engine.Id, session);
            return session;
        }
        finally { _sessionGate.Release(); }
    }

    private void QueueOutput(string engineId, string stream, string text)
    {
        if (Interlocked.Increment(ref _pendingOutputCount) > 1000)
        {
            Interlocked.Decrement(ref _pendingOutputCount); Interlocked.Exchange(ref _droppedOutput, 1); return;
        }
        if (text.Length > 16_000) text = text[..16_000] + "\n[Large output record truncated by the editor.]";
        _pendingOutput.Enqueue((engineId, stream, text));
    }

    private void FlushOutput()
    {
        var changed = false;
        for (var i = 0; i < 1000 && _pendingOutput.TryDequeue(out var output); i++)
        {
            Interlocked.Decrement(ref _pendingOutputCount);
            // Show Microsoft's short-lived sign-in instructions outside the copyable console history.
            const string marker = "CalShell.Device: ";
            bool tagged = output.Text.StartsWith(marker, StringComparison.Ordinal);
            if (tagged || (_connecting && output.EngineId == SelectedEngine?.Id &&
                (output.Text.Contains("aka.ms/devicelogin", StringComparison.OrdinalIgnoreCase) ||
                 output.Text.Contains("microsoft.com/devicelogin", StringComparison.OrdinalIgnoreCase) ||
                 output.Text.Contains("microsoft.com/link", StringComparison.OrdinalIgnoreCase) ||
                 output.Text.Contains("login.microsoftonline.com/common/oauth2/deviceauth", StringComparison.OrdinalIgnoreCase))))
            {
                if (_connecting && !_stopRequested && !_closingInProgress && _prompt is null)
                    DisplayInput(tagged ? output.Text[marker.Length..] : output.Text, device: true);
                continue;
            }
            if (_connecting && _prompt is null && output.Text.StartsWith("Signing in to ", StringComparison.Ordinal))
            {
                _loginOutput.Clear();
                ClearPrompt();
            }
            if (_connecting && output.EngineId == SelectedEngine?.Id && output.Stream.StartsWith("Host", StringComparison.Ordinal))
            {
                _loginOutput.Append(output.Text);
                if (_loginOutput.Length > 128000) _loginOutput.Remove(0, _loginOutput.Length - 96000);
            }
            AppendOutput(output.EngineId, output.Stream, output.Text, false); changed = true;
        }
        if (Interlocked.Exchange(ref _droppedOutput, 0) != 0 && SelectedEngine is { } engine)
        {
            AppendOutput(engine.Id, "Warning", "The editor limited high-volume output to stay responsive. Use a native terminal or explicitly export script results when full output is required.", false); changed = true;
        }
        if ((IsCurrent || Detached || _host.PreviewClient == this) && changed && SelectedEngine is { } active && _consoleBuffers.TryGetValue(active.Id, out var buffer))
        {
            ConsoleOutputBox.ContentSnapshot = buffer.Read(); ConsoleOutputBox.ScrollToEnd();
        }
    }

    private void AppendOutput(string engineId, string stream, string text, bool refresh = true)
    {
        if (!_consoleBuffers.TryGetValue(engineId, out var buffer)) _consoleBuffers[engineId] = buffer = new ConsoleBuffer();
        buffer.Append(stream, text);
        if ((IsCurrent || Detached || _host.PreviewClient == this) && refresh && SelectedEngine?.Id == engineId) { ConsoleOutputBox.ContentSnapshot = buffer.Read(); ConsoleOutputBox.ScrollToEnd(); }
    }

    private void Engine_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ConsoleOutputBox is null || !ReferenceEquals(e.Source, EngineBox)) return;
        SelectCompletionEngine(SelectedEngine);
        if (_ready && SelectedEngine is { } selected)
        {
            Profile = Profile with { EngineId = selected.Id };
            _host.LayoutChanged();
        }
        if (_aiPreview is not null && !string.Equals(_aiPreview.Request.Engine, SelectedEngine?.Name, StringComparison.Ordinal)) ClearAiPreview();
        ConsoleOutputBox.ContentSnapshot = SelectedEngine is { } engine && _consoleBuffers.TryGetValue(engine.Id, out var buffer) ? buffer.Read() : null;
        RefreshSessionStatus();
    }

    private void RefreshSessionStatus()
    {
        if (ConsoleHeading is null) return;
        UpdateTarget();
        _host.UpdateTab(this);
        RefreshVariablesPane();
        if (SelectedEngine is not { } engine) { ConsoleHeading.Text = EngineBox.Items.Count == 0 ? "CONSOLE · No engine found" : "CONSOLE · Select an engine explicitly"; RunButton.IsEnabled = false; return; }
        var started = _sessions.TryGetValue(engine.Id, out var session) && session.IsRunning;
        ConsoleHeading.Text = engine.Name + " · " + (_executionInProgress ? "running" : started ? "persistent session ready" : "not started");
        RunButton.IsEnabled = !_executionInProgress && !_runPreparation;
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        _stopRequested = true;
        ClearPrompt();
        try { if (_activeExecutionSession is { } session) await session.StopAsync(); }
        catch (Exception ex) { ShowError("Stop execution", ex); }
    }

    private async void Restart_Click(object sender, RoutedEventArgs e)
    {
        await WaitForVariableReadAsync();
        if (SelectedEngine is not { } engine || !_sessions.TryGetValue(engine.Id, out var session)) return;
        if (_executionInProgress) { ShowInfo("Stop the running command before restarting its session."); return; }
        if (MessageBox.Show(_host, "Restart clears variables, loaded modules and sign-ins in this engine's session. Continue?", "Restart PowerShell session", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            _connections.Remove(session);
            _sessions.Remove(engine.Id);
            await session.DisposeAsync();
            AppendOutput(engine.Id, "Status", "Previous session closed. A new session will start on the next run.");
            RefreshSessionStatus();
        }
        catch (Exception ex) { ShowError("Restart session", ex); }
    }

    private void Terminal_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedEngine is not { } engine || !EnsureTrusted()) return;
        if (Profile.Connection is not null && MessageBox.Show(_host,
            "The native terminal is separate. It does not inherit this tab's connection or tenant checks. Open it anyway?",
            Profile.Name + " - Native terminal", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            var start = new ProcessStartInfo(engine.ExecutablePath) { UseShellExecute = true, WorkingDirectory = ExecutionFolder };
            start.ArgumentList.Add("-NoLogo"); start.ArgumentList.Add("-NoProfile");
            Process.Start(start);
            StatusText.Text = "Opened a new independent native terminal. Its state and lifetime are separate from the editor session.";
        }
        catch (Exception ex) { ShowError("Open native terminal", ex); }
    }

    private async void RunConsole_Click(object sender, RoutedEventArgs e) => await RunConsoleAsync();
    private async void ConsoleInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { e.Handled = true; await RunConsoleAsync(); }
    }

    private async Task RunConsoleAsync()
    {
        if (_closingInProgress || _runPreparation || _gitBusy) return;
        var text = ConsoleInputBox.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        if (_executionInProgress) { ShowInfo("Wait for the current command or stop it first."); return; }
        if (Profile.Connection is not null && !HasConnection)
        {
            ShowInfo("Connect this session first. Your command is still in the input box.");
            return;
        }
        ConsoleInputBox.Clear();
        await ExecuteAsync(text);
    }

    private string SnapshotOutput()
    {
        FlushOutput();
        return ConsoleOutputBox.Text;
    }

    private void CopyConsole_Click(object sender, RoutedEventArgs e)
    {
        var output = SnapshotOutput();
        if (output.Length == 0) return;
        try
        {
            Clipboard.SetText(output);
            StatusText.Text = "Copied all displayed output. Review sensitive details before sharing.";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            StatusText.Text = "The clipboard is busy. Try Copy all again.";
        }
    }

    private async void ExportConsole_Click(object sender, RoutedEventArgs e)
    {
        // Keep the same snapshot even if output arrives while the save dialog is open.
        var output = SnapshotOutput();
        if (output.Length == 0) return;
        var dialog = new SaveFileDialog
        {
            Title = $"Export output from {Profile.Name}",
            Filter = "Text file (*.txt)|*.txt", DefaultExt = ".txt", AddExtension = true,
            OverwritePrompt = true, FileName = $"CalShell-Output-{DateTime.Now:yyyyMMdd-HHmmss}.txt"
        };
        try
        {
            if (dialog.ShowDialog(_host) != true) return;
            if (!string.Equals(Path.GetExtension(dialog.FileName), ".txt", StringComparison.OrdinalIgnoreCase))
            {
                ShowInfo("Select a .txt file for the console export.");
                return;
            }
            await SaveConsoleTextAsync(dialog.FileName, output);
            StatusText.Text = $"Output saved to {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception ex) { ShowError("Export console output", ex); }
    }

    private static Task SaveConsoleTextAsync(string path, string output) =>
        File.WriteAllTextAsync(path, output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

    private void ClearConsole_Click(object sender, RoutedEventArgs e)
    {
        FlushOutput();
        if (SelectedEngine is { } engine) _consoleBuffers.Remove(engine.Id);
        ConsoleOutputBox.ContentSnapshot = null;
    }

    private async Task CloseSessionsAsync()
    {
        foreach (var session in _sessions.Values)
        {
            try { await session.DisposeAsync(); } catch { }
        }
        _connections.Clear();
        _sessions.Clear();
        while (_pendingOutput.TryDequeue(out _)) Interlocked.Decrement(ref _pendingOutputCount);
        _latestAction = null;
        _history.Clear();
        _consoleBuffers.Clear(); ConsoleOutputBox.ContentSnapshot = null;
    }

    private void ShowInspector(TabItem tab)
    {
        InspectorColumn.Width = new GridLength(360); InspectorColumn.MinWidth = 280;
        InspectorSplitterColumn.Width = new GridLength(5);
        InspectorPanel.Visibility = Visibility.Visible; InspectorSplitter.Visibility = Visibility.Visible;
        InspectorTabs.SelectedItem = tab;
        PositionConsole();
    }
    private void ShowGit_Click(object sender, RoutedEventArgs e) => ShowInspector(GitTab);
    private void ShowAi_Click(object sender, RoutedEventArgs e) => ShowInspector(AiTab);
    private void CloseInspector_Click(object sender, RoutedEventArgs e)
    {
        InspectorPanel.Visibility = Visibility.Collapsed; InspectorSplitter.Visibility = Visibility.Collapsed;
        InspectorColumn.MinWidth = 0; InspectorColumn.Width = new GridLength(0); InspectorSplitterColumn.Width = new GridLength(0);
        PositionConsole();
    }

    private async void GitRefresh_Click(object sender, RoutedEventArgs e) => await RefreshGitAsync();

    private async Task RefreshGitAsync()
    {
        if (_gitBusy || _executionInProgress || _runPreparation) { ShowInfo("Wait for the current execution or Git operation to finish."); return; }
        if (!EnsureTrusted(git: true)) return;
        _gitBusy = true; _host.UpdateTab(this);
        try { await LoadGitStatusAsync(_workspace!); }
        catch (Exception ex) { ShowError("Git status", ex); }
        finally { _gitBusy = false; _host.UpdateTab(this); }
    }

    private async Task LoadGitStatusAsync(string workspace)
    {
        var status = await _git.GetStatusAsync(workspace);
        _loadingGit = true;
        try
        {
            _diffGeneration++; GitChangesList.ItemsSource = null; GitDiffBox.Clear();
            if (!status.Success) { GitRepositoryText.Text = status.Error; GitOutputBox.Text = status.Error; return; }
            GitRepositoryText.Text = $"{status.Branch}\n{status.RemoteUrl ?? "No origin remote"}\n{status.RepositoryRoot}";
            GitChangesList.ItemsSource = status.Entries.Select(entry => new GitEntryView(entry)).ToArray();
            GitOutputBox.Text = status.Entries.Count == 0 ? "Working tree is clean." : $"{status.Entries.Count} changed path(s). Review the diff before staging.";
        }
        finally { _loadingGit = false; }
    }

    private async void GitSelection_Changed(object sender, SelectionChangedEventArgs e) { if (!_loadingGit) await ShowGitDiffAsync(); }
    private async void GitDiffMode_Changed(object sender, RoutedEventArgs e) { if (_ready) await ShowGitDiffAsync(); }

    private async Task ShowGitDiffAsync()
    {
        var generation = ++_diffGeneration;
        if (!_workspaceTrusted || _workspace is null || _gitBusy || GitChangesList.SelectedItem is not GitEntryView entry) { GitDiffBox.Clear(); return; }
        var workspace = _workspace;
        var staged = StagedDiffBox.IsChecked == true;
        GitDiffBox.Text = "Loading diff...";
        try
        {
            var result = await _git.DiffAsync(workspace, entry.Entry.Path, staged);
            if (generation != _diffGeneration || !ReferenceEquals(GitChangesList.SelectedItem, entry) || !string.Equals(workspace, _workspace, StringComparison.OrdinalIgnoreCase)) return;
            GitDiffBox.Text = result.Success ? (string.IsNullOrEmpty(result.Output) ? "No diff for this side. Untracked files may need staging to view a Git diff." : result.Output) : result.Error;
        }
        catch (Exception ex) { if (generation == _diffGeneration) GitDiffBox.Text = ex.Message; }
    }

    private async Task RunGitOperationAsync(Func<string, Task<GitCommandResult>> operation, string label, bool refresh = true)
    {
        if (_closingInProgress) return;
        if (_gitBusy || _executionInProgress || _runPreparation) { ShowInfo("Wait for the current execution or Git operation to finish."); return; }
        if (!EnsureTrusted(git: true)) return;
        _gitBusy = true; _host.UpdateTab(this); StatusText.Text = label + "...";
        try
        {
            var result = await operation(_workspace!);
            if (result.Success && refresh) await LoadGitStatusAsync(_workspace!);
            GitOutputBox.Text = (result.Success ? "Completed." : "Failed.") + "\n" + result.Output + "\n" + result.Error;
            StatusText.Text = label + (result.Success ? " completed" : " failed");
        }
        catch (Exception ex) { ShowError(label, ex); }
        finally { _gitBusy = false; _host.UpdateTab(this); }
    }

    private async void Stage_Click(object sender, RoutedEventArgs e)
    {
        var paths = GitChangesList.SelectedItems.Cast<GitEntryView>().Select(item => item.Entry.Path).ToArray();
        if (paths.Length == 0) { ShowInfo("Select one or more changed files to stage."); return; }
        await RunGitOperationAsync(workspace => _git.StageAsync(workspace, paths), "Stage selected files");
    }

    private async void Commit_Click(object sender, RoutedEventArgs e)
    {
        var message = CommitMessageBox.Text.Trim();
        if (message.Length == 0) { ShowInfo("Enter a commit message first."); return; }
        await RunGitOperationAsync(workspace => _git.CommitAsync(workspace, message), "Commit staged changes");
    }
    private async void Fetch_Click(object sender, RoutedEventArgs e) => await RunGitOperationAsync(workspace => _git.FetchAsync(workspace), "Fetch origin");
    private async void Pull_Click(object sender, RoutedEventArgs e)
    {
        if (_documents.Values.Any(doc => doc.IsDirty && IsDocumentInWorkspace(doc))) { ShowInfo("Save or close unsaved workspace documents before pulling. Reload changed files from disk afterward to review them."); return; }
        await RunGitOperationAsync(workspace => _git.PullAsync(workspace), "Pull fast-forward");
    }
    private async void Push_Click(object sender, RoutedEventArgs e) => await RunGitOperationAsync(workspace => _git.PushAsync(workspace), "Push current branch");

    private async void Clone_Click(object sender, RoutedEventArgs e)
    {
        if (_gitBusy || _executionInProgress || _runPreparation) { ShowInfo("Wait for current operations to finish before cloning."); return; }
        var urlDialog = new TextEntryWindow("Clone GitHub repository", "Enter the HTTPS URL of a GitHub repository. Authentication uses your installed Git credential manager. Do not put tokens in the URL.", initialValue: "https://github.com/", acceptLabel: "Choose destination") { Owner = _host };
        if (urlDialog.ShowDialog() != true) return;
        var url = urlDialog.Response.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(uri.UserInfo)) { ShowInfo("Use an HTTPS github.com repository URL without embedded credentials."); return; }
        var name = Path.GetFileName(uri.AbsolutePath.TrimEnd('/'));
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { ShowInfo("The repository name is not valid for a local folder."); return; }
        var folderDialog = new OpenFolderDialog { Title = "Choose parent folder for the clone" };
        if (folderDialog.ShowDialog(_host) != true) return;
        var destination = Path.Combine(folderDialog.FolderName, name);
        if (Directory.Exists(destination) || File.Exists(destination)) { ShowInfo("The destination already exists. Choose a different parent folder; no existing files will be overwritten."); return; }
        if (MessageBox.Show(_host, "Trust this destination for the Git clone operation?\n\n" + url + "\n→ " + destination + "\n\nNo script will be executed. Opening the cloned folder will require its own execution trust decision.", "Clone repository", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _gitBusy = true; _host.UpdateTab(this);
        try
        {
            StatusText.Text = "Cloning repository...";
            var result = await _git.CloneAsync(url, destination);
            GitOutputBox.Text = result.Output + "\n" + result.Error;
            if (result.Success)
            {
                _gitBusy = false;
                await SetWorkspaceAsync(destination);
                GitOutputBox.Text = result.Output + "\n" + result.Error;
                StatusText.Text = "Repository cloned locally. Review its code before trusting it.";
            }
            else StatusText.Text = "Clone failed. Check the Git panel.";
        }
        catch (Exception ex) { ShowError("Clone repository", ex); }
        finally { _gitBusy = false; _host.UpdateTab(this); }
    }

    private void ReportAiOutput_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            using var browser = Process.Start(new ProcessStartInfo(ScriptAssistReportUrl) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            ShowInfo($"Open {ScriptAssistReportUrl} in your browser to report the output.");
        }
    }

    private async void SaveApiKey_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ApiKeyBox.Password)) { ShowInfo("Enter the API key first."); return; }
        try { await _secureStore.SaveApiKeyAsync(ApiKeyBox.Password.Trim()); KeyStatusText.Text = "Key saved with DPAPI for this Windows user. Never stored in your workspace."; }
        catch (Exception ex) { ShowError("Save API key", ex); }
    }

    private void ForgetApiKey_Click(object sender, RoutedEventArgs e)
    {
        try { _secureStore.ForgetApiKey(); _host.ClearKeys(); }
        catch (Exception ex) { ShowError("Forget API key", ex); }
    }

    private void TrySaveSettings() { try { _settings.Save(); } catch (Exception ex) { StatusText.Text = "Settings could not be saved: " + ex.Message; } }
    private void ScheduleRecovery() { _recoveryTimer.Stop(); _recoveryTimer.Start(); }
    private async void RecoveryTimer_Tick(object? sender, EventArgs e) { _recoveryTimer.Stop(); await SaveRecoveryAsync(); }
    private async Task SaveRecoveryAsync()
    {
        try { await _secureStore.SaveRecoveryAsync(_documents.Values.Where(doc => doc.IsDirty).Select(doc => doc.Recovery()).ToArray()); }
        catch (Exception ex) { StatusText.Text = "Unsaved-draft recovery could not be updated: " + ex.Message; }
    }

    internal async void HandleKey(object sender, KeyEventArgs e)
    {
        if (TryHandleTextZoom(e)) return;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.B) { e.Handled = true; ToggleSidebar_Click(sender, e); return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.J) { e.Handled = true; ToggleConsole_Click(sender, e); return; }
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F5) { e.Handled = true; RunScript_Click(sender, e); }
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F8) { e.Handled = true; RunSelection_Click(sender, e); }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N) { e.Handled = true; New_Click(sender, e); }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O) { e.Handled = true; OpenFile_Click(sender, e); }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S) { e.Handled = true; Save_Click(sender, e); }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S) { e.Handled = true; SaveAs_Click(sender, e); }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Space && CurrentDocument?.Editor.IsKeyboardFocusWithin == true) { e.Handled = true; CompleteEditor_Click(sender, e); }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.W && DocumentTabs.SelectedItem is TabItem tab) { e.Handled = true; await CloseDocumentAsync(tab); }
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => _host.Close();

    private void ShowInfo(string message) => MessageBox.Show(_host, message, Profile.Name + " - CalShell Studio", MessageBoxButton.OK, MessageBoxImage.Information);
    private void ShowError(string operation, Exception ex)
    {
        StatusText.Text = operation + " failed.";
        MessageBox.Show(_host, ex.Message, Profile.Name + " - " + operation, MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
