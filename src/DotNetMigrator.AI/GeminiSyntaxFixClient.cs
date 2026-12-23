using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace DotNetMigrator.AI;

public sealed class GeminiSyntaxFixClient : ISyntaxFixClient
{
    public const string DefaultModel = "gemini-3.5-flash";
    private const string DefaultBaseUrl = "https://generativelanguage.googleapis.com/v1beta";
    private static readonly HashSet<string> AllowedThinkingLevels = new(StringComparer.OrdinalIgnoreCase)
    {
        "MINIMAL",
        "LOW",
        "MEDIUM",
        "HIGH",
        "XHIGH",
    };

    private readonly HttpClient? _httpClient;
    private readonly string? _apiKey;
    private readonly string _model;
    private readonly string _baseUrl;
    private readonly string? _thinkingLevel;

    public GeminiSyntaxFixClient(
        string? apiKey = null,
        string? model = null,
        HttpClient? httpClient = null,
        string? baseUrl = null)
    {
        _apiKey = apiKey
            ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY")
            ?? Environment.GetEnvironmentVariable("GOOGLE_API_KEY");
        _model = model is null
            ? Environment.GetEnvironmentVariable("GEMINI_MODEL")
                ?? Environment.GetEnvironmentVariable("GOOGLE_MODEL")
                ?? DefaultModel
            : string.IsNullOrWhiteSpace(model)
                ? DefaultModel
                : model.Trim();
        _baseUrl = (string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.Trim()).TrimEnd('/');
        _thinkingLevel = ResolveThinkingLevel(_model);

        if (!string.IsNullOrWhiteSpace(_apiKey))
        {
            _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(ResolveTimeoutSeconds()) };
        }
    }

    public bool IsAvailable => _httpClient is not null;

    public async Task<string?> RequestFixAsync(SyntaxFixRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_httpClient is null)
        {
            return null;
        }

        var generationConfig = new Dictionary<string, object?>();
        if (!string.IsNullOrWhiteSpace(_thinkingLevel))
        {
            generationConfig["thinkingConfig"] = new { thinkingLevel = _thinkingLevel };
        }

        var payload = new Dictionary<string, object?>
        {
            ["systemInstruction"] = new
            {
                parts = new[] { new { text = SyntaxFixPrompt.System } },
            },
            ["contents"] = new[]
            {
                new
                {
                    role = "user",
                    parts = new[] { new { text = SyntaxFixPrompt.BuildUser(request) } },
                },
            },
        };
        if (generationConfig.Count > 0)
        {
            payload["generationConfig"] = generationConfig;
        }

        var endpoint = $"{_baseUrl}/models/{Uri.EscapeDataString(_model)}:generateContent";
        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = JsonContent.Create(payload),
        };
        httpRequest.Headers.Add("x-goog-api-key", _apiKey);

        using var response = await _httpClient.SendAsync(httpRequest, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(BuildError(response.StatusCode, body));
        }

        using var document = JsonDocument.Parse(body);
        if (document.RootElement.TryGetProperty("candidates", out var candidates) &&
            candidates.ValueKind == JsonValueKind.Array)
        {
            foreach (var candidate in candidates.EnumerateArray())
            {
                if (!candidate.TryGetProperty("content", out var content) ||
                    !content.TryGetProperty("parts", out var parts) ||
                    parts.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var builder = new StringBuilder();
                foreach (var part in parts.EnumerateArray())
                {
                    if (part.TryGetProperty("thought", out var thought) && thought.ValueKind == JsonValueKind.True)
                    {
                        continue;
                    }

                    if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                    {
                        builder.Append(text.GetString());
                    }
                }

                if (builder.Length > 0)
                {
                    return SyntaxFixPrompt.StripMarkdownFence(builder.ToString());
                }
            }
        }

        if (document.RootElement.TryGetProperty("promptFeedback", out var feedback) &&
            feedback.TryGetProperty("blockReason", out var blockReason) &&
            blockReason.ValueKind == JsonValueKind.String)
        {
            throw new InvalidOperationException($"Gemini blocked the request: {blockReason.GetString()}");
        }

        return null;
    }

    private static string? ResolveThinkingLevel(string model)
    {
        var configured = Environment.GetEnvironmentVariable("GEMINI_THINKING_LEVEL");
        if (!string.IsNullOrWhiteSpace(configured))
        {
            var normalized = configured.Trim().ToUpperInvariant();
            if (!AllowedThinkingLevels.Contains(normalized))
            {
                throw new ArgumentException(
                    $"Unsupported GEMINI_THINKING_LEVEL '{configured}'. Use MINIMAL, LOW, MEDIUM, HIGH, or XHIGH.");
            }

            return normalized;
        }

        return model.StartsWith("gemini-3", StringComparison.OrdinalIgnoreCase) ||
               model.StartsWith("gemini-4", StringComparison.OrdinalIgnoreCase)
            ? "LOW"
            : null;
    }

    private static int ResolveTimeoutSeconds()
        => int.TryParse(Environment.GetEnvironmentVariable("GEMINI_TIMEOUT_SECONDS"), out var value) && value > 0
            ? value
            : 180;

    private static string BuildError(HttpStatusCode statusCode, string body)
    {
        var (message, status, reason) = ExtractErrorDetails(body);
        var prefix = $"Gemini request failed: HTTP {(int)statusCode}";
        if (!string.IsNullOrWhiteSpace(status))
        {
            prefix += $" {status}";
        }

        if (!string.IsNullOrWhiteSpace(reason))
        {
            prefix += $" [{reason}]";
        }

        if (!string.IsNullOrWhiteSpace(message))
        {
            prefix += $" ({message})";
        }

        if (statusCode == HttpStatusCode.Unauthorized)
        {
            prefix += " Verify the key in Google AI Studio; newly created AQ. auth keys can take up to a minute to activate.";
        }

        if (!string.IsNullOrWhiteSpace(message) || !string.IsNullOrWhiteSpace(status))
        {
            return prefix;
        }

        var snippet = body.Length > 500 ? body[..500] : body;
        return string.IsNullOrWhiteSpace(snippet)
            ? prefix
            : $"{prefix} {snippet.Trim()}";
    }

    private static (string? Message, string? Status, string? Reason) ExtractErrorDetails(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (!document.RootElement.TryGetProperty("error", out var error))
            {
                return default;
            }

            var message = TryGetString(error, "message");
            var status = TryGetString(error, "status");
            string? reason = null;
            if (error.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Array)
            {
                foreach (var detail in details.EnumerateArray())
                {
                    reason = TryGetString(detail, "reason");
                    if (!string.IsNullOrWhiteSpace(reason))
                    {
                        break;
                    }
                }
            }

            return (message, status, reason);
        }
        catch (JsonException)
        {
        }

        return default;
    }

    private static string? TryGetString(JsonElement element, string propertyName)
        => element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
