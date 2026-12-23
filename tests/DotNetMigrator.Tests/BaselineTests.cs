using DotNetMigrator.Core.Infrastructure;
using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.Phases;
using DotNetMigrator.Core.Reporting;
using DotNetMigrator.Core.Validation;
using Xunit;

namespace DotNetMigrator.Tests;

public sealed class BaselineTests
{
    [Fact]
    public void Baseline_builds_a_modern_project_on_a_temp_copy()
    {
        var dir = CreateModernProject();
        try
        {
            var analysis = new ClassificationEngine().AnalyzeRepository(dir);
            var baseline = new BaselinePhase().Execute(dir, analysis, Settings(runTests: false));

            Assert.Equal(BaselineBuildStatus.Succeeded, baseline.BuildStatus);
            Assert.Equal("dotnet", baseline.BuildMechanism);
            Assert.True(baseline.BuildCaptured);
            Assert.Equal(BaselineTestStatus.NotAttempted, baseline.TestStatus);
            Assert.False(Directory.Exists(Path.Combine(dir, "obj")));
            Assert.False(Directory.Exists(Path.Combine(dir, "bin")));
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public void Baseline_can_be_disabled()
    {
        var dir = CreateModernProject();
        try
        {
            var analysis = new ClassificationEngine().AnalyzeRepository(dir);
            var baseline = new BaselinePhase().Execute(
                dir,
                analysis,
                Settings(runTests: false, captureBaseline: false));

            Assert.Equal(BaselineBuildStatus.NotAttempted, baseline.BuildStatus);
            Assert.False(baseline.BuildCaptured);
            Assert.Equal(BaselineTestStatus.NotAttempted, baseline.TestStatus);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public void Comparison_flags_a_new_build_failure_as_regression()
    {
        var baseline = new BaselineResult
        {
            BuildStatus = BaselineBuildStatus.Succeeded,
            TestStatus = BaselineTestStatus.NotApplicable,
        };
        var validation = new RepositoryValidationResult
        {
            FinalBuildSucceeded = false,
            BuildSucceeded = false,
            RemainingErrors = ["App.cs(1,1): error CS0103: The name 'Missing' does not exist"],
        };

        var comparison = BaselineComparer.Compare(baseline, validation);

        Assert.True(comparison.Performed);
        Assert.True(comparison.BuildCompared);
        Assert.True(comparison.BuildRegression);
        Assert.True(comparison.RegressionDetected);
    }

    [Fact]
    public void Comparison_treats_identical_build_errors_as_preexisting()
    {
        const string error = "App.cs(1,1): error CS0246: The type or namespace name 'Missing' could not be found";
        var baseline = new BaselineResult
        {
            BuildStatus = BaselineBuildStatus.Failed,
            BuildErrors = [error],
            TestStatus = BaselineTestStatus.NotApplicable,
        };
        var validation = new RepositoryValidationResult
        {
            FinalBuildSucceeded = false,
            BuildSucceeded = false,
            RemainingErrors = [error],
        };

        var comparison = BaselineComparer.Compare(baseline, validation);

        Assert.True(comparison.Performed);
        Assert.False(comparison.RegressionDetected);
        Assert.True(comparison.PreexistingFailures);
    }

    [Fact]
    public void Comparison_flags_new_failing_tests_as_regression()
    {
        var baseline = new BaselineResult
        {
            BuildStatus = BaselineBuildStatus.Succeeded,
            TestStatus = BaselineTestStatus.Passed,
        };
        var validation = new RepositoryValidationResult
        {
            FinalBuildSucceeded = false,
            BuildSucceeded = true,
            TestsRan = true,
            TestsSucceeded = false,
            FailedTests = ["Tests.NewFailure"],
        };

        var comparison = BaselineComparer.Compare(baseline, validation);

        Assert.True(comparison.Performed);
        Assert.True(comparison.TestsCompared);
        Assert.True(comparison.TestsRegression);
        Assert.True(comparison.RegressionDetected);
        Assert.False(comparison.BuildRegression);
    }

    [Fact]
    public void Comparison_treats_identical_failing_tests_as_preexisting()
    {
        var baseline = new BaselineResult
        {
            BuildStatus = BaselineBuildStatus.Succeeded,
            TestStatus = BaselineTestStatus.Failed,
            FailedTests = ["Tests.OldFailure"],
        };
        var validation = new RepositoryValidationResult
        {
            BuildSucceeded = true,
            TestsRan = true,
            TestsSucceeded = false,
            FailedTests = ["Tests.OldFailure"],
        };

        var comparison = BaselineComparer.Compare(baseline, validation);

        Assert.True(comparison.TestsCompared);
        Assert.False(comparison.TestsRegression);
        Assert.False(comparison.RegressionDetected);
        Assert.True(comparison.PreexistingFailures);
    }

    [Fact]
    public void Comparison_is_skipped_when_baseline_was_not_captured()
    {
        var baseline = new BaselineResult
        {
            BuildStatus = BaselineBuildStatus.Unavailable,
            TestStatus = BaselineTestStatus.Unavailable,
        };
        var validation = new RepositoryValidationResult { BuildSucceeded = true };

        var comparison = BaselineComparer.Compare(baseline, validation);

        Assert.False(comparison.Performed);
        Assert.False(comparison.RegressionDetected);
    }

    [Fact]
    public void Ado_cloner_clones_a_git_repository()
    {
        var source = Path.Combine(Path.GetTempPath(), "dnm-clone-src-" + Guid.NewGuid().ToString("N"));
        var destination = Path.Combine(Path.GetTempPath(), "dnm-clone-dst-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(source);
        try
        {
            File.WriteAllText(Path.Combine(source, "README.md"), "clone me\n");
            RunGit(source, "init");
            RunGit(source, "add", "README.md");
            RunGit(source, "-c", "user.email=test@example.com", "-c", "user.name=Test", "commit", "-m", "init");

            var clone = AdoRepositoryCloner.Clone(source, destination);

            Assert.True(clone.Succeeded, clone.Error);
            Assert.True(File.Exists(Path.Combine(destination, "README.md")));
        }
        finally
        {
            TryDelete(source);
            TryDelete(destination);
        }
    }

    [Fact]
    public async Task Pipeline_runs_baseline_before_migration_and_reports_comparison()
    {
        var dir = CreateModernProject();
        try
        {
            var report = await new MigrationPipeline().ExecuteAsync(
                [dir],
                Settings(runTests: false));

            var repository = Assert.Single(report.Repositories);
            Assert.Equal(BaselineBuildStatus.Succeeded, repository.Baseline.BuildStatus);
            Assert.True(repository.BaselineComparison.Performed);
            Assert.False(repository.BaselineComparison.RegressionDetected);
            Assert.Equal(MigrationOutcome.Succeeded, repository.Outcome);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    private static MigrationSettings Settings(bool runTests, bool captureBaseline = true) => new()
    {
        TargetFramework = "net10.0",
        SkipPackageAudit = true,
        SkipAi = true,
        RunTests = runTests,
        CaptureBaseline = captureBaseline,
        Recipe = MigrationRecipe.CreateDefault(),
    };

    private static string CreateModernProject()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dnm-baseline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "App.csproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <ImplicitUsings>enable</ImplicitUsings>
                <Nullable>enable</Nullable>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(dir, "Class1.cs"),
            "namespace App; public static class Class1 { public static int Value => 1; }\n");
        return dir;
    }

    private static void RunGit(string workingDirectory, params string[] arguments)
    {
        var process = ExternalProcess.Run("git", arguments, workingDirectory, TimeSpan.FromSeconds(30));
        Assert.True(process.ExitCode == 0, process.CombinedOutput);
    }

    private static void TryDelete(string path)
    {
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
