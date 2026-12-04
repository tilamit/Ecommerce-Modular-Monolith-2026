using FluentValidation;
using ShopHub.Shared.Infrastructure.RateLimiting;
using ShopHub.Shared.Infrastructure.Security;

namespace ShopHub.Api.Assistant;

/// <summary>
/// <c>/api/v1/assistant</c>. Lives in the host beside <c>Dashboards/</c> for the same reason:
/// it reads across every module and can only reach them through their Contracts.
/// </summary>
internal static class AssistantEndpoints
{
    internal static IEndpointRouteBuilder MapAssistantEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints
            .MapGroup("/api/v1/assistant")
            .WithTags("Assistant")
            .RequireAuthorization(Permissions.AssistantUse);

        group.MapGet("/status", GetStatusAsync)
            .RequireRateLimiting(RateLimitPolicies.Authenticated);

        // The Write policy rather than Authenticated: every question costs a paid model call,
        // so it is throttled like a mutation.
        group.MapPost("/ask", AskAsync)
            .RequireRateLimiting(RateLimitPolicies.Write);

        return endpoints;
    }

    private static async Task<IResult> GetStatusAsync(
        AssistantService assistant,
        CancellationToken cancellationToken) =>
        Results.Ok(await assistant.GetStatusAsync(cancellationToken));

    private static async Task<IResult> AskAsync(
        AskAssistantRequest request,
        AssistantService assistant,
        IValidator<AskAssistantRequest> validator,
        CancellationToken cancellationToken)
    {
        await validator.ValidateAndThrowAsync(request, cancellationToken);

        try
        {
            return Results.Ok(await assistant.AskAsync(request, cancellationToken));
        }
        catch (AssistantUnavailableException ex)
        {
            // An expected outage of a third party, not a fault in this API, so it is answered
            // here with its own code rather than becoming a sanitized 500.
            return Results.Problem(
                statusCode: ex.StatusCode,
                title: "The AI assistant is unavailable.",
                detail: ex.Message,
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code });
        }
    }
}
