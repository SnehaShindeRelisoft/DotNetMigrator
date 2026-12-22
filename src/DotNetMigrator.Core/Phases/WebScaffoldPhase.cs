using System.Xml.Linq;
using DotNetMigrator.Core.Infrastructure;
using DotNetMigrator.Core.Models;
using DotNetMigrator.Core.Validation;

namespace DotNetMigrator.Core.Phases;

/// <summary>
/// Phase 4: optional MVC/Web API host stub + simple appSettings. Not a working clone.
/// </summary>
public sealed class WebScaffoldPhase
{
    public WebScaffoldResult Execute(string repositoryPath, AnalysisReport analysis, MigrationSettings settings)
    {
        var result = new WebScaffoldResult();
        var mvc = analysis.Projects.Any(project =>
            project.Notes.Any(note => note.Contains("MVC", StringComparison.OrdinalIgnoreCase)
                || note.Contains("Web API", StringComparison.OrdinalIgnoreCase)));

        if (!settings.ScaffoldWeb || !mvc)
        {
            result.Notes.Add("Web scaffold skipped (flag off or no MVC/Web API).");
            return result;
        }

        if (settings.DryRun)
        {
            result.Notes.Add("Dry-run: would write a Minimal ASP.NET Core host stub and appsettings.json from simple appSettings.");
            return result;
        }

        var webProjects = analysis.Projects.Where(project => project.Type == ProjectType.Web && project.IsUpgradable);
        foreach (var project in webProjects)
        {
            var dir = Path.GetDirectoryName(project.ProjectPath)!;
            var programPath = Path.Combine(dir, "Program.cs");
            if (!File.Exists(programPath))
            {
                File.WriteAllText(programPath, HostStub);
                result.FilesWritten++;
            }

            var webConfig = Path.Combine(dir, "Web.config");
            var appSettings = Path.Combine(dir, "appsettings.json");
            if (File.Exists(webConfig) && !File.Exists(appSettings))
            {
                var json = ConvertAppSettings(webConfig);
                File.WriteAllText(appSettings, json);
                result.FilesWritten++;
            }

            result.Leftovers.Add("Auth, HttpModules, session, and IIS pipeline were not migrated. See leftover report.");
        }

        return result;
    }

    private static string ConvertAppSettings(string webConfigPath)
    {
        try
        {
            var doc = XDocument.Load(webConfigPath);
            var pairs = doc.Descendants()
                .Where(el => el.Name.LocalName == "add" && el.Parent?.Name.LocalName == "appSettings")
                .Select(el => (
                    Key: ((string?)el.Attribute("key"))?.Trim() ?? string.Empty,
                    Value: ((string?)el.Attribute("value")) ?? string.Empty))
                .Where(pair => pair.Key.Length > 0)
                .ToArray();

            var inner = string.Join("," + Environment.NewLine,
                pairs.Select(pair => $"  \"{Escape(pair.Key)}\": \"{Escape(pair.Value)}\""));
            return "{" + Environment.NewLine + inner + Environment.NewLine + "}" + Environment.NewLine;
        }
        catch
        {
            return "{}" + Environment.NewLine;
        }
    }

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);

    private const string HostStub =
        """
        var builder = WebApplication.CreateBuilder(args);
        var app = builder.Build();
        app.MapGet("/", () => "DotNetMigrator host stub. Auth, modules, and session are leftovers.");
        app.Run();
        """;
}

public sealed class WebScaffoldResult
{
    public int FilesWritten { get; set; }

    public List<string> Leftovers { get; } = [];

    public List<string> Notes { get; } = [];
}
