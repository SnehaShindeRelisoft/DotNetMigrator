namespace DotNetMigrator.Core.Validation;

public sealed class CompilerDiagnostic
{
    public required string ErrorCode { get; init; }

    public required string Message { get; init; }

    public string? FilePath { get; init; }

    public int Line { get; init; }

    public int Column { get; init; }

    public string Display =>
        string.IsNullOrWhiteSpace(FilePath)
            ? $"{ErrorCode}: {Message}"
            : $"{FilePath}({Line},{Column}): error {ErrorCode}: {Message}";
}
