using EcoBO.DTO.Feedback;
using FluentValidation;

namespace EcoService.Validators;

public sealed class FeedbackFilterParamValidator : AbstractValidator<FeedbackFilterParam>
{
    public FeedbackFilterParamValidator()
    {
        RuleFor(x => x.PageIndex)
            .GreaterThanOrEqualTo(1);

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100);
    }
}
