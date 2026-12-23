using System.Text.Json;
using System.Text.Json.Serialization;
using DotNetMigrator.Core.Catalog;

namespace DotNetMigrator.Core.Models;

/// <summary>
/// External JSON configuration. CLI flags override these values.
/// Recipe namespace mappings are extras only — not a default System.Web engine.
/// </summary>
public sealed class MigrationRecipe
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
    };

    [JsonPropertyName("targetFramework")]
    public string TargetFramework { get; set; } = "net10.0";

    [JsonPropertyName("sdkVersion")]
    public string SdkVersion { get; set; } = "10.0.x";

    [JsonPropertyName("useUpgradeAssistant")]
    public bool UseUpgradeAssistant { get; set; }

    [JsonPropertyName("upgradePackages")]
    public bool UpgradePackages { get; set; } = true;

    [JsonPropertyName("modernizeVeracodePipelines")]
    public bool ModernizeVeracodePipelines { get; set; } = true;

    [JsonPropertyName("enableYamlSnapshots")]
    public bool EnableYamlSnapshots { get; set; }

    [JsonPropertyName("runTests")]
    public bool RunTests { get; set; } = true;

    [JsonPropertyName("captureBaseline")]
    public bool CaptureBaseline { get; set; } = true;

    [JsonPropertyName("scaffoldWeb")]
    public bool ScaffoldWeb { get; set; }

    [JsonPropertyName("skipPackageAudit")]
    public bool SkipPackageAudit { get; set; }

    [JsonPropertyName("packageOverrides")]
    public Dictionary<string, string> PackageOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("catalogExtras")]
    public List<RoslynCatalogRule> CatalogExtras { get; set; } = [];

    /// <summary>
    /// Optional extras on top of the JSON catalog. Empty by default.
    /// </summary>
    [JsonPropertyName("namespaceMappings")]
    public Dictionary<string, string> NamespaceMappings { get; set; } = new(StringComparer.Ordinal);

    public static MigrationRecipe CreateDefault() => new();

    public static MigrationRecipe LoadOrDefault(string? recipePath)
    {
        if (string.IsNullOrWhiteSpace(recipePath))
        {
            return CreateDefault();
        }

        var fullPath = Path.GetFullPath(recipePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"Recipe file was not found: {fullPath}", fullPath);
        }

        var json = File.ReadAllText(fullPath);
        var recipe = JsonSerializer.Deserialize<MigrationRecipe>(json, SerializerOptions)
            ?? throw new InvalidOperationException($"Recipe file '{fullPath}' did not contain a valid configuration object.");

        recipe.TargetFramework = string.IsNullOrWhiteSpace(recipe.TargetFramework)
            ? "net10.0"
            : recipe.TargetFramework.Trim();
        recipe.SdkVersion = string.IsNullOrWhiteSpace(recipe.SdkVersion) ? "10.0.x" : recipe.SdkVersion.Trim();
        recipe.NamespaceMappings = Normalize(recipe.NamespaceMappings);
        recipe.PackageOverrides = Normalize(recipe.PackageOverrides);
        recipe.CatalogExtras ??= [];
        return recipe;
    }

    public IReadOnlyList<(string From, string To)> GetOrderedNamespaceMappings()
    {
        return NamespaceMappings
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
            .Select(pair => (From: pair.Key.Trim().TrimEnd('.'), To: pair.Value.Trim().TrimEnd('.')))
            .OrderByDescending(pair => pair.From.Length)
            .ToArray();
    }

    private static Dictionary<string, string> Normalize(Dictionary<string, string>? mappings)
    {
        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (mappings is null)
        {
            return normalized;
        }

        foreach (var pair in mappings)
        {
            if (string.IsNullOrWhiteSpace(pair.Key) || string.IsNullOrWhiteSpace(pair.Value))
            {
                continue;
            }

            normalized[pair.Key.Trim()] = pair.Value.Trim();
        }

        return normalized;
    }
}
