using System.Text.Json;
using System.Text.Json.Serialization;
using DotNetMigrator.Core.Models;

namespace DotNetMigrator.Core.Catalog;

public sealed class RoslynRuleCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    [JsonPropertyName("rules")]
    public List<RoslynCatalogRule> Rules { get; set; } = [];

    public static RoslynRuleCatalog LoadDefault() => Load(DataFile.Resolve("roslyn-rules.json"));

    public static RoslynRuleCatalog Load(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<RoslynRuleCatalog>(json, JsonOptions)
            ?? new RoslynRuleCatalog();
    }

    public RoslynRuleCatalog Merge(IEnumerable<RoslynCatalogRule> extras)
    {
        var merged = new RoslynRuleCatalog();
        merged.Rules.AddRange(Rules);
        foreach (var extra in extras)
        {
            if (string.IsNullOrWhiteSpace(extra.Id))
            {
                continue;
            }

            merged.Rules.RemoveAll(rule => rule.Id.Equals(extra.Id, StringComparison.OrdinalIgnoreCase));
            merged.Rules.Add(extra);
        }

        return merged;
    }

    public IEnumerable<RoslynCatalogRule> Match(string diagnosticId, string message, string tfm, string projectType)
    {
        foreach (var rule in Rules)
        {
            if (!rule.Matches(diagnosticId, message, tfm, projectType))
            {
                continue;
            }

            yield return rule;
        }
    }
}

public sealed class RoslynCatalogRule
{
    public string Id { get; set; } = string.Empty;

    public List<string> DiagnosticIds { get; set; } = [];

    public string? Symbol { get; set; }

    public List<string> Tfms { get; set; } = [];

    public List<string> ProjectTypes { get; set; } = ["*"];

    public string Kind { get; set; } = "report-only";

    public string? From { get; set; }

    public string? To { get; set; }

    public string? AddUsing { get; set; }

    public string? Leftover { get; set; }

    public bool Matches(string diagnosticId, string message, string tfm, string projectType)
    {
        if (DiagnosticIds.Count > 0
            && !DiagnosticIds.Any(id => id.Equals(diagnosticId, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (Tfms.Count > 0 && !Tfms.Any(item => item.Equals(tfm, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (ProjectTypes.Count > 0
            && !ProjectTypes.Any(item => item == "*" || item.Equals(projectType, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(Symbol)
            && !MessageContainsSymbol(message, Symbol)
            && (From is null || message.IndexOf(From, StringComparison.OrdinalIgnoreCase) < 0))
        {
            return false;
        }

        return true;
    }

    private static bool MessageContainsSymbol(string message, string symbol)
    {
        if (message.Contains(symbol, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Compiler messages often split member access into separate quoted tokens, e.g.
        // "'HttpContext' does not contain a definition for 'Current'".
        var segments = symbol.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return segments.Length > 1
            && segments.All(segment => message.Contains(segment, StringComparison.OrdinalIgnoreCase));
    }
}
