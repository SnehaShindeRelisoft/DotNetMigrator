namespace DotNetMigrator.AI;

public static class SyntaxFixClientFactory
{
    public static ISyntaxFixClient Create()
        => Create(Environment.GetEnvironmentVariable, httpClient: null);

    public static ISyntaxFixClient Create(Func<string, string?> environment, HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(environment);

        var provider = FirstNonEmpty(
            environment("DOTNETMIGRATOR_AI_PROVIDER"),
            environment("AI_PROVIDER"));
        var geminiKey = FirstNonEmpty(
            environment("GEMINI_API_KEY"),
            environment("GOOGLE_API_KEY"));
        var openAiKey = FirstNonEmpty(
            environment("OPENAI_API_KEY"),
            environment("OPENAI_KEY"));

        if (!string.IsNullOrWhiteSpace(provider))
        {
            if (provider.Equals("openai", StringComparison.OrdinalIgnoreCase))
            {
                return CreateOpenAi(openAiKey, environment);
            }

            if (provider.Equals("gemini", StringComparison.OrdinalIgnoreCase) ||
                provider.Equals("google", StringComparison.OrdinalIgnoreCase))
            {
                return CreateGemini(geminiKey, environment, httpClient);
            }

            throw new ArgumentException($"Unsupported AI provider '{provider}'. Use 'gemini' or 'openai'.");
        }

        if (!string.IsNullOrWhiteSpace(geminiKey) || string.IsNullOrWhiteSpace(openAiKey))
        {
            return CreateGemini(geminiKey, environment, httpClient);
        }

        return CreateOpenAi(openAiKey, environment);
    }

    private static ISyntaxFixClient CreateGemini(
        string? apiKey,
        Func<string, string?> environment,
        HttpClient? httpClient)
    {
        var model = FirstNonEmpty(
            environment("GEMINI_MODEL"),
            environment("GOOGLE_MODEL")) ?? GeminiSyntaxFixClient.DefaultModel;
        return new GeminiSyntaxFixClient(apiKey ?? string.Empty, model, httpClient);
    }

    private static ISyntaxFixClient CreateOpenAi(string? apiKey, Func<string, string?> environment)
    {
        var model = FirstNonEmpty(environment("OPENAI_MODEL")) ?? OpenAiSyntaxFixClient.DefaultModel;
        return new OpenAiSyntaxFixClient(apiKey ?? string.Empty, model);
    }

    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(static value => !string.IsNullOrWhiteSpace(value))?.Trim();
}
