using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.ProjectSystem;

namespace DotNetMigrator.Core.Phases;

/// <summary>
/// Phase 2 wrapper: SDK-style, TFM pin, packages.config, package map, restore.
/// </summary>
public sealed class StructuringPhase
{
    public StructuringResult Execute(string targetDirectory, MigrationSettings settings) =>
        new ProjectSystemMigrator().Execute(targetDirectory, settings);

    public int Execute(string targetDirectory, MigrationRecipe recipe)
    {
        var settings = new MigrationSettings
        {
            TargetFramework = recipe.TargetFramework,
            UpgradePackages = recipe.UpgradePackages,
            Recipe = recipe,
        };

        return Execute(targetDirectory, settings).ProjectsConverted;
    }
}
