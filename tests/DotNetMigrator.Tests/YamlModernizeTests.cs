using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.Phases;
using Xunit;

namespace DotNetMigrator.Tests;

public sealed class YamlModernizeTests
{
    [Fact]
    public void Pins_sdk_version_and_leaves_veracode_task()
    {
        var copy = Path.Combine(Path.GetTempPath(), "dnm-yaml-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copy);
        File.Copy(
            Path.Combine(RepoPaths.Root, "fixtures", "ci-yaml", "azure-pipelines.yml"),
            Path.Combine(copy, "azure-pipelines.yml"));

        try
        {
            var settings = new MigrationSettings
            {
                SdkVersion = "10.0.x",
                ModernizeVeracodePipelines = true,
                Recipe = MigrationRecipe.CreateDefault(),
            };

            var result = new YamlModernizePhase().Execute(copy, settings);
            Assert.Equal(1, result.FilesTouched);

            var actual = File.ReadAllText(Path.Combine(copy, "azure-pipelines.yml")).Replace("\r\n", "\n");
            var expected = File.ReadAllText(Path.Combine(RepoPaths.Root, "fixtures", "ci-yaml", "expected-azure-pipelines.yml"))
                .Replace("\r\n", "\n");
            Assert.Equal(expected, actual);
        }
        finally
        {
            Directory.Delete(copy, recursive: true);
        }
    }

    [Fact]
    public void Missing_yaml_does_not_fail()
    {
        var copy = Path.Combine(Path.GetTempPath(), "dnm-noyaml-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copy);
        try
        {
            var result = new YamlModernizePhase().Execute(copy, new MigrationSettings
            {
                SdkVersion = "10.0.x",
                ModernizeVeracodePipelines = true,
                Recipe = MigrationRecipe.CreateDefault(),
            });
            Assert.Equal(0, result.FilesTouched);
            Assert.Contains(result.Notes, n => n.Contains("continues", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(copy, recursive: true);
        }
    }
}
