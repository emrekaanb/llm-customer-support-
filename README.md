# LLM-Powered Customer Support Microservice

A conversational AI backend for automotive dealership customer queries. Built in **C#/.NET 8** with **Redis** for session memory and prompt caching, and the **Anthropic Messages API** as the LLM.

## What it does

```
POST /api/chat/message
{
  "sessionId": "abc-123",
  "message": "Merhaba, dün servise bıraktığım aracın durumu ne?",
  "dealership": {
    "dealershipId": "ot-001",
    "dealershipName": "Otokoç Üsküdar",
    "city": "Istanbul",
    "preferredLanguage": "tr"
  }
}
```

Response:

```json
{
  "sessionId": "abc-123",
  "reply": {
    "reply_text": "Merhaba! Servis durumunuzu kontrol edebilmem için lütfen iş emri numaranızı paylaşır mısınız?",
    "intent": "service_status",
    "requires_human": false,
    "suggested_actions": ["İş emri numarasını gir", "Müşteri temsilcisine bağlan"]
  },
  "inputTokens": 320,
  "outputTokens": 48,
  "cacheHit": false
}
```

The reply is **structured JSON, not free text** — so the frontend can render quick-action buttons and route `requires_human=true` cases to a real agent without parsing.

## Three layers of caching

This is a chatty workload (every customer turn is an LLM call) so caching matters. The service uses three complementary mechanisms:

| Layer | What it caches | Where | Win |
|---|---|---|---|
| **Application cache** | Full structured reply for identical (system+history+message) inputs | Redis (`chat:prompt-cache:*`) | Skip the API call entirely for FAQ-style repeats |
| **Anthropic prompt cache** | The system prompt prefix on the API side | Anthropic's servers (`cache_control: ephemeral`) | ~90% input-token discount on cache reads |
| **Session memory** | Sliding window of recent turns | Redis list (`chat:session:*`) | Continuity without resending the entire history forever |

## Architecture

```
src/
├── CustomerSupport.Core/
│   ├── Models/ChatModels.cs          ← request/response + StructuredReply schema
│   ├── Services/
│   │   ├── ChatService.cs            ← orchestrator: cache → LLM → parse → persist
│   │   └── SessionManager.cs         ← Redis-backed sliding-window memory
│   ├── Cache/RedisPromptCache.cs     ← application cache for deterministic replies
│   └── Llm/AnthropicChatClient.cs    ← Messages API client with prompt-caching headers
└── CustomerSupport.Api/
    ├── Program.cs                    ← DI wiring
    └── Controllers/ChatController.cs ← POST /message, GET history, DELETE session
tests/
└── CustomerSupport.Tests/            ← xUnit tests with in-memory fakes
```

The session manager uses `RPUSH + LTRIM + EXPIRE` in a single Redis transaction, so concurrent appends can't grow past `MaxHistoryLength` and idle sessions auto-expire after `TtlMinutes`.

## Running locally

### With Docker Compose (easiest)

```bash
export ANTHROPIC_API_KEY=sk-ant-your-key
docker compose up --build
# API on http://localhost:8080, Redis on localhost:6379
```

### Without Docker

```bash
# 1. Start Redis
docker run -d --name redis -p 6379:6379 redis:7-alpine

# 2. Configure
export Anthropic__ApiKey="sk-ant-..."
export ConnectionStrings__Redis="localhost:6379"

# 3. Run
dotnet run --project src/CustomerSupport.Api
```

Browse Swagger at `https://localhost:7001/swagger`.

## Try it

```bash
# First turn
curl -X POST http://localhost:8080/api/chat/message \
  -H "Content-Type: application/json" \
  -d '{
    "sessionId": "demo-1",
    "message": "Merhaba, fiyat listesi nerede?"
  }'

# Follow-up — the model sees the previous turn from Redis
curl -X POST http://localhost:8080/api/chat/message \
  -H "Content-Type: application/json" \
  -d '{
    "sessionId": "demo-1",
    "message": "2025 model Volkswagen Polo için bakım fiyatı nedir?"
  }'

# Inspect history
curl http://localhost:8080/api/chat/session/demo-1/history
```

## Structured output, robustly

The model is instructed to emit JSON matching `StructuredReply`. In practice models occasionally wrap output in markdown fences or add a stray sentence. `ChatService.ParseStructured` handles both: it scans for the outermost `{...}` block and falls back to a degraded reply rather than throwing — important for a customer-facing service.

## Testing

```bash
dotnet test
```

The test suite uses in-memory fakes for the LLM, session store, and cache, so it runs in milliseconds without external dependencies.

## Roadmap

- [ ] Streaming via SSE for partial-response UX
- [ ] Per-dealership system prompts (custom tone, pricing tables)
- [ ] Tool use for live data (service status, parts availability)
- [ ] Hand-off webhook when `requires_human=true`
- [ ] Cost / token dashboards via OpenTelemetry

## License

MIT
