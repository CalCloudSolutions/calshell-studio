namespace CalShell.Core.AI;

public sealed record AiRequest(
    string Prompt,
    string SelectedText,
    string Engine,
    string Model,
    int MaxOutputTokens = 2000);

public sealed record AiResponse(string Text, string? ProposedReplacement);

public interface ICodeAssistant
{
    Task<AiResponse> ExplainAsync(AiRequest request, string apiKey, CancellationToken cancellationToken = default);
}

public sealed class AiServiceException : Exception
{
    public AiServiceException(string message) : base(message) { }
}
