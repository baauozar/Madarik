using System.Globalization;
using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Validators;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Classroom.Queries;

/// <param name="SentAt">HH:mm in UTC (a fallback if the browser does not convert it).</param>
/// <param name="SentAtUtc">ISO UTC: the browser shows it in the student's time zone.</param>
/// <param name="Id">The stored message id: the page merges history and live messages by it.</param>
public sealed record CourseChatHistoryItemDto(Guid Id, string SenderName, string MessageText, bool IsInstructor, string SentAt, string SentAtUtc)
{
    /// <summary>Hidden after a report: <see cref="MessageText"/> is empty and the lounge shows "Hidden by a moderator".</summary>
    public bool IsHiddenByModerator { get; init; }

    /// <summary>The sender, so the page offers "Report" on other people's messages only (never shown).</summary>
    public bool IsMine { get; init; }
}

/// <summary>The latest messages of the course's lounge on joining. Only for those with access to the classroom (enrolled student, the course's instructor, admin); anyone else gets an empty list.</summary>
/// <param name="IsAdmin">From the hub's principal (see <see cref="IClassroomAccess"/>).</param>
public sealed record GetCourseChatHistoryQuery(string UserId, Guid CourseId, bool IsAdmin = false) : IQuery<IReadOnlyList<CourseChatHistoryItemDto>>;

public sealed class GetCourseChatHistoryQueryValidator : AbstractValidator<GetCourseChatHistoryQuery>
{
    public GetCourseChatHistoryQueryValidator()
    {
        RuleFor(x => x.UserId).UserId();
        RuleFor(x => x.CourseId).Id();
    }
}

public sealed class GetCourseChatHistoryQueryHandler(IAppDbContext dbContext, IClassroomAccess classroomAccess)
    : IQueryHandler<GetCourseChatHistoryQuery, IReadOnlyList<CourseChatHistoryItemDto>>
{
    public const int Shown = 30;

    public async ValueTask<IReadOnlyList<CourseChatHistoryItemDto>> Handle(GetCourseChatHistoryQuery request, CancellationToken ct)
    {
        if (!await classroomAccess.CanAccessClassroomAsync(request.UserId, request.IsAdmin, request.CourseId, ct))
            return [];

        var rows = await dbContext.CourseChatMessages
            .AsNoTracking()
            .Where(m => m.CourseId == request.CourseId)
            .OrderByDescending(m => m.CreatedAtUtc).ThenByDescending(m => m.Id)
            .Take(Shown)
            .Select(m => new { m.Id, m.SenderName, m.MessageText, m.IsInstructorMessage, m.CreatedAtUtc, m.IsHiddenByModerator, m.SenderUserId })
            .ToListAsync(ct);

        return rows
            .OrderBy(m => m.CreatedAtUtc).ThenBy(m => m.Id)
            .Select(m => new CourseChatHistoryItemDto(
                m.Id,
                m.SenderName,
                m.IsHiddenByModerator ? string.Empty : m.MessageText,
                m.IsInstructorMessage,
                m.CreatedAtUtc.ToString("HH:mm", CultureInfo.InvariantCulture),
                m.CreatedAtUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))
            {
                IsHiddenByModerator = m.IsHiddenByModerator,
                IsMine = string.Equals(m.SenderUserId, request.UserId, StringComparison.Ordinal)
            })
            .ToList();
    }
}
