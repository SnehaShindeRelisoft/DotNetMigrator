using System.Diagnostics;
using DotNetMigrator.AI;
using DotNetMigrator.Core.Infrastructure;
using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.Phases;
using DotNetMigrator.Core.ProjectSystem;
using DotNetMigrator.Core.Reporting;
using Xunit;

namespace DotNetMigrator.Tests;

public sealed class HardeningTests
{
    [Fact]
    public void Solution_discovery_supports_slnx()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dnm-slnx-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var slnx = Path.Combine(dir, "App.slnx");
            File.WriteAllText(slnx, "<Solution />");
            Assert.Equal(Path.GetFullPath(slnx), ProjectFileDiscovery.FindSolutionFile(dir));

            var sln = Path.Combine(dir, "App.sln");
            File.WriteAllText(sln, string.Empty);
            Assert.Equal(Path.GetFullPath(sln), ProjectFileDiscovery.FindSolutionFile(dir));
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public void External_process_times_out_and_kills_child()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        Assert.Throws<TimeoutException>(() =>
            ExternalProcess.Run(
                "powershell",
                ["-NoProfile", "-Command", "Start-Sleep -Seconds 30"],
                Path.GetTempPath(),
                TimeSpan.FromMilliseconds(500)));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(15), $"Elapsed: {stopwatch.Elapsed}");
    }

    [Fact]
    public void Upgrade_assistant_is_only_planned_when_enabled()
    {
        var csproj = Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid().ToString("N") + ".csproj");

        var disabled = new StructuringResult();
        UpgradeAssistant.TryUpgrade(csproj, Settings(useUpgradeAssistant: false, dryRun: true), disabled);
        Assert.Empty(disabled.Notes);

        var enabled = new StructuringResult();
        UpgradeAssistant.TryUpgrade(csproj, Settings(useUpgradeAssistant: true, dryRun: true), enabled);
        Assert.Contains(enabled.Notes, note => note.Contains("upgrade-assistant", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Non_git_ai_rollback_restores_file_from_snapshot()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dnm-p5-rollback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Broken.csproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        var cs = Path.Combine(dir, "Broken.cs");
        var original = "class Broken { int x = NoSuchType.Value; }\n";
        File.WriteAllText(cs, original);
        try
        {
            var result = await new ValidationPhase(new StubFixClient(true, "class Broken { int x = StillBroken.Value; }"))
                .ExecuteAsync(dir, new MigrationSettings
                {
                    SkipAi = false,
                    RunTests = false,
                    Recipe = MigrationRecipe.CreateDefault(),
                });

            Assert.False(result.FinalBuildSucceeded);
            Assert.True(result.Rollbacks >= 1, string.Join("; ", result.Notes));
            Assert.Contains(result.RolledBackFiles, file => file.EndsWith("Broken.cs", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(original.Replace("\r\n", "\n"), File.ReadAllText(cs).Replace("\r\n", "\n"));
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public void Report_json_serializes_outcomes_and_counts()
    {
        var report = new MigrationRunReport { TargetFramework = "net10.0", SdkVersion = "10.0.x" };
        report.Repositories.Add(new RepositoryMigrationResult
        {
            RepositoryPath = @"C:\repo",
            SafetyPassed = true,
            RestoreSucceeded = true,
            Validation = new RepositoryValidationResult
            {
                FinalBuildSucceeded = true,
                TestsSucceeded = true,
                Outcome = MigrationOutcome.Succeeded,
            },
        });

        var json = MigrationReportJson.Serialize(report);
        Assert.Contains("\"targetFramework\": \"net10.0\"", json, StringComparison.Ordinal);
        Assert.Contains("\"outcome\": \"Succeeded\"", json, StringComparison.Ordinal);
        Assert.Contains("\"hasFailures\": false", json, StringComparison.Ordinal);
    }

    private static MigrationSettings Settings(bool useUpgradeAssistant, bool dryRun) => new()
    {
        DryRun = dryRun,
        UseUpgradeAssistant = useUpgradeAssistant,
        Recipe = MigrationRecipe.CreateDefault(),
    };

    private static void TryDelete(string path)
    {
        try { Directory.Delete(path, true); }
        catch { /* temp leftovers */ }
    }

    private sealed class StubFixClient(bool available, string? fix) : ISyntaxFixClient
    {
        public bool IsAvailable { get; } = available;

        public Task<string?> RequestFixAsync(SyntaxFixRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(fix);
    }
}
