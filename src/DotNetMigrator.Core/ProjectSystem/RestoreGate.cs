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
        var solutions = Directory.GetFiles(repositoryPath, "*.sln", SearchOption.TopDirectoryOnly);
        if (solutions.Length >= 1)
        {
            return solutions.OrderBy(path => path, StringComparer.OrdinalIgnoreCase).First();
        }

        var projects = Directory.GetFiles(repositoryPath, "*.csproj", SearchOption.TopDirectoryOnly);
        return projects.Length == 1 ? projects[0] : null;
    }
}
