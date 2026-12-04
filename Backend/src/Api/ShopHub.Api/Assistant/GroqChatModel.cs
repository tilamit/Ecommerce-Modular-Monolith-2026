using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace ShopHub.Api.Assistant;

/// <summary>
/// <see cref="IAssistantChatModel"/> over an OpenAI-compatible <c>/chat/completions</c>
/// endpoint (Groq by default). Hand-written over <see cref="HttpClient"/> rather than an SDK:
/// the request and response are a few fields of JSON, and no new package means no new
/// dependency to pin and justify.
/// </summary>
internal sealed partial class GroqChatModel(
    HttpClient http,
    IOptions<AssistantOptions> options,
    ILogger<GroqChatModel> logger) : IAssistantChatModel
{
    private const int MaxAttempts = 4;

    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(60);

    private readonly AssistantOptions _options = options.Value;

    public string ModelName => _options.Model;

    public async Task<ChatModelReply> CompleteAsync(
        IReadOnlyList<ChatMessage> messages,
        IReadOnlyList<AssistantToolDefinition> tools,
        CancellationToken cancellationToken)
    {
        if (!_options.IsConfigured)
        {
            throw new AssistantUnavailableException(
                StatusCodes.Status503ServiceUnavailable,
                "assistant_not_configured",
                "The AI assistant has no API key configured.");
        }

        var body = BuildBody(messages, tools).ToJsonString();

        for (var attempt = 1; ; attempt++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_options.BaseUrl, "chat/completions"))
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);

            HttpResponseMessage response;

            try
            {
                response = await http.SendAsync(request, cancellationToken);
            }
            catch (HttpRequestException ex)
            {
                logger.LogWarning(ex, "The assistant model endpoint could not be reached.");
                throw new AssistantUnavailableException(
                    StatusCodes.Status503ServiceUnavailable,
                    "assistant_unavailable",
                    "The AI assistant could not be reached. Try again in a moment.");
            }

            using (response)
            {
                // A per-minute token limit (Groq's free tier allows 8,000) refills in seconds, so
                // waiting as long as the provider asks turns a burst of questions into slower
                // answers rather than failed ones. The caller's token still caps the total wait.
                if (response.StatusCode == HttpStatusCode.TooManyRequests
                    && attempt < MaxAttempts
                    && RetryDelay(response) is { } delay)
                {
                    if (logger.IsEnabled(LogLevel.Information))
                    {
                        logger.LogInformation(
                            "The assistant model is rate limited; retrying in {Delay} (attempt {Attempt}).",
                            delay,
                            attempt);
                    }

                    await Task.Delay(delay, cancellationToken);
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    // The body can echo the request, so only the provider's error code is logged.
                    var (errorCode, failedGeneration) = await ErrorDetailsAsync(response, cancellationToken);
                    logger.LogWarning(
                        "The assistant model endpoint answered {StatusCode} ({ErrorCode}). Rejected call: {FailedGeneration}",
                        (int)response.StatusCode,
                        errorCode,
                        ForLog(failedGeneration));

                    // The provider rejected a malformed tool call the model generated. Generation
                    // is not deterministic, so asking again usually produces a valid one.
                    if (errorCode == "tool_use_failed" && attempt < MaxAttempts)
                    {
                        continue;
                    }
                    throw response.StatusCode switch
                    {
                        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new AssistantUnavailableException(
                            StatusCodes.Status503ServiceUnavailable,
                            "assistant_not_configured",
                            "The AI assistant's API key was rejected."),
                        HttpStatusCode.TooManyRequests => new AssistantUnavailableException(
                            StatusCodes.Status503ServiceUnavailable,
                            "assistant_busy",
                            "The AI assistant is busy. Wait a few seconds and ask again."),
                        _ => new AssistantUnavailableException(
                            StatusCodes.Status503ServiceUnavailable,
                            "assistant_unavailable",
                            "The AI assistant could not answer. Try again in a moment."),
                    };
                }

                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

                var reply = ParseReply(document.RootElement) with { Truncated = IsTruncated(document.RootElement) };

                if (reply.Truncated)
                {
                    logger.LogWarning(
                        "The assistant model stopped at the {MaxTokens}-token answer limit; the answer is cut short.",
                        _options.MaxAnswerTokens);
                }

                return reply;
            }
        }
    }

    private static bool IsTruncated(JsonElement root) =>
        root.TryGetProperty("choices", out var choices)
        && choices.GetArrayLength() > 0
        && choices[0].TryGetProperty("finish_reason", out var reason)
        && reason.ValueKind == JsonValueKind.String
        && reason.GetString() == "length";

    /// <summary>
    /// The OpenAI-style <c>error.code</c> (or <c>error.type</c>) from a failed response and, for a
    /// rejected tool call, the call the model tried to make (Groq's <c>failed_generation</c>).
    /// </summary>
    private static async Task<(string? Code, string? FailedGeneration)> ErrorDetailsAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            if (!document.RootElement.TryGetProperty("error", out var error))
            {
                return (null, null);
            }

            var code = (error.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null)
                ?? (error.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null);
            var generation = error.TryGetProperty("failed_generation", out var g) && g.ValueKind == JsonValueKind.String
                ? g.GetString()
                : null;

            return (code, generation);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    /// <summary>A rejected tool call for the log: emails masked, length capped (no PII in logs).</summary>
    private static string? ForLog(string? generation) =>
        generation is null
            ? null
            : EmailPattern().Replace(generation.Length > 300 ? generation[..300] + "..." : generation, "***@***");

    [System.Text.RegularExpressions.GeneratedRegex(@"[^\s""@]+@[^\s""@]+")]
    private static partial System.Text.RegularExpressions.Regex EmailPattern();

    /// <summary>
    /// How long the provider asked us to wait, from <c>Retry-After</c> (seconds or a date).
    /// Null when it did not say, or asked for longer than is worth holding a request open.
    /// </summary>
    private static TimeSpan? RetryDelay(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        var delay = retryAfter?.Delta
            ?? (retryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : (TimeSpan?)null)
            ?? TimeSpan.FromSeconds(2);

        if (delay > MaxRetryDelay)
        {
            return null;
        }

        return delay < TimeSpan.Zero ? TimeSpan.Zero : delay + TimeSpan.FromMilliseconds(250);
    }

    private JsonObject BuildBody(IReadOnlyList<ChatMessage> messages, IReadOnlyList<AssistantToolDefinition> tools)
    {
        var body = new JsonObject
        {
            ["model"] = _options.Model,
            ["temperature"] = 0.2,
            ["max_tokens"] = _options.MaxAnswerTokens,
            ["messages"] = new JsonArray([.. messages.Select(ToJson)]),
        };

        if (!string.IsNullOrWhiteSpace(_options.ReasoningEffort))
        {
            body["reasoning_effort"] = _options.ReasoningEffort;
        }

        if (tools.Count > 0)
        {
            body["tools"] = new JsonArray([.. tools.Select(tool => (JsonNode)new JsonObject
            {
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["parameters"] = JsonNode.Parse(tool.Parameters.GetRawText()),
                },
            })]);
            body["tool_choice"] = "auto";
        }

        return body;
    }

    private static JsonNode ToJson(ChatMessage message)
    {
        var node = new JsonObject
        {
            ["role"] = message.Role,
            ["content"] = message.Content,
        };

        if (message.ToolCalls is { Count: > 0 } calls)
        {
            node["tool_calls"] = new JsonArray([.. calls.Select(call => (JsonNode)new JsonObject
            {
                ["id"] = call.Id,
                ["type"] = "function",
                ["function"] = new JsonObject
                {
                    ["name"] = call.Name,
                    ["arguments"] = call.Arguments,
                },
            })]);
        }

        if (message.ToolCallId is not null)
        {
            node["tool_call_id"] = message.ToolCallId;
        }

        return node;
    }

    private static ChatModelReply ParseReply(JsonElement root)
    {
        if (!root.TryGetProperty("choices", out var choices) || choices.GetArrayLength() == 0)
        {
            throw new AssistantUnavailableException(
                StatusCodes.Status503ServiceUnavailable,
                "assistant_unavailable",
                "The AI assistant returned an empty reply.");
        }

        var message = choices[0].GetProperty("message");
        var content = message.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String
            ? c.GetString()
            : null;

        var calls = new List<ChatToolCall>();

        if (message.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array)
        {
            foreach (var call in toolCalls.EnumerateArray())
            {
                var function = call.GetProperty("function");
                calls.Add(new ChatToolCall(
                    call.GetProperty("id").GetString() ?? string.Empty,
                    function.GetProperty("name").GetString() ?? string.Empty,
                    function.TryGetProperty("arguments", out var args) ? args.GetString() ?? "{}" : "{}"));
            }
        }

        return new ChatModelReply(content, calls);
    }
}
