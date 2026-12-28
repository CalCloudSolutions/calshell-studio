using System.Text.RegularExpressions;

namespace CalShell.Core.PowerShell;

// Interpret only the current Azure login table. Answers are the original numeric
// choices, never text copied into a PowerShell command line.
public sealed record SubscriptionChoice(string Number, string Name, Guid Id, bool Default)
{
    public string Label => $"{Name}{(Default ? "   ·   Default" : "")}";

    public static SubscriptionChoice[] Parse(string message, string output)
    {
        if (!message.Contains("Select a tenant and subscription", StringComparison.OrdinalIgnoreCase)) return [];
        int start = output.LastIndexOf("[Tenant and subscription selection]", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return [];
        var choices = new List<SubscriptionChoice>();
        foreach (var line in output[start..].Split('\n'))
        {
            string row = line.TrimStart();
            if (!Regex.IsMatch(row, @"^\[\d")) continue;
            var match = Regex.Match(row, @"^\[([1-9][0-9]*)\]\s*(\*?)\s*(.+?)\s+([0-9a-fA-F-]{36})(?:\s|$)", RegexOptions.NonBacktracking);
            if (!match.Success || !Guid.TryParseExact(match.Groups[4].Value, "D", out var id) || id == Guid.Empty ||
                match.Groups[1].Value != (choices.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)) return [];
            choices.Add(new(match.Groups[1].Value, match.Groups[3].Value.Trim(), id, match.Groups[2].Length > 0));
        }
        return choices.Count(c => c.Default) > 1 ? [] : choices.ToArray();
    }
}
