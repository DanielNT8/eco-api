using EcoBO.DTO.Community.Request;
using FluentValidation;

namespace EcoService.Validators;

public sealed class PostFilterRequestValidator : AbstractValidator<PostFilterRequest>
{
    public PostFilterRequestValidator()
    {
        RuleFor(x => x.PageIndex)
            .GreaterThanOrEqualTo(1);

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100);
    }
}
