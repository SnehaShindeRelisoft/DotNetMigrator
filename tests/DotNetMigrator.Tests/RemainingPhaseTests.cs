using DotNetMigrator.AI;
using DotNetMigrator.Core.Catalog;
using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.Phases;
using DotNetMigrator.Core.Validation;
using Xunit;

namespace DotNetMigrator.Tests;

public sealed class RemainingPhaseTests
{
    [Fact]
    public void Catalog_reports_httpcontext_current_instead_of_rewriting_it()
    {
        var leftovers = RoslynRuleCatalog.LoadDefault()
            .Match("CS0117", "HttpContext does not contain a definition for Current", "net10.0", "Web")
            .Where(rule => rule.Kind == "report-only")
            .Select(rule => rule.Leftover)
            .ToArray();

        Assert.Contains(leftovers, text => text != null && text.Contains("HttpContext.Current", StringComparison.Ordinal));
    }

    [Fact]
    public void Catalog_sqlclient_rule_matches_namespace_error()
    {
        var match = RoslynRuleCatalog.LoadDefault()
            .Match("CS0234", "The type or namespace name 'SqlClient' does not exist in the namespace 'System.Data' (are you missing a using directive for 'System.Data.SqlClient'?)", "net10.0", "ClassLibrary")
            .ToArray();
        Assert.Contains(match, rule => rule.Id == "sqlclient-package-move" && rule.Kind == "replace-using");
    }

    [Fact]
    public void Web_scaffold_writes_host_stub_and_appsettings_for_mvc5()
    {
        var copy = RepoPaths.CopyFixture("mvc5-sample");
        try
        {
            var analysis = new ClassificationEngine().AnalyzeRepository(copy);
            Assert.Contains(analysis.Projects[0].Notes, n => n.Contains("MVC", StringComparison.OrdinalIgnoreCase));

            var result = new WebScaffoldPhase().Execute(copy, analysis, new MigrationSettings
            {
                ScaffoldWeb = true,
                Recipe = MigrationRecipe.CreateDefault(),
            });

            Assert.True(result.FilesWritten >= 2, string.Join("; ", result.Notes));
            Assert.True(File.Exists(Path.Combine(copy, "Program.cs")));
            Assert.Contains("SiteName", File.ReadAllText(Path.Combine(copy, "appsettings.json")), StringComparison.Ordinal);
            Assert.Contains(result.Leftovers, item => item.Contains("session", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            TryDelete(copy);
        }
    }

    [Fact]
    public async Task Skip_ai_leaves_compiler_errors_unfixed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dnm-p5-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Broken.csproj"),
            """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(dir, "Broken.cs"), "class Broken { int x = NoSuchType.Value; }\n");
        try
        {
            var result = await new ValidationPhase(new StubFixClient(true, "class Broken { }"))
                .ExecuteAsync(dir, new MigrationSettings
                {
                    SkipAi = true,
                    RunTests = false,
                    Recipe = MigrationRecipe.CreateDefault(),
                });

            Assert.False(result.FinalBuildSucceeded);
            Assert.Equal(0, result.AiAttempts);
            Assert.Contains(result.RemainingErrors, e => e.Contains("error", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public async Task Empty_ai_fix_records_an_attempt_without_writing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "dnm-p5e-" + Guid.NewGuid().ToString("N"));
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
            var result = await new ValidationPhase(new StubFixClient(true, null))
                .ExecuteAsync(dir, new MigrationSettings
                {
                    SkipAi = false,
                    RunTests = false,
                    Recipe = MigrationRecipe.CreateDefault(),
                });

            Assert.False(result.FinalBuildSucceeded);
            Assert.True(result.AiAttempts >= 1);
            Assert.Contains(result.Notes, n => n.Contains("empty", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(original.Replace("\r\n", "\n"), File.ReadAllText(cs).Replace("\r\n", "\n"));
        }
        finally
        {
            TryDelete(dir);
        }
    }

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
