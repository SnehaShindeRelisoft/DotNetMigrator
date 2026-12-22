using System.Xml.Linq;
using DotNetMigrator.Core.Infrastructure;

namespace DotNetMigrator.Core.ProjectSystem;

/// <summary>
/// Stops NETSDK1013 ("TargetFramework value ''") from MSBuild functions and pack
/// when TFM is empty (design-time, outer pack, Directory.Packages.props in VS).
/// </summary>
internal static class EmptyTfmGuards
{
    public static int ApplyAll(string repositoryPath, string requestedTfm)
    {
        var tfm = TfmPinning.ResolveTfm(requestedTfm, windows: false);
        var updated = 0;
        foreach (var file in EnumerateMsbuildXml(repositoryPath))
        {
            if (ApplyFile(file, tfm))
            {
                updated++;
            }
        }

        return updated;
    }

    internal static bool ApplyFile(string path, string tfm)
    {
        XDocument doc;
        try
        {
            doc = CsprojXml.Load(path);
        }
        catch
        {
            return false;
        }

        if (doc.Root is null)
        {
            return false;
        }

        var changed = GuardCompatibleConditions(doc);
        var name = Path.GetFileName(path);
        if (name.Equals("Directory.Packages.props", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Directory.Build.props", StringComparison.OrdinalIgnoreCase)
            || name.Equals("Directory.Build.targets", StringComparison.OrdinalIgnoreCase))
        {
            changed |= EnsureEmptyTfmFallback(doc, tfm);
        }

        if (changed)
        {
            doc.Save(path);
        }

        return changed;
    }

    internal static string GuardCondition(string condition)
    {
        if (string.IsNullOrWhiteSpace(condition)
            || !condition.Contains("IsTargetFrameworkCompatible", StringComparison.OrdinalIgnoreCase))
        {
            return condition;
        }

        if (condition.Contains("'$(TargetFramework)' != ''", StringComparison.Ordinal)
            || condition.Contains("'$(TargetFramework)'!=''", StringComparison.OrdinalIgnoreCase))
        {
            return condition;
        }

        return "'$(TargetFramework)' != '' and " + condition.Trim();
    }

    private static bool GuardCompatibleConditions(XDocument doc)
    {
        var changed = false;
        foreach (var element in doc.Descendants())
        {
            foreach (var attribute in element.Attributes().ToArray())
            {
                if (!attribute.Name.LocalName.Equals("Condition", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var next = GuardCondition(attribute.Value);
                if (!next.Equals(attribute.Value, StringComparison.Ordinal))
                {
                    attribute.Value = next;
                    changed = true;
                }
            }
        }

        return changed;
    }

    private static bool EnsureEmptyTfmFallback(XDocument doc, string tfm)
    {
        if (doc.Root is null)
        {
            return false;
        }

        var ns = doc.Root.Name.Namespace;
        var already = CsprojXml.Locals(doc, "TargetFramework")
            .Any(el => (el.Attribute("Condition")?.Value ?? string.Empty)
                .Contains("'$(TargetFramework)' == ''", StringComparison.Ordinal));
        if (already)
        {
            return AddPackGuard(doc, ns);
        }

        var group = doc.Root.Elements()
            .FirstOrDefault(el =>
                el.Name.LocalName == "PropertyGroup"
                && !el.Attributes().Any(a => a.Name.LocalName.Equals("Condition", StringComparison.OrdinalIgnoreCase)))
            ?? new XElement(ns + "PropertyGroup");

        if (group.Parent is null)
        {
            doc.Root.AddFirst(group);
        }

        group.Add(new XElement(ns + "TargetFramework", tfm,
            new XAttribute("Condition", "'$(TargetFramework)' == ''")));
        AddPackGuard(doc, ns);
        return true;
    }

    private static bool AddPackGuard(XDocument doc, XNamespace ns)
    {
        if (!CsprojXml.Locals(doc, "GeneratePackageOnBuild").Any())
        {
            return false;
        }

        if (CsprojXml.Locals(doc, "GeneratePackageOnBuild")
            .Any(el => (el.Attribute("Condition")?.Value ?? string.Empty)
                .Contains("'$(TargetFramework)' == ''", StringComparison.Ordinal)))
        {
            return false;
        }

        var group = CsprojXml.Locals(doc, "GeneratePackageOnBuild").First().Parent
            ?? doc.Root!;
        group.Add(new XElement(ns + "GeneratePackageOnBuild", "false",
            new XAttribute("Condition", "'$(TargetFramework)' == ''")));
        return true;
    }

    private static IEnumerable<string> EnumerateMsbuildXml(string repositoryPath)
    {
        var root = Path.GetFullPath(repositoryPath);
        foreach (var pattern in new[] { "*.props", "*.targets", "*.csproj", "*.vbproj", "*.fsproj" })
        {
            foreach (var file in Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories))
            {
                if (!ProjectFileDiscovery.IsIgnoredPath(root, file))
                {
                    yield return file;
                }
            }
        }
    }
}
