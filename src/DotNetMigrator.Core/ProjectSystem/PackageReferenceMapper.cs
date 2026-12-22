using DotNetMigrator.Core.Infrastructure;
using DotNetMigrator.Core.Packages;

namespace DotNetMigrator.Core.ProjectSystem;

internal static class PackageReferenceMapper
{
    public static int Apply(
        string csprojPath,
        PackageMap packageMap,
        bool upgradePackages,
        IReadOnlyDictionary<string, string> packageOverrides,
        bool centralPackageManagement)
    {
        var doc = CsprojXml.Load(csprojPath);
        if (!CsprojXml.IsSdkStyle(doc) || doc.Root is null)
        {
            return 0;
        }

        var changed = 0;
        if (centralPackageManagement)
        {
            changed += CentralPackageManagement.StripVersionsFromProject(doc);
        }

        foreach (var reference in CsprojXml.Locals(doc, "PackageReference").ToArray())
        {
            var id = CsprojXml.Attr(reference, "Include");
            if (id.Length == 0)
            {
                continue;
            }

            if (packageMap.ShouldRemove(id))
            {
                reference.Remove();
                changed++;
                continue;
            }

            var mappedId = packageMap.ResolveId(id);
            if (!mappedId.Equals(id, StringComparison.OrdinalIgnoreCase))
            {
                reference.SetAttributeValue("Include", mappedId);
                id = mappedId;
                changed++;
            }

            if (centralPackageManagement)
            {
                continue;
            }

            var currentVersion = CsprojXml.Attr(reference, "Version");
            if (string.IsNullOrWhiteSpace(currentVersion))
            {
                currentVersion = CsprojXml.Locals(reference, "Version").FirstOrDefault()?.Value.Trim() ?? string.Empty;
            }

            var nextVersion = PackagesConfigConverter.ResolveVersion(
                id,
                currentVersion,
                packageMap,
                upgradePackages,
                packageOverrides);

            if (!string.IsNullOrWhiteSpace(nextVersion) && !nextVersion.Equals(currentVersion, StringComparison.OrdinalIgnoreCase))
            {
                reference.SetAttributeValue("Version", nextVersion);
                foreach (var child in CsprojXml.Locals(reference, "Version").ToArray())
                {
                    child.Remove();
                }

                changed++;
            }
        }

        if (changed > 0)
        {
            doc.Save(csprojPath);
        }

        return changed;
    }
}
