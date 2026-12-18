using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace CalShell.Core.PowerShell;

/// <summary>Finds installed Microsoft engines without searching a workspace or its PATH.</summary>
public static class EngineDiscovery
{
    public static async Task<IReadOnlyList<PowerShellEngine>> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows()) return Array.Empty<PowerShellEngine>();

        var candidates = PowerShell7Paths().Select(path => (Path: path, Legacy: false)).ToList();

        // SystemDirectory is an OS-known absolute path; do not take powershell.exe from PATH.
        candidates.Add((Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), true));

        var probes = candidates.DistinctBy(x => x.Path, StringComparer.OrdinalIgnoreCase)
            .Where(x => File.Exists(x.Path))
            .Select(x => ProbeAsync(x.Path, x.Legacy, cancellationToken));
        var engines = await Task.WhenAll(probes).ConfigureAwait(false);
        return engines.Where(x => x is not null).Cast<PowerShellEngine>()
            .OrderBy(x => x.IsLegacy)
            .ThenByDescending(x => System.Version.TryParse(x.Version, out var version) ? version : new System.Version())
            .DistinctBy(x => x.Id)
            .ToArray();
    }

    internal static List<string> PowerShell7Paths()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var candidates = new List<string>();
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
                    candidates.Add(Path.Combine(directory, "pwsh.exe"));
                }
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }

        foreach (var name in RegisteredPowerShellPackages())
        {
            // Only launch the stable Microsoft package in the protected WindowsApps directory.
            if (IsStablePackageName(name))
                candidates.Add(Path.Combine(programFiles, "WindowsApps", name, "pwsh.exe"));
        }
        return candidates;
    }

    private const string Family = "Microsoft.PowerShell_8wekyb3d8bbwe";
    public static bool IsPackaged(PowerShellEngine engine) => engine.Id == Family;

    internal static bool IsStablePackageName(string name) =>
        System.Text.RegularExpressions.Regex.IsMatch(name,
            @"\AMicrosoft\.PowerShell_7\.[0-9]+\.[0-9]+\.[0-9]+_(x64|arm64|x86)__8wekyb3d8bbwe\z",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackagesByPackageFamily(string family, ref uint count, [Out] IntPtr[]? names,
        ref uint length, IntPtr buffer);

    private static string[] RegisteredPowerShellPackages()
    {
        const int insufficientBuffer = 122;
        uint count = 0, length = 0;
        if (GetPackagesByPackageFamily(Family, ref count, null, ref length, IntPtr.Zero) != insufficientBuffer
            || count is 0 or > 256 || length is 0 or > 65536) return [];
        var names = new IntPtr[count];
        var buffer = Marshal.AllocHGlobal((int)length * sizeof(char));
        try
        {
            if (GetPackagesByPackageFamily(Family, ref count, names, ref length, buffer) != 0) return [];
            return names.Take((int)count).Select(p => Marshal.PtrToStringUni(p) ?? "").ToArray();
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    internal static async Task<PowerShellEngine?> ProbeAsync(string path, bool legacy, CancellationToken cancellationToken)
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
            var packaged = IsStablePackageName(Path.GetFileName(Path.GetDirectoryName(path)) ?? "");
            var id = packaged ? Family : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())))[..12];
            return new PowerShellEngine(id,
                legacy ? "Windows PowerShell 5.1" : $"PowerShell {version}" + (packaged ? " (MSIX)" : ""),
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
