namespace DotNetMigrator.Core.Validation;

internal static class SourceSnippetExtractor
{
    public const int DefaultContextLines = 18;

    public static SourceSnippet Extract(string filePath, int errorLine, int contextLines = DefaultContextLines)
    {
        var lines = File.ReadAllLines(filePath);
        if (lines.Length == 0)
        {
            return new SourceSnippet(1, 1, string.Empty);
        }

        var focus = errorLine <= 0 ? 1 : Math.Min(errorLine, lines.Length);
        var start = Math.Max(1, focus - contextLines);
        var end = Math.Min(lines.Length, focus + contextLines);
        var snippetLines = lines[(start - 1)..end];
        return new SourceSnippet(start, end, string.Join(Environment.NewLine, snippetLines));
    }

    public static void ReplaceRange(string filePath, int startLine, int endLine, string replacement)
    {
        var original = File.ReadAllLines(filePath).ToList();
        var startIndex = Math.Max(0, startLine - 1);
        var exclusiveEnd = Math.Min(original.Count, endLine);
        if (startIndex > exclusiveEnd)
        {
            throw new InvalidOperationException($"Invalid snippet range {startLine}-{endLine} for '{filePath}'.");
        }

        var replacementLines = replacement
            .Replace("\r\n", "\n")
            .Split('\n')
            .ToList();

        original.RemoveRange(startIndex, exclusiveEnd - startIndex);
        original.InsertRange(startIndex, replacementLines);
        File.WriteAllLines(filePath, original);
    }
}

internal readonly record struct SourceSnippet(int StartLine, int EndLine, string Text);
