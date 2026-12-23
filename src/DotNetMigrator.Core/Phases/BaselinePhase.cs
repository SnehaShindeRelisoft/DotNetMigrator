using DotNetMigrator.Core.Infrastructure;
using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.Reporting;
using DotNetMigrator.Core.Validation;

namespace DotNetMigrator.Core.Phases;

/// <summary>
/// Phase 1.5: capture the pre-migration build/test state on a temporary copy so the
/// repository itself is never modified and build artifacts do not dirty the Git tree.
/// </summary>
public sealed class BaselinePhase
{
    private readonly DotNetBuildSandbox _sandbox = new();

    public BaselineResult Execute(
        string repositoryPath,
        AnalysisReport analysis,
        MigrationSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryPath);
        ArgumentNullException.ThrowIfNull(analysis);
        ArgumentNullException.ThrowIfNull(settings);

        var result = new BaselineResult();
        if (!settings.CaptureBaseline)
        {
            result.BuildReason = "Baseline capture is disabled.";
            result.TestReason = "Baseline capture is disabled.";
            return result;
        }

        if (settings.DryRun)
        {
            result.BuildReason = "Dry-run: baseline build was not attempted.";
            result.TestReason = "Dry-run: baseline tests were not attempted.";
            return result;
        }

        if (analysis.Projects.Count == 0)
        {
            result.BuildStatus = BaselineBuildStatus.Unavailable;
            result.BuildReason = "No projects were discovered.";
            result.TestStatus = BaselineTestStatus.Unavailable;
            result.TestReason = "No projects were discovered.";
            return result;
        }

        var hasLegacyProject = analysis.Projects.Any(project => project.Structure == ProjectStructure.LegacyMsbuild);
        string? baselineRoot = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            baselineRoot = CreateBaselineCopy(repositoryPath);
            var entry = DotNetBuildSandbox.FindBuildEntry(baselineRoot);

            if (hasLegacyProject)
            {
                CaptureLegacyBuild(baselineRoot, entry, result);
            }
            else
            {
                CaptureDotNetBuild(baselineRoot, result);
            }

            cancellationToken.ThrowIfCancellationRequested();
            CaptureTests(baselineRoot, hasLegacyProject, settings, result);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (!result.BuildCaptured)
            {
                result.BuildStatus = BaselineBuildStatus.Unavailable;
                result.BuildReason = $"Baseline build could not be captured: {ex.Message}";
            }

            if (!result.TestsCaptured)
            {
                result.TestStatus = BaselineTestStatus.Unavailable;
                result.TestReason = $"Baseline tests could not be captured: {ex.Message}";
            }
        }
        finally
        {
            DeleteDirectory(baselineRoot);
        }

        return result;
    }

    private void CaptureDotNetBuild(string baselineRoot, BaselineResult result)
    {
        result.BuildMechanism = "dotnet";
        var build = _sandbox.Build(baselineRoot);
        result.BuildStatus = build.Succeeded ? BaselineBuildStatus.Succeeded : BaselineBuildStatus.Failed;
        result.BuildExitCode = build.ExitCode;
        result.BuildErrors = build.Diagnostics
            .Select(diagnostic => FormatDiagnostic(diagnostic, baselineRoot))
            .Take(20)
            .ToList();
    }

    private static void CaptureLegacyBuild(string baselineRoot, string? entry, BaselineResult result)
    {
        result.BuildMechanism = "msbuild";
        var msbuild = FindMsBuild();
        if (msbuild is null)
        {
            result.BuildStatus = BaselineBuildStatus.Unavailable;
            result.BuildReason =
                "MSBuild was not found. Legacy .NET Framework baseline builds require Visual Studio Build Tools.";
            result.TestStatus = BaselineTestStatus.Unavailable;
            result.TestReason = result.BuildReason;
            return;
        }

        if (entry is null)
        {
            result.BuildStatus = BaselineBuildStatus.Unavailable;
            result.BuildReason =
                "No solution or single project entry was found for the legacy baseline build.";
            result.TestStatus = BaselineTestStatus.Unavailable;
            result.TestReason = result.BuildReason;
            return;
        }

        var arguments = new List<string>
        {
            entry,
            "/nologo",
            "/verbosity:minimal",
            "/restore",
        };

        var process = ExternalProcess.Run(msbuild, arguments, baselineRoot, TimeSpan.FromMinutes(8));
        var diagnostics = CompilerErrorParser.Parse(process.CombinedOutput);
        result.BuildStatus = process.ExitCode == 0 && diagnostics.Count == 0
            ? BaselineBuildStatus.Succeeded
            : BaselineBuildStatus.Failed;
        result.BuildExitCode = process.ExitCode;
        result.BuildErrors = diagnostics
            .Select(diagnostic => FormatDiagnostic(diagnostic, baselineRoot))
            .Take(20)
            .ToList();
    }

    private void CaptureTests(
        string baselineRoot,
        bool hasLegacyProject,
        MigrationSettings settings,
        BaselineResult result)
    {
        if (!settings.RunTests)
        {
            result.TestStatus = BaselineTestStatus.NotAttempted;
            result.TestReason = "Tests are disabled by settings.";
            return;
        }

        if (!DotNetBuildSandbox.LooksLikeTestRepo(baselineRoot))
        {
            result.TestStatus = BaselineTestStatus.NotApplicable;
            result.TestReason = "No test projects were detected.";
            return;
        }

        if (result.BuildStatus != BaselineBuildStatus.Succeeded)
        {
            result.TestStatus = BaselineTestStatus.Unavailable;
            result.TestReason = "Baseline build did not succeed; baseline tests were not run.";
            return;
        }

        if (hasLegacyProject)
        {
            result.TestStatus = BaselineTestStatus.Unavailable;
            result.TestReason =
                "Legacy test projects require MSBuild/vstest; baseline test capture is unavailable.";
            return;
        }

        var tests = _sandbox.Test(baselineRoot);
        result.TestStatus = tests.Succeeded ? BaselineTestStatus.Passed : BaselineTestStatus.Failed;
        result.TestExitCode = tests.ExitCode;
        result.FailedTests = tests.FailedTests.ToList();
        if (!tests.Attempted)
        {
            result.TestStatus = BaselineTestStatus.NotApplicable;
            result.TestReason = "No test projects were detected.";
        }
    }

    private static string? FindMsBuild()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrWhiteSpace(programFilesX86))
        {
            var vswhere = Path.Combine(programFilesX86, "Microsoft Visual Studio", "Installer", "vswhere.exe");
            if (File.Exists(vswhere))
            {
                try
                {
                    var process = ExternalProcess.Run(
                        vswhere,
                        ["-latest", "-products", "*", "-requires", "Microsoft.Component.MSBuild",
                            "-find", @"MSBuild\**\Bin\MSBuild.exe"],
                        Path.GetTempPath(),
                        TimeSpan.FromSeconds(30));

                    var candidate = process.StandardOutput
                        .Replace("\r\n", "\n")
                        .Split('\n')
                        .Select(line => line.Trim())
                        .FirstOrDefault(line => line.Length > 0 && File.Exists(line));

                    if (candidate is not null)
                    {
                        return candidate;
                    }
                }
                catch
                {
                    // fall through to PATH probing
                }
            }
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(directory.Trim(), "MSBuild.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // ignore malformed PATH entries
            }
        }

        return null;
    }

    private static string FormatDiagnostic(CompilerDiagnostic diagnostic, string baselineRoot)
    {
        var file = diagnostic.FilePath;
        if (!string.IsNullOrWhiteSpace(file) && Path.IsPathRooted(file))
        {
            try
            {
                var relative = Path.GetRelativePath(baselineRoot, file);
                if (!relative.StartsWith("..", StringComparison.Ordinal))
                {
                    file = relative;
                }
            }
            catch
            {
                // keep the original path
            }
        }

        return string.IsNullOrWhiteSpace(file)
            ? $"{diagnostic.ErrorCode}: {diagnostic.Message}"
            : $"{file}({diagnostic.Line},{diagnostic.Column}): error {diagnostic.ErrorCode}: {diagnostic.Message}";
    }

    private static string CreateBaselineCopy(string repositoryPath)
    {
        var source = Path.GetFullPath(repositoryPath);
        var destination = Path.Combine(
            Path.GetTempPath(),
            "dotnetmigrator_baseline_" + Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(destination);
        CopyDirectory(source, destination, new[] { ".git", "bin", "obj", ".vs", "TestResults", "node_modules" });
        return destination;
    }

    private static void CopyDirectory(string sourceDir, string destDir, IEnumerable<string> excludedNames)
    {
        var excluded = new HashSet<string>(excludedNames, StringComparer.OrdinalIgnoreCase);
        foreach (var dir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceDir, dir);
            if (relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(excluded.Contains))
            {
                continue;
            }

            Directory.CreateDirectory(Path.Combine(destDir, relative));
        }

        foreach (var file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var parts = file.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (parts.Any(part => excluded.Contains(part)))
            {
                continue;
            }

            var relative = Path.GetRelativePath(sourceDir, file);
            var dest = Path.Combine(destDir, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(dest) ?? destDir);
            File.Copy(file, dest);
        }
    }

    private static void DeleteDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
            // temp cleanup is best effort
        }
    }
}
