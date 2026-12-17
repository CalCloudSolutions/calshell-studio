namespace CalShell.Core.PowerShell;

// Allowlist for the protected layout. Never serialize a live worker, variables or credentials.
public sealed record ClientProfile(Guid Id, string Name, string? Folder = null, string? EngineId = null,
    ClientConnection? Connection = null)
{
    public static bool ValidName(string? name) => !string.IsNullOrWhiteSpace(name)
        && name.Length <= 48 && name == name.Trim() && !name.Any(c => char.IsControl(c)
            || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format);
}

public sealed record ClientLayout(Guid Active, ClientProfile[] Tabs)
{
    public bool IsValid() => Tabs is { Length: > 0 }
        && Tabs.All(t => t is not null && ClientProfile.ValidName(t.Name) && (t.Connection?.Valid ?? true))
        && Tabs.Any(t => t.Id == Active)
        && Tabs.Select(t => t.Id).Distinct().Count() == Tabs.Length
        && Tabs.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Tabs.Length;
}

public sealed record ClientConnection(Guid Tenant, Guid? Subscription, bool Graph)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Valid => Tenant != Guid.Empty && (Graph || Subscription.HasValue) && Subscription != Guid.Empty;

    // Only formatted GUIDs enter this script. Run in a child scope to keep local helpers private.
    // The check inspects module context, not token lifetime or what a subsequent script might change.
    public string Script(bool connect)
    {
        if (!Valid) throw new InvalidOperationException("Invalid Microsoft connection target.");
        var lines = new List<string> { "& {", "$ErrorActionPreference = 'Stop'" };
        if (connect && Subscription is { } sub)
        {
            lines.Add(@"Az.Accounts\Disable-AzContextAutosave -Scope Process -ErrorAction Stop | Out-Null");
            lines.Add($@"Az.Accounts\Connect-AzAccount -Tenant '{Tenant:D}' -Subscription '{sub:D}' -Scope Process -SkipContextPopulation -ErrorAction Stop | Out-Null");
        }
        if (connect && Graph)
            lines.Add($@"Microsoft.Graph.Authentication\Connect-MgGraph -TenantId '{Tenant:D}' -ContextScope Process -Scopes 'User.Read' -NoWelcome -ErrorAction Stop | Out-Null");
        if (Subscription is { } expected)
        {
            lines.Add(@"$az = Az.Accounts\Get-AzContext -ErrorAction Stop");
            lines.Add($"if ($az.Tenant.Id -ne '{Tenant:D}' -or $az.Subscription.Id -ne '{expected:D}') {{ throw 'Azure tenant or subscription mismatch. Reconnect this client.' }}");
        }
        if (Graph)
        {
            lines.Add(@"$graph = Microsoft.Graph.Authentication\Get-MgContext -ErrorAction Stop");
            lines.Add($"if ($graph.TenantId -ne '{Tenant:D}' -or $graph.ContextScope -ne 'Process') {{ throw 'Microsoft Graph tenant or scope mismatch. Reconnect this client.' }}");
        }
        lines.Add("}");
        return string.Join("\n", lines);
    }
}
