using System.Text.Json.Serialization;

namespace CustomerSupport.Core.Models;

public sealed record ChatRequest(
    string SessionId,
    string Message,
    DealershipContext? Dealership);

public sealed record DealershipContext(
    string DealershipId,
    string DealershipName,
    string City,
    string PreferredLanguage = "tr"); // Turkish default for Otokoç-style deployments

public sealed record ChatResponse(
    string SessionId,
    StructuredReply Reply,
    int InputTokens,
    int OutputTokens,
    bool CacheHit);

/// <summary>
/// Strongly-typed reply schema. The model is prompted to emit JSON matching
/// this shape — easier to consume than free-form text and lets the UI render
/// quick-action buttons without fragile regex.
/// </summary>
public sealed record StructuredReply(
    [property: JsonPropertyName("reply_text")] string ReplyText,
    [property: JsonPropertyName("intent")] string Intent,
    [property: JsonPropertyName("requires_human")] bool RequiresHuman,
    [property: JsonPropertyName("suggested_actions")] string[] SuggestedActions);

public sealed record SessionMessage(string Role, string Content, DateTimeOffset Timestamp);
