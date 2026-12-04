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

    public int MaxAnswerTokens { get; set; } = 1024;

    /// <summary>Wall clock for one question, tool calls included.</summary>
    public int TimeoutSeconds { get; set; } = 60;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}
