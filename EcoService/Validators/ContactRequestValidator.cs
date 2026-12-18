using EcoBO.DTO.Contact;
using FluentValidation;

namespace EcoService.Validators;

public sealed class ContactRequestValidator : AbstractValidator<ContactRequest>
{
    public ContactRequestValidator()
    {
        RuleFor(x => x.UserName)
            .NotEmpty()
            .MaximumLength(100);

        RuleFor(x => x.ContactInfo)
            .MaximumLength(255)
            .When(x => x.ContactInfo != null);

        RuleFor(x => x.Message)
            .MaximumLength(2000)
            .When(x => x.Message != null);
    }
}
