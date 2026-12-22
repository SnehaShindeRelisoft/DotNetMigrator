using System.ClientModel;
using OpenAI.Chat;

namespace DotNetMigrator.AI;

/// <summary>
/// Sends an isolated broken snippet plus the compiler diagnostic to OpenAI. Nothing else is transmitted.
/// </summary>
public sealed class OpenAiSyntaxFixClient : ISyntaxFixClient
{
    public const string DefaultModel = "gpt-4o-mini";

    private readonly ChatClient? _chat;

    public OpenAiSyntaxFixClient(string? apiKey = null, string? model = null)
    {
        var key = apiKey
            ?? Environment.GetEnvironmentVariable("OPENAI_API_KEY")
            ?? Environment.GetEnvironmentVariable("OPENAI_KEY");

        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        var modelName = string.IsNullOrWhiteSpace(model)
            ? Environment.GetEnvironmentVariable("OPENAI_MODEL") ?? DefaultModel
            : model;

        _chat = new ChatClient(modelName, new ApiKeyCredential(key));
    }

    public bool IsAvailable => _chat is not null;

    public async Task<string?> RequestFixAsync(SyntaxFixRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_chat is null)
        {
            return null;
        }

        var messages = new List<ChatMessage>
        {
            new SystemChatMessage(
                "You are a precise C# compiler repair engine. " +
                "You receive one isolated source snippet and one compiler error for a net10 migration leftover. " +
                "Return ONLY the corrected snippet that should replace the provided snippet. " +
                "Do not add markdown fences, comments, or explanations. " +
                "Do not rewrite unrelated code. Keep trivia and indentation unless they cause the error."),
            new UserChatMessage(
                $"Target framework: {request.TargetFramework}{Environment.NewLine}" +
                $"Symbol / diagnostic text: {request.Symbol}{Environment.NewLine}" +
                $"Compiler error code: {request.ErrorCode}{Environment.NewLine}" +
                $"Compiler error message: {request.ErrorMessage}{Environment.NewLine}" +
                $"Snippet lines: {request.StartLine}-{request.EndLine}{Environment.NewLine}" +
                $"Broken snippet:{Environment.NewLine}{request.Snippet}"),
        };

        ChatCompletion completion = await _chat.CompleteChatAsync(messages, cancellationToken: cancellationToken);
        if (completion.Content.Count == 0)
        {
            return null;
        }

        return StripMarkdownFence(completion.Content[0].Text);
    }

    private static string? StripMarkdownFence(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        var lines = trimmed.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count >= 2 && lines[0].StartsWith("```", StringComparison.Ordinal))
        {
            lines.RemoveAt(0);
        }

        if (lines.Count >= 1 && lines[^1].Trim() == "```")
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return string.Join(Environment.NewLine, lines).TrimEnd();
    }
}
