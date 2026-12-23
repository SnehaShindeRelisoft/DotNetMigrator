using DotNetMigrator.Core.Infrastructure;

namespace DotNetMigrator.Core.Phases;

/// <summary>
/// Phase 1 safety gate: refuses to migrate a Git working tree that has uncommitted changes.
/// </summary>
public sealed class SafetyCheckPhase
{
    public void Execute(string targetDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetDirectory);

        var fullPath = Path.GetFullPath(targetDirectory);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"Target directory does not exist: {fullPath}");
        }

        if (!IsGitRepository(fullPath))
        {
            return;
        }

        var status = GetPorcelainStatus(fullPath);
        if (!string.IsNullOrWhiteSpace(status))
        {
            throw new UncleanGitWorkspaceException(fullPath, status);
        }
    }

    private static bool IsGitRepository(string directory)
    {
        var gitMetadata = Path.Combine(directory, ".git");
        return Directory.Exists(gitMetadata) || File.Exists(gitMetadata);
    }

    private static string GetPorcelainStatus(string directory)
    {
        var process = ExternalProcess.Run(
            "git",
            ["status", "--porcelain", "--untracked-files=normal"],
            directory,
            TimeSpan.FromSeconds(30));

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"Unable to inspect Git status for '{directory}'. {process.CombinedOutput.Trim()}");
        }

        return process.StandardOutput.Trim();
    }
}

public sealed class UncleanGitWorkspaceException : InvalidOperationException
{
    public UncleanGitWorkspaceException(string repositoryPath, string porcelainStatus)
        : base(
            $"Migration halted: '{repositoryPath}' has uncommitted Git changes. " +
            "Commit, stash, or discard them before running DotNetMigrator to avoid data loss." +
            Environment.NewLine +
            porcelainStatus)
    {
        RepositoryPath = repositoryPath;
        PorcelainStatus = porcelainStatus;
    }

    public string RepositoryPath { get; }

    public string PorcelainStatus { get; }
}
