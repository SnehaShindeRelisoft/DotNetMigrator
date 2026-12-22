namespace DotNetMigrator.AI;

public interface ISyntaxFixClient
{
    bool IsAvailable { get; }

    Task<string?> RequestFixAsync(SyntaxFixRequest request, CancellationToken cancellationToken = default);
}
