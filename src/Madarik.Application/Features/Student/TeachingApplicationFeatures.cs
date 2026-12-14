// A teaching application from the student dashboard: the status of the latest application (under review, accepted, rejected with the reason) and reapplying after a rejection.
using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Student;

public sealed record TeachingApplicationStatusDto(InstructorApplicationStatus Status, string? RejectionReason, DateTime SubmittedAtUtc);

public sealed record GetMyTeachingApplicationQuery : IQuery<TeachingApplicationStatusDto?>;

public sealed class GetMyTeachingApplicationQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetMyTeachingApplicationQuery, TeachingApplicationStatusDto?>
{
    public async ValueTask<TeachingApplicationStatusDto?> Handle(GetMyTeachingApplicationQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        return await dbContext.InstructorApplications
            .AsNoTracking()
            .Where(a => a.ApplicantUserId == userId)
            .OrderByDescending(a => a.CreatedAtUtc)
            .Select(a => new TeachingApplicationStatusDto(a.Status, a.RejectionReason, a.CreatedAtUtc))
            .FirstOrDefaultAsync(ct);
    }
}

public sealed record ReapplyToTeachCommand(string TitleEn, string? TitleAr, string BioEn, string? BioAr) : ICommand<bool>;

public sealed class ReapplyToTeachCommandValidator : AbstractValidator<ReapplyToTeachCommand>
{
    public ReapplyToTeachCommandValidator()
    {
        RuleFor(x => x.TitleEn).NotEmpty().MaximumLength(120).NoBidiControls();
        RuleFor(x => x.TitleAr!).MaximumLength(120).NoBidiControls().When(x => x.TitleAr is not null);
        RuleFor(x => x.BioEn).NotEmpty().MaximumLength(500).NoBidiControls();
        RuleFor(x => x.BioAr!).MaximumLength(500).NoBidiControls().When(x => x.BioAr is not null);
    }
}

public sealed class ReapplyToTeachCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IUserDirectory userDirectory,
    IRealtimeNotificationService notifications) : ICommandHandler<ReapplyToTeachCommand, bool>
{
    public async ValueTask<bool> Handle(ReapplyToTeachCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (string.IsNullOrWhiteSpace(userId) || currentUser.IsInRole(AppRoles.Instructor) || currentUser.IsInRole(AppRoles.Admin))
            throw new BusinessRuleException("Your account can already teach.", "حسابك يستطيع التدريس بالفعل.");

        // One application under review at a time: reapplying only after a rejection.
        var open = await dbContext.InstructorApplications.AsNoTracking()
            .AnyAsync(a => a.ApplicantUserId == userId && a.Status != InstructorApplicationStatus.Rejected, ct);
        if (open)
            throw new BusinessRuleException(
                "You already have an application under review.",
                "لديك طلب تدريس قيد المراجعة بالفعل.");

        var (nameEn, nameAr) = await userDirectory.GetDisplayNamesAsync(userId, ct);
        var fallbackName = currentUser.Email ?? userId;
        await dbContext.InstructorApplications.AddAsync(new InstructorApplication(
            userId,
            string.IsNullOrWhiteSpace(nameEn) ? fallbackName : nameEn,
            string.IsNullOrWhiteSpace(nameAr) ? (string.IsNullOrWhiteSpace(nameEn) ? fallbackName : nameEn) : nameAr,
            request.TitleEn.Trim(),
            string.IsNullOrWhiteSpace(request.TitleAr) ? request.TitleEn.Trim() : request.TitleAr.Trim(),
            request.BioEn.Trim(),
            string.IsNullOrWhiteSpace(request.BioAr) ? request.BioEn.Trim() : request.BioAr.Trim()), ct);
        await dbContext.SaveChangesAsync(ct);

        await notifications.BroadcastToAdminsAsync("TeachingApplication",
            "A student applied to teach.", "طالب تقدّم للتدريس.", ct);
        return true;
    }
}
