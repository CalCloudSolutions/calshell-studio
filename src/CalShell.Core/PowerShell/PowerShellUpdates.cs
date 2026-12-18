using System.Security.Cryptography;
using System.Text.Json;

namespace CalShell.Core.PowerShell;

public sealed record PowerShellRelease(Version Version, long Bytes, string? Sha256)
{
    public string FileName => $"PowerShell-{Version}.msixbundle";
    public Uri Page => new($"https://github.com/PowerShell/PowerShell/releases/tag/v{Version}");
    public Uri Bundle => new($"https://github.com/PowerShell/PowerShell/releases/download/v{Version}/{FileName}");
}

public static class PowerShellUpdates
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 512 * 1024
    };

    public static async Task<PowerShellRelease> LatestAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "https://api.github.com/repos/PowerShell/PowerShell/releases/latest");
        request.Headers.UserAgent.ParseAdd("CalShellStudio");
        using var response = await Client.SendAsync(request).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
    }

    internal static PowerShellRelease Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.GetProperty("draft").GetBoolean() && !root.GetProperty("prerelease").GetBoolean()
            && root.GetProperty("tag_name").GetString() is { } tag && tag.StartsWith('v')
            && Version.TryParse(tag[1..], out var version) && version.Major == 7
            && version.Build >= 0 && version.Revision < 0 && tag == $"v{version}")
        {
            var release = new PowerShellRelease(version, 0, null);
            if (root.TryGetProperty("assets", out var assets))
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    if (asset.GetProperty("name").GetString() != release.FileName ||
                        !asset.TryGetProperty("digest", out var digest) || digest.GetString() is not { Length: 71 } value ||
                        !value.StartsWith("sha256:", StringComparison.Ordinal) || !value[7..].All(Uri.IsHexDigit) ||
                        !asset.GetProperty("size").TryGetInt64(out var size) || size is <= 0 or > 1_073_741_824) continue;
                    return release with { Bytes = size, Sha256 = value[7..] };
                }
            }
            return release;
        }
        throw new InvalidDataException("No stable PowerShell 7 release found.");
    }

    // Use a fixed repository and a numeric version. No remote command lines or arbitrary asset links.
    public static async Task<string> DownloadAsync(PowerShellRelease release, IProgress<int> progress, CancellationToken token)
    {
        if (release.Sha256 is null) throw new InvalidDataException("Microsoft's package checksum is unavailable.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(20));
        var ct = deadline.Token;
        using var request = new HttpRequestMessage(HttpMethod.Get, release.Bundle);
        request.Headers.UserAgent.ParseAdd("CalShellStudio");
        using var redirect = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (redirect.Headers.Location is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true } location ||
            location.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
            throw new InvalidDataException("GitHub did not return a trusted release download.");
        using var response = await Client.GetAsync(location, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "CalShellStudio-Updates"));
        var destination = Path.Combine(directory.FullName, release.FileName);
        var partial = Path.Combine(directory.FullName, Path.GetRandomFileName());
        try
        {
            await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (var file = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
                await CopyVerifiedAsync(release, body, file, progress, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (OperatingSystem.IsWindows())
                await File.WriteAllTextAsync(partial + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n", ct).ConfigureAwait(false);
            File.Move(partial, destination, overwrite: true);
            return destination;
        }
        finally { File.Delete(partial); }
    }

    internal static async Task CopyVerifiedAsync(PowerShellRelease release, Stream body, Stream file,
        IProgress<int> progress, CancellationToken ct)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long total = 0;
        var percent = -1;
        int count;
        while ((count = await body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            total += count;
            if (total > release.Bytes) throw new InvalidDataException("Unexpected PowerShell package size.");
            hash.AppendData(buffer, 0, count);
            await file.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
            int next = (int)(total * 100 / release.Bytes);
            if (next != percent) progress.Report(percent = next);
        }
        if (total != release.Bytes || !string.Equals(Convert.ToHexString(hash.GetHashAndReset()), release.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("PowerShell package verification failed. The installer was not opened.");
    }

    public static bool ShouldOffer(Version current, Version latest, string ignored, bool manual) =>
        current < latest && (manual || latest.ToString() != ignored);
}
