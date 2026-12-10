using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using CalShell.App.Models;
using CalShell.Core.PowerShell;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;

namespace CalShell.App;

public partial class MainWindow
{
    private CancellationTokenSource? _completionRequest;
    private CompletionWindow? _completionWindow;
    private PowerShellCompletion? _completionWorker;

    private async void SelectCompletionEngine(PowerShellEngine? engine)
    {
        CloseEditorCompletion();
        _completionWorker?.Dispose();
        _completionWorker = null;
        if (engine is null || engine.IsLegacy) return;

        var worker = new PowerShellCompletion(engine);
        _completionWorker = worker;
        try { await worker.WarmUpAsync(); }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException or System.ComponentModel.Win32Exception)
        {
            // A later completion request can retry startup and show any error to the user.
        }
    }

    private void AttachEditorCompletion(ScriptDocument document)
    {
        document.Editor.TextChanged += (_, _) =>
        {
            if (ReferenceEquals(CurrentDocument, document)) _completionRequest?.Cancel();
        };
        document.Editor.TextArea.Caret.PositionChanged += (_, _) =>
        {
            if (ReferenceEquals(CurrentDocument, document)) _completionRequest?.Cancel();
        };
        document.Editor.TextArea.TextEntered += async (_, args) =>
        {
            var offset = document.Editor.CaretOffset;
            if (args.Text == "-" && _completionWindow is null && offset >= 2
                && char.IsWhiteSpace(document.Editor.Document.GetCharAt(offset - 2)))
                await RequestEditorCompletionAsync(document, manuallyRequested: false);
        };
    }

    private async void CompleteEditor_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentDocument is { } document)
        {
            document.Editor.Focus();
            await RequestEditorCompletionAsync(document, manuallyRequested: true);
        }
        else StatusText.Text = "Open a PowerShell script to get suggestions.";
    }

    private async Task RequestEditorCompletionAsync(ScriptDocument document, bool manuallyRequested)
    {
        var engine = SelectedEngine;
        var worker = _completionWorker;
        var editor = document.Editor;
        if (engine is null || worker is null || !document.IsPowerShell || editor.IsReadOnly || _closingInProgress)
        {
            if (manuallyRequested) StatusText.Text = "Select PowerShell 7 and open an editable PowerShell script to get suggestions.";
            return;
        }
        if (editor.Document.TextLength > PowerShellCompletion.MaximumInputLength)
        {
            if (manuallyRequested) StatusText.Text = "Editor completion supports up to 5 million characters.";
            return;
        }

        CloseEditorCompletion();
        var offset = editor.CaretOffset;
        var folder = _workspaceTrusted && _workspace is { } workspace
            ? workspace : Path.GetDirectoryName(engine.ExecutablePath)!;
        using var request = new CancellationTokenSource();
        _completionRequest = request;
        if (manuallyRequested) StatusText.Text = "Getting PowerShell suggestions…";
        try
        {
            if (!manuallyRequested) await Task.Delay(200, request.Token);
            request.Token.ThrowIfCancellationRequested();
            var result = await worker.CompleteAsync(editor.Text, offset, folder, request.Token);
            if (request.IsCancellationRequested || !ReferenceEquals(CurrentDocument, document) || !ReferenceEquals(_completionWorker, worker)
                || !editor.IsKeyboardFocusWithin || editor.IsReadOnly || editor.CaretOffset != offset) return;
            if (result.Items.Length == 0)
            {
                if (manuallyRequested) StatusText.Text = "PowerShell returned no suggestions at the caret.";
                return;
            }

            var window = new CompletionWindow(editor.TextArea)
            {
                StartOffset = result.Start,
                EndOffset = result.Start + result.Length,
                Width = 320,
                MaxHeight = 240
            };
            window.SetResourceReference(BackgroundProperty, "ControlBackground");
            window.SetResourceReference(ForegroundProperty, "AppForeground");
            window.CompletionList.SetResourceReference(BackgroundProperty, "ControlBackground");
            window.CompletionList.SetResourceReference(ForegroundProperty, "AppForeground");
            window.CompletionList.SetResourceReference(FontSizeProperty, "BodyTextSize");
            foreach (var item in result.Items) window.CompletionList.CompletionData.Add(new CompletionEntry(item));
            window.Closed += (_, _) => { if (ReferenceEquals(_completionWindow, window)) _completionWindow = null; };
            _completionWindow = window;
            window.Show();
            if (manuallyRequested) StatusText.Text = "Press Enter or Tab to insert the selected suggestion.";
            if (window.CompletionList.ListBox is { } list)
            {
                list.SetResourceReference(BackgroundProperty, "ControlBackground");
                list.SetResourceReference(ForegroundProperty, "AppForeground");
                list.SetResourceReference(System.Windows.Controls.ItemsControl.ItemContainerStyleProperty, "CalShellListRow");
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException or System.ComponentModel.Win32Exception)
        {
            if (manuallyRequested && !request.IsCancellationRequested) StatusText.Text = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_completionRequest, request)) _completionRequest = null;
        }
    }

    private void CloseEditorCompletion()
    {
        _completionRequest?.Cancel();
        _completionWindow?.Close();
    }

    private sealed class CompletionEntry(PowerShellCompletionItem item) : ICompletionData
    {
        public ImageSource? Image => null;
        public string Text => item.Text;
        public object Content => item.Label;
        public object? Description => item.Description;
        public double Priority => 0;

        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            if (textArea.ReadOnlySectionProvider.CanInsert(completionSegment.Offset))
                textArea.Document.Replace(completionSegment, Text);
        }
    }
}
