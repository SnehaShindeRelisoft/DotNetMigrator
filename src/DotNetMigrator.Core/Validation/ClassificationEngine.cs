using System.Xml.Linq;
using DotNetMigrator.Core.Infrastructure;

namespace DotNetMigrator.Core.Validation;

/// <summary>
/// Zero-write classification of projects: SDK vs legacy, TFM, type, packages.config, out-of-scope blockers.
/// </summary>
public sealed class ClassificationEngine
{
    private static readonly Guid AspNetWebApplicationGuid = Guid.Parse("349c5851-65df-11da-9384-00065b846f21");
    private static readonly Guid WcfServiceGuid = Guid.Parse("3d9ad99f-2412-4246-b90b-4eaa41c64699");

    public AnalysisReport AnalyzeRepository(string repositoryPath)
    {
        var fullPath = Path.GetFullPath(repositoryPath);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException($"Repository path not found: {fullPath}");
        }

        var projects = ProjectFileDiscovery.EnumerateProjectFiles(fullPath)
            .Select(ClassifyProject)
            .ToArray();

        return new AnalysisReport
        {
            RepositoryPath = fullPath,
            Projects = projects,
        };
    }

    public ProjectClassification ClassifyProject(string csprojPath)
    {
        var fullPath = Path.GetFullPath(csprojPath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"Project file not found: {fullPath}", fullPath);
        }

        var projectDirectory = Path.GetDirectoryName(fullPath)!;
        XDocument doc;
        try
        {
            doc = XDocument.Load(fullPath);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Invalid XML in project file '{fullPath}'.", ex);
        }

        var packagesConfigPath = Path.Combine(projectDirectory, "packages.config");
        var hasPackagesConfig = File.Exists(packagesConfigPath);
        var dependencies = ExtractDependencies(doc, packagesConfigPath);
        var notes = new List<string>();
        var blockers = DetectBlockers(doc, projectDirectory, dependencies, notes);
        var frameworkOnly = DetectFrameworkOnlyReferences(doc, dependencies);

        if (hasPackagesConfig)
        {
            notes.Add("packages.config present; later phases should convert to PackageReference.");
        }

        return new ProjectClassification
        {
            ProjectPath = fullPath,
            ProjectName = Path.GetFileNameWithoutExtension(fullPath),
            Structure = DetermineStructure(doc),
            Type = DetermineProjectType(doc, projectDirectory, dependencies),
            CurrentTfms = ExtractTargetFrameworks(doc, projectDirectory),
            Dependencies = dependencies,
            HasPackagesConfig = hasPackagesConfig,
            FrameworkOnlyReferences = frameworkOnly,
            Blockers = blockers,
            Notes = notes,
        };
    }

    private static ProjectStructure DetermineStructure(XDocument doc)
    {
        var root = doc.Root;
        if (root is null)
        {
            return ProjectStructure.Unknown;
        }

        if (root.Attribute("Sdk") is not null)
        {
            return ProjectStructure.ModernSdk;
        }

        if (root.Attribute("ToolsVersion") is not null)
        {
            return ProjectStructure.LegacyMsbuild;
        }

        return ProjectStructure.Unknown;
    }

    private static ProjectType DetermineProjectType(
        XDocument doc,
        string projectDirectory,
        IReadOnlyList<string> dependencies)
    {
        var outputType = LocalDescendants(doc, "OutputType").FirstOrDefault()?.Value.Trim() ?? string.Empty;
        var useWpf = EqualsIgnore(LocalDescendants(doc, "UseWPF").FirstOrDefault()?.Value, "true");
        var useWinForms = EqualsIgnore(LocalDescendants(doc, "UseWindowsForms").FirstOrDefault()?.Value, "true");

        if (dependencies.Any(IsTestPackage) || LocalDescendants(doc, "PackageReference").Any(el => IsTestPackage(IncludeValue(el))))
        {
            return ProjectType.Test;
        }

        if (useWpf || useWinForms || outputType.Equals("WinExe", StringComparison.OrdinalIgnoreCase)
            || dependencies.Any(d => d.Contains("WinForms", StringComparison.OrdinalIgnoreCase) || d.Contains("Wpf", StringComparison.OrdinalIgnoreCase)))
        {
            return ProjectType.Windows;
        }

        if (IsWebProject(doc, projectDirectory, dependencies))
        {
            return ProjectType.Web;
        }

        return outputType.ToLowerInvariant() switch
        {
            "exe" => ProjectType.Console,
            "library" => ProjectType.ClassLibrary,
            _ => ProjectType.ClassLibrary,
        };
    }

    private static bool IsWebProject(XDocument doc, string projectDirectory, IReadOnlyList<string> dependencies)
    {
        if (HasProjectTypeGuid(doc, AspNetWebApplicationGuid))
        {
            return true;
        }

        if (Directory.EnumerateFiles(projectDirectory, "*.aspx", SearchOption.TopDirectoryOnly).Any()
            || Directory.EnumerateFiles(projectDirectory, "*.cshtml", SearchOption.TopDirectoryOnly).Any()
            || File.Exists(Path.Combine(projectDirectory, "Web.config")))
        {
            return true;
        }

        if (HasReferenceContaining(doc, "System.Web") || HasReferenceContaining(doc, "Microsoft.AspNetCore"))
        {
            return true;
        }

        return dependencies.Any(d =>
            d.StartsWith("Microsoft.AspNet", StringComparison.OrdinalIgnoreCase)
            || d.StartsWith("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> ExtractTargetFrameworks(XDocument doc, string projectDirectory)
    {
        var inherited = ReadNearestDirectoryBuildTfms(projectDirectory);
        var declared = ReadDeclaredTfms(doc);
        var source = declared.Count > 0 ? declared : inherited.Tfms;
        var expanded = new List<string>();
        foreach (var token in source)
        {
            var value = ExpandMsbuildProperties(token, inherited.NetCoreFrameworks);
            foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part.Length > 0)
                {
                    expanded.Add(part);
                }
            }
        }

        return expanded.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<string> ReadDeclaredTfms(XDocument doc)
    {
        var tfms = new List<string>();
        foreach (var value in LocalDescendants(doc, "TargetFramework").Select(el => el.Value.Trim()))
        {
            if (value.Length > 0)
            {
                tfms.Add(value);
            }
        }

        foreach (var multi in LocalDescendants(doc, "TargetFrameworks").Select(el => el.Value))
        {
            tfms.AddRange(multi.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        foreach (var legacy in LocalDescendants(doc, "TargetFrameworkVersion").Select(el => el.Value.Trim()))
        {
            if (legacy.Length > 0)
            {
                tfms.Add(legacy);
            }
        }

        return tfms;
    }

    private static (string NetCoreFrameworks, List<string> Tfms) ReadNearestDirectoryBuildTfms(string projectDirectory)
    {
        var dir = new DirectoryInfo(Path.GetFullPath(projectDirectory));
        while (dir is not null)
        {
            var propsPath = Path.Combine(dir.FullName, "Directory.Build.props");
            if (File.Exists(propsPath))
            {
                try
                {
                    var props = XDocument.Load(propsPath);
                    var netCore = LocalDescendants(props, "NetCoreFrameworks").FirstOrDefault()?.Value.Trim() ?? string.Empty;
                    var tfms = ReadDeclaredTfms(props);
                    return (netCore, tfms);
                }
                catch
                {
                    return (string.Empty, []);
                }
            }

            dir = dir.Parent;
        }

        return (string.Empty, []);
    }

    private static string ExpandMsbuildProperties(string value, string netCoreFrameworks)
    {
        if (string.IsNullOrWhiteSpace(value) || string.IsNullOrWhiteSpace(netCoreFrameworks))
        {
            return value;
        }

        return value.Replace("$(NetCoreFrameworks)", netCoreFrameworks, StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> ExtractDependencies(XDocument doc, string packagesConfigPath)
    {
        var deps = new List<string>();
        foreach (var pkg in LocalDescendants(doc, "PackageReference"))
        {
            var id = IncludeValue(pkg);
            if (id.Length > 0)
            {
                deps.Add(id);
            }
        }

        if (File.Exists(packagesConfigPath))
        {
            try
            {
                var packagesDoc = XDocument.Load(packagesConfigPath);
                foreach (var pkg in LocalDescendants(packagesDoc, "package"))
                {
                    var id = (string?)pkg.Attribute("id");
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        deps.Add(id.Trim());
                    }
                }
            }
            catch
            {
                // packages.config is advisory; classification still proceeds
            }
        }

        return deps.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<MigrationBlocker> DetectBlockers(
        XDocument doc,
        string projectDirectory,
        IReadOnlyList<string> dependencies,
        List<string> notes)
    {
        var blockers = new List<MigrationBlocker>();

        var aspxFiles = EnumerateTopAndContent(projectDirectory, doc, ".aspx", ".ascx", ".master");
        if (aspxFiles.Count > 0)
        {
            blockers.Add(new MigrationBlocker
            {
                BlockerName = "WebForms",
                Evidence = string.Join(", ", aspxFiles.Take(5)),
                Reason = "WebForms (.aspx / viewstate / page lifecycle) is out of scope. Analyze must stop, not convert.",
            });
        }

        var asmxFiles = EnumerateTopAndContent(projectDirectory, doc, ".asmx");
        if (asmxFiles.Count > 0 || HasReferenceContaining(doc, "System.Web.Services"))
        {
            blockers.Add(new MigrationBlocker
            {
                BlockerName = "ASMX",
                Evidence = asmxFiles.Count > 0 ? string.Join(", ", asmxFiles.Take(5)) : "System.Web.Services",
                Reason = "ASMX web services are out of scope.",
            });
        }

        if (HasProjectTypeGuid(doc, WcfServiceGuid)
            || HasReferenceContaining(doc, "System.ServiceModel")
            || Directory.EnumerateFiles(projectDirectory, "*.svc", SearchOption.TopDirectoryOnly).Any())
        {
            blockers.Add(new MigrationBlocker
            {
                BlockerName = "WCF",
                Evidence = "System.ServiceModel / .svc / WCF project type",
                Reason = "WCF is out of scope (especially sessions, transactions, wsHttp).",
            });
        }

        if (HasReferenceContaining(doc, "System.Runtime.Remoting"))
        {
            blockers.Add(new MigrationBlocker
            {
                BlockerName = "Remoting",
                Evidence = "System.Runtime.Remoting",
                Reason = "Remoting and AppDomains are out of scope.",
            });
        }

        if (dependencies.Any(d => d.Equals("Microsoft.AspNet.Mvc", StringComparison.OrdinalIgnoreCase))
            || HasReferenceContaining(doc, "System.Web.Mvc")
            || HasReferenceContaining(doc, "Microsoft.AspNet.Mvc"))
        {
            notes.Add("ASP.NET MVC 5 detected: best-effort only (host stub later, not a full rewrite).");
        }

        if (dependencies.Any(d => d.Equals("Microsoft.AspNet.WebApi", StringComparison.OrdinalIgnoreCase)
                || d.StartsWith("Microsoft.AspNet.WebApi.", StringComparison.OrdinalIgnoreCase))
            || HasReferenceContaining(doc, "System.Web.Http"))
        {
            notes.Add("ASP.NET Web API 2 detected: best-effort only.");
        }

        if (dependencies.Any(IsEf6) || HasReferenceContaining(doc, "System.Data.Entity"))
        {
            blockers.Add(new MigrationBlocker
            {
                BlockerName = "EF6",
                Evidence = "EntityFramework / System.Data.Entity",
                Reason = "EF6 is Framework-only. Migrate to EF Core separately; this tool will not rewrite the data layer.",
            });
        }

        return blockers
            .GroupBy(b => b.BlockerName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    private static List<string> DetectFrameworkOnlyReferences(XDocument doc, IReadOnlyList<string> dependencies)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var el in LocalDescendants(doc, "Reference"))
        {
            var include = IncludeValue(el);
            var simple = include.Split(',')[0].Trim();
            if (IsFrameworkOnlyAssembly(simple))
            {
                found.Add(simple);
            }
        }

        foreach (var dep in dependencies)
        {
            if (IsEf6(dep) || dep.Equals("Microsoft.AspNet.Mvc", StringComparison.OrdinalIgnoreCase))
            {
                found.Add(dep);
            }
        }

        return found.OrderBy(item => item, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsFrameworkOnlyAssembly(string simpleName) =>
        simpleName.Equals("System.Web", StringComparison.OrdinalIgnoreCase)
        || simpleName.StartsWith("System.Web.", StringComparison.OrdinalIgnoreCase)
        || simpleName.Equals("System.ServiceModel", StringComparison.OrdinalIgnoreCase)
        || simpleName.StartsWith("System.ServiceModel.", StringComparison.OrdinalIgnoreCase)
        || simpleName.Equals("System.Runtime.Remoting", StringComparison.OrdinalIgnoreCase)
        || simpleName.Equals("System.Data.Entity", StringComparison.OrdinalIgnoreCase)
        || simpleName.Equals("EntityFramework", StringComparison.OrdinalIgnoreCase);

    private static bool IsEf6(string id) =>
        id.Equals("EntityFramework", StringComparison.OrdinalIgnoreCase)
        && !id.Contains("Core", StringComparison.OrdinalIgnoreCase);

    private static List<string> EnumerateTopAndContent(string projectDirectory, XDocument doc, params string[] extensions)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ext in extensions)
        {
            foreach (var file in Directory.EnumerateFiles(projectDirectory, "*" + ext, SearchOption.AllDirectories))
            {
                if (!ProjectFileDiscovery.IsIgnoredPath(projectDirectory, file))
                {
                    found.Add(Path.GetFileName(file));
                }
            }
        }

        foreach (var el in LocalDescendants(doc, "Content").Concat(LocalDescendants(doc, "Compile")).Concat(LocalDescendants(doc, "None")))
        {
            var include = IncludeValue(el);
            if (extensions.Any(ext => include.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
            {
                found.Add(Path.GetFileName(include));
            }
        }

        return found.ToList();
    }

    private static bool HasProjectTypeGuid(XDocument doc, Guid guid)
    {
        var raw = LocalDescendants(doc, "ProjectTypeGuids").FirstOrDefault()?.Value ?? string.Empty;
        return raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => Guid.TryParse(token.Trim('{', '}'), out var parsed) ? parsed : Guid.Empty)
            .Any(parsed => parsed == guid);
    }

    private static bool HasReferenceContaining(XDocument doc, string token) =>
        LocalDescendants(doc, "Reference").Any(el =>
            IncludeValue(el).Contains(token, StringComparison.OrdinalIgnoreCase));

    private static bool IsTestPackage(string id) =>
        id.Contains("xunit", StringComparison.OrdinalIgnoreCase)
        || id.Contains("nunit", StringComparison.OrdinalIgnoreCase)
        || id.Contains("mstest", StringComparison.OrdinalIgnoreCase)
        || id.Contains("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<XElement> LocalDescendants(XContainer container, string localName) =>
        container.Descendants().Where(el => el.Name.LocalName.Equals(localName, StringComparison.Ordinal));

    private static string IncludeValue(XElement element) =>
        ((string?)element.Attribute("Include"))?.Trim() ?? string.Empty;

    private static bool EqualsIgnore(string? left, string right) =>
        string.Equals(left?.Trim(), right, StringComparison.OrdinalIgnoreCase);
}
