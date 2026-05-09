using StackExchange.Redis;

namespace CustomerSupport.Core.Cache;

public interface IPromptCache
{
    Task<string?> GetAsync(string key, CancellationToken cancellationToken = default);
    Task SetAsync(string key, string value, TimeSpan ttl, CancellationToken cancellationToken = default);
}

/// <summary>
/// Application-level cache for deterministic LLM responses. Useful for FAQ-style
/// queries where the same input should always produce the same output.
///
/// Note: this complements (not replaces) Anthropic's server-side prompt caching.
/// Server-side caching reduces token cost on the prefix of the request; this
/// cache lets us skip the API call entirely when we've seen the exact question.
/// </summary>
public sealed class RedisPromptCache : IPromptCache
{
    private readonly IConnectionMultiplexer _redis;

    public RedisPromptCache(IConnectionMultiplexer redis)
    {
        _redis = redis;
    }

    private static string KeyFor(string key) => $"chat:prompt-cache:{key}";

    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var value = await _redis.GetDatabase().StringGetAsync(KeyFor(key));
        return value.HasValue ? value.ToString() : null;
    }

    public Task SetAsync(string key, string value, TimeSpan ttl, CancellationToken cancellationToken = default)
        => _redis.GetDatabase().StringSetAsync(KeyFor(key), value, ttl);
}
