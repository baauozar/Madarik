using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Mediator;

namespace Madarik.Application.Features.LeadsAndContact.Commands.CreateContactMessage
{
    public sealed record CreateContactMessageCommand(
     string FullName,
     string Phone,
     string Email,
     string Subject,
     string Message) : ICommand<Guid>;

    /// <summary>Returns the new message's id, or <see cref="Guid.Empty"/> when the same message was just saved (a repeated post).</summary>
    public sealed class CreateContactMessageCommandHandler(IAppDbContext dbContext, IRequestThrottle throttle, IRepeatedPostKeyHasher repeatKeys)
        : ICommandHandler<CreateContactMessageCommand, Guid>
    {
        public async ValueTask<Guid> Handle(CreateContactMessageCommand request, CancellationToken cancellationToken)
        {
            var message = new ContactMessage(request.FullName, request.Phone, request.Email, request.Subject, request.Message);
            // The sender is the email typed in the form (the per-IP limit is the "forms" rate limiter in front of it).
            var key = RepeatedPost.Key(repeatKeys, "contact", request.Email, request.FullName, request.Phone, request.Subject, request.Message);
            var saved = await RepeatedPost.SaveOnceAsync(throttle, key, async () =>
            {
                await dbContext.ContactMessages.AddAsync(message, cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);
            }, cancellationToken);
            return saved ? message.Id : Guid.Empty;
        }
    }

    public sealed class CreateContactMessageCommandValidator : AbstractValidator<CreateContactMessageCommand>
    {
        public CreateContactMessageCommandValidator()
        {
            RuleFor(x => x.FullName).NotEmpty().MaximumLength(120).PersonName();
            RuleFor(x => x.Phone).MaximumLength(30); // optional: an empty phone is allowed
            RuleFor(x => x.Email).NotEmpty().EmailAddress().StrictEmail().MaximumLength(150);
            RuleFor(x => x.Subject).NotEmpty().MaximumLength(180);
            RuleFor(x => x.Message).NotEmpty().MinimumLength(10).MaximumLength(4000);
        }
    }
}
