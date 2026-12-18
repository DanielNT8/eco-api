using EcoBO.DTO.Community.Request;
using FluentValidation;

namespace EcoService.Validators;

public sealed class CreatePostRequestValidator : AbstractValidator<CreatePostRequest>
{
    public CreatePostRequestValidator()
    {
        RuleFor(x => x.Title)
            .NotEmpty()
            .MaximumLength(200);

        RuleFor(x => x.Content)
            .NotEmpty()
            .MaximumLength(20000);

        RuleFor(x => x.Hashtags)
            .Must(hashtags => hashtags == null || hashtags.Count <= 10)
            .WithMessage("Hashtags cannot exceed 10 items.");
    }
}
