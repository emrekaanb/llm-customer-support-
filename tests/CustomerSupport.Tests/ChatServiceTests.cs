using CustomerSupport.Core.Cache;
using CustomerSupport.Core.Llm;
using CustomerSupport.Core.Models;
using CustomerSupport.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CustomerSupport.Tests;

public class ChatServiceTests
{
    [Fact]
    public async Task First_Call_Hits_Llm_And_Caches_Result()
    {
        var llm = new FakeLlm("""{"reply_text":"Merhaba!","intent":"general","requires_human":false,"suggested_actions":[]}""");
        var sessions = new InMemorySessionManager();
        var cache = new InMemoryPromptCache();

        var svc = new ChatService(llm, sessions, cache,
            Options.Create(new ChatServiceOptions { EnableApplicationCache = true }),
            NullLogger<ChatService>.Instance);

        var response = await svc.HandleAsync(new ChatRequest("s1", "Merhaba", null));

        Assert.False(response.CacheHit);
        Assert.Equal(1, llm.CallCount);
        Assert.Equal("Merhaba!", response.Reply.ReplyText);
        Assert.Equal(2, (await sessions.GetHistoryAsync("s1")).Count); // user + assistant
    }

    [Fact]
    public async Task Identical_Second_Call_Returns_From_Cache()
    {
        var llm = new FakeLlm("""{"reply_text":"Same","intent":"general","requires_human":false,"suggested_actions":[]}""");
        var sessions = new InMemorySessionManager();
        var cache = new InMemoryPromptCache();

        var svc = new ChatService(llm, sessions, cache,
            Options.Create(new ChatServiceOptions { EnableApplicationCache = true }),
            NullLogger<ChatService>.Instance);

        // Two calls in different sessions but identical input → cache hit on the second.
        await svc.HandleAsync(new ChatRequest("s1", "Hello", null));
        var second = await svc.HandleAsync(new ChatRequest("s2", "Hello", null));

        Assert.True(second.CacheHit);
        Assert.Equal(1, llm.CallCount);
    }

    [Fact]
    public void Parser_Tolerates_Markdown_Fenced_Json()
    {
        var raw = "```json\n{\"reply_text\":\"hi\",\"intent\":\"general\",\"requires_human\":false,\"suggested_actions\":[\"a\"]}\n```";
        var parsed = ChatService.ParseStructured(raw);
        Assert.Equal("hi", parsed.ReplyText);
        Assert.Single(parsed.SuggestedActions);
    }

    [Fact]
    public void Parser_Falls_Back_When_Json_Is_Invalid()
    {
        var parsed = ChatService.ParseStructured("totally not json");
        Assert.Equal("totally not json", parsed.ReplyText);
        Assert.False(parsed.RequiresHuman);
    }

    // --- fakes -------------------------------------------------------------

    private sealed class FakeLlm : IChatLlmClient
    {
        private readonly string _response;
        public int CallCount { get; private set; }

        public FakeLlm(string response) { _response = response; }

        public Task<LlmChatResponse> GetReplyAsync(
            string systemPrompt, IEnumerable<SessionMessage> history, string userMessage,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(new LlmChatResponse(_response, 100, 50, null, null));
        }
    }

    private sealed class InMemorySessionManager : ISessionManager
    {
        private readonly Dictionary<string, List<SessionMessage>> _store = new();

        public Task<IReadOnlyList<SessionMessage>> GetHistoryAsync(string sessionId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SessionMessage>>(
                _store.TryGetValue(sessionId, out var l) ? l : new List<SessionMessage>());

        public Task AppendAsync(string sessionId, SessionMessage message, CancellationToken cancellationToken = default)
        {
            if (!_store.ContainsKey(sessionId)) _store[sessionId] = new();
            _store[sessionId].Add(message);
            return Task.CompletedTask;
        }

        public Task ClearAsync(string sessionId, CancellationToken cancellationToken = default)
        {
            _store.Remove(sessionId);
            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryPromptCache : IPromptCache
    {
        private readonly Dictionary<string, string> _store = new();

        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
            => Task.FromResult(_store.TryGetValue(key, out var v) ? v : null);

        public Task SetAsync(string key, string value, TimeSpan ttl, CancellationToken cancellationToken = default)
        {
            _store[key] = value;
            return Task.CompletedTask;
        }
    }
}
