namespace CalShell.Core.PowerShell;

public sealed record PowerShellEngine(string Id, string Name, string ExecutablePath, string Version, bool IsLegacy);

public sealed record SessionOutput(string Stream, string Text);

public sealed record PromptRequest(string Id, string Message, bool IsSecret);

public sealed record ExecutionResult(bool Success, bool WasStopped, string? Error);
