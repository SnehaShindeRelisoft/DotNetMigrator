namespace DotNetMigrator.AI;

internal static class SyntaxFixPrompt
{
    public const string System =
        "You are a precise C# compiler repair engine. " +
        "You receive one isolated source snippet and one compiler error for a net10 migration leftover. " +
        "Return ONLY the corrected snippet that should replace the provided snippet. " +
        "Do not add markdown fences, comments, or explanations. " +
        "Do not rewrite unrelated code. Keep trivia and indentation unless they cause the error.";

    public static string BuildUser(SyntaxFixRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return $"Target framework: {request.TargetFramework}{Environment.NewLine}" +
               $"Symbol / diagnostic text: {request.Symbol}{Environment.NewLine}" +
               $"Compiler error code: {request.ErrorCode}{Environment.NewLine}" +
               $"Compiler error message: {request.ErrorMessage}{Environment.NewLine}" +
               $"Snippet lines: {request.StartLine}-{request.EndLine}{Environment.NewLine}" +
               $"Broken snippet:{Environment.NewLine}{request.Snippet}";
    }

    public static string? StripMarkdownFence(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        var lines = trimmed.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count >= 2 && lines[0].StartsWith("```", StringComparison.Ordinal))
        {
            lines.RemoveAt(0);
        }

        if (lines.Count >= 1 && lines[^1].Trim() == "```")
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return string.Join(Environment.NewLine, lines).TrimEnd();
    }
}
