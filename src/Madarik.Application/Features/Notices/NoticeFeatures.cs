using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Notices;

// The notification inbox. Every event that sends a live notice to one person also stores it for that person
// (NoticeInbox.Add, in the same save as the event), so a notice sent while they are offline, or after the toast faded,
// is still in the bell. Admin-wide broadcasts are not stored. Private: only the recipient ever reads or changes a notice.

public static class NoticeInbox
{
    /// <summary>Stores one notice per recipient (duplicates and blanks skipped); the caller saves with its own change.</summary>
    public static void Add(IAppDbContext dbContext, IEnumerable<string> recipientUserIds, string kind,
        string textEn, string textAr, string? linkPath, Guid? courseId = null)
    {
        foreach (var userId in recipientUserIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal))
            dbContext.UserNotices.Add(new UserNotice(userId, kind, textEn, textAr, linkPath, courseId));
    }

    public static void Add(IAppDbContext dbContext, string recipientUserId, string kind,
        string textEn, string textAr, string? linkPath, Guid? courseId = null)
        => Add(dbContext, [recipientUserId], kind, textEn, textAr, linkPath, courseId);
}

public sealed record NoticeDto(
    Guid Id,
    string Kind,
    string TextEn,
    string TextAr,
    bool IsRead,
    DateTime CreatedAtUtc);

/// <param name="UnreadCount">The real count; the bell shows "99+" above <see cref="BadgeCap"/>.</param>
public sealed record NoticeMenuDto(IReadOnlyList<NoticeDto> Latest, int UnreadCount)
{
    public const int BadgeCap = 99;
    public const int MenuSize = 30;
}

/// <summary>The bell: the newest 30 notices and the unread count.</summary>
public sealed record GetMyNoticeMenuQuery : IQuery<NoticeMenuDto>;

public sealed class GetMyNoticeMenuQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetMyNoticeMenuQuery, NoticeMenuDto>
{
    public async ValueTask<NoticeMenuDto> Handle(GetMyNoticeMenuQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var mine = dbContext.UserNotices.AsNoTracking().Where(n => n.RecipientUserId == userId);
        var latest = await NoticeReads.Newest(mine).Take(NoticeMenuDto.MenuSize).ToListAsync(ct);
        var unread = await mine.CountAsync(n => n.ReadAtUtc == null, ct);
        return new NoticeMenuDto(latest, unread);
    }
}

/// <summary>The notices page `/account/notices`, newest first, 20 a page.</summary>
public sealed record GetMyNoticesQuery(int Page = 1) : IQuery<PagedResultDto<NoticeDto>>
{
    public const int PageSize = 20;
}

public sealed class GetMyNoticesQueryValidator : AbstractValidator<GetMyNoticesQuery>
{
    public GetMyNoticesQueryValidator() => RuleFor(x => x.Page).InclusiveBetween(1, 10_000);
}

public sealed class GetMyNoticesQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetMyNoticesQuery, PagedResultDto<NoticeDto>>
{
    public async ValueTask<PagedResultDto<NoticeDto>> Handle(GetMyNoticesQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var mine = dbContext.UserNotices.AsNoTracking().Where(n => n.RecipientUserId == userId);
        var total = await mine.CountAsync(ct);
        var pages = Math.Max(1, (int)Math.Ceiling(total / (double)GetMyNoticesQuery.PageSize));
        var page = Math.Min(request.Page, pages);
        var items = await NoticeReads.Newest(mine)
            .Skip((page - 1) * GetMyNoticesQuery.PageSize)
            .Take(GetMyNoticesQuery.PageSize)
            .ToListAsync(ct);
        return new PagedResultDto<NoticeDto>(items, page, GetMyNoticesQuery.PageSize, total, pages);
    }
}

/// <summary>
/// Opens one notice: marks it read and returns where to go. Null means the user's dashboard: the notice has
/// no link, or its course is gone or no longer open to them. Another user's notice id is not found.
/// </summary>
public sealed record OpenNoticeCommand(Guid NoticeId) : ICommand<string?>;

public sealed class OpenNoticeCommandValidator : AbstractValidator<OpenNoticeCommand>
{
    public OpenNoticeCommandValidator() => RuleFor(x => x.NoticeId).Id();
}

public sealed class OpenNoticeCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<OpenNoticeCommand, string?>
{
    public async ValueTask<string?> Handle(OpenNoticeCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        var notice = await dbContext.UserNotices
            .FirstOrDefaultAsync(n => n.Id == request.NoticeId && n.RecipientUserId == userId, ct)
            ?? throw new NotFoundException(nameof(UserNotice), request.NoticeId);

        if (!notice.IsRead)
        {
            notice.MarkRead(clock.GetUtcNow().UtcDateTime);
            await dbContext.SaveChangesAsync(ct);
        }

        if (notice.LinkPath is null)
            return null;
        if (notice.CourseId is { } courseId && !await dbContext.Courses.AnyAsync(c => c.Id == courseId && c.Status != CourseStatus.Archived, ct))
            return null;
        return notice.LinkPath;
    }
}

/// <summary>"Mark all as read": only the caller's own notices. Returns how many changed.</summary>
public sealed record MarkAllNoticesReadCommand : ICommand<int>;

public sealed class MarkAllNoticesReadCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<MarkAllNoticesReadCommand, int>
{
    public async ValueTask<int> Handle(MarkAllNoticesReadCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? string.Empty;
        // Tracked, not ExecuteUpdate: the handler tests run on EF InMemory. A user holds at most 90 days of notices.
        var unread = await dbContext.UserNotices
            .Where(n => n.RecipientUserId == userId && n.ReadAtUtc == null)
            .ToListAsync(ct);
        if (unread.Count == 0)
            return 0;

        var now = clock.GetUtcNow().UtcDateTime;
        unread.ForEach(n => n.MarkRead(now));
        await dbContext.SaveChangesAsync(ct);
        return unread.Count;
    }
}

internal static class NoticeReads
{
    public static IQueryable<NoticeDto> Newest(IQueryable<UserNotice> notices)
        => notices
            .OrderByDescending(n => n.CreatedAtUtc).ThenByDescending(n => n.Id)
            .Select(n => new NoticeDto(n.Id, n.Kind, n.TextEn, n.TextAr, n.ReadAtUtc != null, n.CreatedAtUtc));
}
