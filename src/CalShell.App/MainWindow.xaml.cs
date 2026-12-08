using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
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

public partial class MainWindow : Window
{
    private const string ScriptAssistReportUrl = "https://calcloud.me/contact";

    private readonly LocalSettings _settings = LocalSettings.Load();
    private readonly SecureLocalStore _secureStore = new();
    private readonly GitService _git = new();
    private readonly OpenAiAssistant _assistant = new();
    private readonly Dictionary<TabItem, ScriptDocument> _documents = new();
    private readonly Dictionary<string, PowerShellSession> _sessions = new();
    private readonly Dictionary<string, StringBuilder> _consoleBuffers = new();
    private readonly SemaphoreSlim _sessionGate = new(1, 1);
    private readonly SemaphoreSlim _executionGate = new(1, 1);
    private readonly DispatcherTimer _recoveryTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _outputTimer = new() { Interval = TimeSpan.FromMilliseconds(75) };
    private readonly ConcurrentQueue<(string EngineId, string Stream, string Text)> _pendingOutput = new();
    private int _pendingOutputCount;
    private int _droppedOutput;
    private string? _workspace;
    private bool _workspaceTrusted;
    private bool _ready;
    private bool _isElevated;
    private bool _closingApproved;
    private bool _closingInProgress;
    private bool _executionInProgress;
    private bool _runPreparation;
    private ScriptDocument? _preparedDocument;
    private bool _gitBusy;
    private bool _loadingGit;
    private int _diffGeneration;
    private int _untitledSequence;
    private PowerShellSession? _activeExecutionSession;
    private CancellationTokenSource? _aiCancellation;
    private AiSnapshot? _aiSnapshot;
    private string? _proposedReplacement;

    private ScriptDocument? CurrentDocument => DocumentTabs.SelectedItem is TabItem tab && _documents.TryGetValue(tab, out var doc) ? doc : null;
    private PowerShellEngine? SelectedEngine => EngineBox.SelectedItem as PowerShellEngine;
    private sealed record AiSnapshot(ScriptDocument Document, int Start, int Length, string Text, string FullDocumentText, string Engine);
    private sealed record GitEntryView(GitStatusEntry Entry)
    {
        public string Display => $"{Entry.IndexStatus}{Entry.WorkTreeStatus}  {Entry.Path}";
    }
    private sealed record ExplorerNode(string Path, bool IsDirectory);

    public MainWindow()
    {
        InitializeComponent();
        _recoveryTimer.Tick += RecoveryTimer_Tick;
        _outputTimer.Tick += (_, _) => FlushOutput();
        _outputTimer.Start();
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            ThemeManager.Apply(_settings.Theme);
            using (var identity = WindowsIdentity.GetCurrent()) _isElevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            PermissionStatusText.Text = _isElevated ? "ADMINISTRATOR · scripts inherit elevation" : "Standard user";
            if (_isElevated) PermissionStatusText.SetResourceReference(TextBlock.ForegroundProperty, "WarningForeground");
            ThemeBox.SelectedIndex = _settings.Theme switch { "Light" => 1, "Dark" => 2, _ => 0 };
            AiModelBox.Text = _settings.AiModel;
            try
            {
                ApiKeyBox.Password = _secureStore.ReadApiKey() ?? "";
                if (ApiKeyBox.Password.Length > 0) KeyStatusText.Text = "Saved key loaded for this Windows user.";
            }
            catch { KeyStatusText.Text = "The saved key could not be decrypted. Enter and save it again."; }

            var engines = await EngineDiscovery.DiscoverAsync();
            EngineBox.ItemsSource = engines;
            EngineBox.SelectedItem = engines.FirstOrDefault(engine => !engine.IsLegacy);
            RestoreDrafts();
            if (_documents.Count == 0) AddDocument(ScriptDocument.New(++_untitledSequence));
            _ready = true;
            SystemEvents.UserPreferenceChanged += SystemPreferenceChanged;
            RefreshSessionStatus();
            if (engines.Count == 0) StatusText.Text = "No supported PowerShell engine found. Install PowerShell 7 or enable Windows PowerShell 5.1.";
            else if (SelectedEngine is null) StatusText.Text = "PowerShell 7 not found. Choose Windows PowerShell 5.1 explicitly, or install PowerShell 7.";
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
            if (MessageBox.Show(this, $"Recover {drafts.Count} unsaved script draft(s) from the previous session? Recovery restores text only; no script runs or connections are resumed.", "Recover unsaved drafts", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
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
        SearchPanel.Install(document.Editor);
        var tab = new TabItem { Content = document.Editor, Tag = document };
        var title = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var close = new Button { Content = "×", FontSize = 15, Padding = new Thickness(5, 0, 5, 0), MinHeight = 22, Margin = new Thickness(7, 0, 0, 0), ToolTip = "Close script" };
        close.Click += async (_, args) => { args.Handled = true; await CloseDocumentAsync(tab); };
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(title); header.Children.Add(close); tab.Header = header;
        _documents.Add(tab, document);
        DocumentTabs.Items.Add(tab);
        DocumentTabs.SelectedItem = tab;
        document.Editor.TextChanged += (_, _) =>
        {
            RefreshDocumentHeader(tab, document);
            ScheduleRecovery();
            RefreshDocumentStatus();
            if (_aiSnapshot?.Document == document) ApplyAiButton.IsEnabled = CanApplyAi();
        };
        document.Editor.TextArea.Caret.PositionChanged += (_, _) => RefreshDocumentStatus();
        RefreshDocumentHeader(tab, document);
        document.Editor.Focus();
    }

    private void RefreshDocumentHeader(TabItem tab, ScriptDocument document)
    {
        if (tab.Header is StackPanel header && header.Children[0] is TextBlock title) title.Text = document.DisplayName + (document.IsDirty ? " •" : "");
        tab.ToolTip = document.FilePath ?? "Unsaved script";
    }

    private void ApplyEditorTheme(ScriptDocument document)
    {
        document.Editor.SetResourceReference(Control.BackgroundProperty, "EditorBackground");
        document.Editor.SetResourceReference(Control.ForegroundProperty, "AppForeground");
        document.Editor.LineNumbersForeground = (Brush)FindResource("MutedForeground");
        document.Editor.TextArea.SelectionBrush = (Brush)FindResource("SelectionBrush");
        document.Editor.SyntaxHighlighting = ThemeManager.CreatePowerShellHighlighting();
        document.Editor.FontSize = _settings.EditorFontSize;
    }

    private void Document_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, DocumentTabs)) return;
        RefreshDocumentStatus();
    }

    private void RefreshDocumentStatus()
    {
        if (DocumentStatusText is null) return;
        var doc = CurrentDocument;
        DocumentStatusText.Text = doc is null ? "" : $"{doc.EncodingLabel} · Ln {doc.Editor.TextArea.Caret.Line}, Col {doc.Editor.TextArea.Caret.Column}";
        Title = (doc is null ? "CalShell Studio" : $"{doc.DisplayName}{(doc.IsDirty ? " *" : "")} - CalShell Studio") + (_isElevated ? " [Administrator]" : "");
    }

    private void New_Click(object sender, RoutedEventArgs e)
    {
        if (_documents.Count >= 40) { ShowInfo("This alpha supports up to 40 open documents."); return; }
        AddDocument(ScriptDocument.New(++_untitledSequence));
    }

    private async void OpenFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Open PowerShell script", Filter = "PowerShell files|*.ps1;*.psm1;*.psd1|All files|*.*", Multiselect = false };
        if (dialog.ShowDialog(this) == true) await OpenDocumentAsync(dialog.FileName);
    }

    private async Task OpenDocumentAsync(string path)
    {
        try
        {
            var existing = _documents.FirstOrDefault(pair => string.Equals(pair.Value.FilePath, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
            if (existing.Key is not null) { DocumentTabs.SelectedItem = existing.Key; return; }
            if (_documents.Count >= 40) { ShowInfo("Close a document before opening another. This alpha supports 40 tabs."); return; }
            var doc = await ScriptDocument.OpenAsync(path);
            AddDocument(doc);
            if (_workspace is null) await SetWorkspaceAsync(Path.GetDirectoryName(Path.GetFullPath(path))!);
            StatusText.Text = "Opened " + doc.DisplayName;
        }
        catch (Exception ex) { ShowError("Open script", ex); }
    }

    private async void Save_Click(object sender, RoutedEventArgs e) { if (!_runPreparation && CurrentDocument is { } doc) await SaveDocumentAsync(doc); }
    private async void SaveAs_Click(object sender, RoutedEventArgs e) { if (!_runPreparation && CurrentDocument is { } doc) await SaveDocumentAsync(doc, true); }

    private async void ReloadScript_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentDocument is not { FilePath: not null } doc) return;
        if (_runPreparation && ReferenceEquals(doc, _preparedDocument)) { ShowInfo("Wait for this script's execution to finish before reloading it."); return; }
        if (doc.IsDirty && MessageBox.Show(this, "Discard unsaved editor changes and reload the saved file?", "Reload script", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            var replacement = await ScriptDocument.OpenAsync(doc.FilePath);
            var tab = _documents.First(pair => pair.Value == doc).Key;
            _documents.Remove(tab); DocumentTabs.Items.Remove(tab);
            if (_aiSnapshot?.Document == doc) ClearAiPreview();
            AddDocument(replacement); await SaveRecoveryAsync();
            StatusText.Text = "Reloaded " + replacement.DisplayName + " from disk. Review before running.";
        }
        catch (Exception ex) { ShowError("Reload script", ex); }
    }

    private async Task<bool> SaveDocumentAsync(ScriptDocument doc, bool saveAs = false)
    {
        try
        {
            var path = doc.FilePath;
            if (saveAs || path is null)
            {
                var dialog = new SaveFileDialog { Title = "Save PowerShell script", FileName = doc.DisplayName, Filter = "PowerShell script|*.ps1|PowerShell module|*.psm1|PowerShell data|*.psd1|All files|*.*", DefaultExt = ".ps1", AddExtension = true, OverwritePrompt = true };
                if (_workspace is not null) dialog.InitialDirectory = _workspace;
                if (dialog.ShowDialog(this) != true) return false;
                path = dialog.FileName;
            }
            if (await doc.ChangedOnDiskAsync(path) && MessageBox.Show(this, "This file changed or was removed outside CalShell. Overwrite the on-disk file with the editor content?", "External file change", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return false;
            await doc.SaveAsync(path);
            var tab = _documents.First(pair => pair.Value == doc).Key;
            RefreshDocumentHeader(tab, doc); RefreshDocumentStatus();
            await SaveRecoveryAsync();
            StatusText.Text = "Saved " + doc.DisplayName + " · " + doc.EncodingLabel;
            if (_workspace is null) await SetWorkspaceAsync(Path.GetDirectoryName(path)!, true);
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
            var answer = MessageBox.Show(this, $"Save changes to {doc.DisplayName}?", "Unsaved script", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return false;
            if (answer == MessageBoxResult.Yes && !await SaveDocumentAsync(doc)) return false;
        }
        _documents.Remove(tab); DocumentTabs.Items.Remove(tab);
        if (_aiSnapshot?.Document == doc) ClearAiPreview();
        await SaveRecoveryAsync();
        return true;
    }

    private async void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Open a script workspace" };
        if (dialog.ShowDialog(this) == true) await SetWorkspaceAsync(dialog.FolderName);
    }

    private async Task<bool> SetWorkspaceAsync(string folder, bool initialWorkspaceForSave = false)
    {
        try
        {
            var full = Path.GetFullPath(folder);
            if (!Directory.Exists(full)) throw new DirectoryNotFoundException("The workspace folder does not exist.");
            if (string.Equals(full, _workspace, StringComparison.OrdinalIgnoreCase)) return true;
            if (_executionInProgress || (_runPreparation && !(initialWorkspaceForSave && _workspace is null)) || _gitBusy) { ShowInfo("Wait for the current execution or Git operation to finish before changing workspace."); return false; }
            if (_sessions.Count > 0 && MessageBox.Show(this, "Changing workspace closes the current PowerShell sessions, including their variables, modules and sign-ins. Continue?", "Change workspace", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return false;
            await CloseSessionsAsync();
            _workspace = full; _workspaceTrusted = false;
            ExplorerHint.Text = full;
            WorkspaceText.Text = "Untrusted workspace: " + full;
            TrustButton.Content = "Trust workspace"; TrustButton.IsEnabled = true;
            GitRepositoryText.Text = "Refresh to inspect this repository after trusting the workspace.";
            _diffGeneration++; GitChangesList.ItemsSource = null; GitDiffBox.Clear(); GitOutputBox.Clear();
            ClearAiPreview();
            ExplorerTree.Items.Clear();
            var root = CreateExplorerNode(full, true);
            root.Header = new DirectoryInfo(full).Name;
            ExplorerTree.Items.Add(root); root.IsExpanded = true;
            RefreshSessionStatus();
            return true;
        }
        catch (Exception ex) { ShowError("Open workspace", ex); return false; }
    }

    private TreeViewItem CreateExplorerNode(string path, bool directory)
    {
        var item = new TreeViewItem { Header = Path.GetFileName(path), Tag = new ExplorerNode(path, directory), ToolTip = path };
        if (directory)
        {
            item.Items.Add(new TreeViewItem { Header = "Loading...", IsEnabled = false });
            item.Expanded += Explorer_Expanded;
        }
        return item;
    }

    private void Explorer_Expanded(object sender, RoutedEventArgs e)
    {
        if (sender is not TreeViewItem item || !ReferenceEquals(e.OriginalSource, item) || item.Tag is not ExplorerNode node || !node.IsDirectory) return;
        item.Expanded -= Explorer_Expanded;
        item.Items.Clear();
        try
        {
            var entries = Directory.EnumerateFileSystemEntries(node.Path).Take(1001).ToArray();
            foreach (var path in entries.Take(1000).OrderBy(p => !Directory.Exists(p)).ThenBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
                var directory = (attributes & FileAttributes.Directory) != 0;
                if (directory && Path.GetFileName(path) is ".git" or ".vs" or "bin" or "obj") continue;
                if (!directory && !new[] { ".ps1", ".psm1", ".psd1" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) continue;
                item.Items.Add(CreateExplorerNode(path, directory));
            }
            if (entries.Length > 1000) item.Items.Add(new TreeViewItem { Header = "Folder limited to 1,000 entries", IsEnabled = false });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            item.Items.Add(new TreeViewItem { Header = "Folder unavailable", ToolTip = ex.Message, IsEnabled = false });
        }
    }

    private async void Explorer_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ExplorerTree.SelectedItem is TreeViewItem { Tag: ExplorerNode { IsDirectory: false } node }) await OpenDocumentAsync(node.Path);
    }

    private bool EnsureTrusted()
    {
        if (_workspace is null) { ShowInfo("Open a folder or save/open a script first. Trust is scoped to that workspace for this window."); return false; }
        if (_workspaceTrusted) return true;
        var answer = MessageBox.Show(this, "Trust this workspace for this window?\n\n" + _workspace + "\n\nThis permits PowerShell execution and Git commands. Scripts run with your Windows permissions. Trust is not a sandbox and does not make downloaded code safe. Existing Windows security policies still apply.", "Trust workspace", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return false;
        _workspaceTrusted = true;
        WorkspaceText.Text = "Trusted for this window: " + _workspace;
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

    private void Trust_Click(object sender, RoutedEventArgs e) => EnsureTrusted();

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
        if (!string.IsNullOrWhiteSpace(code)) await ExecuteAsync(code);
    }

    private async Task ExecuteAsync(string script, string? filePath = null, bool preparedScript = false)
    {
        if (_closingInProgress) return;
        if (_gitBusy || (_runPreparation && !preparedScript)) { ShowInfo("Wait for the current Git operation or script preparation to finish."); return; }
        if (SelectedEngine is null) { ShowInfo("No supported PowerShell engine is selected."); return; }
        if (!EnsureTrusted()) return;
        if (!await _executionGate.WaitAsync(0)) { ShowInfo("A command is already running. Stop it or wait for completion."); return; }
        _executionInProgress = true;
        EngineBox.IsEnabled = false;
        try
        {
            var session = await GetSessionAsync();
            _activeExecutionSession = session;
            StopButton.IsEnabled = true;
            AppendOutput(session.Engine.Id, "Host", filePath is null ? "Running selection or console input." : "Running " + Path.GetFileName(filePath));
            RefreshSessionStatus();
            var result = await session.ExecuteAsync(script, filePath);
            if (result.WasStopped) AppendOutput(session.Engine.Id, "Host", "Execution stopped. Completed changes are not rolled back.");
            else if (!result.Success && !string.IsNullOrWhiteSpace(result.Error)) AppendOutput(session.Engine.Id, "Error", result.Error);
        }
        catch (Exception ex) { ShowError("PowerShell execution", ex); }
        finally
        {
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
            if (_sessions.TryGetValue(engine.Id, out var existing)) { await existing.StartAsync(_workspace!); return existing; }
            var session = new PowerShellSession(engine);
            session.OutputReceived += output => QueueOutput(engine.Id, output.Stream, output.Text);
            session.PromptRequested += request =>
            {
                if (!Dispatcher.HasShutdownStarted) Dispatcher.InvokeAsync(async () =>
                {
                    var dialog = new TextEntryWindow("PowerShell input", request.Message, request.IsSecret) { Owner = this };
                    var accepted = dialog.ShowDialog() == true;
                    try { await session.SendInputAsync(request.Id, accepted ? dialog.Response : "", !accepted); }
                    catch (Exception ex) { AppendOutput(engine.Id, "Error", ex.Message); }
                });
            };
            try { await session.StartAsync(_workspace!); }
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
            AppendOutput(output.EngineId, output.Stream, output.Text, false); changed = true;
        }
        if (Interlocked.Exchange(ref _droppedOutput, 0) != 0 && SelectedEngine is { } engine)
        {
            AppendOutput(engine.Id, "Warning", "The editor limited high-volume output to stay responsive. Use a native terminal or explicitly export script results when full output is required.", false); changed = true;
        }
        if (changed && SelectedEngine is { } active && _consoleBuffers.TryGetValue(active.Id, out var buffer))
        {
            ConsoleOutputBox.Text = buffer.ToString(); ConsoleOutputBox.ScrollToEnd();
        }
    }

    private void AppendOutput(string engineId, string stream, string text, bool refresh = true)
    {
        if (!_consoleBuffers.TryGetValue(engineId, out var buffer)) _consoleBuffers[engineId] = buffer = new StringBuilder();
        if (!string.Equals(stream, "Output", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(stream)) buffer.Append('[').Append(stream).Append("] ");
        buffer.Append(text);
        if (!text.EndsWith('\n')) buffer.AppendLine();
        if (buffer.Length > 500_000) buffer.Remove(0, buffer.Length - 350_000);
        if (refresh && SelectedEngine?.Id == engineId) { ConsoleOutputBox.Text = buffer.ToString(); ConsoleOutputBox.ScrollToEnd(); }
    }

    private void Engine_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (ConsoleOutputBox is null) return;
        if (_aiSnapshot is not null && !string.Equals(_aiSnapshot.Engine, SelectedEngine?.Name, StringComparison.Ordinal)) ClearAiPreview();
        ConsoleOutputBox.Text = SelectedEngine is { } engine && _consoleBuffers.TryGetValue(engine.Id, out var buffer) ? buffer.ToString() : "";
        RefreshSessionStatus();
    }

    private void RefreshSessionStatus()
    {
        if (ConsoleHeading is null) return;
        if (SelectedEngine is not { } engine) { ConsoleHeading.Text = EngineBox.Items.Count == 0 ? "CONSOLE · No engine found" : "CONSOLE · Select an engine explicitly"; RunButton.IsEnabled = false; return; }
        var started = _sessions.TryGetValue(engine.Id, out var session) && session.IsRunning;
        ConsoleHeading.Text = engine.Name + " · " + (_executionInProgress ? "running" : started ? "persistent session ready" : "not started");
        RunButton.IsEnabled = !_executionInProgress && !_runPreparation;
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        try { if (_activeExecutionSession is { } session) await session.StopAsync(); }
        catch (Exception ex) { ShowError("Stop execution", ex); }
    }

    private async void Restart_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedEngine is not { } engine || !_sessions.TryGetValue(engine.Id, out var session)) return;
        if (_executionInProgress) { ShowInfo("Stop the running command before restarting its session."); return; }
        if (MessageBox.Show(this, "Restart clears variables, loaded modules and sign-ins in this engine's session. Continue?", "Restart PowerShell session", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        try
        {
            await session.DisposeAsync(); _sessions.Remove(engine.Id);
            AppendOutput(engine.Id, "Host", "Previous session closed. A new session will start on the next run.");
            RefreshSessionStatus();
        }
        catch (Exception ex) { ShowError("Restart session", ex); }
    }

    private void Terminal_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedEngine is not { } engine || !EnsureTrusted()) return;
        try
        {
            var start = new ProcessStartInfo(engine.ExecutablePath) { UseShellExecute = true, WorkingDirectory = _workspace! };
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
        var text = ConsoleInputBox.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        if (_executionInProgress) { ShowInfo("Wait for the current command or stop it first."); return; }
        ConsoleInputBox.Clear();
        await ExecuteAsync(text);
    }

    private void ClearConsole_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedEngine is { } engine) _consoleBuffers.Remove(engine.Id);
        ConsoleOutputBox.Clear();
    }

    private async Task CloseSessionsAsync()
    {
        foreach (var session in _sessions.Values)
        {
            try { await session.DisposeAsync(); } catch { }
        }
        _sessions.Clear();
        while (_pendingOutput.TryDequeue(out _)) Interlocked.Decrement(ref _pendingOutputCount);
        _consoleBuffers.Clear(); ConsoleOutputBox.Clear();
    }

    private void ShowInspector(TabItem tab)
    {
        InspectorColumn.Width = new GridLength(360); InspectorColumn.MinWidth = 280;
        InspectorSplitterColumn.Width = new GridLength(5);
        InspectorPanel.Visibility = Visibility.Visible; InspectorSplitter.Visibility = Visibility.Visible;
        InspectorTabs.SelectedItem = tab;
    }
    private void ShowGit_Click(object sender, RoutedEventArgs e) => ShowInspector(GitTab);
    private void ShowAi_Click(object sender, RoutedEventArgs e) => ShowInspector(AiTab);
    private void CloseInspector_Click(object sender, RoutedEventArgs e)
    {
        InspectorPanel.Visibility = Visibility.Collapsed; InspectorSplitter.Visibility = Visibility.Collapsed;
        InspectorColumn.MinWidth = 0; InspectorColumn.Width = new GridLength(0); InspectorSplitterColumn.Width = new GridLength(0);
    }

    private async void GitRefresh_Click(object sender, RoutedEventArgs e) => await RefreshGitAsync();

    private async Task RefreshGitAsync()
    {
        if (_gitBusy || _executionInProgress || _runPreparation) { ShowInfo("Wait for the current execution or Git operation to finish."); return; }
        if (!EnsureTrusted()) return;
        _gitBusy = true;
        try { await LoadGitStatusAsync(_workspace!); }
        catch (Exception ex) { ShowError("Git status", ex); }
        finally { _gitBusy = false; }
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
        if (!EnsureTrusted()) return;
        _gitBusy = true; StatusText.Text = label + "...";
        try
        {
            var result = await operation(_workspace!);
            if (result.Success && refresh) await LoadGitStatusAsync(_workspace!);
            GitOutputBox.Text = (result.Success ? "Completed." : "Failed.") + "\n" + result.Output + "\n" + result.Error;
            StatusText.Text = label + (result.Success ? " completed" : " failed");
        }
        catch (Exception ex) { ShowError(label, ex); }
        finally { _gitBusy = false; }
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
        var urlDialog = new TextEntryWindow("Clone GitHub repository", "Enter the HTTPS URL of a GitHub repository. Authentication uses your installed Git credential manager. Do not put tokens in the URL.", initialValue: "https://github.com/", acceptLabel: "Choose destination") { Owner = this };
        if (urlDialog.ShowDialog() != true) return;
        var url = urlDialog.Response.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) || !string.IsNullOrEmpty(uri.UserInfo)) { ShowInfo("Use an HTTPS github.com repository URL without embedded credentials."); return; }
        var name = Path.GetFileName(uri.AbsolutePath.TrimEnd('/'));
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
        if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { ShowInfo("The repository name is not valid for a local folder."); return; }
        var folderDialog = new OpenFolderDialog { Title = "Choose parent folder for the clone" };
        if (folderDialog.ShowDialog(this) != true) return;
        var destination = Path.Combine(folderDialog.FolderName, name);
        if (Directory.Exists(destination) || File.Exists(destination)) { ShowInfo("The destination already exists. Choose a different parent folder; no existing files will be overwritten."); return; }
        if (MessageBox.Show(this, "Trust this destination for the Git clone operation?\n\n" + url + "\n→ " + destination + "\n\nNo script will be executed. Opening the cloned folder will require its own execution trust decision.", "Clone repository", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _gitBusy = true;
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
        finally { _gitBusy = false; }
    }

    private void PrepareAi_Click(object sender, RoutedEventArgs e)
    {
        var doc = CurrentDocument;
        if (SelectedEngine is null) { ShowInfo("Select a target PowerShell engine before preparing AI context."); return; }
        if (doc is null || doc.Editor.SelectionLength == 0) { ShowInfo("Select the code you want to share with the AI provider, then click Preview selected code."); return; }
        if (doc.Editor.SelectionLength > 60_000) { ShowInfo("Select less than 60,000 characters for one AI request."); return; }
        if (_aiCancellation is not null) { ShowInfo("Wait for or cancel the current AI request before changing its context."); return; }
        _aiSnapshot = new(doc, doc.Editor.SelectionStart, doc.Editor.SelectionLength, doc.Editor.SelectedText, doc.Editor.Text, SelectedEngine.Name);
        AiContextBox.Text = _aiSnapshot.Text;
        AiScopeText.Text = $"Outgoing code: {doc.DisplayName}, {_aiSnapshot.Length:N0} selected characters. Engine: {_aiSnapshot.Engine}.";
        AiResponseBox.Clear(); AiReplacementBox.Clear(); _proposedReplacement = null; ApplyAiButton.IsEnabled = false;
        AiStatusText.Text = "Review this selection and prompt. Nothing has been sent yet.";
    }

    private async void SendAi_Click(object sender, RoutedEventArgs e)
    {
        if (_aiSnapshot is null) { ShowInfo("Preview the selected code first."); return; }
        if (SelectedEngine is null || !string.Equals(_aiSnapshot.Engine, SelectedEngine.Name, StringComparison.Ordinal)) { ShowInfo("The target engine changed. Preview the selection again before sending."); return; }
        if (_aiCancellation is not null) return;
        var key = ApiKeyBox.Password.Trim(); var model = AiModelBox.Text.Trim();
        if (key.Length == 0 || model.Length == 0) { ShowInfo("Enter an OpenAI API key and a model ID available to your API project."); return; }
        var action = (AiActionBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Explain selection";
        var userPrompt = AiPromptBox.Text.Trim();
        var prompt = action + ". " + (userPrompt.Length == 0 ? "Focus on correctness, compatibility and practical PowerShell behavior." : userPrompt);
        if (action == "Propose replacement") prompt += " Provide the replacement for the entire selected text in exactly one fenced powershell code block. Explain it separately. Do not execute anything.";
        else prompt += " Explain your findings; do not propose an executable replacement block unless specifically necessary for the explanation.";
        _settings.AiModel = model; TrySaveSettings();
        _aiCancellation = new CancellationTokenSource();
        SendAiButton.IsEnabled = false; CancelAiButton.IsEnabled = true; ApplyAiButton.IsEnabled = false;
        _proposedReplacement = null; AiResponseBox.Clear(); AiReplacementBox.Clear();
        AiStatusText.Text = "Sending the previewed selection and prompt to OpenAI...";
        var snapshot = _aiSnapshot;
        try
        {
            var response = await _assistant.ExplainAsync(new AiRequest(prompt, snapshot.Text, snapshot.Engine, model), key, _aiCancellation.Token);
            if (!ReferenceEquals(_aiSnapshot, snapshot) || _closingApproved) return;
            AiResponseBox.Text = response.Text;
            _proposedReplacement = action == "Propose replacement" ? response.ProposedReplacement : null;
            AiReplacementBox.Text = _proposedReplacement ?? "No complete, unambiguous replacement was returned.";
            ApplyAiButton.IsEnabled = CanApplyAi();
            AiStatusText.Text = "Response received. No edits or commands were applied automatically.";
        }
        catch (OperationCanceledException) { AiStatusText.Text = "AI request canceled. No edit applied."; }
        catch (Exception ex) { AiStatusText.Text = ex.Message; }
        finally { _aiCancellation.Dispose(); _aiCancellation = null; SendAiButton.IsEnabled = true; CancelAiButton.IsEnabled = false; }
    }

    private bool CanApplyAi() => _aiSnapshot is { } snapshot && _proposedReplacement is not null && _documents.Values.Contains(snapshot.Document) && !(_runPreparation && ReferenceEquals(snapshot.Document, _preparedDocument)) && string.Equals(snapshot.Engine, SelectedEngine?.Name, StringComparison.Ordinal) && string.Equals(snapshot.Document.Editor.Text, snapshot.FullDocumentText, StringComparison.Ordinal);

    private void ApplyAi_Click(object sender, RoutedEventArgs e)
    {
        if (!CanApplyAi()) { ShowInfo("The document changed after the request, or the replacement is incomplete. Preview a fresh selection and request a new suggestion."); ApplyAiButton.IsEnabled = false; return; }
        var snapshot = _aiSnapshot!;
        var tab = _documents.First(pair => pair.Value == snapshot.Document).Key;
        DocumentTabs.SelectedItem = tab;
        snapshot.Document.Editor.Document.Replace(snapshot.Start, snapshot.Length, _proposedReplacement!);
        snapshot.Document.Editor.Select(snapshot.Start, _proposedReplacement!.Length);
        _proposedReplacement = null; ApplyAiButton.IsEnabled = false;
        AiStatusText.Text = "Replacement applied to the editor. Review and save it; nothing was executed.";
    }

    private void ClearAiPreview()
    {
        _aiCancellation?.Cancel(); _aiSnapshot = null; _proposedReplacement = null;
        AiContextBox.Clear(); AiResponseBox.Clear(); AiReplacementBox.Clear(); ApplyAiButton.IsEnabled = false;
        AiScopeText.Text = "Select code in an editor tab, then preview it here.";
    }
    private void CancelAi_Click(object sender, RoutedEventArgs e) => _aiCancellation?.Cancel();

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
        try { _secureStore.ForgetApiKey(); ApiKeyBox.Clear(); KeyStatusText.Text = "Saved key removed from this PC."; }
        catch (Exception ex) { ShowError("Forget API key", ex); }
    }

    private void Theme_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        _settings.Theme = (ThemeBox.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "System";
        ApplyTheme(); TrySaveSettings();
    }
    private void ApplyTheme() { ThemeManager.Apply(_settings.Theme); foreach (var doc in _documents.Values) ApplyEditorTheme(doc); }
    private void SystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_settings.Theme == "System" && !Dispatcher.HasShutdownStarted) Dispatcher.InvokeAsync(ApplyTheme);
    }
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => ChangeFontSize(1);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => ChangeFontSize(-1);
    private void ChangeFontSize(int delta)
    {
        _settings.EditorFontSize = Math.Clamp(_settings.EditorFontSize + delta, 10, 28);
        foreach (var doc in _documents.Values) doc.Editor.FontSize = _settings.EditorFontSize;
        TrySaveSettings();
    }
    private void TrySaveSettings() { try { _settings.Save(); } catch (Exception ex) { StatusText.Text = "Settings could not be saved: " + ex.Message; } }
    private void ScheduleRecovery() { _recoveryTimer.Stop(); _recoveryTimer.Start(); }
    private async void RecoveryTimer_Tick(object? sender, EventArgs e) { _recoveryTimer.Stop(); await SaveRecoveryAsync(); }
    private async Task SaveRecoveryAsync()
    {
        try { await _secureStore.SaveRecoveryAsync(_documents.Values.Where(doc => doc.IsDirty).Select(doc => doc.Recovery()).ToArray()); }
        catch (Exception ex) { StatusText.Text = "Unsaved-draft recovery could not be updated: " + ex.Message; }
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F5) { e.Handled = true; RunScript_Click(sender, e); }
        else if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.F8) { e.Handled = true; RunSelection_Click(sender, e); }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N) { e.Handled = true; New_Click(sender, e); }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.O) { e.Handled = true; OpenFile_Click(sender, e); }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.S) { e.Handled = true; Save_Click(sender, e); }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S) { e.Handled = true; SaveAs_Click(sender, e); }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.W && DocumentTabs.SelectedItem is TabItem tab) { e.Handled = true; await CloseDocumentAsync(tab); }
    }

    private void About_Click(object sender, RoutedEventArgs e) => MessageBox.Show(this, "CalShell Studio 0.1 alpha\nby CalCloud\n\nNative editor, separate PowerShell 7 and 5.1 sessions, local/GitHub script workspaces and optional AI review.\n\nThis alpha provides syntax highlighting and search. PowerShell Editor Services completion, debugger, remote-session UI and advanced terminal emulation are planned, not implemented. Use the native-terminal button for interactive terminal applications.\n\nScripts run with your Windows permissions. Stopping execution does not roll back completed changes.", "About CalShell Studio", MessageBoxButton.OK, MessageBoxImage.Information);
    private void Exit_Click(object sender, RoutedEventArgs e) => Close();

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_closingApproved) return;
        e.Cancel = true;
        if (_closingInProgress) return;
        if (_gitBusy) { ShowInfo("A Git operation is still running. Wait for it to finish before closing this alpha."); return; }
        if (_runPreparation && !_executionInProgress) { ShowInfo("Finish or cancel the script save/preparation before closing."); return; }
        _closingInProgress = true;
        try
        {
            if (_executionInProgress)
            {
                if (MessageBox.Show(this, "A PowerShell command is running. Closing terminates its session but cannot undo completed changes. Close anyway?", "Execution in progress", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                if (_activeExecutionSession is { } running) await running.StopAsync();
                // Await the app-level execution guard so F5 releases its read-only editor state.
                await _executionGate.WaitAsync(); _executionGate.Release();
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            }
            IsEnabled = false;
            foreach (var pair in _documents.ToArray()) if (!await CloseDocumentAsync(pair.Key)) return;
            _recoveryTimer.Stop(); _aiCancellation?.Cancel();
            SystemEvents.UserPreferenceChanged -= SystemPreferenceChanged;
            await CloseSessionsAsync(); _outputTimer.Stop();
            await _secureStore.SaveRecoveryAsync([]);
            _assistant.Dispose(); TrySaveSettings();
            _closingApproved = true; Close();
        }
        catch (Exception ex) { ShowError("Close application", ex); }
        finally { _closingInProgress = false; if (!_closingApproved) IsEnabled = true; }
    }

    private void ShowInfo(string message) => MessageBox.Show(this, message, "CalShell Studio", MessageBoxButton.OK, MessageBoxImage.Information);
    private void ShowError(string operation, Exception ex)
    {
        StatusText.Text = operation + " failed.";
        MessageBox.Show(this, ex.Message, operation, MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
