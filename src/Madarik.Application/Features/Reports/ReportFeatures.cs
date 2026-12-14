using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Reports;

// Reports of blog comments, lounge messages and lesson videos. Who may see an item may report it
// (a lesson: enrolled students only); admins moderate everything, a course's own instructor moderates its lounge and its
// lessons. Anyone else asking about a report or an item gets "not found". The reporter is never shown to the author or to
// other students.

public enum ReportOutcome
{
    Reported,
    /// <summary>The same person reported the same item before: accepted silently, no second row.</summary>
    AlreadyReported,
    /// <summary>Their own comment or message: there is no Report action for it.</summary>
    OwnContent,
    /// <summary>More than <see cref="ReportContentCommandHandler.PerHour"/> reports in an hour from this account.</summary>
    TooMany
}

public sealed record ReportContentCommand(ReportTarget Target, Guid TargetId, ReportReason Reason, string? Note)
    : ICommand<ReportOutcome>;

public sealed class ReportContentCommandValidator : AbstractValidator<ReportContentCommand>
{
    public ReportContentCommandValidator()
    {
        RuleFor(x => x.Target).IsInEnum();
        RuleFor(x => x.TargetId).Id();
        RuleFor(x => x.Reason).IsInEnum().Must((command, reason) => ContentReport.ReasonFits(command.Target, reason));
        RuleFor(x => x.Note!).MaximumLength(ContentReport.MaxNoteLength).When(x => x.Note is not null);
    }
}

public sealed class ReportContentCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IClassroomAccess classroomAccess,
    IRequestThrottle throttle,
    TimeProvider clock) : ICommandHandler<ReportContentCommand, ReportOutcome>
{
    public const int PerHour = 10;
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);

    public async ValueTask<ReportOutcome> Handle(ReportContentCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (string.IsNullOrWhiteSpace(userId))
            throw new NotFoundException(request.Target.ToString(), request.TargetId);

        var (courseId, isOwn) = request.Target switch
        {
            ReportTarget.BlogComment => await BlogCommentAsync(request.TargetId, ct),
            ReportTarget.Lesson => await LessonAsync(userId, request.TargetId, ct),
            _ => await LoungeMessageAsync(userId, request.TargetId, ct)
        };
        if (isOwn)
            return ReportOutcome.OwnContent;

        var earlier = await dbContext.ContentReports
            .FirstOrDefaultAsync(r => r.Target == request.Target && r.TargetId == request.TargetId && r.ReporterUserId == userId, ct);
        // An open report, or a closed one on a comment or message: accepted silently. A resolved lesson report opens again.
        if (earlier is not null && (earlier.IsOpen || request.Target != ReportTarget.Lesson))
            return ReportOutcome.AlreadyReported;

        if (!await TakeSeatAsync(userId, ct))
            return ReportOutcome.TooMany;

        if (earlier is not null)
        {
            earlier.Reopen(request.Reason, request.Note, clock.GetUtcNow().UtcDateTime);
            await dbContext.SaveChangesAsync(ct);
            return ReportOutcome.Reported;
        }

        dbContext.ContentReports.Add(new ContentReport(request.Target, request.TargetId, courseId, userId, request.Reason, request.Note));
        try
        {
            await dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A double click: the unique (item, reporter) index kept the first post. Any other failure is not ours to hide.
            dbContext.ResetTracking();
            if (await dbContext.ContentReports.AnyAsync(r => r.Target == request.Target && r.TargetId == request.TargetId && r.ReporterUserId == userId, ct))
                return ReportOutcome.AlreadyReported;
            throw;
        }
        return ReportOutcome.Reported;
    }

    /// <summary>A visible comment (approved, not hidden). Comments carry an email, not a user id: "own" is by the account's email.</summary>
    /// <remarks>
    /// The limit of matching by email: a comment is posted with a typed email and no account link, so a visitor may have used
    /// the student's address before the account existed (then the student cannot report it), and a comment the student wrote
    /// under another address counts as someone else's (then they could report their own). Neither gives access to anything:
    /// a report only queues the item for a moderator, who sees the item and decides.
    /// </remarks>
    private async Task<(Guid? CourseId, bool IsOwn)> BlogCommentAsync(Guid commentId, CancellationToken ct)
    {
        var comment = await dbContext.BlogComments.AsNoTracking()
            .Where(c => c.Id == commentId && c.IsApproved && !c.IsHiddenByModerator && c.BlogPost != null)
            .Select(c => new { c.AuthorEmail })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(BlogComment), commentId);
        var email = currentUser.Email;
        return (null, !string.IsNullOrWhiteSpace(email) && string.Equals(comment.AuthorEmail, email.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A visible lounge message the reporter can read (enrolled, the course's instructor, or an admin).</summary>
    private async Task<(Guid? CourseId, bool IsOwn)> LoungeMessageAsync(string userId, Guid messageId, CancellationToken ct)
    {
        var message = await dbContext.CourseChatMessages.AsNoTracking()
            .Where(m => m.Id == messageId && !m.IsHiddenByModerator)
            .Select(m => new { m.CourseId, m.SenderUserId })
            .FirstOrDefaultAsync(ct);
        if (message is null || !await classroomAccess.CanAccessClassroomAsync(userId, message.CourseId, ct))
            throw new NotFoundException(nameof(CourseChatRoomMessage), messageId);
        return (message.CourseId, string.Equals(message.SenderUserId, userId, StringComparison.Ordinal));
    }

    /// <summary>
    /// A lesson whose video a student reports: only a student with a live enrolment in its course. A refunded
    /// student (the enrolment is soft-deleted), a visitor, another instructor or the course's own instructor get "not found",
    /// as does a deleted lesson. Reporting changes nothing about completing the lesson.
    /// </summary>
    private async Task<(Guid? CourseId, bool IsOwn)> LessonAsync(string userId, Guid lessonId, CancellationToken ct)
    {
        var courseId = await dbContext.CourseLectures.AsNoTracking()
            .Where(l => l.Id == lessonId && l.CourseSection != null)
            .Select(l => (Guid?)l.CourseSection!.CourseId)
            .FirstOrDefaultAsync(ct);
        if (courseId is null || !await dbContext.Enrollments.AnyAsync(e => e.StudentUserId == userId && e.CourseId == courseId, ct))
            throw new NotFoundException(nameof(CourseLecture), lessonId);
        return (courseId, false);
    }

    /// <summary>One of the account's hourly seats (one throttle key per seat, so it holds across servers with the shared store).</summary>
    private async Task<bool> TakeSeatAsync(string userId, CancellationToken ct)
    {
        for (var seat = 0; seat < PerHour; seat++)
        {
            if ((await throttle.TryAcquireAsync($"report:{userId}:{seat}", Window, ct)).Acquired)
                return true;
        }
        return false;
    }
}

/// <param name="Excerpt">The reported text (empty once hidden).</param>
/// <param name="PlaceLink">Where it was posted: the blog post, or the course's classroom.</param>
/// <param name="TopReason">The reason most reporters picked.</param>
/// <remarks>A lesson report: <c>Excerpt</c> is the lesson's English title (both titles in <see cref="LessonTitleEn"/> and
/// <see cref="LessonTitleAr"/>), the place is the course and the link opens its curriculum; <c>AuthorName</c> is empty.</remarks>
public sealed record ReportRowDto(
    ReportTarget Target,
    Guid TargetId,
    string Excerpt,
    string AuthorName,
    string PlaceEn,
    string PlaceAr,
    string? PlaceLink,
    int ReporterCount,
    ReportReason TopReason,
    DateTime LatestReportedAtUtc,
    bool ItemGone)
{
    public string? LessonTitleEn { get; init; }
    public string? LessonTitleAr { get; init; }
}

/// <summary>
/// The moderation list: one row per reported item with open reports, newest report first, 20 a page. Admins see
/// every report; an instructor sees the lounge reports of their own courses only; anyone else sees none.
/// </summary>
public sealed record GetOpenReportsQuery(int Page = 1) : IQuery<PagedResultDto<ReportRowDto>>
{
    public const int PageSize = 20;
}

public sealed class GetOpenReportsQueryValidator : AbstractValidator<GetOpenReportsQuery>
{
    public GetOpenReportsQueryValidator() => RuleFor(x => x.Page).InclusiveBetween(1, 10_000);
}

public sealed class GetOpenReportsQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetOpenReportsQuery, PagedResultDto<ReportRowDto>>
{
    public async ValueTask<PagedResultDto<ReportRowDto>> Handle(GetOpenReportsQuery request, CancellationToken ct)
    {
        var open = ReportScope.OpenFor(dbContext, currentUser);
        var groups = open.GroupBy(r => new { r.Target, r.TargetId })
            .Select(g => new { g.Key.Target, g.Key.TargetId, Count = g.Count(), Latest = g.Max(r => r.ReportedAtUtc) });

        var total = await groups.CountAsync(ct);
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)GetOpenReportsQuery.PageSize));
        var page = Math.Min(request.Page, pages);
        var rows = await groups
            .OrderByDescending(g => g.Latest).ThenBy(g => g.TargetId)
            .Skip((page - 1) * GetOpenReportsQuery.PageSize)
            .Take(GetOpenReportsQuery.PageSize)
            .ToListAsync(ct);

        var commentIds = rows.Where(r => r.Target == ReportTarget.BlogComment).Select(r => r.TargetId).ToList();
        var messageIds = rows.Where(r => r.Target == ReportTarget.LoungeMessage).Select(r => r.TargetId).ToList();
        var lessonIds = rows.Where(r => r.Target == ReportTarget.Lesson).Select(r => r.TargetId).ToList();
        var allIds = rows.Select(r => r.TargetId).ToList();

        var comments = await dbContext.BlogComments.AsNoTracking()
            .Where(c => commentIds.Contains(c.Id))
            .Select(c => new { c.Id, c.Message, c.AuthorName, c.IsHiddenByModerator, Slug = c.BlogPost!.Slug, c.BlogPost.TitleEn, c.BlogPost.TitleAr })
            .ToDictionaryAsync(c => c.Id, ct);
        var messages = await dbContext.CourseChatMessages.AsNoTracking()
            .Where(m => messageIds.Contains(m.Id))
            .Select(m => new { m.Id, m.MessageText, m.SenderName, m.IsHiddenByModerator, m.Course!.Slug, m.Course.TitleEn, m.Course.TitleAr })
            .ToDictionaryAsync(m => m.Id, ct);
        var lessons = await dbContext.CourseLectures.AsNoTracking()
            .Where(l => lessonIds.Contains(l.Id) && l.CourseSection != null && l.CourseSection.Course != null)
            .Select(l => new
            {
                l.Id,
                l.TitleEn,
                l.TitleAr,
                CourseId = l.CourseSection!.Course!.Id,
                CourseTitleEn = l.CourseSection.Course.TitleEn,
                CourseTitleAr = l.CourseSection.Course.TitleAr
            })
            .ToDictionaryAsync(l => l.Id, ct);
        var reasons = await open.Where(r => allIds.Contains(r.TargetId))
            .Select(r => new { r.TargetId, r.Reason })
            .ToListAsync(ct);

        var items = rows.Select(g =>
        {
            var top = reasons.Where(r => r.TargetId == g.TargetId)
                .GroupBy(r => r.Reason).OrderByDescending(r => r.Count()).ThenBy(r => r.Key)
                .Select(r => r.Key).FirstOrDefault(ReportReason.Other);
            if (g.Target == ReportTarget.BlogComment && comments.TryGetValue(g.TargetId, out var c))
                return new ReportRowDto(g.Target, g.TargetId, c.IsHiddenByModerator ? string.Empty : Excerpt(c.Message), c.AuthorName,
                    c.TitleEn, c.TitleAr, $"/blog/{c.Slug}#comment-{c.Id}", g.Count, top, g.Latest, c.IsHiddenByModerator);
            if (g.Target == ReportTarget.LoungeMessage && messages.TryGetValue(g.TargetId, out var m))
                return new ReportRowDto(g.Target, g.TargetId, m.IsHiddenByModerator ? string.Empty : Excerpt(m.MessageText), m.SenderName,
                    m.TitleEn, m.TitleAr, $"/student/classroom/{m.Slug}", g.Count, top, g.Latest, m.IsHiddenByModerator);
            if (g.Target == ReportTarget.Lesson && lessons.TryGetValue(g.TargetId, out var l))
                return new ReportRowDto(g.Target, g.TargetId, l.TitleEn, string.Empty, l.CourseTitleEn, l.CourseTitleAr,
                    $"/instructor/curriculum?courseId={l.CourseId}", g.Count, top, g.Latest, false)
                { LessonTitleEn = l.TitleEn, LessonTitleAr = l.TitleAr };
            // Deleted since (a lounge message older than 90 days, a deleted lesson): the row stays so the reports can be closed.
            return new ReportRowDto(g.Target, g.TargetId, string.Empty, string.Empty, string.Empty, string.Empty, null, g.Count, top, g.Latest, true);
        }).ToList();

        return new PagedResultDto<ReportRowDto>(items, page, GetOpenReportsQuery.PageSize, total, pages);
    }

    private const int ExcerptLength = 200;

    private static string Excerpt(string text) => text.Length <= ExcerptLength ? text : text[..ExcerptLength] + "…";
}

/// <summary>The number of reported items waiting, for the sidebar badge (same scope as <see cref="GetOpenReportsQuery"/>).</summary>
public sealed record GetOpenReportCountQuery : IQuery<int>;

public sealed class GetOpenReportCountQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetOpenReportCountQuery, int>
{
    public async ValueTask<int> Handle(GetOpenReportCountQuery request, CancellationToken ct)
        => await ReportScope.OpenFor(dbContext, currentUser)
            .Select(r => new { r.Target, r.TargetId })
            .Distinct()
            .CountAsync(ct);
}

/// <summary>"Dismiss": every open report on the item is closed and the item stays. Audited.</summary>
public sealed record DismissReportsCommand(ReportTarget Target, Guid TargetId) : ICommand<bool>;

public sealed class DismissReportsCommandValidator : AbstractValidator<DismissReportsCommand>
{
    public DismissReportsCommandValidator()
    {
        RuleFor(x => x.Target).IsInEnum();
        RuleFor(x => x.TargetId).Id();
    }
}

public sealed class DismissReportsCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser, IActivityLogger activityLogger, TimeProvider clock)
    : ICommandHandler<DismissReportsCommand, bool>
{
    public async ValueTask<bool> Handle(DismissReportsCommand request, CancellationToken ct)
    {
        var reports = await ReportScope.OpenOnItemAsync(dbContext, currentUser, request.Target, request.TargetId, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        reports.ForEach(r => r.Resolve(ReportStatus.Dismissed, now));
        await activityLogger.StageAsync("Report.Dismissed", request.Target.ToString(), request.TargetId.ToString(),
            $"Dismissed {reports.Count} report(s)", ct);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

/// <summary>
/// "Hide content": the comment or lounge message is soft-hidden for everyone (the row stays; readers see "Hidden
/// by a moderator"), and its open reports close. A hidden blog comment changes a cached public page. Audited.
/// </summary>
public sealed record HideReportedContentCommand(ReportTarget Target, Guid TargetId) : ICommand<bool>, IInvalidatesPublicCache;

public sealed class HideReportedContentCommandValidator : AbstractValidator<HideReportedContentCommand>
{
    public HideReportedContentCommandValidator()
    {
        // A lesson is never hidden: its reports are resolved (ResolveLessonReportsCommand).
        RuleFor(x => x.Target).IsInEnum().NotEqual(ReportTarget.Lesson);
        RuleFor(x => x.TargetId).Id();
    }
}

public sealed class HideReportedContentCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IActivityLogger activityLogger,
    TimeProvider clock,
    ICourseLoungeModeration lounge) : ICommandHandler<HideReportedContentCommand, bool>
{
    public async ValueTask<bool> Handle(HideReportedContentCommand request, CancellationToken ct)
    {
        var reports = await ReportScope.OpenOnItemAsync(dbContext, currentUser, request.Target, request.TargetId, ct);
        Guid? loungeCourseId = null;

        if (request.Target == ReportTarget.BlogComment)
        {
            var comment = await dbContext.BlogComments.FirstOrDefaultAsync(c => c.Id == request.TargetId, ct)
                ?? throw new NotFoundException(nameof(BlogComment), request.TargetId);
            comment.HideByModerator();
        }
        else
        {
            var message = await dbContext.CourseChatMessages.FirstOrDefaultAsync(m => m.Id == request.TargetId, ct)
                ?? throw new NotFoundException(nameof(CourseChatRoomMessage), request.TargetId);
            message.HideByModerator();
            loungeCourseId = message.CourseId;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        reports.ForEach(r => r.Resolve(ReportStatus.ContentHidden, now));
        await activityLogger.StageAsync("Report.ContentHidden", request.Target.ToString(), request.TargetId.ToString(),
            $"Hidden after {reports.Count} report(s)", ct);
        await dbContext.SaveChangesAsync(ct);

        // After the save: open lounge pages swap the text for the label at once.
        if (loungeCourseId is { } courseId)
            await lounge.MessageHiddenAsync(courseId, request.TargetId, CancellationToken.None);
        return true;
    }
}

/// <summary>
/// "Resolve" for a lesson whose video was reported: closes every open report on the lesson; the lesson itself is
/// not touched. The course's instructor or an admin only (anyone else: not found). Audited; nothing is deleted.
/// </summary>
public sealed record ResolveLessonReportsCommand(Guid LessonId) : ICommand<bool>;

public sealed class ResolveLessonReportsCommandValidator : AbstractValidator<ResolveLessonReportsCommand>
{
    public ResolveLessonReportsCommandValidator() => RuleFor(x => x.LessonId).Id();
}

public sealed class ResolveLessonReportsCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser, IActivityLogger activityLogger, TimeProvider clock)
    : ICommandHandler<ResolveLessonReportsCommand, bool>
{
    public async ValueTask<bool> Handle(ResolveLessonReportsCommand request, CancellationToken ct)
    {
        var reports = await ReportScope.OpenOnItemAsync(dbContext, currentUser, ReportTarget.Lesson, request.LessonId, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        reports.ForEach(r => r.Resolve(ReportStatus.Resolved, now));
        await activityLogger.StageAsync("Report.Resolved", nameof(ReportTarget.Lesson), request.LessonId.ToString(),
            $"Resolved {reports.Count} report(s)", ct);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

internal static class ReportScope
{
    /// <summary>Open reports the caller may moderate: all for an admin, their own courses' lounges and lessons for an instructor.</summary>
    public static IQueryable<ContentReport> OpenFor(IAppDbContext dbContext, ICurrentUser currentUser)
    {
        var open = dbContext.ContentReports.AsNoTracking().Where(r => r.Status == ReportStatus.Open);
        if (currentUser.IsInRole(AppRoles.Admin))
            return open;
        var userId = currentUser.UserId ?? string.Empty;
        if (!currentUser.IsInRole(AppRoles.Instructor) || userId.Length == 0)
            return open.Where(_ => false);
        return open.Where(r => (r.Target == ReportTarget.LoungeMessage || r.Target == ReportTarget.Lesson) &&
            dbContext.Courses.Any(c => c.Id == r.CourseId && c.InstructorProfile != null && c.InstructorProfile.ApplicationUserId == userId));
    }

    /// <summary>The open reports on one item, tracked; not found when there are none the caller may moderate.</summary>
    public static async Task<List<ContentReport>> OpenOnItemAsync(IAppDbContext dbContext, ICurrentUser currentUser,
        ReportTarget target, Guid targetId, CancellationToken ct)
    {
        var ids = await OpenFor(dbContext, currentUser)
            .Where(r => r.Target == target && r.TargetId == targetId)
            .Select(r => r.Id)
            .ToListAsync(ct);
        if (ids.Count == 0)
            throw new NotFoundException(target.ToString(), targetId);
        return await dbContext.ContentReports.Where(r => ids.Contains(r.Id)).ToListAsync(ct);
    }
}
