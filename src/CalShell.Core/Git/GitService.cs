using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace CalShell.Core.Git;

/// <summary>
/// Narrow Git operations for a workspace explicitly trusted by the caller. This is not a sandbox.
/// Git is discovered only in standard Program Files installs, never through a workspace or PATH.
/// Network operations initially support the origin remote on HTTPS github.com only.
/// </summary>
public sealed class GitService
{
    private const int MaximumOutputCharacters = 4 * 1024 * 1024;
    public string? ExecutablePath { get; } = DiscoverExecutable();
    public bool IsAvailable => ExecutablePath is not null;

    public async Task<GitRepositoryStatus> GetStatusAsync(string workspace, CancellationToken cancellationToken = default)
    {
        var rootResult = await RunAsync(workspace, ["rev-parse", "--show-toplevel"], cancellationToken).ConfigureAwait(false);
        if (!rootResult.Success) return new(false, null, null, null, [], rootResult.Error);
        var root = rootResult.Output.Trim();
        var status = await RunWithFiltersDisabledAsync(root, ["status", "--porcelain=v1", "-z", "--branch", "--untracked-files=all", "--ignore-submodules=all"], cancellationToken).ConfigureAwait(false);
        if (!status.Success) return new(false, root, null, null, [], status.Error);
        var parsed = ParsePorcelain(status.Output);
        var remote = await RunAsync(root, ["remote", "get-url", "origin"], cancellationToken).ConfigureAwait(false);
        return new(true, root, parsed.Branch, remote.Success ? SanitizeText(remote.Output.Trim()) : null, parsed.Entries, string.Empty);
    }

    public async Task<GitCommandResult> DiffAsync(string workspace, string path, bool staged = false, CancellationToken cancellationToken = default)
    {
        var repository = await GetRootAsync(workspace, cancellationToken).ConfigureAwait(false);
        if (!repository.Success) return repository;
        var root = repository.Output.Trim();
        if (!TryRelativePath(root, path, out var relative, out var error)) return GitCommandResult.Failure(error);
        var args = new List<string> { "diff", "--no-ext-diff", "--no-textconv", "--ignore-submodules=all", "--no-color" };
        if (staged) args.Add("--cached");
        args.AddRange(["--", relative!]);
        return await RunWithFiltersDisabledAsync(root, args, cancellationToken).ConfigureAwait(false);
    }

    public async Task<GitCommandResult> StageAsync(string workspace, IReadOnlyCollection<string> paths, CancellationToken cancellationToken = default)
    {
        if (paths is null || paths.Count == 0) return GitCommandResult.Failure("Select the specific changed files to stage first.");
        if (paths.Count > 1000) return GitCommandResult.Failure("Stage fewer than 1,001 explicitly selected files at a time.");
        var repository = await GetRootAsync(workspace, cancellationToken).ConfigureAwait(false);
        if (!repository.Success) return repository;
        var root = repository.Output.Trim();
        var args = new List<string> { "add", "--" };
        foreach (var path in paths)
        {
            if (!TryRelativePath(root, path, out var relative, out var error)) return GitCommandResult.Failure(error);
            if (Directory.Exists(Path.Combine(root, relative!)))
                return GitCommandResult.Failure("Select individual changed files to stage. This action does not recursively stage folders.");
            args.Add(relative!);
        }
        var attributes = await RunAsync(root, ["check-attr", "-z", "filter", "--", .. args.Skip(2)], cancellationToken).ConfigureAwait(false);
        if (!attributes.Success) return attributes;
        var fields = attributes.Output.Split('\0');
        for (var index = 2; index < fields.Length; index += 3)
            if (fields[index] is not ("unspecified" or "unset" or ""))
                return GitCommandResult.Failure("A selected file uses Git LFS or a custom content filter. Stage and commit that file in your normal Git client; CalShell will not run filters or stage their unfiltered content.");
        return await RunWithFiltersDisabledAsync(root, args, cancellationToken).ConfigureAwait(false);
    }

    public async Task<GitCommandResult> CommitAsync(string workspace, string message, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(message) || message.Length > 8000)
            return GitCommandResult.Failure("Enter a commit message between 1 and 8,000 characters. Only already staged changes will be committed.");
        var repository = await GetRootAsync(workspace, cancellationToken).ConfigureAwait(false);
        if (!repository.Success) return repository;
        var signing = await RunAsync(repository.Output.Trim(), ["config", "--bool", "--get", "commit.gpgSign"],
            cancellationToken, inspectOriginalSigning: true).ConfigureAwait(false);
        if (!signing.Success && signing.ExitCode != 1) return signing;
        if (signing.Output.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
            return GitCommandResult.Failure("Git commit signing is enabled for this repository or user. CalShell will not override that setting or launch a signing helper. Commit the staged changes using your existing Git client.");
        return await RunWithFiltersDisabledAsync(repository.Output.Trim(), ["commit", "--no-verify", "--no-gpg-sign", "-F", "-"], cancellationToken, standardInput: message).ConfigureAwait(false);
    }

    public Task<GitCommandResult> FetchAsync(string workspace, CancellationToken cancellationToken = default)
        => NetworkOperationAsync(workspace, "fetch", cancellationToken);

    public Task<GitCommandResult> PullAsync(string workspace, CancellationToken cancellationToken = default)
        => NetworkOperationAsync(workspace, "pull", cancellationToken);

    public Task<GitCommandResult> PushAsync(string workspace, CancellationToken cancellationToken = default)
        => NetworkOperationAsync(workspace, "push", cancellationToken);

    public async Task<GitCommandResult> CloneAsync(string httpsGitHubUrl, string destination, CancellationToken cancellationToken = default)
    {
        if (!TryValidateGitHubUrl(httpsGitHubUrl, out var normalized, out var error)) return GitCommandResult.Failure(error);
        string fullPath;
        string parent;
        try
        {
            fullPath = Path.GetFullPath(destination);
            parent = Path.GetDirectoryName(fullPath) ?? string.Empty;
            if (Directory.Exists(fullPath) || File.Exists(fullPath))
                return GitCommandResult.Failure("Choose a new destination folder that does not already exist.");
            if (!Directory.Exists(parent)) return GitCommandResult.Failure("Choose a destination whose parent folder already exists.");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return GitCommandResult.Failure("The clone destination is not a valid local folder path.");
        }
        var clone = await RunWithFiltersDisabledAsync(parent,
            ["clone", "--no-recurse-submodules", "--origin", "origin", "--", normalized!, fullPath],
            cancellationToken, network: true).ConfigureAwait(false);
        return clone.Success ? await WarnAboutFilteredFilesAsync(fullPath, clone, cancellationToken).ConfigureAwait(false) : clone;
    }

    private async Task<GitCommandResult> NetworkOperationAsync(string workspace, string operation, CancellationToken cancellationToken)
    {
        var repository = await GetRootAsync(workspace, cancellationToken).ConfigureAwait(false);
        if (!repository.Success) return repository;
        var root = repository.Output.Trim();
        // get-url expands insteadOf/pushInsteadOf; validate every URL that Git would actually use.
        var remoteArgs = operation == "push"
            ? new[] { "remote", "get-url", "--push", "--all", "origin" }
            : new[] { "remote", "get-url", "--all", "origin" };
        var remote = await RunAsync(root, remoteArgs, cancellationToken).ConfigureAwait(false);
        if (!remote.Success) return GitCommandResult.Failure("This workspace has no usable origin remote. Open or clone a GitHub repository first.");
        var urls = remote.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (urls.Length != 1) return GitCommandResult.Failure("The initial Git integration requires exactly one origin URL. Multiple remotes or push destinations need external review.");
        if (!TryValidateGitHubUrl(urls[0], out _, out var error)) return GitCommandResult.Failure(error);

        if (operation == "fetch")
            return await RunAsync(root, ["fetch", "--prune", "--no-recurse-submodules", "origin"], cancellationToken, network: true).ConfigureAwait(false);

        var branchResult = await RunAsync(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken).ConfigureAwait(false);
        if (!branchResult.Success) return GitCommandResult.Failure("Check out a named local branch before pulling or pushing. Detached HEAD is not supported by these buttons.");
        var branch = branchResult.Output.Trim();
        var branchCheck = await RunAsync(root, ["check-ref-format", "--branch", branch], cancellationToken).ConfigureAwait(false);
        if (!branchCheck.Success) return GitCommandResult.Failure("The current branch name cannot be used for this Git operation.");
        if (operation == "pull")
        {
            var pull = await RunWithFiltersDisabledAsync(root,
                ["pull", "--ff-only", "--no-rebase", "--no-recurse-submodules", "origin", branch], cancellationToken, network: true).ConfigureAwait(false);
            return pull.Success ? await WarnAboutFilteredFilesAsync(root, pull, cancellationToken).ConfigureAwait(false) : pull;
        }
        // Explicit refspec avoids configured push refspecs, mirror mode and accidental multi-branch pushes.
        return await RunAsync(root,
            ["push", "--no-verify", "--set-upstream", "--recurse-submodules=no", "origin", $"HEAD:refs/heads/{branch}"], cancellationToken, network: true).ConfigureAwait(false);
    }

    private Task<GitCommandResult> GetRootAsync(string workspace, CancellationToken cancellationToken)
        => RunAsync(workspace, ["rev-parse", "--show-toplevel"], cancellationToken);

    private async Task<GitCommandResult> WarnAboutFilteredFilesAsync(string root, GitCommandResult result, CancellationToken cancellationToken)
    {
        var files = await RunAsync(root, ["ls-files", "--cached", "-z"], cancellationToken).ConfigureAwait(false);
        if (!files.Success)
            return result with { Output = result.Output.TrimEnd() + "\nWARNING: The operation completed, but Git filter attributes could not be checked. Inspect the working files in your normal Git client before running scripts.\n" };
        var attributes = await RunAsync(root, ["check-attr", "-z", "--stdin", "filter"], cancellationToken, standardInput: files.Output).ConfigureAwait(false);
        if (!attributes.Success)
            return result with { Output = result.Output.TrimEnd() + "\nWARNING: The operation completed, but Git filter attributes could not be checked. Inspect the working files in your normal Git client before running scripts.\n" };
        var fields = attributes.Output.Split('\0');
        var filtered = 0;
        for (var index = 2; index < fields.Length; index += 3)
            if (fields[index] is not ("unspecified" or "unset" or "")) filtered++;
        return filtered == 0 ? result : result with
        {
            Output = result.Output.TrimEnd() + $"\nWARNING: {filtered} tracked file(s) declare Git LFS or custom content filters. CalShell does not run those filters, so working files may contain stored representations such as LFS pointers. Restore and review those files in your existing Git client before using them.\n"
        };
    }

    private async Task<GitCommandResult> RunWithFiltersDisabledAsync(string workspace, IReadOnlyList<string> args,
        CancellationToken cancellationToken, bool network = false, string? standardInput = null)
    {
        var filters = await RunAsync(workspace,
            ["config", "--null", "--name-only", "--get-regexp", @"^filter\..*\.(clean|process|smudge|required)$"], cancellationToken).ConfigureAwait(false);
        if (!filters.Success && filters.ExitCode != 1) return filters;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in filters.Output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var match = Regex.Match(key, @"\A(filter\.[^\r\n\0]+)\.(?:clean|process|smudge|required)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            if (!match.Success) return GitCommandResult.Failure("This repository has an unsupported Git filter configuration. Review it outside CalShell Studio.");
            names.Add(match.Groups[1].Value);
        }
        if (names.Count > 128) return GitCommandResult.Failure("This repository has too many custom Git filters for the initial integration.");
        var overrides = new List<string>();
        foreach (var name in names)
        {
            overrides.AddRange(["-c", name + ".clean=", "-c", name + ".smudge=", "-c", name + ".process=", "-c", name + ".required=false"]);
        }
        return await RunAsync(workspace, args, cancellationToken, network: network, standardInput: standardInput, extraGlobalArguments: overrides).ConfigureAwait(false);
    }

    private async Task<GitCommandResult> RunAsync(string workspace, IReadOnlyList<string> arguments,
        CancellationToken cancellationToken, bool network = false, string? standardInput = null,
        IReadOnlyList<string>? extraGlobalArguments = null, bool inspectOriginalSigning = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ExecutablePath is null)
            return GitCommandResult.Failure("Git for Windows was not found in Program Files. Install Git for Windows with Git Credential Manager, then reopen CalShell Studio.");
        string directory;
        try
        {
            directory = Path.GetFullPath(workspace);
            if (!Directory.Exists(directory)) return GitCommandResult.Failure("The workspace folder no longer exists.");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return GitCommandResult.Failure("Select a valid local workspace folder first.");
        }

        DirectoryInfo? hooksDirectory = null;
        try
        {
            hooksDirectory = Directory.CreateTempSubdirectory("calshell-no-hooks-");
            var start = new ProcessStartInfo(ExecutablePath)
            {
                WorkingDirectory = directory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                StandardInputEncoding = new UTF8Encoding(false)
            };
            foreach (var key in start.Environment.Keys.Where(key => key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray())
                start.Environment.Remove(key);
            // Restrict executable lookup for Git's subprocesses; never inherit a workspace entry on PATH.
            var gitRoot = Path.GetDirectoryName(Path.GetDirectoryName(ExecutablePath))!;
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            start.Environment["PATH"] = string.Join(Path.PathSeparator, new[]
            {
                Path.Combine(gitRoot, "cmd"), Path.Combine(gitRoot, "mingw64", "bin"),
                Path.Combine(gitRoot, "usr", "bin"), Environment.SystemDirectory, windows,
                Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0")
            });
            start.Environment["GIT_TERMINAL_PROMPT"] = "0";
            start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
            // A signing-policy read must see system/user/local settings; it never launches a signing helper.
            if (!inspectOriginalSigning) start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
            start.Environment["GIT_ATTR_NOSYSTEM"] = "1";
            start.Environment["GIT_LFS_SKIP_SMUDGE"] = "1";
            start.ArgumentList.Add("--no-pager");
            start.ArgumentList.Add("--literal-pathspecs");
            var config = new[]
            {
                "core.fsmonitor=false", $"core.hooksPath={hooksDirectory.FullName}",
                "core.untrackedCache=false", "diff.external=", "diff.trustExitCode=false",
                "diff.ignoreSubmodules=all", "submodule.recurse=false", "fetch.recurseSubmodules=false",
                "push.recurseSubmodules=no", "remote.origin.mirror=false", "push.followTags=false",
                "maintenance.auto=false", "gc.auto=0", "fetch.writeCommitGraph=false",
                "commit.gpgSign=false", "tag.gpgSign=false", "protocol.allow=never",
                "protocol.https.allow=always", "http.sslVerify=true", "http.followRedirects=false",
                "http.extraHeader=", "credential.helper=", "credential.helper=manager", "color.ui=false"
            };
            foreach (var value in config)
            {
                if (inspectOriginalSigning && value.StartsWith("commit.gpgSign=", StringComparison.OrdinalIgnoreCase)) continue;
                start.ArgumentList.Add("-c"); start.ArgumentList.Add(value);
            }
            if (extraGlobalArguments is not null)
                foreach (var value in extraGlobalArguments) start.ArgumentList.Add(value);
            foreach (var argument in arguments) start.ArgumentList.Add(argument);

            using var process = new Process { StartInfo = start };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(network ? TimeSpan.FromMinutes(3) : TimeSpan.FromSeconds(45));
            process.Start();
            var outputTask = ReadBoundedAsync(process.StandardOutput, timeout.Token);
            var errorTask = ReadBoundedAsync(process.StandardError, timeout.Token);
            try
            {
                if (standardInput is not null)
                    await process.StandardInput.WriteAsync(standardInput.AsMemory(), timeout.Token).ConfigureAwait(false);
                process.StandardInput.Close();
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                var output = await outputTask.ConfigureAwait(false);
                var error = await errorTask.ConfigureAwait(false);
                if (output.Truncated || error.Truncated)
                    return new(false, process.ExitCode, output.Text,
                        "Git output exceeded the display limit. The command may have completed; refresh status and review the repository before retrying a change.");
                return new(process.ExitCode == 0, process.ExitCode, output.Text,
                    process.ExitCode == 0 ? SanitizeText(error.Text.Trim()) : FriendlyGitError(error.Text, process.ExitCode));
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
                try { await Task.WhenAll(outputTask, errorTask).ConfigureAwait(false); }
                catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException) { }
                cancellationToken.ThrowIfCancellationRequested();
                return GitCommandResult.Failure("Git timed out. The command was stopped; refresh status before retrying. Complete any required Git Credential Manager browser sign-in.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            return GitCommandResult.Failure("Git could not complete this operation. Check the installation and workspace permissions. " + SanitizeText(ex.Message));
        }
        finally
        {
            try { hooksDirectory?.Delete(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public static (string? Branch, IReadOnlyList<GitStatusEntry> Entries) ParsePorcelain(string output)
    {
        var entries = new List<GitStatusEntry>();
        string? branch = null;
        var records = output.Split('\0');
        for (var index = 0; index < records.Length; index++)
        {
            var record = records[index];
            if (record.StartsWith("## ", StringComparison.Ordinal))
            {
                branch = record[3..];
                var tracking = branch.IndexOf("...", StringComparison.Ordinal);
                if (tracking >= 0) branch = branch[..tracking];
                continue;
            }
            if (record.Length < 4 || record[2] != ' ') continue;
            var original = (record[0] is 'R' or 'C' || record[1] is 'R' or 'C') && index + 1 < records.Length
                ? records[++index] : null;
            entries.Add(new(record[3..], original, record[0], record[1]));
        }
        return (branch, entries);
    }

    public static bool TryValidateGitHubUrl(string? value, out string? normalized, out string error)
    {
        normalized = null;
        error = "Use an HTTPS github.com repository URL such as https://github.com/owner/repository.git. SSH, custom hosts, embedded credentials and URL parameters are not supported in this first release.";
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl) || value != value.Trim()
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            || uri.Port != 443 || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            return false;
        var path = uri.AbsolutePath.Trim('/');
        if (!Regex.IsMatch(path, @"\A[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?/[A-Za-z0-9_.-]+\z", RegexOptions.CultureInvariant))
            return false;
        var repository = path[(path.IndexOf('/') + 1)..];
        if (repository is "." or ".." or ".git") return false;
        normalized = "https://github.com/" + path + (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? string.Empty : ".git");
        error = string.Empty;
        return true;
    }

    public static string SanitizeText(string value)
    {
        var sanitized = Regex.Replace(value, @"(?i)(https?://)[^\s/@]+@", "$1[REDACTED]@", RegexOptions.CultureInvariant);
        sanitized = Regex.Replace(sanitized, @"(?i)\b(?:github_pat_[A-Za-z0-9_]+|gh[pousr]_[A-Za-z0-9]+|sk-[A-Za-z0-9_-]{12,})\b", "[REDACTED]", RegexOptions.CultureInvariant);
        return Regex.Replace(sanitized, @"(?i)([?&](?:access_token|token|key|api_key)=)[^&\s]+", "$1[REDACTED]", RegexOptions.CultureInvariant);
    }

    private static string FriendlyGitError(string text, int exitCode)
    {
        var safe = SanitizeText(text.Trim());
        if (safe.Length == 0) safe = $"Git exited with code {exitCode}.";
        if (safe.Contains("could not read Username", StringComparison.OrdinalIgnoreCase)
            || safe.Contains("Authentication failed", StringComparison.OrdinalIgnoreCase))
            safe += "\nSign in through Git Credential Manager using your browser and confirm access to this repository. Do not put tokens in the remote URL.";
        if (safe.Contains("Author identity unknown", StringComparison.OrdinalIgnoreCase))
            safe += "\nSet your Git author name and email using Git for Windows, then retry the commit.";
        if (safe.Contains("Not possible to fast-forward", StringComparison.OrdinalIgnoreCase))
            safe += "\nThe branches have diverged. Review and resolve the history in a full Git client; CalShell will not merge, rebase or force-push automatically.";
        return safe;
    }

    private static bool TryRelativePath(string root, string path, out string? relative, out string error)
    {
        relative = null;
        error = "Select a file inside the current repository. Paths outside the repository and .git metadata are not allowed.";
        try
        {
            if (string.IsNullOrWhiteSpace(path) || path.IndexOf('\0') >= 0) return false;
            var full = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(root, path));
            var relativePath = Path.GetRelativePath(root, full);
            if (relativePath == "." || relativePath == ".." || Path.IsPathRooted(relativePath)
                || relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || relativePath.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar])
                    .Any(segment => segment.Equals(".git", StringComparison.OrdinalIgnoreCase))) return false;
            relative = relativePath;
            error = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return false; }
    }

    private static string? DiscoverExecutable()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetEnvironmentVariable("ProgramW6432")
        };
        foreach (var root in roots.Where(root => !string.IsNullOrWhiteSpace(root)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var path = Path.Combine(root!, "Git", "cmd", "git.exe");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    private static async Task<(string Text, bool Truncated)> ReadBoundedAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var text = new StringBuilder();
        var buffer = new char[8192];
        var truncated = false;
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            var remaining = MaximumOutputCharacters - text.Length;
            if (remaining > 0) text.Append(buffer, 0, Math.Min(remaining, read));
            if (read > remaining) truncated = true;
        }
        return (text.ToString(), truncated);
    }
}
