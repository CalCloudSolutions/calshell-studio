using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CalShell.App.Services;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace CalShell.App;

internal sealed class ConsoleBuffer
{
    internal record struct Span(int Start, int End, ConsoleColor Color);
    private readonly StringBuilder _text = new();
    internal readonly List<Span> Colors = new();
    internal record Snapshot(ConsoleBuffer Buffer, string Text);
    internal Snapshot Read() => new(this, _text.ToString());

    internal void Append(string stream, string text)
    {
        bool host = stream == "Host" || stream.StartsWith("Host:", StringComparison.Ordinal);
        ConsoleColor? color = stream switch
        {
            "Error" => ConsoleColor.Red, "Warning" => ConsoleColor.Yellow,
            "Status" or "Debug" or "Verbose" => ConsoleColor.DarkGray,
            "Information" => ConsoleColor.Cyan, _ => null
        };
        if (stream.StartsWith("Host:", StringComparison.Ordinal) &&
            Enum.TryParse<ConsoleColor>(stream.AsSpan(5), out var requested) && Enum.IsDefined(requested))
            color = requested;
        if (!host && _text.Length > 0 && _text[^1] != '\n') _text.AppendLine();
        int start = _text.Length;
        if (!host && stream is not ("Output" or "Status" or "")) _text.Append('[').Append(stream).Append("] ");
        _text.Append(text);
        if (!host && !text.EndsWith('\n')) _text.AppendLine();
        if (color.HasValue && start < _text.Length)
        {
            if (Colors.Count > 0 && Colors[^1].End == start && Colors[^1].Color == color)
                Colors[^1] = Colors[^1] with { End = _text.Length };
            else Colors.Add(new(start, _text.Length, color.Value));
        }
        if (_text.Length <= 500_000) return;
        int cut = _text.Length - 350_000;
        _text.Remove(0, cut);
        Colors.RemoveAll(s => s.End <= cut);
        for (int i = 0; i < Colors.Count; i++)
            Colors[i] = new(Math.Max(0, Colors[i].Start-cut), Colors[i].End-cut, Colors[i].Color);
    }
}

public sealed class ConsoleView : TextEditor
{
    internal static readonly DependencyProperty ContentSnapshotProperty = DependencyProperty.Register(
        nameof(ContentSnapshot), typeof(ConsoleBuffer.Snapshot), typeof(ConsoleView),
        new PropertyMetadata(null, (d,e) => ((ConsoleView)d).RenderOutput((ConsoleBuffer.Snapshot?)e.NewValue)));
    internal ConsoleBuffer.Snapshot? ContentSnapshot
    {
        get => (ConsoleBuffer.Snapshot?)GetValue(ContentSnapshotProperty);
        set => SetValue(ContentSnapshotProperty, value);
    }

    public ConsoleView()
    {
        IsReadOnly = WordWrap = true;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Options.EnableHyperlinks = Options.EnableEmailHyperlinks = false;
        SetResourceReference(BackgroundProperty, "EditorBackground");
        SetResourceReference(ForegroundProperty, "AppForeground");
        TextArea.SetResourceReference(ICSharpCode.AvalonEdit.Editing.TextArea.SelectionBrushProperty,"SelectionBrush");
        TextArea.SetResourceReference(ICSharpCode.AvalonEdit.Editing.TextArea.SelectionForegroundProperty,"AppForeground");
        TextArea.TextView.LineTransformers.Add(new OutputColors(this));
    }


    private void RenderOutput(ConsoleBuffer.Snapshot? data)
    {
        Text = data?.Text ?? "";
        Document.UndoStack.ClearAll();
        ScrollToEnd();
    }

    private sealed class OutputColors(ConsoleView view) : DocumentColorizingTransformer
    {
        private static readonly Regex Divider = new(@"^\s*-{2,}(?:\s+-+)*\s*$", RegexOptions.NonBacktracking);
        private static readonly Brush[] Dark = Palette("#ABB6C6 #7BA8FF #69CB8E #50BFC3 #FF8989 #CA92E8 #DCAC66 #D3DCE8 #9AAFC5 #8ABEFF #79EA98 #58DFE0 #FF8888 #F2A8EF #FFE184 #FFFFFF");
        private static readonly Brush[] Light = Palette("#101824 #18418B #17592C #006063 #952231 #702683 #724411 #374456 #526073 #1254B1 #087339 #006C77 #BA2338 #942C96 #855000 #273345");
        private static Brush[] Palette(string values) => values.Split(' ').Select(v =>
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(v));
            brush.Freeze();
            return (Brush)brush;
        }).ToArray();

        protected override void ColorizeLine(DocumentLine line)
        {
            if (line.Length == 0 || view.ContentSnapshot is not { } data || SystemParameters.HighContrast) return;
            var palette = ThemeManager.IsDark ? Dark : Light;
            void Paint(int start, int end, ConsoleColor color) =>
                ChangeLinePart(start,end,e => e.TextRunProperties.SetForegroundBrush(palette[(int)color]));
            bool Rule(DocumentLine? l) => l is { Length: > 1 and < 2048 } && Divider.IsMatch(view.Document.GetText(l));
            if (Rule(line) || Rule(line.NextLine)) Paint(line.Offset,line.EndOffset,ConsoleColor.Green);
            var spans = data.Buffer.Colors;
            int lo = 0, hi = spans.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (spans[mid].End <= line.Offset) lo = mid + 1;
                else hi = mid;
            }
            for (; lo < spans.Count && spans[lo].Start < line.EndOffset; lo++)
            {
                var s = spans[lo];
                Paint(Math.Max(line.Offset,s.Start),Math.Min(line.EndOffset,s.End),s.Color);
            }
        }
    }
}
