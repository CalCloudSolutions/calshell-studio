using System.Windows;
using System.Windows.Controls;
using CalShell.Core.AI;

namespace CalShell.App.Views;

public partial class CodeReviewWindow : UserControl
{
    private readonly string _before, _after, _summary;

    internal event Action<bool>? Decided;

    internal CodeReviewWindow(string target, string before, string after, bool draft, AiRequest request, string response)
    {
        InitializeComponent();
        Request.Text = request.Prompt;
        Context.Text = request.Engine + "   /   " + request.Model + "\n" + request.Action;
        Response.Text = response;
        Scope.Text = draft ? "New draft" : "Proposed edit to selected code";
        Target.Text = target;
        _before = before;
        _after = after;
        if (draft) Approve.Content = "Open unsaved draft";
        var changes = CodeComparison.Lines(before, after).ToArray();
        int line = 0;
        Diff.ItemsSource = changes.Select(c => new
        {
            c.Mark, c.Text, Number = c.Mark == '-' ? "    " : (++line).ToString().PadLeft(4)
        }).ToArray();
        _summary = $"+ {changes.Count(c => c.Mark == '+')} added    - {changes.Count(c => c.Mark == '-')} removed";
        Summary.Text = _summary;
    }

    private void SelectTab(Button selected)
    {
        foreach (var button in new[] { Changes, Original, Proposed })
            button.Style = (Style)FindResource(button == selected ? "NavActive" : "QuietAction");
    }

    private void Changes_Click(object sender, RoutedEventArgs e)
    {
        SelectTab(Changes);
        Code.Visibility = Visibility.Collapsed;
        Diff.Visibility = Visibility.Visible;
        Summary.Text = _summary;
    }

    private void ShowCode(string text, string label)
    {
        SelectTab(label == "Original" ? Original : Proposed);
        Diff.Visibility = Visibility.Collapsed;
        Code.Visibility = Visibility.Visible;
        Code.Text = text;
        Code.ScrollToHome();
        Summary.Text = label;
    }

    private void Original_Click(object sender, RoutedEventArgs e) => ShowCode(_before, "Original");
    private void Proposed_Click(object sender, RoutedEventArgs e) => ShowCode(_after, "Proposed");
    private void Approve_Click(object sender, RoutedEventArgs e) => Decided?.Invoke(true);
    private void Back_Click(object sender, RoutedEventArgs e) => Decided?.Invoke(false);
}
