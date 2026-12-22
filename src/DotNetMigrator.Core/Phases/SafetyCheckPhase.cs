using System.Diagnostics;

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
        var startInfo = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        startInfo.ArgumentList.Add("status");
        startInfo.ArgumentList.Add("--porcelain");
        startInfo.ArgumentList.Add("--untracked-files=normal");

        try
        {
            using var process = Process.Start(startInfo)
                ?? throw new InvalidOperationException($"Failed to start git in '{directory}'.");

            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            if (process.ExitCode != 0)
            {
                var detail = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                throw new InvalidOperationException(
                    $"Unable to inspect Git status for '{directory}'. {detail.Trim()}");
            }

            return stdout.Trim();
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException(
                $"Unable to run git for '{directory}'. Ensure Git is installed and on PATH.",
                ex);
        }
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
