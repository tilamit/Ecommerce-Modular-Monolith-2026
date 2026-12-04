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
internal sealed class GroqChatModel(
    HttpClient http,
    IOptions<AssistantOptions> options,
    ILogger<GroqChatModel> logger) : IAssistantChatModel
{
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

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_options.BaseUrl, "chat/completions"))
        {
            Content = new StringContent(BuildBody(messages, tools).ToJsonString(), Encoding.UTF8, "application/json"),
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
            if (!response.IsSuccessStatusCode)
            {
                // The body can echo the request; log the status only.
                logger.LogWarning("The assistant model endpoint answered {StatusCode}.", (int)response.StatusCode);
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

            return ParseReply(document.RootElement);
        }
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
