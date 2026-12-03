using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace CalShell.Core.PowerShell;

/// <summary>Finds installed Microsoft engines without searching a workspace or its PATH.</summary>
public static class EngineDiscovery
{
    public static async Task<IReadOnlyList<PowerShellEngine>> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows()) return Array.Empty<PowerShellEngine>();

        var candidates = new List<(string Path, bool Legacy)>();
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var root = Path.Combine(programFiles, "PowerShell");
        if (Directory.Exists(root))
        {
            try
            {
                foreach (var directory in Directory.EnumerateDirectories(root))
                {
                    var name = Path.GetFileName(directory);
                    // Preview installations are intentionally excluded from the default picker.
                    if (!int.TryParse(name.Split('.')[0], out var major) || major < 7 || name.Contains('-')) continue;
                    candidates.Add((Path.Combine(directory, "pwsh.exe"), false));
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }

        // SystemDirectory is an OS-known absolute path; do not take powershell.exe from PATH.
        candidates.Add((Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), true));

        var probes = candidates.DistinctBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .Where(x => File.Exists(x.Path))
            .Select(x => ProbeAsync(x.Path, x.Legacy, cancellationToken));
        var engines = await Task.WhenAll(probes).ConfigureAwait(false);
        return engines.Where(x => x is not null).Cast<PowerShellEngine>()
            .OrderBy(x => x.IsLegacy)
            .ThenByDescending(x => System.Version.TryParse(x.Version, out var version) ? version : new System.Version())
            .ToArray();
    }

    private static async Task<PowerShellEngine?> ProbeAsync(string path, bool legacy, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(Path.GetFullPath(path))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Environment.SystemDirectory
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-Command", "$PSVersionTable.PSVersion.ToString()" })
            info.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = info };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            if (!process.Start()) return null;
            var outputTask = process.StandardOutput.ReadToEndAsync(deadline.Token);
            var errorTask = process.StandardError.ReadToEndAsync(deadline.Token);
            await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            var output = (await outputTask.ConfigureAwait(false)).Trim();
            await errorTask.ConfigureAwait(false);
            if (process.ExitCode != 0 || !System.Version.TryParse(output, out var version)) return null;
            if (legacy ? version.Major != 5 || version.Minor != 1 : version.Major != 7) return null;
            var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())))[..12];
            return new PowerShellEngine(id,
                legacy ? "Windows PowerShell 5.1" : $"PowerShell {version}",
                Path.GetFullPath(path), version.ToString(), legacy);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return null; }
        catch (System.ComponentModel.Win32Exception) { return null; }
        catch (IOException) { return null; }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }
}
