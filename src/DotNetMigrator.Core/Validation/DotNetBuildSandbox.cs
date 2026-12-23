using System.Xml.Linq;
using DotNetMigrator.Core.Infrastructure;

namespace DotNetMigrator.Core.Validation;

internal sealed class DotNetBuildSandbox
{
    public BuildAttemptResult Build(string repositoryPath)
    {
        var workingDirectory = Path.GetFullPath(repositoryPath);
        var arguments = new List<string> { "build", "--nologo", "--verbosity", "minimal" };
        var projectOrSolution = FindBuildEntry(workingDirectory);
        if (projectOrSolution is not null)
        {
            arguments.Insert(1, projectOrSolution);
        }

        var process = ExternalProcess.Run("dotnet", arguments, workingDirectory, TimeSpan.FromMinutes(8));
        var diagnostics = CompilerErrorParser.Parse(process.CombinedOutput);
        return new BuildAttemptResult(
            Succeeded: process.ExitCode == 0 && diagnostics.Count == 0,
            ExitCode: process.ExitCode,
            StandardOutput: process.StandardOutput,
            StandardError: process.StandardError,
            Diagnostics: diagnostics);
    }

    public TestAttemptResult Test(string repositoryPath)
    {
        var workingDirectory = Path.GetFullPath(repositoryPath);
        if (!LooksLikeTestRepo(workingDirectory))
        {
            return new TestAttemptResult(
                Attempted: false,
                Succeeded: true,
                ExitCode: 0,
                Output: string.Empty,
                FailedTests: []);
        }

        var resultsDirectory = Path.Combine(
            Path.GetTempPath(),
            "dotnetmigrator_testresults_" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(resultsDirectory);
        try
        {
            var arguments = new List<string>
            {
                "test",
                "--nologo",
                "--verbosity",
                "minimal",
                "--no-restore",
                "--logger",
                "trx;LogFileName=results.trx",
                "--results-directory",
                resultsDirectory,
            };
            var entry = FindBuildEntry(workingDirectory);
            if (entry is not null)
            {
                arguments.Insert(1, entry);
            }

            var process = ExternalProcess.Run("dotnet", arguments, workingDirectory, TimeSpan.FromMinutes(10));
            var trxPath = Path.Combine(resultsDirectory, "results.trx");
            var failedTests = ParseFailedTests(trxPath);
            return new TestAttemptResult(
                Attempted: true,
                Succeeded: process.ExitCode == 0,
                ExitCode: process.ExitCode,
                Output: process.CombinedOutput,
                FailedTests: failedTests);
        }
        finally
        {
            try
            {
                if (Directory.Exists(resultsDirectory))
                {
                    Directory.Delete(resultsDirectory, recursive: true);
                }
            }
            catch
            {
                // temp cleanup is best effort
            }
        }
    }

    internal static bool LooksLikeTestRepo(string repositoryPath)
    {
        foreach (var csproj in Directory.EnumerateFiles(repositoryPath, "*.csproj", SearchOption.AllDirectories))
        {
            if (ProjectFileDiscovery.IsIgnoredPath(repositoryPath, csproj))
            {
                continue;
            }

            var text = File.ReadAllText(csproj);
            if (text.Contains("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase)
                || text.Contains("xunit", StringComparison.OrdinalIgnoreCase)
                || text.Contains("NUnit", StringComparison.OrdinalIgnoreCase)
                || text.Contains("MSTest", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static string? FindBuildEntry(string repositoryPath)
    {
        var solution = ProjectFileDiscovery.FindSolutionFile(repositoryPath);
        if (solution is not null)
        {
            return solution;
        }

        var projects = Directory.GetFiles(repositoryPath, "*.csproj", SearchOption.TopDirectoryOnly);
        return projects.Length == 1 ? projects[0] : null;
    }

    private static IReadOnlyList<string> ParseFailedTests(string trxPath)
    {
        if (!File.Exists(trxPath))
        {
            return [];
        }

        try
        {
            var doc = XDocument.Load(trxPath);
            return doc
                .Descendants()
                .Where(el => el.Name.LocalName.Equals("UnitTestResult", StringComparison.Ordinal))
                .Where(el => string.Equals(((string?)el.Attribute("outcome"))?.Trim(), "Failed", StringComparison.OrdinalIgnoreCase))
                .Select(el => ((string?)el.Attribute("testName"))?.Trim() ?? string.Empty)
                .Where(name => name.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch
        {
            return [];
        }
    }
}

internal sealed record BuildAttemptResult(
    bool Succeeded,
    int ExitCode,
    string StandardOutput,
    string StandardError,
    IReadOnlyList<CompilerDiagnostic> Diagnostics)
{
    public IReadOnlyList<CompilerDiagnostic> FileDiagnostics =>
        Diagnostics.Where(item => !string.IsNullOrWhiteSpace(item.FilePath)).ToArray();
}

internal sealed record TestAttemptResult(
    bool Attempted,
    bool Succeeded,
    int ExitCode,
    string Output,
    IReadOnlyList<string> FailedTests);
