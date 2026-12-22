using DotNetMigrator.Core.Contract;
using DotNetMigrator.Core.Reporting;
using DotNetMigrator.Core.Validation;
using Xunit;

namespace DotNetMigrator.Tests;

public sealed class ContractAndGoldenFixtureTests
{
    [Fact]
    public void Contract_documents_exit_codes_and_refuses_success_on_red()
    {
        var text = MigrationContract.Render();
        Assert.Contains("Exit 0 only if enabled gates pass", text, StringComparison.Ordinal);
        Assert.Contains("Never print SUCCESS on a red build", text, StringComparison.Ordinal);
        Assert.Contains("WebForms", text, StringComparison.Ordinal);
        Assert.Contains(MigrationContract.TargetTfm, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Exit_code_is_nonzero_when_build_gate_fails()
    {
        var report = new MigrationRunReport();
        report.Repositories.Add(new RepositoryMigrationResult
        {
            RepositoryPath = "x",
            SafetyPassed = true,
            RestoreSucceeded = true,
            Validation = new RepositoryValidationResult
            {
                FinalBuildSucceeded = false,
                TestsSucceeded = true,
                Outcome = MigrationOutcome.Failed,
            },
        });

        Assert.Equal(ProcessExitCodes.GatesFailed, ProcessExitCodes.FromReport(report));
    }

    [Theory]
    [InlineData("net48-library", true, ProjectStructure.LegacyMsbuild, ProjectType.ClassLibrary)]
    [InlineData("net8-sdk-library", true, ProjectStructure.ModernSdk, ProjectType.ClassLibrary)]
    [InlineData("packages-config-console", true, ProjectStructure.LegacyMsbuild, ProjectType.Console)]
    [InlineData("webforms-report-only", false, ProjectStructure.LegacyMsbuild, ProjectType.Web)]
    public void Golden_fixtures_match_phase0_contract(
        string fixture,
        bool upgradable,
        ProjectStructure structure,
        ProjectType type)
    {
        var report = new ClassificationEngine().AnalyzeRepository(RepoPaths.Fixture(fixture));
        Assert.Single(report.Projects);
        var project = report.Projects[0];
        Assert.Equal(upgradable, project.IsUpgradable);
        Assert.Equal(structure, project.Structure);
        Assert.Equal(type, project.Type);
        Assert.Equal(upgradable ? ProcessExitCodes.GatesPassed : ProcessExitCodes.GatesFailed,
            ProcessExitCodes.FromAnalysis([report]));
    }

    [Fact]
    public void WebForms_fixture_is_unsupported_and_names_the_blocker()
    {
        var report = new ClassificationEngine().AnalyzeRepository(RepoPaths.Fixture("webforms-report-only"));
        Assert.Contains(report.Projects[0].Blockers, blocker => blocker.BlockerName == "WebForms");
        Assert.Contains(report.Projects[0].FrameworkOnlyReferences, item => item.Contains("System.Web", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Packages_config_console_is_flagged_for_later_conversion()
    {
        var report = new ClassificationEngine().AnalyzeRepository(RepoPaths.Fixture("packages-config-console"));
        Assert.True(report.Projects[0].HasPackagesConfig);
        Assert.Contains("Newtonsoft.Json", report.Projects[0].Dependencies);
    }

    [Fact]
    public void Analyze_resolves_inherited_and_netcoreframeworks_tfms()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dnm-analyze-tfm-" + Guid.NewGuid().ToString("N"));
        var src = Path.Combine(dir, "src");
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "Directory.Build.props"),
            """
            <Project>
              <PropertyGroup>
                <NetCoreFrameworks>net6.0;net8.0</NetCoreFrameworks>
                <TargetFrameworks>netstandard2.0;$(NetCoreFrameworks)</TargetFrameworks>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(src, "Inherited.csproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <AssemblyName>Inherited</AssemblyName>
              </PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(src, "Explicit.csproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFrameworks>$(NetCoreFrameworks)</TargetFrameworks>
              </PropertyGroup>
            </Project>
            """);
        try
        {
            var report = new ClassificationEngine().AnalyzeRepository(dir);
            var inherited = report.Projects.Single(p => p.ProjectName == "Inherited");
            var explicitTfm = report.Projects.Single(p => p.ProjectName == "Explicit");
            Assert.Contains("netstandard2.0", inherited.CurrentTfms);
            Assert.Contains("net6.0", inherited.CurrentTfms);
            Assert.Contains("net8.0", inherited.CurrentTfms);
            Assert.DoesNotContain(inherited.CurrentTfms, t => t.Contains("$", StringComparison.Ordinal));
            Assert.Equal(new[] { "net6.0", "net8.0" }, explicitTfm.CurrentTfms.OrderBy(t => t, StringComparer.Ordinal).ToArray());
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }
}
