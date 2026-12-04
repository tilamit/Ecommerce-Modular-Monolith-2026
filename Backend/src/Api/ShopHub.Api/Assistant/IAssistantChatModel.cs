using System.Text.Json;

namespace ShopHub.Api.Assistant;

/// <summary>
/// The model behind the assistant. One implementation talks to Groq; the integration tests
/// swap in a scripted one so the suite never leaves the process. Swapping to a local model
/// later is a second implementation of this interface, nothing else.
/// </summary>
internal interface IAssistantChatModel
{
    string ModelName { get; }

    Task<ChatModelReply> CompleteAsync(
        IReadOnlyList<ChatMessage> messages,
        IReadOnlyList<AssistantToolDefinition> tools,
        CancellationToken cancellationToken);
}

/// <summary>
/// One message in the conversation sent to the model. <see cref="Role"/> is <c>system</c>,
/// <c>user</c>, <c>assistant</c> or <c>tool</c>.
/// </summary>
internal sealed record ChatMessage(
    string Role,
    string? Content,
    IReadOnlyList<ChatToolCall>? ToolCalls = null,
    string? ToolCallId = null);

/// <summary>A tool the model asked for. <see cref="Arguments"/> is the raw JSON it produced.</summary>
internal sealed record ChatToolCall(string Id, string Name, string Arguments);

/// <summary>
/// Either a final answer in <see cref="Content"/> or tool calls to run first.
/// <see cref="Truncated"/> is true when the model hit the output limit mid-answer.
/// </summary>
internal sealed record ChatModelReply(string? Content, IReadOnlyList<ChatToolCall> ToolCalls, bool Truncated = false);

/// <summary>A tool as the model sees it: a name, prose and a JSON Schema for its arguments.</summary>
internal sealed record AssistantToolDefinition(string Name, string Description, JsonElement Parameters);

/// <summary>
/// The model could not be reached or refused the request. The endpoint turns this into a
/// ProblemDetails with <see cref="Code"/>, so the SPA can say something more useful than
/// "something went wrong".
/// </summary>
internal sealed class AssistantUnavailableException(int statusCode, string code, string message)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;

    public string Code { get; } = code;
}
