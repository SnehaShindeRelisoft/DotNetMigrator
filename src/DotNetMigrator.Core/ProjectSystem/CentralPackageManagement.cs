using System.Xml.Linq;
using DotNetMigrator.Core.Infrastructure;
using DotNetMigrator.Core.Packages;

namespace DotNetMigrator.Core.ProjectSystem;

internal static class CentralPackageManagement
{
    public static bool IsEnabled(string repositoryPath) =>
        FindDirectoryPackagesProps(repositoryPath) is not null;

    public static string? FindDirectoryPackagesProps(string startDirectory)
    {
        var dir = new DirectoryInfo(Path.GetFullPath(startDirectory));
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "Directory.Packages.props");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        return null;
    }

    public static int StripVersionsFromProject(XDocument doc)
    {
        var stripped = 0;
        foreach (var reference in CsprojXml.Locals(doc, "PackageReference").ToArray())
        {
            if (reference.Attribute("Version") is not null)
            {
                reference.Attribute("Version")!.Remove();
                stripped++;
            }

            foreach (var child in CsprojXml.Locals(reference, "Version").ToArray())
            {
                child.Remove();
                stripped++;
            }
        }

        return stripped;
    }

    public static int ApplyMapToDirectoryPackages(
        string repositoryPath,
        PackageMap packageMap,
        bool upgradePackages,
        IReadOnlyDictionary<string, string> packageOverrides)
    {
        var propsPath = FindDirectoryPackagesProps(repositoryPath);
        if (propsPath is null || !upgradePackages)
        {
            return 0;
        }

        var doc = CsprojXml.Load(propsPath);
        if (doc.Root is null)
        {
            return 0;
        }

        var changed = 0;
        foreach (var item in CsprojXml.Locals(doc, "PackageVersion").ToArray())
        {
            var id = CsprojXml.Attr(item, "Include");
            if (id.Length == 0)
            {
                continue;
            }

            if (packageMap.ShouldRemove(id))
            {
                item.Remove();
                changed++;
                continue;
            }

            var mappedId = packageMap.ResolveId(id);
            if (!mappedId.Equals(id, StringComparison.OrdinalIgnoreCase))
            {
                item.SetAttributeValue("Include", mappedId);
                id = mappedId;
                changed++;
            }

            var current = CsprojXml.Attr(item, "Version");
            var next = PackagesConfigConverter.ResolveVersion(
                id,
                current,
                packageMap,
                upgradePackages,
                packageOverrides);
            if (!string.IsNullOrWhiteSpace(next) && !next.Equals(current, StringComparison.OrdinalIgnoreCase))
            {
                item.SetAttributeValue("Version", next);
                changed++;
            }
        }

        if (changed > 0)
        {
            doc.Save(propsPath);
        }

        return changed;
    }

    public static int StripVersionsFromAllProjects(string repositoryPath)
    {
        var stripped = 0;
        foreach (var csproj in ProjectFileDiscovery.EnumerateProjectFiles(repositoryPath))
        {
            if (!CentralPackageManagement.IsEnabled(Path.GetDirectoryName(csproj)!))
            {
                continue;
            }

            var doc = CsprojXml.Load(csproj);
            if (StripVersionsFromProject(doc) == 0)
            {
                continue;
            }

            doc.Save(csproj);
            stripped++;
        }

        return stripped;
    }
}
