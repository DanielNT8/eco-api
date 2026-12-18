using EcoBO.DTO.Feedback;
using FluentValidation;

namespace EcoService.Validators;

public sealed class FeedbackRequestValidator : AbstractValidator<FeedbackRequest>
{
    public FeedbackRequestValidator()
    {
        RuleFor(x => x.UserName)
            .NotEmpty()
            .MaximumLength(100);

        RuleFor(x => x.Message)
            .NotEmpty()
            .MaximumLength(2000);

        RuleFor(x => x.ContactInfo)
            .MaximumLength(255)
            .When(x => x.ContactInfo != null);
    }
}
