using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CustomerSupport.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CustomerSupport.Core.Llm;

public sealed class AnthropicOptions
{
    public string ApiKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://api.anthropic.com";
    public string AnthropicVersion { get; set; } = "2023-06-01";
    public string Model { get; set; } = "claude-sonnet-4-6";
    public int MaxTokens { get; set; } = 1024;

    /// <summary>Enable Anthropic server-side prompt caching for the system prompt.</summary>
    public bool EnablePromptCaching { get; set; } = true;
}

public interface IChatLlmClient
{
    Task<LlmChatResponse> GetReplyAsync(
        string systemPrompt,
        IEnumerable<SessionMessage> history,
        string userMessage,
        CancellationToken cancellationToken = default);
}

public sealed record LlmChatResponse(
    string RawJsonContent,
    int InputTokens,
    int OutputTokens,
    int? CacheReadTokens,
    int? CacheCreationTokens);

public sealed class AnthropicChatClient : IChatLlmClient
{
    private readonly HttpClient _httpClient;
    private readonly AnthropicOptions _options;
    private readonly ILogger<AnthropicChatClient> _logger;

    public AnthropicChatClient(
        HttpClient httpClient,
        IOptions<AnthropicOptions> options,
        ILogger<AnthropicChatClient> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;

        if (_httpClient.BaseAddress is null)
            _httpClient.BaseAddress = new Uri(_options.BaseUrl);

        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("x-api-key", _options.ApiKey);
        _httpClient.DefaultRequestHeaders.TryAddWithoutValidation("anthropic-version", _options.AnthropicVersion);
    }

    public async Task<LlmChatResponse> GetReplyAsync(
        string systemPrompt,
        IEnumerable<SessionMessage> history,
        string userMessage,
        CancellationToken cancellationToken = default)
    {
        var systemBlocks = BuildSystem(systemPrompt);
        var messages = BuildMessages(history, userMessage);

        var payload = new JsonObject
        {
            ["model"] = _options.Model,
            ["max_tokens"] = _options.MaxTokens,
            ["system"] = systemBlocks,
            ["messages"] = messages
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/messages")
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("Anthropic API error {Status}: {Body}", (int)response.StatusCode, body);
            throw new HttpRequestException($"Anthropic API returned {(int)response.StatusCode}");
        }

        return Parse(body);
    }

    private JsonNode BuildSystem(string systemPrompt)
    {
        // Multi-block system prompt so we can mark the (long, stable) instructions
        // as cacheable. The user-facing intro stays uncached so we can tweak it freely.
        var block = new JsonObject
        {
            ["type"] = "text",
            ["text"] = systemPrompt
        };

        if (_options.EnablePromptCaching)
        {
            block["cache_control"] = new JsonObject { ["type"] = "ephemeral" };
        }

        return new JsonArray { block };
    }

    private static JsonArray BuildMessages(IEnumerable<SessionMessage> history, string userMessage)
    {
        var arr = new JsonArray();
        foreach (var msg in history)
        {
            arr.Add(new JsonObject { ["role"] = msg.Role, ["content"] = msg.Content });
        }
        arr.Add(new JsonObject { ["role"] = "user", ["content"] = userMessage });
        return arr;
    }

    private static LlmChatResponse Parse(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        // Concatenate any text blocks. We expect the model to return JSON text.
        var sb = new StringBuilder();
        foreach (var item in root.GetProperty("content").EnumerateArray())
        {
            if (item.GetProperty("type").GetString() == "text")
            {
                sb.Append(item.GetProperty("text").GetString());
            }
        }

        var usage = root.GetProperty("usage");
        int? cacheRead = usage.TryGetProperty("cache_read_input_tokens", out var cr) ? cr.GetInt32() : null;
        int? cacheCreation = usage.TryGetProperty("cache_creation_input_tokens", out var cc) ? cc.GetInt32() : null;

        return new LlmChatResponse(
            RawJsonContent: sb.ToString(),
            InputTokens: usage.GetProperty("input_tokens").GetInt32(),
            OutputTokens: usage.GetProperty("output_tokens").GetInt32(),
            CacheReadTokens: cacheRead,
            CacheCreationTokens: cacheCreation);
    }
}
