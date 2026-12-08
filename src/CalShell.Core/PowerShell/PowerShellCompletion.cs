using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace CalShell.Core.PowerShell;

public sealed record PowerShellCompletionItem(string Text, string Label, string? Description);
public sealed record PowerShellCompletionResult(int Start, int Length, PowerShellCompletionItem[] Items);

/// <summary>Completes editor input in a separate, profile-free PowerShell 7 process.</summary>
public static class PowerShellCompletion
{
    public const int MaximumInputLength = 5 * 1024 * 1024;

    public static async Task<PowerShellCompletionResult> CompleteAsync(PowerShellEngine engine, string text, int cursor,
        string workingDirectory, CancellationToken cancellationToken = default)
    {
        if (engine.IsLegacy) throw new NotSupportedException("Editor completion requires PowerShell 7.");
        ArgumentOutOfRangeException.ThrowIfNegative(cursor);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(cursor, text.Length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(text.Length, MaximumInputLength);
        var worker = Path.Combine(AppContext.BaseDirectory, "Runtime", "CalShell.Completion.ps1");
        if (!File.Exists(worker)) throw new FileNotFoundException("The PowerShell completion runtime file is missing.", worker);
        var utf8 = new UTF8Encoding(false);
        var start = new ProcessStartInfo(engine.ExecutablePath)
        {
            WorkingDirectory = Path.GetFullPath(workingDirectory),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8
        };
        start.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(engine.ExecutablePath)!, "Modules");
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File", worker })
            start.ArgumentList.Add(argument);
        using var process = new Process { StartInfo = start };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(18));
        var token = deadline.Token;
        token.ThrowIfCancellationRequested();
        if (!process.Start()) throw new InvalidOperationException("PowerShell completion failed to start.");
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(token);
            var errors = process.StandardError.ReadToEndAsync(token);
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new { Text = text, Cursor = cursor }).AsMemory(), token).ConfigureAwait(false);
            process.StandardInput.Close();
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            var response = await output.ConfigureAwait(false);
            await errors.ConfigureAwait(false);
            if (process.ExitCode != 0) throw new InvalidOperationException("PowerShell completion could not finish. Check the selected engine and Windows script policy.");
            var result = JsonSerializer.Deserialize<PowerShellCompletionResult>(response);
            if (result is null || result.Items is null)
                throw new InvalidOperationException("PowerShell did not return a valid completion result.");
            if (result.Items.Length == 0) return new(cursor, 0, []);
            if (result.Start < 0 || result.Start > cursor || result.Length < cursor - result.Start || result.Length > text.Length - result.Start)
                throw new InvalidOperationException("PowerShell returned an invalid completion range.");
            return result;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("PowerShell completion timed out.");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException("PowerShell did not return a valid completion result.");
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        }
    }
}
