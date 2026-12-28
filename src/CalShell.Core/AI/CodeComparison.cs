namespace CalShell.Core.AI;

public sealed record CodeChange(char Mark, string Text);

public static class CodeComparison
{
    // Bound the edit matrix for long generated responses. The fallback still
    // shows every changed line and keeps common leading/trailing lines.
    public static IEnumerable<CodeChange> Lines(string before, string after)
    {
        string[] original = before.ReplaceLineEndings("\n").Split('\n');
        string[] proposed = after.ReplaceLineEndings("\n").Split('\n');
        int i = 0, j = 0, a = original.Length, b = proposed.Length;
        while (i < a && j < b && original[i] == proposed[j])
        {
            yield return new(' ', original[i++]);
            j++;
        }
        while (a > i && b > j && original[a - 1] == proposed[b - 1]) { a--; b--; }
        int offset = i;
        int[,]? lengths = null;
        if (i < a && j < b && (long)(a - i + 1) * (b - j + 1) <= 500_000)
        {
            lengths = new int[a - offset + 1, b - offset + 1];
            for (int x = a - 1; x >= i; x--)
            for (int y = b - 1; y >= j; y--)
                lengths[x-offset, y-offset] = original[x] == proposed[y]
                    ? 1 + lengths[x-offset+1, y-offset+1]
                    : Math.Max(lengths[x-offset+1, y-offset], lengths[x-offset, y-offset+1]);
        }
        while (i < a || j < b)
        {
            if (i < a && j < b && original[i] == proposed[j])
            {
                yield return new(' ', original[i++]);
                j++;
            }
            else if (i < a && (j == b || lengths == null || lengths[i-offset+1,j-offset] >= lengths[i-offset,j-offset+1]))
                yield return new('-', original[i++]);
            else yield return new('+', proposed[j++]);
        }
        while (i < original.Length) yield return new(' ', original[i++]);
    }
}
