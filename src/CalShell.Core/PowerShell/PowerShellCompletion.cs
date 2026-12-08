using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace CalShell.Core.PowerShell;

public sealed record PowerShellCompletionItem(string Text, string Label, string? Description);
public sealed record PowerShellCompletionResult(int Start, int Length, PowerShellCompletionItem[] Items);

/// <summary>Reuses a separate, profile-free PowerShell 7 process for editor completion.</summary>
public sealed class PowerShellCompletion : IDisposable
{
    public const int MaximumInputLength = 5 * 1024 * 1024;
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(18);
    private readonly PowerShellEngine _engine;
    private readonly string _engineDirectory;
    private readonly SemaphoreSlim _requests = new(1, 1);
    private readonly object _lifecycle = new();
    private Process? _process;
    private bool _disposed;

    public PowerShellCompletion(PowerShellEngine engine)
    {
        if (engine.IsLegacy) throw new NotSupportedException("Editor completion requires PowerShell 7.");
        _engine = engine;
        _engineDirectory = Path.GetDirectoryName(engine.ExecutablePath)!;
    }

    public Task WarmUpAsync() => Task.Run(async () =>
    {
        await _requests.WaitAsync().ConfigureAwait(false);
        try { await GetProcessAsync().ConfigureAwait(false); }
        finally { _requests.Release(); }
    });

    public Task<PowerShellCompletionResult> CompleteAsync(string text, int cursor, string workingDirectory,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cursor);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cursor, text.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(text.Length, MaximumInputLength);

        return Task.Run<PowerShellCompletionResult>(async () =>
        {
            await _requests.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var process = await GetProcessAsync().ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                var folder = Directory.Exists(workingDirectory) ? Path.GetFullPath(workingDirectory) : _engineDirectory;
                var request = JsonSerializer.Serialize(new { Text = text, Cursor = cursor, WorkingDirectory = folder });
                cancellationToken.ThrowIfCancellationRequested();

                // Once sent, consume the response even if the editor moves on, so the next
                // request can reuse the same process and read its own response.
                using var deadline = new CancellationTokenSource(OperationTimeout);
                Response response;
                try
                {
                    await process.StandardInput.WriteLineAsync(request.AsMemory(), deadline.Token).ConfigureAwait(false);
                    await process.StandardInput.FlushAsync(deadline.Token).ConfigureAwait(false);
                    var line = await ReadLineAsync(process, deadline.Token).ConfigureAwait(false);
                    response = JsonSerializer.Deserialize<Response>(line) ?? throw new JsonException();
                    if (!response.Error && (response.Items is null || (response.Items.Length > 0
                        && (response.Start < 0 || response.Start > cursor || response.Length < cursor - response.Start
                            || response.Length > text.Length - response.Start))))
                        throw new InvalidOperationException("PowerShell returned an invalid completion result.");
                }
                catch (OperationCanceledException)
                {
                    StopProcess();
                    throw new TimeoutException("PowerShell completion timed out.");
                }
                catch (JsonException ex)
                {
                    StopProcess();
                    throw new InvalidOperationException("PowerShell did not return a valid completion result.", ex);
                }
                catch
                {
                    StopProcess();
                    throw;
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (response.Error) throw new InvalidOperationException("PowerShell could not complete suggestions for this input.");
                return response.Items!.Length == 0 ? new(cursor, 0, []) : new(response.Start, response.Length, response.Items);
            }
            finally { _requests.Release(); }
        }, cancellationToken);
    }

    // Keep the one-shot entry point available for callers that do not maintain an editor session.
    public static async Task<PowerShellCompletionResult> CompleteAsync(PowerShellEngine engine, string text, int cursor,
        string workingDirectory, CancellationToken cancellationToken = default)
    {
        using var completion = new PowerShellCompletion(engine);
        return await completion.CompleteAsync(text, cursor, workingDirectory, cancellationToken).ConfigureAwait(false);
    }

    private async Task<Process> GetProcessAsync()
    {
        Process process;
        try
        {
            lock (_lifecycle)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_process is { HasExited: false } running) return running;
                _process?.Dispose();
                _process = process = new Process { StartInfo = CreateStartInfo() };
                if (!process.Start()) throw new InvalidOperationException("PowerShell completion failed to start.");
                process.BeginErrorReadLine();
            }

            using var deadline = new CancellationTokenSource(OperationTimeout);
            if (await ReadLineAsync(process, deadline.Token).ConfigureAwait(false) != """{"Ready":true}""")
                throw new InvalidOperationException("PowerShell completion did not start correctly.");
            return process;
        }
        catch (OperationCanceledException)
        {
            StopProcess();
            throw new TimeoutException("PowerShell completion timed out while starting.");
        }
        catch
        {
            StopProcess();
            throw;
        }
    }

    private ProcessStartInfo CreateStartInfo()
    {
        var worker = Path.Combine(AppContext.BaseDirectory, "Runtime", "CalShell.Completion.ps1");
        if (!File.Exists(worker)) throw new FileNotFoundException("The PowerShell completion runtime file is missing.", worker);
        var utf8 = new UTF8Encoding(false);
        var start = new ProcessStartInfo(_engine.ExecutablePath)
        {
            WorkingDirectory = _engineDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8
        };
        start.Environment["PSModulePath"] = Path.Combine(_engineDirectory, "Modules");
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File", worker })
            start.ArgumentList.Add(argument);
        return start;
    }

    private static async Task<string> ReadLineAsync(Process process, CancellationToken token) =>
        await process.StandardOutput.ReadLineAsync(token).ConfigureAwait(false)
        ?? throw new InvalidOperationException("PowerShell completion stopped. Check the selected engine and Windows script policy.");

    private void StopProcess()
    {
        lock (_lifecycle)
        {
            if (_process is not { } process) return;
            _process = null;
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
            finally { process.Dispose(); }
        }
    }

    public void Dispose()
    {
        lock (_lifecycle) _disposed = true;
        StopProcess();
    }

    private sealed record Response(int Start, int Length, PowerShellCompletionItem[]? Items, bool Error);
}
