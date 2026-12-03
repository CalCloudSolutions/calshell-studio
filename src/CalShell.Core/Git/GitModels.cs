namespace CalShell.Core.Git;

public sealed record GitCommandResult(bool Success, int ExitCode, string Output, string Error)
{
    public static GitCommandResult Failure(string error, int exitCode = -1) => new(false, exitCode, string.Empty, error);
}

public sealed record GitStatusEntry(string Path, string? OriginalPath, char IndexStatus, char WorkTreeStatus)
{
    public bool IsStaged => IndexStatus is not (' ' or '?' or '!');
    public bool IsUntracked => IndexStatus == '?' && WorkTreeStatus == '?';
    public bool IsConflict => IndexStatus == 'U' || WorkTreeStatus == 'U'
        || (IndexStatus == 'A' && WorkTreeStatus == 'A')
        || (IndexStatus == 'D' && WorkTreeStatus == 'D');
    public string DisplayStatus => $"{IndexStatus}{WorkTreeStatus}";
}

public sealed record GitRepositoryStatus(
    bool Success,
    string? RepositoryRoot,
    string? Branch,
    string? RemoteUrl,
    IReadOnlyList<GitStatusEntry> Entries,
    string Error);
