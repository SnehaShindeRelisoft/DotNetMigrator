using System.Xml.Linq;

namespace DotNetMigrator.Core.Infrastructure;

internal static class CsprojXml
{
    public static XDocument Load(string path) => XDocument.Load(path);

    public static IEnumerable<XElement> Locals(XContainer container, string localName) =>
        container.Descendants().Where(el => el.Name.LocalName.Equals(localName, StringComparison.Ordinal));

    public static string Attr(XElement element, string name) =>
        ((string?)element.Attribute(name))?.Trim() ?? string.Empty;

    public static bool IsSdkStyle(XDocument doc) =>
        doc.Root?.Attribute("Sdk") is not null;

    public static bool HasLegacyToolsVersion(XDocument doc) =>
        doc.Root?.Attribute("ToolsVersion") is not null;

    public static bool EqualsIgnore(string? left, string right) =>
        string.Equals(left?.Trim(), right, StringComparison.OrdinalIgnoreCase);
}
