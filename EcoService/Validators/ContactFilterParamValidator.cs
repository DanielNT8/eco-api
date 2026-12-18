using EcoBO.DTO.Contact;
using EcoBO.Enums;
using FluentValidation;

namespace EcoService.Validators;

public sealed class ContactFilterParamValidator : AbstractValidator<ContactFilterParam>
{
    public ContactFilterParamValidator()
    {
        RuleFor(x => x.PageNumber)
            .GreaterThanOrEqualTo(1);

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, 100);

        RuleFor(x => x.Status)
            .Must(status => Enum.TryParse<ContactStatus>(status, ignoreCase: true, out _))
            .When(x => !string.IsNullOrWhiteSpace(x.Status))
            .WithMessage("Status must be a valid ContactStatus (PENDING, DONE, CANCELED).");
    }
}
