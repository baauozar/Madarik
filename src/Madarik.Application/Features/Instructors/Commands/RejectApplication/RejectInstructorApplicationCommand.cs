using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Features.Notices;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Instructors.Commands.RejectApplication;

public sealed record RejectInstructorApplicationCommand(Guid ApplicationId, string Reason) : ICommand<bool>;

public sealed class RejectInstructorApplicationCommandValidator : AbstractValidator<RejectInstructorApplicationCommand>
{
    public RejectInstructorApplicationCommandValidator()
    {
        RuleFor(x => x.ApplicationId).NotEqual(Guid.Empty);
        RuleFor(x => x.Reason).NotEmpty().MinimumLength(5).MaximumLength(1000);
    }
}

public sealed class RejectInstructorApplicationCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IUserDirectory userDirectory,
    IOptions<AppOptions> appOptions,
    TimeProvider clock,
    IRealtimeNotificationService notifications) : ICommandHandler<RejectInstructorApplicationCommand, bool>
{
    // No reason in the notice: it is in the email, and a notice is shown in a menu others may glance at.
    public const string NoticeEn = "Your teaching application was not approved.";
    public const string NoticeAr = "لم يُعتمد طلب التدريس الخاص بك.";
    public const string NoticeLink = "/student/dashboard";

    public async ValueTask<bool> Handle(RejectInstructorApplicationCommand request, CancellationToken ct)
    {
        if (!currentUser.IsInRole(AppRoles.Admin) || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new UnauthorizedAccessException("Only administrators can reject instructor applications.");

        var app = await dbContext.InstructorApplications
            .FirstOrDefaultAsync(a => a.Id == request.ApplicationId, ct);

        if (app is null)
            throw new NotFoundException(nameof(InstructorApplication), request.ApplicationId);

        app.Reject(currentUser.UserId, request.Reason, clock.GetUtcNow().UtcDateTime);
        if (await InstructorApplicationDecisionEmail.BuildAsync(userDirectory, appOptions.Value, app, approved: false, ct) is { } email)
            await dbContext.OutboxMessages.AddAsync(email, ct);
        NoticeInbox.Add(dbContext, app.ApplicantUserId, "ApplicationDecision", NoticeEn, NoticeAr, NoticeLink);
        await dbContext.SaveChangesAsync(ct);
        await notifications.NotifyUserAsync(app.ApplicantUserId, "ApplicationDecision", NoticeEn, NoticeAr, ct);
        return true;
    }
}
