using System.Diagnostics;
using System.Text;

namespace CalShell.Core.PowerShell;

/// <summary>
/// Owns one persistent PowerShell worker running with the app's permissions. Separate workers provide engine and
/// state separation; they do not sandbox scripts or undo changes made by a script.
/// </summary>
public sealed class PowerShellSession : IAsyncDisposable
{
    private readonly object _state = new();
    private readonly SemaphoreSlim _writer = new(1, 1);
    private readonly SemaphoreSlim _startup = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly StringBuilder _startupErrors = new();
    private Process? _process;
    private Task? _readerTask;
    private Task? _errorTask;
    private Task? _exitTask;
    private TaskCompletionSource<bool>? _ready;
    private TaskCompletionSource<ExecutionResult>? _execution;
    private string? _executionId;
    private string _protocol = "";
    private volatile bool _busy;
    private volatile bool _disposed;

    public PowerShellSession(PowerShellEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        if (!Path.IsPathFullyQualified(engine.ExecutablePath))
            throw new ArgumentException("An absolute PowerShell executable path is required.", nameof(engine));
        Engine = engine;
    }

    public PowerShellEngine Engine { get; }
    public bool IsBusy => _busy;
    public bool IsRunning
    {
        get
        {
            var process = _process;
            if (_disposed || process is null || _ready?.Task.IsCompletedSuccessfully != true) return false;
            try { return !process.HasExited; }
            catch (InvalidOperationException) { return false; }
        }
    }

    /// <remarks>Raised on a background reader. UI consumers must marshal to their UI dispatcher.</remarks>
    public event Action<SessionOutput>? OutputReceived;
    /// <remarks>Raised on a background reader. Respond asynchronously through SendInputAsync.</remarks>
    public event Action<PromptRequest>? PromptRequested;

    public async Task StartAsync(string workingDirectory, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var directory = Path.GetFullPath(workingDirectory);
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(directory);
        await _startup.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_process is { HasExited: false })
            {
                if (_ready is not null) await _ready.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            if (_exitTask is not null)
                await _exitTask.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            if (!File.Exists(Engine.ExecutablePath)) throw new FileNotFoundException("The selected PowerShell engine no longer exists.", Engine.ExecutablePath);
            var bootstrap = Path.Combine(AppContext.BaseDirectory, "Runtime", "CalShell.Bridge.ps1");
            if (!File.Exists(bootstrap)) throw new FileNotFoundException("CalShell's runtime files are missing. Reinstall or rebuild the application.", bootstrap);
            lock (_state) _startupErrors.Clear();
            _ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _protocol = "CalShell-" + Guid.NewGuid().ToString("N");

            var start = new ProcessStartInfo(Engine.ExecutablePath)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false),
                StandardOutputEncoding = new UTF8Encoding(false),
                StandardErrorEncoding = new UTF8Encoding(false),
                WorkingDirectory = directory
            };
            // No ExecutionPolicy, EncodedCommand, profile loading, elevation, or shell interpolation.
            foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File", bootstrap, "-WorkingDirectory", directory, "-ProtocolToken", _protocol })
                start.ArgumentList.Add(argument);
            var process = new Process { StartInfo = start };
            _process?.Dispose();
            _process = process;
            if (!process.Start()) throw new InvalidOperationException("PowerShell did not start.");
            _readerTask = ReadOutputAsync(process, _ready, _protocol);
            _errorTask = ReadErrorsAsync(process);
            _exitTask = ObserveExitAsync(process, _readerTask, _errorTask, _ready);
            try
            {
                await _ready.Task.WaitAsync(TimeSpan.FromSeconds(45), cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                TerminateOwnedProcess(process);
                throw;
            }
        }
        finally { _startup.Release(); }
    }

    /// <summary>
    /// Runs text in the persistent session. With filePath, runs the saved file instead of the
    /// supplied text, preserving PSScriptRoot and PSCommandPath. The UI must save edits first.
    /// Saved files are dot sourced, matching the persistent-state ISE workflow.
    /// </summary>
    public async Task<ExecutionResult> ExecuteAsync(string script, string? filePath = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(script);
        cancellationToken.ThrowIfCancellationRequested();
        var payload = filePath is null ? script : Path.GetFullPath(filePath);
        if (filePath is not null && !File.Exists(payload)) throw new FileNotFoundException("Save the script before running it.", payload);
        return await SendExecutionAsync(filePath is null ? "script" : "file", payload, cancellationToken).ConfigureAwait(false);
    }

    public Task<ExecutionResult> SetVariableAsync(string name, string value, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);
        return SendExecutionAsync("set-variable", NormalizeVariableName(name) + "\n" + value, cancellationToken);
    }

    public Task<ExecutionResult> RemoveVariableAsync(string name, CancellationToken cancellationToken = default) =>
        SendExecutionAsync("remove-variable", NormalizeVariableName(name), cancellationToken);

    public async Task<IReadOnlyList<SessionVariable>> GetVariablesAsync(CancellationToken cancellationToken = default)
    {
        var result = await SendExecutionAsync("list-variables", "", cancellationToken).ConfigureAwait(false);
        if (!result.Success || result.Variables is null)
            throw new InvalidOperationException(result.Error ?? "The session variable list could not be read.");
        return result.Variables;
    }

    public static string NormalizeVariableName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        name = name.Trim();
        if (name.StartsWith('$')) name = name[1..];
        if (name.Length == 0 || !(char.IsLetter(name[0]) || name[0] == '_')
            || name.Skip(1).Any(character => !(char.IsLetterOrDigit(character) || character == '_')))
            throw new ArgumentException("Enter a variable name such as tenant or $tenant. Use letters, digits, and underscores.");
        return name;
    }

    private async Task<ExecutionResult> SendExecutionAsync(string kind, string payload, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (_process is null || _process.HasExited || _ready?.Task.IsCompletedSuccessfully != true)
            throw new InvalidOperationException("This PowerShell session is not running. Select the engine again to start a fresh session.");
        var completion = new TaskCompletionSource<ExecutionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var id = Guid.NewGuid().ToString("N");
        lock (_state)
        {
            if (_busy) throw new InvalidOperationException("This session is already running a command.");
            _busy = true;
            _execution = completion;
            _executionId = id;
        }
        try
        {
            await SendAsync($"exec\t{id}\t{kind}\t{Encode(payload)}").ConfigureAwait(false);
            using var registration = cancellationToken.Register(() => _ = StopWithoutThrowingAsync(id));
            return await completion.Task.ConfigureAwait(false);
        }
        finally
        {
            lock (_state)
            {
                if (ReferenceEquals(_execution, completion))
                {
                    _busy = false;
                    _execution = null;
                    _executionId = null;
                }
            }
        }
    }

    public Task StopAsync() => StopAsync(null);

    private async Task StopAsync(string? expectedId)
    {
        TaskCompletionSource<ExecutionResult>? current;
        string? id;
        lock (_state)
        {
            current = _execution;
            id = _executionId;
        }
        if (current is null || current.Task.IsCompleted || id is null || (expectedId != null && id != expectedId)) return;
        try
        {
            await SendAsync("stop\t" + id).ConfigureAwait(false);
            await current.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Emit(new SessionOutput("Warning", "The command did not stop cooperatively. Its PowerShell process and child processes were terminated; session state was lost. Completed changes cannot be undone.\n"));
            current.TrySetResult(new ExecutionResult(false, true, "PowerShell was terminated after stop timed out. Start a fresh session."));
            if (_process is not null)
            {
                TerminateOwnedProcess(_process);
                try { await _process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
                catch (TimeoutException) { }
                catch (InvalidOperationException) { }
            }
        }
        catch (IOException)
        {
            current.TrySetResult(new ExecutionResult(false, true, "The PowerShell session ended while stopping."));
        }
        catch (InvalidOperationException)
        {
            current.TrySetResult(new ExecutionResult(false, true, "The PowerShell session is no longer running."));
        }
    }

    public Task SendInputAsync(string requestId, string text, bool cancelled = false)
    {
        if (!Guid.TryParseExact(requestId, "N", out _)) throw new ArgumentException("Invalid prompt identifier.", nameof(requestId));
        // Prompt answers are neither logged nor echoed. Secure answers still cross this private
        // process pipe as text and are immediately converted to SecureString in the worker.
        return SendAsync($"input\t{requestId}\t{(cancelled ? "1" : "0")}\t{Encode(cancelled ? "" : text)}");
    }

    private async Task SendAsync(string line)
    {
        await _writer.WaitAsync().ConfigureAwait(false);
        try
        {
            var process = _process;
            if (process is null || process.HasExited) throw new InvalidOperationException("The PowerShell session has ended.");
            await process.StandardInput.WriteLineAsync(_protocol + "\t" + line).ConfigureAwait(false);
            await process.StandardInput.FlushAsync().ConfigureAwait(false);
        }
        finally { _writer.Release(); }
    }

    private async Task ReadOutputAsync(Process process, TaskCompletionSource<bool> ready, string protocol)
    {
        try
        {
            while (await process.StandardOutput.ReadLineAsync(_lifetime.Token).ConfigureAwait(false) is { } line)
            {
                if (!line.StartsWith(protocol + "\t", StringComparison.Ordinal))
                {
                    Emit(new SessionOutput("Native", line + Environment.NewLine));
                    continue;
                }
                var parts = line.Split('\t');
                try
                {
                    switch (parts.ElementAtOrDefault(1))
                    {
                        case "ready" when parts.Length == 3:
                            ready.TrySetResult(true);
                            break;
                        case "output" when parts.Length == 4:
                            Emit(new SessionOutput(parts[2], Decode(parts[3])));
                            break;
                        case "prompt" when parts.Length == 5:
                            var prompt = new PromptRequest(parts[2], Decode(parts[4]), parts[3] == "1");
                            var handler = PromptRequested;
                            if (handler is null)
                            {
                                Emit(new SessionOutput("Error", "PowerShell requested input, but no input handler is attached. The prompt was cancelled.\n"));
                                await SendInputAsync(prompt.Id, "", true).ConfigureAwait(false);
                            }
                            else
                            {
                                try { handler(prompt); }
                                catch
                                {
                                    await SendInputAsync(prompt.Id, "", true).ConfigureAwait(false);
                                    Emit(new SessionOutput("Error", "The input dialog failed; the prompt was cancelled.\n"));
                                }
                            }
                            break;
                        case "complete" when parts.Length is 6 or 7:
                            lock (_state)
                            {
                                if (parts[2] == _executionId)
                                    _execution?.TrySetResult(new ExecutionResult(parts[3] == "1", parts[4] == "1", EmptyToNull(Decode(parts[5])))
                                    {
                                        Variables = parts.Length == 7 ? DecodeVariables(parts[6]) : null
                                    });
                            }
                            break;
                        case "fatal" when parts.Length == 3:
                            var error = Decode(parts[2]);
                            Emit(new SessionOutput("Error", error + Environment.NewLine));
                            ready.TrySetException(new InvalidOperationException(error));
                            lock (_state)
                            {
                                if (ReferenceEquals(_process, process)) _execution?.TrySetResult(new ExecutionResult(false, false, error));
                            }
                            break;
                        default:
                            Emit(new SessionOutput("Warning", "An unrecognized message was received from the PowerShell worker.\n"));
                            break;
                    }
                }
                catch (FormatException) { Emit(new SessionOutput("Warning", "An invalid message was received from the PowerShell worker.\n")); }
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    private static SessionVariable[] DecodeVariables(string payload) =>
        Decode(payload).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line =>
        {
            var fields = line.Split('\t', 3);
            if (fields.Length != 3) throw new FormatException("Invalid session variable row.");
            return new SessionVariable(Decode(fields[0]), fields[1] == "-" ? null : Decode(fields[2]), fields[1] == "p");
        }).OrderBy(variable => variable.Name, StringComparer.OrdinalIgnoreCase).ToArray();

    private async Task ReadErrorsAsync(Process process)
    {
        try
        {
            while (await process.StandardError.ReadLineAsync(_lifetime.Token).ConfigureAwait(false) is { } line)
            {
                lock (_state)
                {
                    if (_startupErrors.Length < 8000) _startupErrors.AppendLine(line);
                }
                Emit(new SessionOutput("Error", line + Environment.NewLine));
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
    }

    private async Task ObserveExitAsync(Process process, Task stdout, Task stderr, TaskCompletionSource<bool> ready)
    {
        try
        {
            await process.WaitForExitAsync().ConfigureAwait(false);
            await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            string startupError;
            lock (_state) startupError = _startupErrors.ToString().Trim();
            var message = string.IsNullOrWhiteSpace(startupError)
                ? $"PowerShell ended with exit code {process.ExitCode}. Start a fresh session to continue."
                : "PowerShell could not start or ended unexpectedly: " + startupError;
            ready.TrySetException(new InvalidOperationException(message));
            lock (_state)
            {
                if (ReferenceEquals(_process, process))
                    _execution?.TrySetResult(new ExecutionResult(false, false, message));
            }
        }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    private void Emit(SessionOutput output)
    {
        var subscribers = OutputReceived;
        if (subscribers is null) return;
        foreach (Action<SessionOutput> subscriber in subscribers.GetInvocationList())
        {
            try { subscriber(output); }
            catch { /* A view failure must not block the process output pump. */ }
        }
    }

    private async Task StopWithoutThrowingAsync(string? id = null)
    {
        try { await StopAsync(id).ConfigureAwait(false); }
        catch (ObjectDisposedException) { }
    }

    private static void TerminateOwnedProcess(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await StopWithoutThrowingAsync().ConfigureAwait(false);
        var process = _process;
        if (process is not null)
        {
            try
            {
                if (!process.HasExited)
                {
                    await SendAsync("exit").ConfigureAwait(false);
                    await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                }
            }
            catch (TimeoutException) { TerminateOwnedProcess(process); }
            catch (IOException) { TerminateOwnedProcess(process); }
            catch (InvalidOperationException) { }
            try { if (_exitTask is not null) await _exitTask.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
            catch (TimeoutException) { }
            _lifetime.Cancel();
            process.Dispose();
        }
        _lifetime.Dispose();
        // SemaphoreSlims are kept alive for any already-scheduled cancellation callback.
    }

    private static string Encode(string? value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? ""));
    private static string Decode(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(value));
    private static string? EmptyToNull(string value) => value.Length == 0 ? null : value;
}
