using FluentValidation;
using SLAMgmt.API.Dtos;

public sealed class SlaCreateValidator : AbstractValidator<SlaCreateDto>
{
    private static readonly string[] Allowed = { "Draft", "Active", "Expired" };

    public SlaCreateValidator()
    {
        RuleFor(x => x.SbuId).GreaterThan(0);

        RuleFor(x => x.Title)
            .NotEmpty()
            .MaximumLength(300);

        RuleFor(x => x.Status)
            .NotEmpty()
            .Must(s => Allowed.Contains(s))
            .WithMessage("Status must be one of: Draft, Active, Expired.");

        // if both dates present -> EffectiveTo >= EffectiveFrom
        RuleFor(x => x.EffectiveTo)
            .Must((dto, to) =>
                !to.HasValue || !dto.EffectiveFrom.HasValue || to.Value >= dto.EffectiveFrom.Value)
            .WithMessage("'EffectiveTo' must be on or after 'EffectiveFrom'.");
    }
}

public sealed class SlaUpdateValidator : AbstractValidator<SlaUpdateDto>
{
    private static readonly string[] Allowed = { "Draft", "Active", "Expired" };

    public SlaUpdateValidator()
    {
        RuleFor(x => x.Title)
            .MaximumLength(300)
            .When(x => x.Title != null);

        RuleFor(x => x.Status!)
            .Must(s => Allowed.Contains(s))
            .When(x => x.Status != null)
            .WithMessage("Status must be one of: Draft, Active, Expired.");

        RuleFor(x => x.EffectiveTo)
            .Must((dto, to) =>
                !to.HasValue || !dto.EffectiveFrom.HasValue || to.Value >= dto.EffectiveFrom.Value)
            .WithMessage("'EffectiveTo' must be on or after 'EffectiveFrom'.");
    }
}
