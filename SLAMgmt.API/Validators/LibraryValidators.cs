using FluentValidation;
using SLAMgmt.API.Dtos;

namespace SLAMgmt.API.Validators
{
    public class ClauseCreateValidator : AbstractValidator<ClauseCreateDto>
    {
        public ClauseCreateValidator()
        {
            RuleFor(x => x.Category).NotEmpty().MaximumLength(100);
            RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
            RuleFor(x => x.Body).NotEmpty();
        }
    }
    public class ClauseUpdateValidator : AbstractValidator<ClauseUpdateDto>
    {
        public ClauseUpdateValidator()
        {
            Include(new ClauseCreateValidator());
            RuleFor(x => x.Id).GreaterThan(0);
        }
    }

    public class KpiTypeCreateValidator : AbstractValidator<KpiTypeCreateDto>
    {
        public KpiTypeCreateValidator()
        {
            RuleFor(x => x.Code).NotEmpty().MaximumLength(100);
            RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
            RuleFor(x => x.Unit).NotEmpty().MaximumLength(50);
        }
    }
    public class KpiTypeUpdateValidator : AbstractValidator<KpiTypeUpdateDto>
    {
        public KpiTypeUpdateValidator()
        {
            Include(new KpiTypeCreateValidator());
            RuleFor(x => x.Id).GreaterThan(0);
        }
    }

    public class TemplateCreateValidator : AbstractValidator<TemplateCreateDto>
    {
        public TemplateCreateValidator()
        {
            RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
            RuleFor(x => x.Description).MaximumLength(500).When(x => x.Description != null);
            RuleFor(x => x.JsonDefinition).NotEmpty();
        }
    }
    public class TemplateUpdateValidator : AbstractValidator<TemplateUpdateDto>
    {
        public TemplateUpdateValidator()
        {
            Include(new TemplateCreateValidator());
            RuleFor(x => x.Id).GreaterThan(0);
        }
    }
}
