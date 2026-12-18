using EcoBO.DTO.Event;
using FluentValidation;

namespace EcoService.Validators;

public sealed class JoinEventRequestValidator : AbstractValidator<JoinEventRequest>
{
    public JoinEventRequestValidator()
    {
        RuleFor(x => x.ParticipantName)
            .NotEmpty()
            .MaximumLength(100);

        RuleFor(x => x.ParticipantEmail)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(255);

        RuleFor(x => x.ParticipantPhone)
            .MaximumLength(30)
            .When(x => x.ParticipantPhone != null);
    }
}
