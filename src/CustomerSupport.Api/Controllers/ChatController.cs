using CustomerSupport.Core.Models;
using CustomerSupport.Core.Services;
using Microsoft.AspNetCore.Mvc;

namespace CustomerSupport.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public sealed class ChatController : ControllerBase
{
    private readonly IChatService _chatService;
    private readonly ISessionManager _sessions;

    public ChatController(IChatService chatService, ISessionManager sessions)
    {
        _chatService = chatService;
        _sessions = sessions;
    }

    /// <summary>Send a customer message and get a structured reply.</summary>
    [HttpPost("message")]
    public async Task<ActionResult<ChatResponse>> SendMessage(
        [FromBody] ChatRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.SessionId) || string.IsNullOrWhiteSpace(request.Message))
            return BadRequest(new { error = "sessionId and message are required." });

        var response = await _chatService.HandleAsync(request, cancellationToken);
        return Ok(response);
    }

    /// <summary>Fetch the conversation history for a session.</summary>
    [HttpGet("session/{sessionId}/history")]
    public async Task<ActionResult<IReadOnlyList<SessionMessage>>> GetHistory(
        string sessionId,
        CancellationToken cancellationToken)
    {
        var history = await _sessions.GetHistoryAsync(sessionId, cancellationToken);
        return Ok(history);
    }

    /// <summary>Clear the conversation history for a session.</summary>
    [HttpDelete("session/{sessionId}")]
    public async Task<IActionResult> ClearSession(string sessionId, CancellationToken cancellationToken)
    {
        await _sessions.ClearAsync(sessionId, cancellationToken);
        return NoContent();
    }
}
