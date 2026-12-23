using System.Net;
using System.Text;
using System.Text.Json;
using DotNetMigrator.AI;
using Xunit;

namespace DotNetMigrator.Tests;

public sealed class GeminiClientTests
{
    [Fact]
    public async Task Gemini_client_posts_request_and_extracts_answer_text()
    {
        string? capturedUri = null;
        string? capturedKey = null;
        string? capturedBody = null;
        var handler = new StubHttpMessageHandler(async request =>
        {
            capturedUri = request.RequestUri?.ToString();
            capturedKey = request.Headers.GetValues("x-goog-api-key").Single();
            capturedBody = await request.Content!.ReadAsStringAsync();
            return JsonResponse(
                """
                {
                  "candidates": [
                    {
                      "content": {
                        "role": "model",
                        "parts": [
                          { "text": "thinking about the fix", "thought": true },
                          { "text": "```csharp\nclass Fixed { }\n```" }
                        ]
                      }
                    }
                  ]
                }
                """);
        });

        var client = new GeminiSyntaxFixClient(
            "gemini-test-key",
            "gemini-3.5-flash",
            new HttpClient(handler));

        Assert.True(client.IsAvailable);
        var fix = await client.RequestFixAsync(Request());

        Assert.Equal("class Fixed { }", fix);
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash:generateContent",
            capturedUri);
        Assert.Equal("gemini-test-key", capturedKey);
        Assert.Contains("CS0433", capturedBody, StringComparison.Ordinal);
        Assert.Contains("systemInstruction", capturedBody, StringComparison.Ordinal);
        Assert.Contains("contents", capturedBody, StringComparison.Ordinal);

        using var document = JsonDocument.Parse(capturedBody!);
        var generationConfig = document.RootElement.GetProperty("generationConfig");
        Assert.Equal(
            "LOW",
            generationConfig.GetProperty("thinkingConfig").GetProperty("thinkingLevel").GetString());
        Assert.False(generationConfig.TryGetProperty("temperature", out _));
    }

    [Fact]
    public async Task Gemini_client_reports_api_error_without_leaking_key()
    {
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(
            JsonResponse(
                """
                {
                  "error": {
                    "code": 400,
                    "message": "API key not valid. Please pass a valid API key.",
                    "status": "INVALID_ARGUMENT",
                    "details": [
                      {
                        "reason": "ACCESS_TOKEN_TYPE_UNSUPPORTED"
                      }
                    ]
                  }
                }
                """,
                HttpStatusCode.BadRequest)));

        var client = new GeminiSyntaxFixClient(
            "secret-gemini-key",
            "gemini-3.5-flash",
            new HttpClient(handler));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.RequestFixAsync(Request()));

        Assert.Contains("Gemini request failed: HTTP 400", exception.Message, StringComparison.Ordinal);
        Assert.Contains("INVALID_ARGUMENT", exception.Message, StringComparison.Ordinal);
        Assert.Contains("ACCESS_TOKEN_TYPE_UNSUPPORTED", exception.Message, StringComparison.Ordinal);
        Assert.Contains("API key not valid", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-gemini-key", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Factory_prefers_gemini_key_and_honors_explicit_provider()
    {
        var environment = new Dictionary<string, string?>
        {
            ["GEMINI_API_KEY"] = "gemini-key",
            ["OPENAI_API_KEY"] = "openai-key",
        };

        var defaultClient = SyntaxFixClientFactory.Create(name => environment.GetValueOrDefault(name));
        Assert.IsType<GeminiSyntaxFixClient>(defaultClient);

        environment["DOTNETMIGRATOR_AI_PROVIDER"] = "openai";
        var openAiClient = SyntaxFixClientFactory.Create(name => environment.GetValueOrDefault(name));
        Assert.IsType<OpenAiSyntaxFixClient>(openAiClient);

        environment.Remove("DOTNETMIGRATOR_AI_PROVIDER");
        environment["GEMINI_API_KEY"] = null;
        var fallbackClient = SyntaxFixClientFactory.Create(name => environment.GetValueOrDefault(name));
        Assert.IsType<OpenAiSyntaxFixClient>(fallbackClient);
    }

    [Fact]
    public void Factory_without_api_keys_returns_unavailable_client()
    {
        var client = SyntaxFixClientFactory.Create(_ => null);

        Assert.False(client.IsAvailable);
    }

    private static SyntaxFixRequest Request() => new()
    {
        FilePath = "Program.cs",
        ErrorCode = "CS0433",
        ErrorMessage = "The type 'Program' exists in both 'ApiBestPractices.Endpoints' and 'controllers'.",
        Snippet = "var builder = WebApplication.CreateBuilder(args);",
        StartLine = 1,
        EndLine = 1,
        TargetFramework = "net10.0",
        Symbol = "Program",
    };

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode statusCode = HttpStatusCode.OK)
        => new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => handler(request);
    }
}
