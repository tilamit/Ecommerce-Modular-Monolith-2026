namespace ShopHub.Api.Assistant;

/// <summary>
/// Bound from the <c>Assistant</c> configuration section. The API key is never in
/// <c>appsettings.json</c>: it comes from user-secrets in Development and from the
/// environment elsewhere, like <c>Jwt:SigningKey</c>.
/// </summary>
internal sealed class AssistantOptions
{
    public const string SectionName = "Assistant";

    /// <summary>Any OpenAI-compatible chat completions endpoint. Groq by default.</summary>
    public Uri BaseUrl { get; set; } = new("https://api.groq.com/openai/v1/");

    public string Model { get; set; } = "openai/gpt-oss-120b";

    /// <summary>Empty means the feature answers 503 <c>assistant_not_configured</c>.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Model round trips that may call tools before an answer is forced.</summary>
    public int MaxToolRounds { get; set; } = 5;

    /// <summary>Earlier turns sent with a question. A long thread makes a model wander.</summary>
    public int MaxHistoryMessages { get; set; } = 20;

    /// <summary>
    /// Output budget per model call. Reasoning models spend part of it thinking before they
    /// write, so a category-by-category answer needs more than a one-line one.
    /// </summary>
    public int MaxAnswerTokens { get; set; } = 1536;

    /// <summary>
    /// <c>low</c>, <c>medium</c> or <c>high</c> for models that reason (gpt-oss, Qwen3), sent
    /// as <c>reasoning_effort</c>. Low is plenty for picking a tool and reading numbers back,
    /// and leaves more of the budget and the rate limit for the answer. Empty sends nothing,
    /// for models that do not accept the parameter.
    /// </summary>
    public string? ReasoningEffort { get; set; } = "low";

    /// <summary>
    /// Wall clock for one question, tool calls and rate-limit waits included. Generous because
    /// on a free tier a comparison question can wait out a per-minute token limit twice.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 120;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}
