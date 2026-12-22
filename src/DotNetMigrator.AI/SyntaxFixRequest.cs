namespace DotNetMigrator.AI;

public sealed class SyntaxFixRequest
{
    public required string FilePath { get; init; }

    public required string ErrorCode { get; init; }

    public required string ErrorMessage { get; init; }

    public required string Snippet { get; init; }

    public int StartLine { get; init; }

    public int EndLine { get; init; }

    // Added for ValidationPhase context
    public string TargetFramework { get; init; } = string.Empty;

    public string Symbol { get; init; } = string.Empty;
}
