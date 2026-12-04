using FluentValidation;

namespace ShopHub.Api.Assistant;

internal static class AssistantServiceExtensions
{
    internal static IServiceCollection AddAssistant(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<AssistantOptions>(configuration.GetSection(AssistantOptions.SectionName));

        // Typed client: pooled handlers, and the per-request timeout is the service's own
        // linked token rather than HttpClient.Timeout.
        services.AddHttpClient<IAssistantChatModel, GroqChatModel>(client =>
            client.Timeout = Timeout.InfiniteTimeSpan);

        services.AddScoped<AssistantToolbox>();
        services.AddScoped<AssistantService>();
        services.AddScoped<IValidator<AskAssistantRequest>, AskAssistantRequestValidator>();

        return services;
    }
}
