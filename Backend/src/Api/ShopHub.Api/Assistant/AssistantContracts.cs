namespace ShopHub.Api.Assistant;

/// <summary>
/// One question, plus the earlier turns of the same chat. The server keeps no conversation
/// state: the SPA holds the thread for the browser session and sends it back, so there is
/// no table of questions about customers to retain or purge.
/// </summary>
internal sealed record AskAssistantRequest(string Question, IReadOnlyList<AssistantTurn>? History);

/// <summary>An earlier turn. <see cref="Role"/> is <c>user</c> or <c>assistant</c>.</summary>
internal sealed record AssistantTurn(string Role, string Content);

/// <summary>
/// The answer, with the tools it was built from, so a surprising number can be traced to
/// where it came from rather than taken on trust.
/// </summary>
internal sealed record AssistantAnswer(
    string Answer,
    IReadOnlyList<AssistantToolUse> ToolsUsed,
    string Model,
    long ElapsedMs);

internal sealed record AssistantToolUse(string Name, bool Succeeded);

/// <summary>What the chat page shows before the first question.</summary>
internal sealed record AssistantStatus(bool Configured, string Model, IReadOnlyList<string> Tools);
