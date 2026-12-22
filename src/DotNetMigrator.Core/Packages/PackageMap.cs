using System.Text.Json;
using System.Text.Json.Serialization;

namespace DotNetMigrator.Core.Packages;

public sealed class PackageMap
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    [JsonPropertyName("versions")]
    public Dictionary<string, string> Versions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("replacements")]
    public Dictionary<string, string> Replacements { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("remove")]
    public List<string> Remove { get; set; } = [];

    public static PackageMap LoadDefault() => Load(DataFile.Resolve("package-map.json"));

    public static PackageMap Load(string path)
    {
        var json = File.ReadAllText(path);
        var map = JsonSerializer.Deserialize<PackageMap>(json, JsonOptions)
            ?? throw new InvalidOperationException($"Package map '{path}' is empty.");

        map.Versions = new Dictionary<string, string>(map.Versions, StringComparer.OrdinalIgnoreCase);
        map.Replacements = new Dictionary<string, string>(map.Replacements, StringComparer.OrdinalIgnoreCase);
        return map;
    }

    public string? MappedVersion(string packageId)
    {
        return Versions.TryGetValue(packageId, out var version) ? version : null;
    }

    public bool ShouldRemove(string packageId) =>
        Remove.Any(id => id.Equals(packageId, StringComparison.OrdinalIgnoreCase));

    public string ResolveId(string packageId) =>
        Replacements.TryGetValue(packageId, out var replacement) ? replacement : packageId;
}
