using System.Text.Json;

namespace CalShell.Core.PowerShell;

public static class PowerShellUpdates
{
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 512 * 1024
    };

    public static async Task<Version> LatestAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            "https://api.github.com/repos/PowerShell/PowerShell/releases/latest");
        request.Headers.UserAgent.ParseAdd("CalShellStudio");
        using var response = await Client.SendAsync(request).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
    }

    internal static Version Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.GetProperty("draft").GetBoolean() && !root.GetProperty("prerelease").GetBoolean()
            && root.GetProperty("tag_name").GetString() is { } tag && tag.StartsWith('v')
            && Version.TryParse(tag[1..], out var version) && version.Major == 7
            && version.Build >= 0 && version.Revision < 0) return version;
        throw new InvalidDataException("No stable PowerShell 7 release found.");
    }

    public static bool ShouldOffer(Version current, Version latest, string ignored, bool manual) =>
        current < latest && (manual || latest.ToString() != ignored);
}
