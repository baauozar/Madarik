using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Features.Notices;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Instructors.Commands.ApproveApplication;

public sealed record ApproveInstructorApplicationCommand(Guid ApplicationId) : ICommand<Guid>, IInvalidatesPublicCache;

public sealed class ApproveInstructorApplicationCommandValidator : AbstractValidator<ApproveInstructorApplicationCommand>
{
    public ApproveInstructorApplicationCommandValidator()
    {
        RuleFor(x => x.ApplicationId).NotEqual(Guid.Empty);
    }
}

public sealed class ApproveInstructorApplicationCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IIdentityRoleService identityRoleService,
    IUserDirectory userDirectory,
    IOptions<AppOptions> appOptions,
    TimeProvider clock,
    IRealtimeNotificationService notifications) : ICommandHandler<ApproveInstructorApplicationCommand, Guid>
{
    public const string NoticeEn = "Your teaching application was approved. You can now create courses.";
    public const string NoticeAr = "اعتُمد طلب التدريس الخاص بك. يمكنك الآن إنشاء دورات.";
    public const string NoticeLink = "/instructor/dashboard";

    private string? _approvedApplicant;

    public async ValueTask<Guid> Handle(ApproveInstructorApplicationCommand request, CancellationToken ct)
    {
        // N9: Strict role guard inside handler
        if (!currentUser.IsInRole(AppRoles.Admin) || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new UnauthorizedAccessException("Only administrators can approve instructor applications.");

        var adminId = currentUser.UserId;

        // The decision, the profile and the role in one transaction: Identity saves through the same context, so a refused
        // role (IdentityChangeRefusedException) or a failed save rolls back everything and the application stays pending.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        var approvedProfileId = await strategy.ExecuteAsync(async () =>
        {
            dbContext.ResetTracking();
            _approvedApplicant = null;
            await using var transaction = await dbContext.BeginTransactionIfSupportedAsync(ct);
            var profileId = await ApproveAsync(request.ApplicationId, adminId, ct);
            if (transaction is not null)
                await transaction.CommitAsync(ct);
            return profileId;
        });

        // After the commit: a live toast only for a decision that was really made now (a second click sends nothing).
        if (_approvedApplicant is { } applicant)
            await notifications.NotifyUserAsync(applicant, "ApplicationDecision", NoticeEn, NoticeAr, ct);
        return approvedProfileId;
    }

    private async Task<Guid> ApproveAsync(Guid applicationId, string adminId, CancellationToken ct)
    {
        var app = await dbContext.InstructorApplications
            .FirstOrDefaultAsync(a => a.Id == applicationId, ct);

        if (app is null)
            throw new NotFoundException(nameof(InstructorApplication), applicationId);

        if (app.Status == InstructorApplicationStatus.Approved) // a second click on "Approve": the same result with no repeat
        {
            var existingProfile = await dbContext.InstructorProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.ApplicationUserId == app.ApplicantUserId, ct);
            return existingProfile?.Id ?? app.Id;
        }

        // Anyone can sign up with someone else's address and apply to teach: until the mailbox's owner confirms it, the
        // application may carry a stranger's name and bio, which approval would publish as an instructor profile.
        if (!await identityRoleService.IsEmailConfirmedAsync(app.ApplicantUserId, ct))
            throw new BusinessRuleException(
                "The applicant has not confirmed their email address yet, so this application cannot be approved.",
                "لم يؤكّد المتقدّم بريده الإلكتروني بعد، فلا يمكن اعتماد هذا الطلب.");

        app.Approve(adminId, clock.GetUtcNow().UtcDateTime);

        // An account the admin manually gave the instructor role before approval already has a profile: no second profile is created (and the unique index prevents it).
        var profile = await dbContext.InstructorProfiles
            .FirstOrDefaultAsync(p => p.ApplicationUserId == app.ApplicantUserId, ct);
        if (profile is null)
        {
            profile = new InstructorProfile(
                app.FullNameEn,
                app.FullNameAr,
                app.TitleEn,
                app.TitleAr,
                app.BioEn,
                app.BioAr,
                app.BioEn,
                app.BioAr,
                photoUrl: null,
                app.ApplicantUserId);
            await dbContext.InstructorProfiles.AddAsync(profile, ct);
        }

        if (await InstructorApplicationDecisionEmail.BuildAsync(userDirectory, appOptions.Value, app, approved: true, ct) is { } email)
            await dbContext.OutboxMessages.AddAsync(email, ct);
        NoticeInbox.Add(dbContext, app.ApplicantUserId, "ApplicationDecision", NoticeEn, NoticeAr, NoticeLink);
        _approvedApplicant = app.ApplicantUserId;
        await dbContext.SaveChangesAsync(ct);
        await identityRoleService.PromoteToInstructorAsync(app.ApplicantUserId, ct);

        return profile.Id;
    }
}
