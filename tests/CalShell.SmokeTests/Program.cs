using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using CalShell.Core.AI;
using CalShell.Core.Git;
using CalShell.Core.PowerShell;

try
{
    OfflineChecks();
    await PowerShellPackageChecksAsync();
    await PowerShellInstallChecksAsync();
    await ScriptAssistChecksAsync();
    if (args.SequenceEqual(new[] { "--offline" }))
    {
        Console.WriteLine("PASS: Offline Git and AI boundary checks.");
        return 0;
    }
    if (args.Length != 2 || args[0] != "--engine" || !Path.IsPathFullyQualified(args[1]) || !File.Exists(args[1]))
    {
        Console.Error.WriteLine("Usage: CalShell.SmokeTests --engine <absolute PowerShell executable path> | --offline");
        return 2;
    }
    await EngineChecksAsync(args[1]);
    Console.WriteLine("PASS: Engine persistence, isolation, streams, file semantics, prompts, and stop checks.");
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine("FAIL: " + error);
    return 1;
}

static async Task PowerShellPackageChecksAsync()
{
    const string json = """
        {"tag_name":"v7.7.1","draft":false,"prerelease":false,
         "assets":[{"name":"PowerShell-7.7.1.msixbundle","size":3,
           "digest":"sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
           "browser_download_url":"https://example.invalid/bundle"}]}
        """;
    var release = PowerShellUpdates.Parse(json);
    Assert(release.Bundle.AbsoluteUri == "https://github.com/PowerShell/PowerShell/releases/download/v7.7.1/PowerShell-7.7.1.msixbundle"
        && PowerShellUpdates.Parse(json.Replace(".msixbundle", ".zip")).Sha256 == null,
        "Use only the exact Microsoft PowerShell release bundle");
    using var target = new MemoryStream();
    async Task Verify(string body)
    {
        using var source = new MemoryStream(Encoding.UTF8.GetBytes(body));
        await PowerShellUpdates.CopyVerifiedAsync(release, source, target, new Progress<int>(), default);
    }
    await Verify("abc");
    Assert(Encoding.UTF8.GetString(target.ToArray()) == "abc", "Matching update bytes and SHA-256 accepted");
    foreach (var bad in new[] { "abd", "ab", "abcd" })
    {
        try { await Verify(bad); throw new Exception("Accepted invalid update bytes"); }
        catch (InvalidDataException) { }
    }
    Console.WriteLine("PASS: Reject altered, incomplete and oversized update downloads");
}

static async Task PowerShellInstallChecksAsync()
{
    var current = new Version(7, 6, 11);
    var when = DateTime.UtcNow;
    var original = new PowerShellInstallMonitor.Installation("native", when);
    var files = new List<PowerShellInstallMonitor.Installation> { original };
    int probes = 0;
    var monitor = new PowerShellInstallMonitor(() => files, (path, _) =>
    {
        probes++;
        var version = path switch { "same" => current.ToString(), "older" => "7.6.0", "native" => "7.7.2", _ => "7.7.1" };
        return Task.FromResult<PowerShellEngine?>(path == "partial" ? null : new PowerShellEngine(path, path, path, version, false));
    });
    Assert(await monitor.FindUpgradeAsync(current) == null && probes == 0,
        "No restart or subprocess for an unchanged installation or cancelled installer");
    files.AddRange([new("partial", when), new("older", when), new("same", when)]);
    Assert(await monitor.FindUpgradeAsync(current) == null && await monitor.FindUpgradeAsync(current) == null && probes == 3,
        "No restart for failed, older or same-version installations and no repeated probes");
    files.Add(new("msix", when));
    Assert(await monitor.FindUpgradeAsync(current) == new Version(7, 7, 1) &&
        await monitor.FindUpgradeAsync(current) == new Version(7, 7, 1) && probes == 4,
        "Offer restart for a verified newer MSIX without probing it twice");
    files.RemoveAll(file => file.Path == "msix");
    Assert(await monitor.FindUpgradeAsync(current) == null, "Withdraw restart if the new engine is removed");
    files[0] = original with { Written = when.AddMinutes(1) };
    Assert(await monitor.FindUpgradeAsync(current) == new Version(7, 7, 2) && probes == 5,
        "Detect an in-place PowerShell upgrade and offer restart");
}

static void OfflineChecks()
{
    const string prompt = "Select a tenant and subscription (type a number or Enter to accept default):";
    const string listing = """
        [Tenant and subscription selection]
        No   Subscription name      Subscription ID                       Tenant name
        [1]    Example Sandbox      00000000-0000-4000-8000-000000000001  Example
        [2] *  Production (West)    00000000-0000-4000-8000-000000000002
        """;
    var options = SubscriptionChoice.Parse(prompt, listing);
    Assert(options.Length == 2 && options[1] is { Number: "2", Default: true, Name: "Production (West)" },
        "Subscription table preserves default, display name and actual choice");
    Assert(SubscriptionChoice.Parse("Enter code", listing).Length == 0 &&
        SubscriptionChoice.Parse(prompt, listing.Replace("[2]", "[3]")).Length == 0 &&
        SubscriptionChoice.Parse(prompt, listing + "\n[Tenant and subscription selection]\n[1] invalid").Length == 0,
        "Unrecognized, incomplete or stale listings fall back to manual input");
    var changes = CodeComparison.Lines("one\r\ntwo\r\nthree", "one\nchanged\nthree").ToArray();
    Assert(new string(changes.Select(x => x.Mark).ToArray()) == " -+ " && changes[1].Text == "two" &&
        changes[2].Text == "changed", "Script Assist highlights replaced lines and retains surrounding context");
    var oldLines = string.Join("\n", Enumerable.Range(1, 900));
    var newLines = string.Join("\n", Enumerable.Range(1000, 900));
    Assert(CodeComparison.Lines(oldLines, newLines).Count() == 1800, "Large comparison preserves both sides without quadratic allocation");

    const string release = """{"tag_name":"v7.7.2","draft":false,"prerelease":false}""";
    var latest = PowerShellUpdates.Parse(release).Version;
    var current = new Version(7, 7, 1);
    Assert(PowerShellUpdates.ShouldOffer(current, latest, "7.7.1", false)
        && !PowerShellUpdates.ShouldOffer(current, latest, "7.7.2", false)
        && PowerShellUpdates.ShouldOffer(current, latest, "7.7.2", true)
        && !PowerShellUpdates.ShouldOffer(latest, latest, "", true)
        && !PowerShellUpdates.ShouldOffer(latest, current, "", false), "Ignore one stable update and allow manual recheck");
    foreach (var bad in new[] { release.Replace("false", "true"), release.Replace("7.7.2", "8.0.0"), release.Replace("7.7.2","7.7.2-preview") })
    {
        try { PowerShellUpdates.Parse(bad); throw new Exception("Accepted invalid release"); }
        catch (InvalidDataException) { }
    }
    Assert(EngineDiscovery.IsStablePackageName("Microsoft.PowerShell_7.7.1.0_x64__8wekyb3d8bbwe")
        && !EngineDiscovery.IsStablePackageName("Microsoft.PowerShellPreview_7.7.1.0_x64__8wekyb3d8bbwe")
        && !EngineDiscovery.IsStablePackageName("Microsoft.PowerShell_7.7.1.0_x64__other"),
        "Recognize only stable PowerShell packages from Microsoft");
    var tenant = Guid.NewGuid();
    var target = new ClientConnection(tenant, Guid.NewGuid());
    var first = new ClientProfile(Guid.Empty, "Client A", @"C:\Scripts", "pwsh", target);
    var second = new ClientProfile(Guid.NewGuid(), "Client B");
    var layout = new ClientLayout(second.Id, [first, second]);
    var legacy = new ClientLayout(first.Id, [first with { Name = "Client 1" }, second]);
    var migrated = legacy.WithSessionNames();
    Assert(migrated.Tabs[0].Name == "Session_1" && migrated.Tabs[1] == second &&
        (legacy with { Tabs = [legacy.Tabs[0], second with { Name = "session_1" }] }).WithSessionNames().IsValid() &&
        (legacy with { NamingVersion = 1 }).WithSessionNames().Tabs[0].Name == "Client 1",
        "Default session names migrate once, preserving custom names and avoiding collisions");
    var saved = JsonSerializer.Serialize(layout);
    var restored = JsonSerializer.Deserialize<ClientLayout>(saved)!;
    Assert(restored.IsValid() && restored.Active == second.Id && restored.Tabs.SequenceEqual(layout.Tabs),
        "Saved client order, selected tab, engine, folder and Microsoft targets round trip");
    Assert(!new ClientLayout(first.Id, [first, second with { Name = "client a" }]).IsValid()
        && !new ClientLayout(first.Id, [first, first with { Name = "Other" }]).IsValid()
        && !ClientProfile.ValidName(" ") && !ClientProfile.ValidName("A\nB"), "Reject ambiguous client names and identities");
    Assert(!new ClientConnection(Guid.Empty).Valid && new ClientConnection(tenant).Valid
        && !new ClientConnection(tenant, Guid.Empty).Valid, "Reject missing and empty Microsoft identifiers");
    const MicrosoftServices both = MicrosoftServices.Azure | MicrosoftServices.Graph;
    var unpinned = new ClientConnection(tenant);
    Assert(!unpinned.Script(true, MicrosoftServices.Azure).Contains("-Subscription") &&
        !unpinned.Script(true, MicrosoftServices.Azure).Contains("Connect-MgGraph") &&
        !unpinned.Script(true, MicrosoftServices.Graph).Contains("Connect-AzAccount"), "Optional subscription and independent module availability");
    try { target.Script(true, MicrosoftServices.Graph); throw new Exception("Accepted a subscription without Azure"); }
    catch (InvalidOperationException) { }
    Assert(!target.Script(false, both).Contains("Connect-") && target.Script(true, both).Contains("-ContextScope Process")
        && target.Script(true, both).Contains("-Scope Process") && target.Script(true, both).Contains("-Scopes 'User.Read'"),
        "Connection checks do not sign in and connection requests are process scoped");

    var status = GitService.ParsePorcelain("## main...origin/main\0R  new name.ps1\0old name.ps1\0?? line\nbreak.ps1\0 M unchanged name.ps1\0");
    Assert(status.Branch == "main", "Git branch parsing");
    Assert(status.Entries.Count == 3, "Git NUL record parsing");
    Assert(status.Entries[0].Path == "new name.ps1" && status.Entries[0].OriginalPath == "old name.ps1", "Git rename destination order");
    Assert(status.Entries[1].Path == "line\nbreak.ps1", "Git filenames preserve newlines");
    Assert(status.Entries[2].Path == "unchanged name.ps1", "Git filenames preserve spaces");
    Assert(GitService.TryValidateGitHubUrl("https://github.com/CalCloudSolutions/calshell-studio", out var normalized, out _)
        && normalized == "https://github.com/CalCloudSolutions/calshell-studio.git", "GitHub URL normalization");
    foreach (var invalid in new[]
    {
        "https://user:synthetic-password@github.com/example/repo.git",
        "https://github.com.attacker.example/example/repo.git",
        "https://example.com/example/repo.git",
        "http://github.com/example/repo.git",
        "https://github.com/example/repo.git?token=synthetic",
        "https://github.com/example/repo.git#fragment",
        "https://github.com:444/example/repo.git",
        "--upload-pack=malicious",
        "https://github.com/example/repo.git\n"
    }) Assert(!GitService.TryValidateGitHubUrl(invalid, out _, out _), "Reject unsafe Git clone URL");

    var redacted = GitService.SanitizeText("https://user:synthetic-password@github.com/x/y ghp_abcdefghijklmnop sk-abcdefghijklmnop ?token=synthetic-value");
    Assert(!redacted.Contains("synthetic-password") && !redacted.Contains("ghp_") && !redacted.Contains("sk-")
        && !redacted.Contains("synthetic-value"), "Sensitive Git diagnostics redaction");
    Assert(OpenAiAssistant.ExtractSingleReplacement("Explanation.\n```powershell\nGet-Date\n```\n")?.Trim() == "Get-Date", "Single AI replacement block");
    Assert(OpenAiAssistant.ExtractSingleReplacement("```powershell\nGet-Date\n```\n```powershell\nGet-Item .\n```") is null,
        "Multiple AI blocks cannot be silently applied");
    Assert(OpenAiAssistant.ExtractSingleReplacement("```bash\nls\n```") is null, "Non-PowerShell blocks cannot be silently applied");
    Assert(OpenAiAssistant.ExtractSingleReplacement("Get-Date") is null, "Unstructured AI prose cannot become a replacement");
}

static async Task ScriptAssistChecksAsync()
{
    using var transport = new ScriptAssistTestTransport();
    using var assistant = new OpenAiAssistant(transport);
    var draft = new AiRequest("List the files in a folder", "synthetic-private-editor-text", "PowerShell 7", "synthetic-model",
        Action: AiAction.DraftScript);
    var response = await assistant.ExplainAsync(draft, "synthetic-api-key");
    Assert(response.ProposedReplacement?.Trim() == "Get-ChildItem", "A prompt-only request can return a script draft");
    using (var outer = JsonDocument.Parse(transport.RequestBody))
    using (var input = JsonDocument.Parse(outer.RootElement.GetProperty("input").GetString()!))
    {
        Assert(input.RootElement.GetProperty("selectedSource").ValueKind == JsonValueKind.Null,
            "A prompt-only draft never sends editor text");
        Assert(outer.RootElement.GetProperty("tools").GetArrayLength() == 0 &&
            !outer.RootElement.GetProperty("store").GetBoolean(), "Script Assist requests neither tools nor response storage");
    }

    var command = draft with { Action = AiAction.DraftCommand };
    Assert((await assistant.ExplainAsync(command, "synthetic-api-key")).ProposedReplacement == "Get-ChildItem",
        "A draft command is ready to copy without a trailing line break");
    transport.Answer = "```powershell\nGet-ChildItem\nGet-Date\n```";
    Assert((await assistant.ExplainAsync(command, "synthetic-api-key")).ProposedReplacement is null,
        "Multi-line output is not offered by the Copy command action");

    var replacement = draft with { Action = AiAction.ReplaceSelection, SelectedText = "Get-Item ." };
    Assert((await assistant.ExplainAsync(replacement, "synthetic-api-key")).ProposedReplacement is not null,
        "A valid selected-code replacement is available to review");
    transport.ResponseStatus = "incomplete";
    Assert((await assistant.ExplainAsync(replacement, "synthetic-api-key")).ProposedReplacement is null,
        "An incomplete result cannot be applied or copied as suggested code");
}

static async Task EngineChecksAsync(string executable)
{
    var legacy = Path.GetFileName(executable).Equals("powershell.exe", StringComparison.OrdinalIgnoreCase);
    var engine = new PowerShellEngine("smoke", legacy ? "Windows PowerShell 5.1" : "PowerShell 7", executable, "test", legacy);
    var folder = Path.Combine(Path.GetTempPath(), "CalShell smoke '$()[ ] Ω " + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(folder);
    try
    {
        if (OperatingSystem.IsWindows())
        {
            var repo = Directory.CreateDirectory(Path.Combine(folder, "repo")).FullName;
            var nested = Directory.CreateDirectory(Path.Combine(repo, "scripts")).FullName;
            var script = Path.Combine(nested, "local.ps1");
            File.WriteAllText(script, "Get-Date");
            if (WorkspacePolicy.IsPlainLocalFolder(folder))
                Assert(WorkspacePolicy.IsPlainLocalFolder(script, script: true), "Local script requires no Git trust");
            Directory.CreateDirectory(Path.Combine(repo, ".git"));
            Assert(!WorkspacePolicy.IsPlainLocalFolder(nested) && !WorkspacePolicy.IsPlainLocalFolder(script, script: true),
                "Git initialization protects nested scripts and subfolders");
            var tree = Directory.CreateDirectory(Path.Combine(folder, "worktree")).FullName;
            File.WriteAllText(Path.Combine(tree, ".git"), "gitdir: example");
            Assert(!WorkspacePolicy.IsPlainLocalFolder(tree), "Worktree marker requires trust");
            Assert(!WorkspacePolicy.IsPlainLocalFolder(@"\\example.invalid\folder"), "Network path requires trust");
        }
        if (!legacy)
        {
            using var worker = new PowerShellCompletion(engine);
            await worker.WarmUpAsync();
            const string input = "Get-ChildItem -";
            var completion = await worker.CompleteAsync(input, input.Length, folder);
            Assert(completion.Start == input.Length - 1 && completion.Length == 1 &&
                completion.Items.Any(item => item.Text == "-LiteralPath"), "PowerShell 7 completes parameters with the correct replacement range");

            const string commandPrefix = "Get-ChildI";
            var command = await worker.CompleteAsync(commandPrefix, commandPrefix.Length, folder);
            Assert(command.Items.Any(item => item.Text == "Get-ChildItem"), "PowerShell 7 completes cmdlet names");

            const string unsavedText = "Set-Content -LiteralPath 'completion-must-not-run.txt' -Value 'test'\nGet-ChildItem -Li";
            var fromEditor = await worker.CompleteAsync(unsavedText, unsavedText.Length, folder);
            Assert(fromEditor.Items.Any(item => item.Text == "-LiteralPath") && !File.Exists(Path.Combine(folder, "completion-must-not-run.txt")),
                "Completion uses the editor buffer without executing its commands");

            var otherFolder = Directory.CreateDirectory(Path.Combine(folder, "other")).FullName;
            await File.WriteAllTextAsync(Path.Combine(folder, "cal-completion-fixture.txt"), "");
            const string relativePath = "Get-Item -LiteralPath ./cal-completion-";
            var inWorkspace = await worker.CompleteAsync(relativePath, relativePath.Length, folder);
            var inOtherFolder = await worker.CompleteAsync(relativePath, relativePath.Length, otherFolder);
            Assert(inWorkspace.Items.Any(item => item.Label == "cal-completion-fixture.txt")
                && inOtherFolder.Items.All(item => item.Label != "cal-completion-fixture.txt"),
                "Reused completion resolves relative paths in the current workspace");

            using var canceled = new CancellationTokenSource();
            var stale = worker.CompleteAsync(input, input.Length, folder, canceled.Token);
            canceled.Cancel();
            try { await stale; }
            catch (OperationCanceledException) when (canceled.IsCancellationRequested) { }
            var afterCancellation = await worker.CompleteAsync(commandPrefix, commandPrefix.Length, folder);
            Assert(afterCancellation.Items.Any(item => item.Text == "Get-ChildItem"),
                "A stale completion request does not interfere with the next response");
        }

        await using var session = new PowerShellSession(engine);
        var output = new ConcurrentQueue<SessionOutput>();
        var prompts = new ConcurrentQueue<PromptRequest>();
        var promptErrors = new ConcurrentQueue<Exception>();
        session.OutputReceived += output.Enqueue;
        session.PromptRequested += prompt =>
        {
            prompts.Enqueue(prompt);
            _ = ReplyAsync(prompt);
        };
        async Task ReplyAsync(PromptRequest prompt)
        {
            try
            {
                await session.SendInputAsync(prompt.Id,
                    prompt.IsSecret ? "synthetic-secret" : "synthetic-answer-λ",
                    prompt.Message.Contains("Cancel smoke", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception error) { promptErrors.Enqueue(error); }
        }

        await session.StartAsync(folder).WaitAsync(TimeSpan.FromSeconds(60));
        if (OperatingSystem.IsWindows())
        {
            // Use local functions only. Never attempt real sign-in in a smoke test.
            var exchange = await RunAsync(session, output, """
                & {
                    function Connect-ExchangeOnline {
                        [CmdletBinding()] param([switch]$DisableWAM = $false)
                        "EXO:$DisableWAM"
                    }
                    Connect-ExchangeOnline
                    Connect-ExchangeOnline -DisableWAM:$false
                    function Connect-ExchangeOnline { [CmdletBinding()] param() 'OLD-EXO' }
                    Connect-ExchangeOnline
                }
                """);
            Assert(exchange.Result.Success && exchange.Text.Contains("EXO:True") &&
                exchange.Text.Contains("EXO:False") && exchange.Text.Contains("OLD-EXO"),
                "Embedded Exchange sign-in default, explicit override and older module compatibility");
        }
        var version = await RunAsync(session, output, "'ENGINE:' + $PSVersionTable.PSVersion.Major");
        Assert(version.Result.Success && version.Text.Contains(legacy ? "ENGINE:5" : "ENGINE:7"), "Requested engine actually executes");
        var location = await RunAsync(session, output, "'CWD:' + (Get-Location).Path");
        Assert(location.Result.Success && location.Text.Contains("CWD:" + folder), "Startup directory is literal and persists");

        Assert((await RunAsync(session, output, "$global:calShellSmokeState = 'persistent-λ'; 'STATE-SET'")).Result.Success, "Set persistent state");
        var persisted = await RunAsync(session, output, "'STATE:' + $global:calShellSmokeState");
        Assert(persisted.Text.Contains("STATE:persistent-λ"), "Selection state and Unicode persist");

        const string tenantValue = "example-λ'\t$ tenant\n$(throw 'must remain text')";
        var encodedTenant = Convert.ToBase64String(Encoding.UTF8.GetBytes(tenantValue));
        while (output.TryDequeue(out _)) { }
        var variableSet = await session.SetVariableAsync("$Tenant", tenantValue).WaitAsync(TimeSpan.FromSeconds(20));
        Assert(variableSet.Success && output.IsEmpty, "Setting a variable does not write its value to the console");
        var variables = await session.GetVariablesAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert(variables.Any(row => string.Equals(row.Name, "tenant", StringComparison.OrdinalIgnoreCase)
                && row.TextValue == tenantValue && !row.IsPreview)
            && variables.Any(row => row.Name == "calShellSmokeState" && row.TextValue == "persistent-λ"),
            "Listing variables reads literal editor and command values from the live session");
        Assert(output.IsEmpty && !variables.Any(row => row.Name is "PSVersionTable" or "ErrorActionPreference"),
            "Listing variables omits automatic defaults and keeps values out of the console");
        var variableFromCommand = await RunAsync(session, output, "[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($tenant))");
        Assert(variableFromCommand.Result.Success && variableFromCommand.Text.Contains(encodedTenant),
            "The selected engine preserves multiline and script-like variable values as literal text");
        var protectedChange = await session.SetVariableAsync("$Error", "not an error collection").WaitAsync(TimeSpan.FromSeconds(20));
        Assert(!protectedChange.Success && protectedChange.Error?.Contains("reserves this variable") == true,
            "The variable editor protects PowerShell automatic variables");

        await using (var other = new PowerShellSession(engine))
        {
            var otherOutput = new ConcurrentQueue<SessionOutput>();
            other.OutputReceived += otherOutput.Enqueue;
            await other.StartAsync(folder).WaitAsync(TimeSpan.FromSeconds(60));
            var isolated = await RunAsync(other, otherOutput,
                "if ((Get-Variable -Name calShellSmokeState -Scope Global -ErrorAction SilentlyContinue) -or (Get-Variable -Name tenant -Scope Global -ErrorAction SilentlyContinue)) { 'STATE-LEAKED' } else { 'ISOLATED' }");
            Assert(isolated.Text.Contains("ISOLATED") && !isolated.Text.Contains("STATE-LEAKED"), "Independent session state");

            var pidA = await RunAsync(session, output, "$PID");
            var pidB = await RunAsync(other, otherOutput, "$PID");
            Assert(int.TryParse(pidA.Text.Trim(), out var a) && int.TryParse(pidB.Text.Trim(), out var b) && a != b,
                "Two client sessions on the same engine use different processes");
            Assert((await other.SetVariableAsync("tenant", "client-b")).Success, "Set second client's tenant");
            var background = other.ExecuteAsync("'B-RUNNING'; Start-Sleep -Seconds 45; 'B-FINISHED'");
            await WaitUntilAsync(() => otherOutput.Any(entry => entry.Text.Contains("B-RUNNING")), TimeSpan.FromSeconds(10));
            var concurrent = await RunAsync(session, output, "[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($tenant))");
            Assert(other.IsBusy && concurrent.Result.Success && concurrent.Text.Contains(encodedTenant)
                && !concurrent.Text.Contains("B-RUNNING"), "Client A executes while B is running with independent variables and output");
            await other.StopAsync();
            Assert((await background.WaitAsync(TimeSpan.FromSeconds(10))).WasStopped
                && !otherOutput.Any(entry => entry.Text.Contains("B-FINISHED")), "Client B stops independently");
            Assert((await RunAsync(other, otherOutput, "$tenant")).Text.Trim() == "client-b"
                && (await RunAsync(session, output, "$PID")).Text == pidA.Text, "Stopping B preserves A and both sessions");
            // A background tab can be waiting on input when the user stops or closes it.
            // Reuse immediately to exercise the stop/dispose boundary.
            var waiting = new ConcurrentQueue<PromptRequest>();
            other.PromptRequested += waiting.Enqueue;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var pending = other.ExecuteAsync("Read-Host 'Background input'");
                await WaitUntilAsync(() => !waiting.IsEmpty, TimeSpan.FromSeconds(10));
                waiting.Clear();
                await other.StopAsync();
                var interrupted = await pending.WaitAsync(TimeSpan.FromSeconds(10));
                var after = await RunAsync(other, otherOutput, "$tenant");
                Assert(interrupted.WasStopped && after.Result.Success && after.Text.Trim() == "client-b",
                    "Stopping background input preserves client B for immediate reuse");
            }
            await CheckClientTargetsAsync(other, otherOutput);

            // Only module metadata is probed. The temporary module path belongs to this disposable worker.
            var moduleDir = Directory.CreateDirectory(Path.Combine(folder, "fake-modules")).FullName;
            foreach (var module in new[] { "Az.Accounts", "Microsoft.Graph.Authentication" })
            {
                var dir = Directory.CreateDirectory(Path.Combine(moduleDir, module)).FullName;
                await File.WriteAllTextAsync(Path.Combine(dir, module + ".psd1"), "@{ ModuleVersion = '1.0.0' }");
            }
            var probe = await RunAsync(other, otherOutput, "$env:PSModulePath = '" + moduleDir.Replace("'", "''") + "'");
            Assert(probe.Result.Success && await ClientConnection.DiscoverAsync(other) == (MicrosoftServices.Azure | MicrosoftServices.Graph),
                "Discover both providers in the selected engine without connecting");
        }

        var streams = await RunAsync(session, output,
            "Write-Output 'OUTPUT-MARK'; Write-Host 'HOST-MARK'; Write-Warning 'WARNING-MARK'; Write-Information 'INFO-MARK' -InformationAction Continue; Write-Error 'ERROR-MARK'; 'AFTER-ERROR'");
        Assert(!streams.Result.Success && !streams.Result.WasStopped, "Nonterminating errors are reported as errors");
        Assert(streams.Entries.Any(x => x.Stream == "Output" && x.Text.Contains("OUTPUT-MARK")), "Output stream");
        Assert(streams.Text.Contains("HOST-MARK"), "Write-Host output is visible");
        var colors = await RunAsync(session, output, "Write-Host 'SECTION' -ForegroundColor Cyan; Write-Host 'LEFT' -NoNewline -ForegroundColor Red; Write-Host 'RIGHT'");
        Assert(colors.Entries.Any(e => e.Stream == "Host:Cyan" && e.Text.Contains("SECTION")) &&
            colors.Entries.Any(e => e.Stream == "Host:Red" && e.Text == "LEFT"),
            "Write-Host preserves foreground colors and no-newline fragments");
        Assert(streams.Entries.Any(x => x.Stream == "Warning" && x.Text.Contains("WARNING-MARK")), "Warning stream");
        Assert(streams.Entries.Any(x => x.Stream == "Information" && x.Text.Contains("INFO-MARK")), "Information stream");
        Assert(streams.Entries.Any(x => x.Stream == "Error" && x.Text.Contains("ERROR-MARK")), "Error stream");
        Assert(streams.Text.Contains("AFTER-ERROR"), "Nonterminating errors do not abort later statements");

        var bulk = await RunAsync(session, output, "1..2000 | ForEach-Object { 'BULK-' + $_ }");
        Assert(bulk.Result.Success && bulk.Entries.Count(x => x.Stream == "Output" && x.Text.StartsWith("BULK-", StringComparison.Ordinal)) == 2000,
            "Drained output collections retain every streamed line");

        var scriptFile = Path.Combine(folder, "quoted ' script Ω.ps1");
        await File.WriteAllTextAsync(scriptFile,
            "$global:calShellSavedState = 'file-state'; 'ROOT:' + $PSScriptRoot; 'PATH:' + $PSCommandPath; 'FILE-λ'; 'TENANT:' + [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($tenant))",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        while (output.TryDequeue(out _)) { }
        var savedResult = await session.ExecuteAsync("throw 'unsaved text must not run in file mode'", scriptFile).WaitAsync(TimeSpan.FromSeconds(20));
        var savedText = string.Concat(output.Select(x => x.Text));
        Assert(savedResult.Success && savedText.Contains("ROOT:" + folder) && savedText.Contains("PATH:" + scriptFile)
            && savedText.Contains("FILE-λ"), "Saved script path, apostrophes, Unicode, and PSScriptRoot");
        Assert((await RunAsync(session, output, "'SAVED:' + $global:calShellSavedState")).Text.Contains("SAVED:file-state"), "Saved file retains ISE-style state");
        Assert(savedText.Contains("TENANT:" + encodedTenant), "Saved scripts can read a variable set in the session");
        var replacement = await session.SetVariableAsync("TENANT", "replacement").WaitAsync(TimeSpan.FromSeconds(20));
        Assert(replacement.Success && (await RunAsync(session, output, "$tenant")).Text.Contains("replacement"),
            "Variable names are case-insensitive when updating a value");
        var removal = await session.RemoveVariableAsync("$tenant").WaitAsync(TimeSpan.FromSeconds(20));
        var remaining = await RunAsync(session, output, "[bool](Get-Variable -Name tenant -Scope Global -ErrorAction SilentlyContinue)");
        Assert(removal.Success && remaining.Text.Trim() == "False", "Removing a variable clears it from the same session");
        var afterRemoval = await session.GetVariablesAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert(afterRemoval.Any(row => row.Name == "calShellSavedState" && row.TextValue == "file-state")
            && !afterRemoval.Any(row => string.Equals(row.Name, "tenant", StringComparison.OrdinalIgnoreCase)),
            "The list follows saved scripts and removals");

        var plain = await RunAsync(session, output, "$reply = Read-Host 'Plain smoke prompt'; 'ANSWER:' + $reply");
        Assert(plain.Result.Success && plain.Text.Contains("ANSWER:synthetic-answer-λ"), "Read-Host prompt response");
        Assert(prompts.Any(x => !x.IsSecret), "Plain input is labeled nonsecret");
        var secure = await RunAsync(session, output, "$secret = Read-Host 'Secure smoke prompt' -AsSecureString; 'SECRET-LENGTH:' + $secret.Length");
        Assert(secure.Result.Success && secure.Text.Contains("SECRET-LENGTH:16"), "Secure input becomes SecureString");
        Assert(prompts.Any(x => x.IsSecret) && !secure.Text.Contains("synthetic-secret"), "Secure input is labeled and never echoed");
        var cancelledPrompt = await RunAsync(session, output, "Read-Host 'Cancel smoke prompt'");
        Assert(cancelledPrompt.Result.WasStopped || !cancelledPrompt.Result.Success, "Cancelled prompt ends execution");
        Assert(promptErrors.IsEmpty, "Prompt bridge responses complete successfully");

        while (output.TryDequeue(out _)) { }
        var running = session.ExecuteAsync("'STARTED-LONG-COMMAND'; Start-Sleep -Seconds 30; 'MUST-NOT-APPEAR'");
        await WaitUntilAsync(() => output.Any(x => x.Text.Contains("STARTED-LONG-COMMAND")), TimeSpan.FromSeconds(10));
        Assert(session.IsBusy, "Busy state is visible");
        var blockedSecondRun = false;
        try { await session.ExecuteAsync("'OVERLAP'"); }
        catch (InvalidOperationException) { blockedSecondRun = true; }
        Assert(blockedSecondRun, "Overlapping execution is rejected");
        await session.StopAsync();
        var stopped = await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert(stopped.WasStopped && !output.Any(x => x.Text.Contains("MUST-NOT-APPEAR")), "Cooperative command stop");
        Assert((await RunAsync(session, output, "'AFTER-STOP:' + $global:calShellSmokeState")).Text.Contains("AFTER-STOP:persistent-λ"),
            "Cooperative stop keeps the session usable");

        using (var cancellation = new CancellationTokenSource())
        {
            var cancellable = session.ExecuteAsync("'CANCEL-READY'; Start-Sleep -Seconds 30; 'CANCEL-MISSED'",
                cancellationToken: cancellation.Token);
            await WaitUntilAsync(() => output.Any(entry => entry.Text.Contains("CANCEL-READY")), TimeSpan.FromSeconds(10));
            cancellation.Cancel();
            var cancelled = await cancellable.WaitAsync(TimeSpan.FromSeconds(10));
            Assert(cancelled.WasStopped && !output.Any(entry => entry.Text.Contains("CANCEL-MISSED")),
                "CancellationToken stops execution");
        }

        var rawConsole = await RunAsync(session, output, "$Host.UI.RawUI.ReadKey('NoEcho,IncludeKeyDown')");
        Assert(!rawConsole.Result.Success && rawConsole.Text.Contains("external PowerShell terminal"), "Unsupported raw terminal input fails clearly");
        Assert((await RunAsync(session, output, "'RECOVERED'")).Text.Contains("RECOVERED"), "Session remains usable after a failed command");
    }
    finally
    {
        // Only this harness's newly created synthetic fixture directory is removed.
        try { Directory.Delete(folder, recursive: true); }
        catch (IOException) { Console.Error.WriteLine("Could not remove synthetic smoke fixture: " + folder); }
        catch (UnauthorizedAccessException) { Console.Error.WriteLine("Could not remove synthetic smoke fixture: " + folder); }
    }
}

static async Task CheckClientTargetsAsync(PowerShellSession session, ConcurrentQueue<SessionOutput> output)
{
    // Bind to synthetic module names so a failed setup can never sign into a real account.
    var setup = await RunAsync(session, output, """
        New-Module -Name CalShellSyntheticAzure -ScriptBlock {
            function Disable-AzContextAutosave { param($Scope) if ($Scope -ne 'Process') { throw 'scope' } }
            function Connect-AzAccount {
                param($Tenant, $Subscription, $Scope, [switch]$SkipContextPopulation, [switch]$UseDeviceAuthentication)
                if ($Scope -ne 'Process') { throw 'scope' }
                if ($UseDeviceAuthentication) { $global:azureDevice++ }
                else { $global:azureWindow++ }
                if ($global:fixtureMode -eq 'AzureHandle' -and !$UseDeviceAuthentication) { throw 'A window handle must be configured.' }
                $script:context = @{Tenant=@{Id=$Tenant}; Subscription=@{Id=$Subscription}}
            }
            function Get-AzContext { $script:context }
        } | Import-Module -Global
        New-Module -Name CalShellSyntheticGraph -ScriptBlock {
            function Connect-MgGraph {
                param($TenantId, $ContextScope, $Scopes, [switch]$NoWelcome, [switch]$UseDeviceCode)
                if ($Scopes -ne 'User.Read' -or $ContextScope -ne 'Process') { throw 'scope' }
                if ($UseDeviceCode) {
                    $global:graphDevice++
                    'Use https://microsoft.com/devicelogin synthetic-challenge'
                    [pscustomobject]@{Account='private-fixture-account'}
                }
                elseif ($global:fixtureMode -eq 'GraphHandle') {
                    Write-Error 'InteractiveBrowserCredential authentication failed: A window handle must be configured.' -ErrorAction Stop
                }
                elseif ($global:fixtureMode -eq 'Denied') { throw 'Access denied' }
                $script:context = @{TenantId=$TenantId; ContextScope=$ContextScope}
            }
            function Get-MgContext { $script:context }
        } | Import-Module -Global
        """);
    Assert(setup.Result.Success, "Prepare offline Microsoft context fixtures");
    const MicrosoftServices both = MicrosoftServices.Azure | MicrosoftServices.Graph;
    async Task<bool> Check(ClientConnection target, bool connect = false, MicrosoftServices services = both)
    {
        var script = target.Script(connect, services).Replace(@"Az.Accounts\", @"CalShellSyntheticAzure\")
            .Replace(@"Microsoft.Graph.Authentication\", @"CalShellSyntheticGraph\");
        var result = await RunAsync(session, output, script);
        if (connect && result.Text.Contains("Microsoft Graph account picker"))
            Assert(result.Text.Contains("CalShell.Device: Use https://microsoft.com/devicelogin synthetic-challenge") && !result.Text.Contains("private-fixture-account"),
                "Graph device prompt reaches the host without account objects");
        return result.Result.Success;
    }
    var profile = new ClientConnection(Guid.NewGuid(), Guid.NewGuid());
    Assert(await Check(profile, true) && await Check(profile), "Process-scoped Azure and Graph contexts verified with synthetic providers");
    Assert(!await Check(profile with { Tenant = Guid.NewGuid(), Subscription = null })
        && !await Check(profile with { Subscription = Guid.NewGuid() })
        && !await Check(profile with { Tenant = Guid.NewGuid() }, services: MicrosoftServices.Azure)
        && !await Check(new ClientConnection(Guid.NewGuid()), services: MicrosoftServices.Graph), "Reject mismatched Graph tenant, Azure subscription and Azure tenant");
    async Task Mode(string mode)
    {
        var reset = await RunAsync(session, output, $"$global:fixtureMode='{mode}'; $global:graphDevice=0; $global:azureDevice=0; $global:azureWindow=0");
        Assert(reset.Result.Success, "Prepare " + mode + " sign-in fixture");
    }
    async Task<string> Attempts() => (await RunAsync(session, output, @"""$azureWindow/$azureDevice/$graphDevice""")).Text.Trim();
    await Mode("GraphHandle");
    Assert(await Check(profile, true) && await Check(profile) && await Attempts() == "1/0/1",
        "Missing Graph window retries only Graph and verifies both contexts");
    await Mode("AzureHandle");
    Assert(await Check(profile, true) && await Check(profile) && await Attempts() == "1/1/0",
        "Azure window fallback keeps the subscription and tenant pinned");
    await Mode("Denied");
    Assert(!await Check(profile, true) && await Attempts() == "1/0/0",
        "No device fallback for permission or policy errors");
    await Mode("Normal");
    var flexible = new ClientConnection(profile.Tenant);
    Assert(await Check(flexible, true) && await Check(flexible)
        && await Check(profile, true) && await Check(flexible)
        && !await Check(new ClientConnection(Guid.NewGuid()), services: MicrosoftServices.Azure),
        "Unpinned sessions accept subscription changes only within the target tenant");
}

static async Task<(ExecutionResult Result, string Text, SessionOutput[] Entries)> RunAsync(
    PowerShellSession session, ConcurrentQueue<SessionOutput> output, string script)
{
    while (output.TryDequeue(out _)) { }
    var result = await session.ExecuteAsync(script).WaitAsync(TimeSpan.FromSeconds(20));
    var entries = output.ToArray();
    return (result, string.Concat(entries.Select(x => x.Text)), entries);
}

static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout)
{
    var deadline = DateTime.UtcNow + timeout;
    while (!predicate())
    {
        if (DateTime.UtcNow >= deadline) throw new TimeoutException("The engine did not stream the start marker in time.");
        await Task.Delay(50);
    }
}

static void Assert(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException("Assertion failed: " + name);
    Console.WriteLine("PASS: " + name);
}

sealed class ScriptAssistTestTransport : HttpMessageHandler
{
    public string RequestBody { get; private set; } = "";
    public string Answer { get; set; } = "```powershell\nGet-ChildItem\n```";
    public string ResponseStatus { get; set; } = "completed";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
        var body = JsonSerializer.Serialize(new
        {
            status = ResponseStatus,
            output = new[] { new { type = "message", content = new[] { new { type = "output_text", text = Answer } } } }
        });
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) };
    }
}
