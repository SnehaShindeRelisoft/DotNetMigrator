using System.Text.RegularExpressions;

namespace DotNetMigrator.Core.Validation;

internal static class CompilerErrorParser
{
    private static readonly Regex FileError = new(
        @"^(?<file>.+?)\((?<line>\d+),(?<column>\d+)\):\s+error\s+(?<code>[A-Z]+\d+)\s*:\s*(?<message>.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex GenericError = new(
        @"error\s+(?<code>[A-Z]+\d+)\s*:\s*(?<message>.*)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static IReadOnlyList<CompilerDiagnostic> Parse(string buildOutput)
    {
        var diagnostics = new List<CompilerDiagnostic>();
        if (string.IsNullOrWhiteSpace(buildOutput))
        {
            return diagnostics;
        }

        foreach (var rawLine in buildOutput.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.Contains(" warning ", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fileMatch = FileError.Match(line);
            if (fileMatch.Success)
            {
                diagnostics.Add(new CompilerDiagnostic
                {
                    FilePath = fileMatch.Groups["file"].Value.Trim(),
                    Line = int.Parse(fileMatch.Groups["line"].Value),
                    Column = int.Parse(fileMatch.Groups["column"].Value),
                    ErrorCode = fileMatch.Groups["code"].Value,
                    Message = fileMatch.Groups["message"].Value.Trim(),
                });
                continue;
            }

            var generic = GenericError.Match(line);
            if (generic.Success)
            {
                diagnostics.Add(new CompilerDiagnostic
                {
                    ErrorCode = generic.Groups["code"].Value,
                    Message = generic.Groups["message"].Value.Trim(),
                    Line = 0,
                    Column = 0,
                });
            }
        }

        return diagnostics
            .DistinctBy(item => (item.FilePath, item.Line, item.Column, item.ErrorCode, item.Message))
            .ToArray();
    }
}
