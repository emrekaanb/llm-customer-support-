using System.Text.Json;
using CustomerSupport.Core.Models;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace CustomerSupport.Core.Services;

public sealed class SessionOptions
{
    /// <summary>Number of past messages to keep per session (sliding window).</summary>
    public int MaxHistoryLength { get; set; } = 20;

    /// <summary>How long a session lives without new activity.</summary>
    public TimeSpan TtlMinutes { get; set; } = TimeSpan.FromMinutes(60);
}

public interface ISessionManager
{
    Task<IReadOnlyList<SessionMessage>> GetHistoryAsync(string sessionId, CancellationToken cancellationToken = default);
    Task AppendAsync(string sessionId, SessionMessage message, CancellationToken cancellationToken = default);
    Task ClearAsync(string sessionId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Redis-backed conversation memory. Each session is one Redis list,
/// trimmed to the last N entries on every append.
/// </summary>
public sealed class RedisSessionManager : ISessionManager
{
    private readonly IConnectionMultiplexer _redis;
    private readonly SessionOptions _options;

    public RedisSessionManager(IConnectionMultiplexer redis, IOptions<SessionOptions> options)
    {
        _redis = redis;
        _options = options.Value;
    }

    private static string KeyFor(string sessionId) => $"chat:session:{sessionId}";

    public async Task<IReadOnlyList<SessionMessage>> GetHistoryAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        var db = _redis.GetDatabase();
        var entries = await db.ListRangeAsync(KeyFor(sessionId), 0, -1);
        var messages = new List<SessionMessage>(entries.Length);
        foreach (var entry in entries)
        {
            if (!entry.HasValue) continue;
            var msg = JsonSerializer.Deserialize<SessionMessage>(entry!);
            if (msg is not null) messages.Add(msg);
        }
        return messages;
    }

    public async Task AppendAsync(string sessionId, SessionMessage message, CancellationToken cancellationToken = default)
    {
        var db = _redis.GetDatabase();
        var key = KeyFor(sessionId);
        var payload = JsonSerializer.Serialize(message);

        // RPUSH + LTRIM keeps a sliding window. Wrapped in a transaction so
        // concurrent appends can't grow the list beyond the cap.
        var tx = db.CreateTransaction();
        _ = tx.ListRightPushAsync(key, payload);
        _ = tx.ListTrimAsync(key, -_options.MaxHistoryLength, -1);
        _ = tx.KeyExpireAsync(key, _options.TtlMinutes);
        await tx.ExecuteAsync();
    }

    public Task ClearAsync(string sessionId, CancellationToken cancellationToken = default)
        => _redis.GetDatabase().KeyDeleteAsync(KeyFor(sessionId));
}
