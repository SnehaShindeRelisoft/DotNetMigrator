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
    public void YAML_snapshots_are_written_when_enabled()
    {
        var copy = Path.Combine(Path.GetTempPath(), "dnm-yamlsnap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copy);
        File.Copy(
            Path.Combine(RepoPaths.Root, "fixtures", "ci-yaml", "azure-pipelines.yml"),
            Path.Combine(copy, "azure-pipelines.yml"));
        try
        {
            var result = new YamlModernizePhase().Execute(copy, new MigrationSettings
            {
                SdkVersion = "10.0.x",
                EnableYamlSnapshots = true,
                Recipe = MigrationRecipe.CreateDefault(),
            });

            Assert.Equal(1, result.FilesTouched);
            var snapshots = Path.Combine(copy, ".dotnetmigrator", "yaml-snapshots");
            Assert.True(File.Exists(Path.Combine(snapshots, "original", "azure-pipelines.yml")));
            Assert.True(File.Exists(Path.Combine(snapshots, "updated", "azure-pipelines.yml")));
        }
        finally
        {
            Directory.Delete(copy, recursive: true);
        }
    }

    [Fact]
    public void Disabled_yaml_modernization_leaves_file_untouched()
    {
        var copy = Path.Combine(Path.GetTempPath(), "dnm-yamloff-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copy);
        var pipeline = Path.Combine(copy, "azure-pipelines.yml");
        File.Copy(
            Path.Combine(RepoPaths.Root, "fixtures", "ci-yaml", "azure-pipelines.yml"),
            pipeline);
        try
        {
            var original = File.ReadAllText(pipeline);
            var result = new YamlModernizePhase().Execute(copy, new MigrationSettings
            {
                SdkVersion = "10.0.x",
                ModernizeVeracodePipelines = false,
                Recipe = MigrationRecipe.CreateDefault(),
            });

            Assert.Equal(0, result.FilesTouched);
            Assert.Equal(original, File.ReadAllText(pipeline));
            Assert.Contains(result.Notes, note => note.Contains("disabled", StringComparison.OrdinalIgnoreCase));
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
