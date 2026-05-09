using CustomerSupport.Core.Cache;
using CustomerSupport.Core.Llm;
using CustomerSupport.Core.Services;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// --- Options ---------------------------------------------------------------
builder.Services.Configure<AnthropicOptions>(builder.Configuration.GetSection("Anthropic"));
builder.Services.Configure<SessionOptions>(builder.Configuration.GetSection("Session"));
builder.Services.Configure<ChatServiceOptions>(builder.Configuration.GetSection("Chat"));

// --- Redis -----------------------------------------------------------------
var redisConnectionString = builder.Configuration.GetConnectionString("Redis") ?? "localhost:6379";
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
    ConnectionMultiplexer.Connect(redisConnectionString));

// --- Services --------------------------------------------------------------
builder.Services.AddSingleton<ISessionManager, RedisSessionManager>();
builder.Services.AddSingleton<IPromptCache, RedisPromptCache>();
builder.Services.AddHttpClient<IChatLlmClient, AnthropicChatClient>();
builder.Services.AddSingleton<IChatService, ChatService>();

// --- Health checks ---------------------------------------------------------
builder.Services.AddHealthChecks();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.MapControllers();
app.MapHealthChecks("/health");

app.Run();
