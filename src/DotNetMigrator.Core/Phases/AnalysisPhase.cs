using DotNetMigrator.Core.Validation;

namespace DotNetMigrator.Core.Phases;

/// <summary>
/// Phase 1: classify projects and list blockers. Does not write files.
/// </summary>
public sealed class AnalysisPhase
{
    private readonly ClassificationEngine _engine = new();

    public AnalysisReport Execute(string repositoryPath) => _engine.AnalyzeRepository(repositoryPath);

    public static void RenderReport(AnalysisReport report)
    {
        Console.WriteLine();
        Console.WriteLine("=== Phase 1: Analysis (no file writes) ===");
        Console.WriteLine($"Repository: {report.RepositoryPath}");
        Console.WriteLine($"Projects: {report.Projects.Count}  Upgradable: {report.UpgradableCount}  Unsupported: {report.UnsupportedCount}");
        Console.WriteLine($"Assessment: {report.Assessment}");
        Console.WriteLine();

        if (report.Projects.Count == 0)
        {
            Console.WriteLine("No .csproj/.vbproj files found.");
            return;
        }

        foreach (var project in report.Projects)
        {
            var mark = project.IsUpgradable ? "[UPGRADABLE]" : "[UNSUPPORTED]";
            Console.WriteLine($"{mark} {project.ProjectName}");
            Console.WriteLine($"  Path       : {project.ProjectPath}");
            Console.WriteLine($"  Structure  : {project.Structure}");
            Console.WriteLine($"  Type       : {project.Type}");
            Console.WriteLine($"  TFM(s)     : {(project.CurrentTfms.Count == 0 ? "(none)" : string.Join(", ", project.CurrentTfms))}");
            Console.WriteLine($"  packages.config : {(project.HasPackagesConfig ? "yes" : "no")}");
            if (project.FrameworkOnlyReferences.Count > 0)
            {
                Console.WriteLine($"  Framework-only : {string.Join(", ", project.FrameworkOnlyReferences)}");
            }
            if (project.Dependencies.Count > 0)
            {
                Console.WriteLine($"  Packages   : {string.Join(", ", project.Dependencies)}");
            }

            foreach (var note in project.Notes)
            {
                Console.WriteLine($"  Note       : {note}");
            }

            foreach (var blocker in project.Blockers)
            {
                Console.WriteLine($"  Blocker    : {blocker.BlockerName}");
                Console.WriteLine($"    Evidence : {blocker.Evidence}");
                Console.WriteLine($"    Reason   : {blocker.Reason}");
            }

            Console.WriteLine();
        }

        if (report.UnsupportedCount > 0)
        {
            Console.WriteLine("Migration must STOP for this repository (out of scope). Do not convert.");
        }
    }
}
