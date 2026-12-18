namespace CalShell.Core.PowerShell;

/// <summary>Watch supported local installations without repeatedly starting PowerShell.</summary>
public sealed class PowerShellInstallMonitor
{
    internal readonly record struct Installation(string Path, DateTime Written);
    private readonly Func<IEnumerable<Installation>> _scan;
    private readonly Func<string, CancellationToken, Task<PowerShellEngine?>> _probe;
    private readonly Dictionary<Installation, Version?> _known = [];
    private readonly Dictionary<Installation, DateTime> _retryAfter = [];

    public PowerShellInstallMonitor() : this(Scan, (path, token) => EngineDiscovery.ProbeAsync(path, false, token)) { }

    internal PowerShellInstallMonitor(Func<IEnumerable<Installation>> scan,
        Func<string, CancellationToken, Task<PowerShellEngine?>> probe)
    {
        _scan = scan;
        _probe = probe;
        foreach (var file in scan()) _known[file] = null;
    }

    private static IEnumerable<Installation> Scan()
    {
        // MSIX registrations change the path. An in-place MSI upgrade changes the file.
        foreach (var path in EngineDiscovery.PowerShell7Paths())
        {
            var file = new FileInfo(path);
            if (file.Exists) yield return new Installation(path, file.LastWriteTimeUtc);
        }
    }

    public async Task<Version?> FindUpgradeAsync(Version? current, CancellationToken token = default)
    {
        Version? newest = null;
        foreach (var file in _scan())
        {
            token.ThrowIfCancellationRequested();
            if (!_known.TryGetValue(file, out var version))
            {
                if (_retryAfter.TryGetValue(file, out var retry) && retry > DateTime.UtcNow) continue;
                // Installer launch, exit and file creation alone do not establish success.
                var engine = await _probe(file.Path, token).ConfigureAwait(false);
                if (engine == null || !Version.TryParse(engine.Version, out version) || version.Major != 7)
                {
                    _retryAfter[file] = DateTime.UtcNow.AddSeconds(30);
                    continue;
                }
                _retryAfter.Remove(file);
                _known[file] = version;
            }
            if (version != null && version > current && version > newest) newest = version;
        }
        return newest;
    }
}
