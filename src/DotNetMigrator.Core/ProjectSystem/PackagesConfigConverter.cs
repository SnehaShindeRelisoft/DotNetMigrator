using System.Xml.Linq;
using DotNetMigrator.Core.Infrastructure;
using DotNetMigrator.Core.Packages;

namespace DotNetMigrator.Core.ProjectSystem;

internal sealed record NuGetPackage(string Id, string Version);

internal static class PackagesConfigConverter
{
    public static IReadOnlyList<NuGetPackage> ReadPackages(string packagesConfigPath)
    {
        if (!File.Exists(packagesConfigPath))
        {
            return [];
        }

        try
        {
            var doc = XDocument.Load(packagesConfigPath);
            return CsprojXml.Locals(doc, "package")
                .Select(el => new NuGetPackage(
                    ((string?)el.Attribute("id"))?.Trim() ?? string.Empty,
                    ((string?)el.Attribute("version"))?.Trim() ?? string.Empty))
                .Where(pkg => pkg.Id.Length > 0 && pkg.Version.Length > 0)
                .ToArray();
        }
        catch
        {
            return [];
        }
    }

    public static bool Convert(
        string csprojPath,
        PackageMap packageMap,
        bool upgradePackages,
        IReadOnlyDictionary<string, string> packageOverrides)
    {
        var projectDirectory = Path.GetDirectoryName(csprojPath)!;
        var packagesConfig = Path.Combine(projectDirectory, "packages.config");
        if (!File.Exists(packagesConfig))
        {
            return false;
        }

        var doc = CsprojXml.Load(csprojPath);
        if (!CsprojXml.IsSdkStyle(doc) || doc.Root is null)
        {
            return false;
        }

        var existing = CsprojXml.Locals(doc, "PackageReference")
            .Select(el => CsprojXml.Attr(el, "Include"))
            .Where(id => id.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var itemGroup = new XElement("ItemGroup");
        var added = false;
        foreach (var package in ReadPackages(packagesConfig))
        {
            var id = packageMap.ResolveId(package.Id);
            if (packageMap.ShouldRemove(id) || existing.Contains(id))
            {
                continue;
            }

            var version = ResolveVersion(id, package.Version, packageMap, upgradePackages, packageOverrides);
            itemGroup.Add(new XElement("PackageReference",
                new XAttribute("Include", id),
                new XAttribute("Version", version)));
            existing.Add(id);
            added = true;
        }

        if (added)
        {
            doc.Root.Add(itemGroup);
            doc.Save(csprojPath);
        }

        File.Delete(packagesConfig);
        return true;
    }

    internal static string ResolveVersion(
        string packageId,
        string currentVersion,
        PackageMap packageMap,
        bool upgradePackages,
        IReadOnlyDictionary<string, string> packageOverrides)
    {
        if (packageOverrides.TryGetValue(packageId, out var overrideVersion) && !string.IsNullOrWhiteSpace(overrideVersion))
        {
            return overrideVersion.Trim();
        }

        if (upgradePackages)
        {
            var mapped = packageMap.MappedVersion(packageId);
            if (!string.IsNullOrWhiteSpace(mapped))
            {
                return mapped;
            }
        }

        return currentVersion;
    }
}
