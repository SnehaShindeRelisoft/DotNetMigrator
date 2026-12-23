using DotNetMigrator.Core.Infrastructure;

namespace DotNetMigrator.Core.ProjectSystem;

internal sealed record RestoreResult(bool Succeeded, string Output);

internal static class RestoreGate
{
    public static RestoreResult Run(string repositoryPath, bool skipPackageAudit)
    {
        var arguments = new List<string> { "restore", "--force", "--nologo", "--verbosity", "minimal" };
        if (skipPackageAudit)
        {
            arguments.Add("-p:NuGetAudit=false");
        }

        var entry = FindEntry(repositoryPath);
        if (entry is not null)
        {
            arguments.Insert(1, entry);
        }

        var process = ExternalProcess.Run("dotnet", arguments, repositoryPath, TimeSpan.FromMinutes(8));
        return new RestoreResult(process.ExitCode == 0, process.CombinedOutput);
    }

    private static string? FindEntry(string repositoryPath)
    {
        var solution = ProjectFileDiscovery.FindSolutionFile(repositoryPath);
        if (solution is not null)
        {
            return solution;
        }

        var projects = Directory.GetFiles(repositoryPath, "*.csproj", SearchOption.TopDirectoryOnly);
        return projects.Length == 1 ? projects[0] : null;
    }
}
