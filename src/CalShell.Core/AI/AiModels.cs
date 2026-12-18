namespace CalShell.Core.AI;

public enum AiAction
{
    ExplainSelection,
    ReviewSelection,
    ReplaceSelection,
    DraftScript,
    DraftCommand
}

public sealed record AiRequest(
    string Prompt,
    string SelectedText,
    string Engine,
    string Model,
    int MaxOutputTokens = 2000,
    AiAction Action = AiAction.ExplainSelection)
{
    public bool RequiresSelection => Action is AiAction.ExplainSelection or AiAction.ReviewSelection or AiAction.ReplaceSelection;
    public bool ProducesCode => Action is AiAction.ReplaceSelection or AiAction.DraftScript or AiAction.DraftCommand;
}

public sealed record AiResponse(string Text, string? ProposedReplacement);

public interface ICodeAssistant
{
    Task<AiResponse> ExplainAsync(AiRequest request, string apiKey, CancellationToken cancellationToken = default);
}

public sealed class AiServiceException : Exception
{
    public AiServiceException(string message) : base(message) { }
}
