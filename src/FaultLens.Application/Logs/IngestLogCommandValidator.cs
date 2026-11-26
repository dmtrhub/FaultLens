using FluentValidation;

namespace FaultLens.Application.Logs;

public sealed class IngestLogCommandValidator : AbstractValidator<IngestLogCommand>
{
    private static readonly string[] AllowedLevels =
        ["Trace", "Debug", "Information", "Warning", "Error", "Critical", "Fatal"];

    public IngestLogCommandValidator()
    {
        RuleFor(x => x.ServiceName)
            .NotEmpty().WithMessage("ServiceName is required.")
            .MaximumLength(100);

        RuleFor(x => x.Environment)
            .NotEmpty().WithMessage("Environment is required.")
            .MaximumLength(50);

        RuleFor(x => x.Level)
            .NotEmpty().WithMessage("Level is required.")
            .Must(level => AllowedLevels.Contains(level, StringComparer.OrdinalIgnoreCase))
            .WithMessage($"Level must be one of: {string.Join(", ", AllowedLevels)}.");

        RuleFor(x => x.Message)
            .NotEmpty().WithMessage("Message is required.")
            .MaximumLength(8000);

        RuleFor(x => x.Exception)
            .MaximumLength(32000)
            .When(x => x.Exception is not null);
    }
}