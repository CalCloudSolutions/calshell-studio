namespace CalShell.Core.PowerShell;

public sealed record PowerShellEngine(string Id, string Name, string ExecutablePath, string Version, bool IsLegacy);

public sealed record SessionOutput(string Stream, string Text);

public sealed record PromptRequest(string Id, string Message, bool IsSecret);

public sealed record ExecutionResult(bool Success, bool WasStopped, string? Error)
{
    internal IReadOnlyList<SessionVariable>? Variables { get; init; }
}

public sealed record SessionVariable(string Name, string? TextValue, bool IsPreview)
{
    public string DisplayName => "$" + Name;
    public string Preview
    {
        get
        {
            if (TextValue is null) return "PowerShell value";
            if (TextValue.Length == 0) return "Empty text";
            var firstLine = TextValue.Split(['\r', '\n'], 2, StringSplitOptions.None)[0];
            return IsPreview || firstLine.Length != TextValue.Length ? firstLine + "…" : firstLine;
        }
    }
}
