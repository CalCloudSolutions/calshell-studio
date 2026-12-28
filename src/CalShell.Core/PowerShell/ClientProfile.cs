namespace CalShell.Core.PowerShell;

// Allowlist for the protected layout. Never serialize a live worker, variables or credentials.
public sealed record ClientProfile(Guid Id, string Name, string? Folder = null, string? EngineId = null,
    ClientConnection? Connection = null)
{
    public int ColourIndex { get; init; } = -1;

    public static bool ValidName(string? name) => !string.IsNullOrWhiteSpace(name)
        && name.Length <= 48 && name == name.Trim() && !name.Any(c => char.IsControl(c)
            || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format);
}

public sealed record ClientLayout(Guid Active, ClientProfile[] Tabs)
{
    // The first tabbed build used "Client N". Convert only exact default labels once.
    public int NamingVersion { get; init; }

    public ClientLayout WithSessionNames()
    {
        if (NamingVersion != 0) return this;
        var names = Tabs.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var migrated = Tabs.Select(t =>
        {
            if (!t.Name.StartsWith("Client ", StringComparison.Ordinal) ||
                !int.TryParse(t.Name.AsSpan(7), out var n) || n < 1 || t.Name != "Client " + n) return t;
            var replacement = "Session_" + n;
            return names.Add(replacement) ? t with { Name = replacement } : t;
        }).ToArray();
        return this with { Tabs = migrated, NamingVersion = 1 };
    }

    public bool IsValid() => Tabs is { Length: > 0 }
        && Tabs.All(t => t is not null && ClientProfile.ValidName(t.Name) && (t.Connection?.Valid ?? true))
        && Tabs.Any(t => t.Id == Active)
        && Tabs.Select(t => t.Id).Distinct().Count() == Tabs.Length
        && Tabs.Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Tabs.Length;
}

[Flags]
public enum MicrosoftServices { None = 0, Azure = 1, Graph = 2 }

public sealed record ClientConnection(Guid Tenant, Guid? Subscription = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Valid => Tenant != Guid.Empty && Subscription != Guid.Empty;

    // Probe once in the selected engine. Retain the exact set in memory so removing
    // a module cannot silently weaken a previously established session's checks.
    public static async Task<MicrosoftServices> DiscoverAsync(PowerShellSession session)
    {
        var services = MicrosoftServices.None;
        void Collect(SessionOutput line)
        {
            if (line.Stream != "Output") return;
            switch (line.Text.Trim())
            {
                case "Az.Accounts": services |= MicrosoftServices.Azure; break;
                case "Microsoft.Graph.Authentication": services |= MicrosoftServices.Graph; break;
            }
        }
        session.OutputReceived += Collect;
        try
        {
            var result = await session.ExecuteAsync("""
                & {
                    foreach ($module in 'Az.Accounts','Microsoft.Graph.Authentication') {
                        if (Microsoft.PowerShell.Core\Get-Module -ListAvailable -Name $module -ErrorAction Stop) { $module }
                    }
                }
                """);
            return result.Success && !result.WasStopped ? services : MicrosoftServices.None;
        }
        finally { session.OutputReceived -= Collect; }
    }

    // A headless worker may not have an HWND for Microsoft's account picker.
    // Retry only that provider and only this specific failure, preserving the target and scopes.
    private static void AddSignIn(List<string> lines, string service, string command, string deviceParameter)
    {
        lines.Add($"'Signing in to {service}...'");
        lines.Add($"try {{ {command} -ErrorAction Stop | Out-Null }}");
        lines.Add("catch {");
        lines.Add(@"  if ($_.Exception.Message -notmatch 'A window handle must be configured|aka\.ms/msal-net-wam#parent-window-handles') { throw }");
        lines.Add($"  'The {service} account picker needs a window. Complete Microsoft device sign-in for this session.'");
        // Graph emits the challenge as a success-stream string before waiting for sign-in.
        // Forward it immediately through the host, keeping account objects out of the transcript.
        lines.Add($"  {command} {deviceParameter} -WarningAction Continue -ErrorAction Stop | " +
            @"Microsoft.PowerShell.Core\ForEach-Object { if ($_ -is [string]) { $Host.UI.WriteLine((""CalShell.Device: "" + $_)) } }");
        lines.Add("}");
    }

    // Only formatted GUIDs enter this script. Module contexts cannot prove token lifetime.
    public string Script(bool connect, MicrosoftServices services)
    {
        if (!Valid) throw new InvalidOperationException("Invalid Microsoft connection target.");
        var azure = services.HasFlag(MicrosoftServices.Azure);
        var graph = services.HasFlag(MicrosoftServices.Graph);
        if (Subscription.HasValue && !azure)
            throw new InvalidOperationException("Install Az.Accounts in this engine to connect to an Azure subscription.");
        if (!azure && !graph)
            throw new InvalidOperationException("Install Az.Accounts or Microsoft.Graph.Authentication in this engine and retry.");
        var lines = new List<string> { "& {", "$ErrorActionPreference = 'Stop'" };
        if (connect && azure)
        {
            var pin = Subscription is { } sub ? $" -Subscription '{sub:D}' -SkipContextPopulation" : "";
            lines.Add(@"Az.Accounts\Disable-AzContextAutosave -Scope Process -ErrorAction Stop | Out-Null");
            AddSignIn(lines, "Azure", $@"Az.Accounts\Connect-AzAccount -Tenant '{Tenant:D}'{pin} -Scope Process",
                "-UseDeviceAuthentication");
        }
        if (connect && graph)
            AddSignIn(lines, "Microsoft Graph",
                $@"Microsoft.Graph.Authentication\Connect-MgGraph -TenantId '{Tenant:D}' -ContextScope Process -Scopes 'User.Read' -NoWelcome",
                "-UseDeviceCode");
        if (azure)
        {
            lines.Add(@"$az = Az.Accounts\Get-AzContext -ErrorAction Stop");
            lines.Add($"if ($az.Tenant.Id -ne '{Tenant:D}') {{ throw 'Azure tenant mismatch. Reconnect this session.' }}");
            if (Subscription is { } expected)
                lines.Add($"if ($az.Subscription.Id -ne '{expected:D}') {{ throw 'Azure subscription mismatch. Reconnect this session.' }}");
            if (connect) lines.Add("if ($az.Subscription.Id) { 'Active Azure subscription: ' + $az.Subscription.Id }");
        }
        if (graph)
        {
            lines.Add(@"$graph = Microsoft.Graph.Authentication\Get-MgContext -ErrorAction Stop");
            lines.Add($"if ($graph.TenantId -ne '{Tenant:D}' -or $graph.ContextScope -ne 'Process') {{ throw 'Microsoft Graph tenant or scope mismatch. Reconnect this session.' }}");
        }
        lines.Add("}");
        return string.Join("\n", lines);
    }
}
