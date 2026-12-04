using FluentValidation;

namespace ShopHub.Api.Assistant;

internal sealed class AskAssistantRequestValidator : AbstractValidator<AskAssistantRequest>
{
    internal const int MaxQuestionLength = 1000;
    internal const int MaxTurnLength = 8000;
    internal const int MaxTurns = 50;

    public AskAssistantRequestValidator()
    {
        RuleFor(r => r.Question).NotEmpty().MaximumLength(MaxQuestionLength);

        RuleFor(r => r.History)
            .Must(history => history is null || history.Count <= MaxTurns)
            .WithMessage($"History can hold at most {MaxTurns} turns.");

        // Only the two conversational roles. A client-supplied "system" or "tool" turn would
        // be a way to inject instructions or fabricated data into the model's context.
        RuleForEach(r => r.History).ChildRules(turn =>
        {
            turn.RuleFor(t => t.Role)
                .Must(role => role is "user" or "assistant")
                .WithMessage("Role must be 'user' or 'assistant'.");
            turn.RuleFor(t => t.Content).NotEmpty().MaximumLength(MaxTurnLength);
        });
    }
}
