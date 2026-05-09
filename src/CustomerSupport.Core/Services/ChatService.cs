using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CustomerSupport.Core.Cache;
using CustomerSupport.Core.Llm;
using CustomerSupport.Core.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CustomerSupport.Core.Services;

public sealed class ChatServiceOptions
{
    public TimeSpan PromptCacheTtl { get; set; } = TimeSpan.FromHours(6);

    /// <summary>If true, identical (system+history+message) inputs return cached replies.</summary>
    public bool EnableApplicationCache { get; set; } = true;

    public string SystemPromptTemplate { get; set; } =
        "You are a customer support assistant for an automotive dealership. " +
        "Reply in {LANGUAGE}. Be concise, polite, and accurate. " +
        "If the question requires human follow-up (legal, complaint, refund, accident), set requires_human=true.\n\n" +
        "Dealership context:\n" +
        "  Name: {DEALERSHIP_NAME}\n" +
        "  City: {CITY}\n\n" +
        "You MUST respond with valid JSON only, matching this schema:\n" +
        "{\n" +
        "  \"reply_text\": string,\n" +
        "  \"intent\": one of [appointment, service_status, pricing, parts, complaint, general],\n" +
        "  \"requires_human\": boolean,\n" +
        "  \"suggested_actions\": array of short button labels (max 3)\n" +
        "}\n" +
        "No prose outside the JSON. No markdown fences.";
}

public interface IChatService
{
    Task<ChatResponse> HandleAsync(ChatRequest request, CancellationToken cancellationToken = default);
}

public sealed class ChatService : IChatService
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly IChatLlmClient _llm;
    private readonly ISessionManager _sessions;
    private readonly IPromptCache _cache;
    private readonly ChatServiceOptions _options;
    private readonly ILogger<ChatService> _logger;

    public ChatService(
        IChatLlmClient llm,
        ISessionManager sessions,
        IPromptCache cache,
        IOptions<ChatServiceOptions> options,
        ILogger<ChatService> logger)
    {
        _llm = llm;
        _sessions = sessions;
        _cache = cache;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<ChatResponse> HandleAsync(ChatRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Message))
            throw new ArgumentException("Message cannot be empty.", nameof(request));

        var dealership = request.Dealership ?? new DealershipContext("default", "Otokoç", "Istanbul");
        var systemPrompt = BuildSystemPrompt(dealership);
        var history = await _sessions.GetHistoryAsync(request.SessionId, cancellationToken);

        // Application-level cache: skip the API call entirely for identical inputs.
        var cacheKey = ComputeCacheKey(systemPrompt, history, request.Message);
        if (_options.EnableApplicationCache)
        {
            var cached = await _cache.GetAsync(cacheKey, cancellationToken);
            if (cached is not null)
            {
                _logger.LogInformation("Application cache HIT for session {SessionId}", request.SessionId);
                var cachedReply = ParseStructured(cached);
                await PersistTurn(request, cachedReply, cancellationToken);
                return new ChatResponse(request.SessionId, cachedReply, 0, 0, CacheHit: true);
            }
        }

        var llmResponse = await _llm.GetReplyAsync(systemPrompt, history, request.Message, cancellationToken);

        _logger.LogInformation(
            "LLM call: input={In} output={Out} cache_read={CR} cache_create={CC}",
            llmResponse.InputTokens, llmResponse.OutputTokens,
            llmResponse.CacheReadTokens, llmResponse.CacheCreationTokens);

        var reply = ParseStructured(llmResponse.RawJsonContent);

        if (_options.EnableApplicationCache)
        {
            await _cache.SetAsync(cacheKey, llmResponse.RawJsonContent, _options.PromptCacheTtl, cancellationToken);
        }

        await PersistTurn(request, reply, cancellationToken);

        return new ChatResponse(
            SessionId: request.SessionId,
            Reply: reply,
            InputTokens: llmResponse.InputTokens,
            OutputTokens: llmResponse.OutputTokens,
            CacheHit: false);
    }

    private string BuildSystemPrompt(DealershipContext dealership)
    {
        var language = dealership.PreferredLanguage.Equals("tr", StringComparison.OrdinalIgnoreCase)
            ? "Turkish"
            : "English";

        return _options.SystemPromptTemplate
            .Replace("{LANGUAGE}", language)
            .Replace("{DEALERSHIP_NAME}", dealership.DealershipName)
            .Replace("{CITY}", dealership.City);
    }

    private async Task PersistTurn(ChatRequest request, StructuredReply reply, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        await _sessions.AppendAsync(request.SessionId,
            new SessionMessage("user", request.Message, now), cancellationToken);
        await _sessions.AppendAsync(request.SessionId,
            new SessionMessage("assistant", reply.ReplyText, now.AddMilliseconds(1)), cancellationToken);
    }

    /// <summary>
    /// Robust parser: tolerates models that wrap JSON in markdown fences or
    /// add a stray sentence before the JSON. Falls back to a degraded reply
    /// rather than throwing, since this is a customer-facing service.
    /// </summary>
    internal static StructuredReply ParseStructured(string raw)
    {
        var json = ExtractJson(raw);
        try
        {
            var reply = JsonSerializer.Deserialize<StructuredReply>(json, JsonOpts);
            if (reply is not null) return reply;
        }
        catch (JsonException) { /* fall through */ }

        return new StructuredReply(
            ReplyText: raw.Trim(),
            Intent: "general",
            RequiresHuman: false,
            SuggestedActions: Array.Empty<string>());
    }

    private static string ExtractJson(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start >= 0 && end > start) return text.Substring(start, end - start + 1);
        return text;
    }

    private static string ComputeCacheKey(string systemPrompt, IReadOnlyList<SessionMessage> history, string message)
    {
        var sb = new StringBuilder();
        sb.Append(systemPrompt).Append('|');
        foreach (var m in history) sb.Append(m.Role).Append(':').Append(m.Content).Append('|');
        sb.Append("user:").Append(message);

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash);
    }
}
