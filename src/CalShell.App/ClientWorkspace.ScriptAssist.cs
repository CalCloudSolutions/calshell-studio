using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using CalShell.App.Models;
using CalShell.Core.AI;

namespace CalShell.App;

public partial class ClientWorkspace
{
    private void OpenAiSetupLink(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { ShowInfo($"Open {e.Uri.AbsoluteUri} in your browser."); }
    }

    private sealed record AiSelection(ScriptDocument Document, int Start, int Length, string DocumentText);
    private sealed record AiPreview(AiRequest Request, AiSelection? Selection);

    private AiPreview? _aiPreview;
    private string? _suggestedCode;

    private AiAction SelectedAiAction => (AiActionBox.SelectedItem as ComboBoxItem)?.Tag is AiAction action
        ? action : AiAction.ExplainSelection;

    private void AiInputs_Changed(object sender, RoutedEventArgs e)
    {
        if (AiScopeText is null) return;
        if (_aiPreview is not null) ClearAiPreview();
        else UpdateAiHint();
    }

    private void UpdateAiHint() => AiScopeText.Text = SelectedAiAction is AiAction.DraftScript or AiAction.DraftCommand
        ? "Describe what you want to create. The request includes only your instruction and the target engine and model."
        : "Select PowerShell code in the editor to include it in the request.";

    private void PrepareAi_Click(object sender, RoutedEventArgs e)
    {
        if (_aiCancellation is not null) { ShowInfo("Wait for or cancel the current request before previewing another one."); return; }
        if (SelectedEngine is not { } engine) { ShowInfo("Select a target PowerShell engine first."); return; }
        var model = AiModelBox.Text.Trim();
        if (model.Length == 0) { ShowInfo("Enter an API model ID available to your OpenAI project."); return; }
        var action = SelectedAiAction;
        var instruction = AiPromptBox.Text.Trim();
        var request = new AiRequest(instruction, "", engine.Name, model, Action: action);
        AiSelection? selection = null;
        var sourceLabel = "Editor code: None";
        if (request.RequiresSelection)
        {
            var document = CurrentDocument;
            if (document is null || document.Editor.SelectionLength == 0)
            {
                ShowInfo("Select the PowerShell code you want to include in the request.");
                return;
            }
            if (document.Editor.SelectionLength > 60_000) { ShowInfo("Select at most 60,000 characters for one request."); return; }
            if (instruction.Length == 0) instruction = "Focus on correctness, compatibility, and practical PowerShell behavior.";
            selection = new(document, document.Editor.SelectionStart, document.Editor.SelectionLength, document.Editor.Text);
            request = request with { Prompt = instruction, SelectedText = document.Editor.SelectedText };
            sourceLabel = $"Editor code: {document.DisplayName}, {selection.Length:N0} selected characters";
        }
        if (instruction.Length is < 1 or > 8000)
        {
            ShowInfo("Enter an instruction between 1 and 8,000 characters.");
            return;
        }

        _aiPreview = new(request, selection);
        _suggestedCode = null;
        AiResponseBox.Clear();
        AiReplacementBox.Clear();
        var actionLabel = ((ComboBoxItem)AiActionBox.SelectedItem).Content;
        AiContextBox.Text = $"Action: {actionLabel}\nEngine: {engine.Name}\nModel: {model}\n\nInstruction\n{instruction}";
        if (selection is not null) AiContextBox.Text += "\n\nSelected code\n" + request.SelectedText;
        AiContextBox.Visibility = Visibility.Visible;
        AiScopeText.Text = sourceLabel;
        AiStatusText.Text = "Review the request before sending.";
        RefreshAiActions();
    }

    private async void SendAi_Click(object sender, RoutedEventArgs e)
    {
        if (_aiPreview is not { } preview || _aiCancellation is not null) return;
        var key = ApiKeyBox.Password.Trim();
        if (key.Length == 0) { ShowInfo("Enter your OpenAI API key."); return; }
        _settings.AiModel = preview.Request.Model;
        TrySaveSettings();
        using var cancellation = new CancellationTokenSource();
        _aiCancellation = cancellation;
        _suggestedCode = null;
        AiResponseBox.Clear();
        AiReplacementBox.Clear();
        AiStatusText.Text = "Sending the previewed request to OpenAI…";
        RefreshAiActions();
        try
        {
            var response = await _assistant.ExplainAsync(preview.Request, key, cancellation.Token);
            if (!ReferenceEquals(_aiPreview, preview) || _closingApproved) return;
            cancellation.Token.ThrowIfCancellationRequested();
            AiResponseBox.Text = response.Text;
            _suggestedCode = response.ProposedReplacement;
            AiReplacementBox.Text = _suggestedCode ?? "";
            AiStatusText.Text = preview.Request.ProducesCode && _suggestedCode is null
                ? "The response did not include complete code for this action."
                : "Review the response before using it.";
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_aiPreview, preview)) AiStatusText.Text = "Request canceled.";
        }
        catch (AiServiceException ex)
        {
            if (ReferenceEquals(_aiPreview, preview)) AiStatusText.Text = ex.Message;
        }
        finally
        {
            _aiCancellation = null;
            RefreshAiActions();
        }
    }

    private bool CanApplyAiReplacement() =>
        _aiPreview is { Request.Action: AiAction.ReplaceSelection, Selection: { } selection } &&
        _suggestedCode is not null && !selection.Document.Editor.IsReadOnly &&
        _documents.ContainsValue(selection.Document) &&
        selection.Document.Editor.Document.TextLength == selection.DocumentText.Length &&
        string.Equals(selection.Document.Editor.Text, selection.DocumentText, StringComparison.Ordinal);

    private void RefreshAiActions()
    {
        var action = _aiPreview?.Request.Action;
        SendAiButton.IsEnabled = _aiPreview is not null && _aiCancellation is null;
        CancelAiButton.IsEnabled = _aiCancellation is not null;
        AiCodeSection.Visibility = _suggestedCode is not null ? Visibility.Visible : Visibility.Collapsed;
        CopyAiCodeButton.Content = action == AiAction.DraftCommand ? "Copy command" : "Copy code";
        ApplyAiButton.Content = action == AiAction.DraftScript ? "Review draft" : "Review changes";
        ApplyAiButton.Visibility = action is AiAction.DraftScript or AiAction.ReplaceSelection ? Visibility.Visible : Visibility.Collapsed;
        ApplyAiButton.IsEnabled = action == AiAction.DraftScript || CanApplyAiReplacement();
    }

    private void ApplyAi_Click(object sender, RoutedEventArgs e)
    {
        if (_aiPreview is not { } preview || _suggestedCode is not { } code) return;
        bool draft = preview.Request.Action == AiAction.DraftScript;
        if (!draft && !CanApplyAiReplacement()) return;
        string target = draft ? "New script" : preview.Selection!.Document.DisplayName;
        var review = new Views.CodeReviewWindow($"{Profile.Name}   /   {target}",
            draft ? "" : preview.Request.SelectedText, code, draft, preview.Request, AiResponseBox.Text);
        _host.Review(this, review, () => ApproveSuggestion(preview,code,draft));
    }

    private void ApproveSuggestion(AiPreview preview, string code, bool draft)
    {
        if (!ReferenceEquals(preview, _aiPreview) || _suggestedCode != code || !IsCurrent || _closingInProgress || _aiCancellation != null)
        {
            ShowInfo("This suggestion has changed. Review the latest response first.");
            return;
        }
        if (draft)
        {
            if (_documents.Count + _openingDocuments.Count >= 40) { ShowInfo("Close a document before opening a new draft."); return; }
            var document = ScriptDocument.New(++_untitledSequence);
            AddDocument(document);
            document.Editor.Text = code;
            AiStatusText.Text = "Draft opened in a new, unsaved script tab.";
            return;
        }
        if (!CanApplyAiReplacement() || preview.Selection is not { } selection)
        {
            ShowInfo("Preview the current document and request a fresh replacement before applying an edit.");
            return;
        }

        DocumentTabs.SelectedItem = _documents.First(pair => pair.Value == selection.Document).Key;
        selection.Document.Editor.Document.Replace(selection.Start, selection.Length, code);
        selection.Document.Editor.Select(selection.Start, code.Length);
        RefreshAiActions();
        AiStatusText.Text = "Replacement applied to the editor. Review before saving or running it.";
    }

    private void CopyAiCode_Click(object sender, RoutedEventArgs e)
    {
        if (_suggestedCode is not { } code) return;
        try
        {
            // A trailing newline can submit a pasted command in some terminals.
            Clipboard.SetText(code.TrimEnd('\r', '\n'));
            AiStatusText.Text = "Copied to clipboard.";
        }
        catch (ExternalException ex) { ShowError("Copy suggested code", ex); }
    }

    private void ClearAiPreview()
    {
        _aiPreview = null;
        _aiCancellation?.Cancel();
        _suggestedCode = null;
        AiContextBox.Clear();
        AiContextBox.Visibility = Visibility.Collapsed;
        AiResponseBox.Clear();
        AiReplacementBox.Clear();
        AiStatusText.Text = "";
        UpdateAiHint();
        RefreshAiActions();
    }

    private void CancelAi_Click(object sender, RoutedEventArgs e) => _aiCancellation?.Cancel();
}
