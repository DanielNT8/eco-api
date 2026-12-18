using EcoBO.DTO.Donation;
using FluentValidation;

namespace EcoService.Validators;

public sealed class DonationRequestValidator : AbstractValidator<DonationRequest>
{
    public DonationRequestValidator()
    {
        RuleFor(x => x.Amount)
            .GreaterThan(0)
            .WithMessage("Donation amount must be greater than zero.");

        RuleFor(x => x.Description)
            .MaximumLength(250)
            .When(x => x.Description != null);
    }
}
