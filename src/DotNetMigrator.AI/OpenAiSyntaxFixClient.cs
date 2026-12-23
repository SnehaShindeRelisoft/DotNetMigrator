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
            new SystemChatMessage(SyntaxFixPrompt.System),
            new UserChatMessage(SyntaxFixPrompt.BuildUser(request)),
        };

        ChatCompletion completion = await _chat.CompleteChatAsync(messages, cancellationToken: cancellationToken);
        if (completion.Content.Count == 0)
        {
            return null;
        }

        return SyntaxFixPrompt.StripMarkdownFence(completion.Content[0].Text);
    }
}
