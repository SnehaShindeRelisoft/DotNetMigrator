using System.Xml.Linq;
using DotNetMigrator.Core.Infrastructure;

namespace DotNetMigrator.Core.ProjectSystem;

internal static class TfmPinning
{
    public static bool Pin(string csprojPath, string requestedTfm)
    {
        var doc = CsprojXml.Load(csprojPath);
        if (!CsprojXml.IsSdkStyle(doc) || doc.Root is null)
        {
            return false;
        }

        var useWindows = NeedsWindowsTfm(doc);
        var tfm = ResolveTfm(requestedTfm, useWindows);
        var changed = PinFrameworkElements(doc, tfm, injectIfMissing: true);

        foreach (var element in CsprojXml.Locals(doc, "SetTargetFramework").ToArray())
        {
            var next = "TargetFramework=" + tfm;
            if (!element.Value.Trim().Equals(next, StringComparison.OrdinalIgnoreCase))
            {
                element.Value = next;
                changed = true;
            }
        }

        foreach (var legacy in CsprojXml.Locals(doc, "TargetFrameworkVersion").ToArray())
        {
            legacy.Remove();
            changed = true;
        }

        if (changed)
        {
            doc.Save(csprojPath);
        }

        return changed;
    }

    public static string ResolveTfm(string requestedTfm, bool windows)
    {
        var tfm = string.IsNullOrWhiteSpace(requestedTfm) ? "net10.0" : requestedTfm.Trim();
        if (windows && tfm.Equals("net10.0", StringComparison.OrdinalIgnoreCase))
        {
            return "net10.0-windows";
        }

        return tfm;
    }

    internal static bool PinFrameworkElements(XDocument doc, string tfm, bool injectIfMissing)
    {
        if (doc.Root is null)
        {
            return false;
        }

        var ns = doc.Root.Name.Namespace;
        var changed = false;

        foreach (var element in CsprojXml.Locals(doc, "TargetFrameworks").ToArray())
        {
            element.Name = ns + "TargetFramework";
            element.Value = tfm;
            changed = true;
        }

        var frameworks = CsprojXml.Locals(doc, "TargetFramework").ToArray();
        if (frameworks.Length == 0)
        {
            if (!injectIfMissing)
            {
                return changed;
            }

            var group = FindOrCreatePropertyGroup(doc.Root);
            group.AddFirst(new XElement(ns + "TargetFramework", tfm));
            return true;
        }

        if (NeedsPin(frameworks[0].Value, tfm))
        {
            frameworks[0].Value = tfm;
            changed = true;
        }

        for (var i = 1; i < frameworks.Length; i++)
        {
            frameworks[i].Remove();
            changed = true;
        }

        return changed;
    }

    internal static bool NeedsPin(string current, string tfm)
    {
        var value = current.Trim();
        if (value.Equals(tfm, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return value.Contains('$', StringComparison.Ordinal)
            || value.Contains(';', StringComparison.Ordinal)
            || !value.Equals(tfm, StringComparison.OrdinalIgnoreCase);
    }

    private static XElement FindOrCreatePropertyGroup(XElement root)
    {
        var ns = root.Name.Namespace;
        var existing = root.Elements()
            .FirstOrDefault(el =>
                el.Name.LocalName == "PropertyGroup" &&
                !el.Attributes().Any(a => a.Name.LocalName.Equals("Condition", StringComparison.OrdinalIgnoreCase)));
        if (existing is not null)
        {
            return existing;
        }

        var created = new XElement(ns + "PropertyGroup");
        root.AddFirst(created);
        return created;
    }

    private static bool NeedsWindowsTfm(XDocument doc)
    {
        var outputType = CsprojXml.Locals(doc, "OutputType").FirstOrDefault()?.Value;
        return CsprojXml.EqualsIgnore(CsprojXml.Locals(doc, "UseWPF").FirstOrDefault()?.Value, "true")
            || CsprojXml.EqualsIgnore(CsprojXml.Locals(doc, "UseWindowsForms").FirstOrDefault()?.Value, "true")
            || string.Equals(outputType, "WinExe", StringComparison.OrdinalIgnoreCase);
    }
}
