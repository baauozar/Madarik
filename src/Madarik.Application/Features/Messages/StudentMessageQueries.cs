using FluentValidation;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Messages;

// The student's side of the order list on the contact form, "my messages" and one thread. Every query is
// scoped to ICurrentUser; another student's message is not found.

/// <summary>An order the student can still ask to refund.</summary>
/// <param name="HasOpenMessage">A New or Replied message is already about this order, so a second one would be refused.</param>
public sealed record MyRefundableOrderDto(
    Guid OrderId,
    string PaymentReference,
    string CourseTitleEn,
    string CourseTitleAr,
    DateTime PaidAtUtc,
    bool HasOpenMessage);

/// <summary>The signed-in sender's own paid, not refunded orders, newest first (the contact form's order list).</summary>
public sealed record GetMyOpenRefundableOrdersQuery : IQuery<IReadOnlyList<MyRefundableOrderDto>>
{
    /// <summary>A bound on the list; a student with more paid orders picks among the newest.</summary>
    public const int Limit = 50;
}

public sealed class GetMyOpenRefundableOrdersQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetMyOpenRefundableOrdersQuery, IReadOnlyList<MyRefundableOrderDto>>
{
    public async ValueTask<IReadOnlyList<MyRefundableOrderDto>> Handle(GetMyOpenRefundableOrdersQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (string.IsNullOrWhiteSpace(userId))
            return [];

        return await StudentMessageOrders.Refundable(dbContext, userId)
            .OrderByDescending(o => o.PaidAtUtc ?? o.CreatedAtUtc).ThenByDescending(o => o.Id)
            .Take(GetMyOpenRefundableOrdersQuery.Limit)
            .Select(o => new MyRefundableOrderDto(
                o.Id,
                o.PaymentReference ?? "DEMO",
                o.Course != null ? o.Course.TitleEn : "Course",
                o.Course != null ? o.Course.TitleAr : "دورة",
                o.PaidAtUtc ?? o.CreatedAtUtc,
                dbContext.ContactMessages.Any(m => m.OrderId == o.Id && m.Status != ContactMessageStatus.Closed)))
            .ToListAsync(ct);
    }
}

public sealed record MyMessageItemDto(
    Guid Id,
    string Subject,
    ContactMessageTopic Topic,
    ContactMessageStatus Status,
    DateTime SentAtUtc,
    string? CourseTitleEn,
    string? CourseTitleAr,
    int ReplyCount);

/// <summary>"My messages" at /student/messages, newest first.</summary>
public sealed record GetMyMessagesQuery(int Page = 1) : IQuery<PagedResultDto<MyMessageItemDto>>
{
    public const int PageSize = 20;
}

public sealed class GetMyMessagesQueryValidator : AbstractValidator<GetMyMessagesQuery>
{
    public GetMyMessagesQueryValidator() => RuleFor(x => x.Page).InclusiveBetween(1, Guards.MaxPage);
}

public sealed class GetMyMessagesQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetMyMessagesQuery, PagedResultDto<MyMessageItemDto>>
{
    public async ValueTask<PagedResultDto<MyMessageItemDto>> Handle(GetMyMessagesQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        // A caller without an id sees nothing, never the visitors' messages (their sender id is null).
        var mine = string.IsNullOrWhiteSpace(userId)
            ? dbContext.ContactMessages.AsNoTracking().Where(_ => false)
            : dbContext.ContactMessages.AsNoTracking().Where(m => m.SenderUserId == userId);

        var window = await mine.CountPageAsync(Math.Max(1, request.Page), GetMyMessagesQuery.PageSize, ct);
        var items = await mine
            .OrderByDescending(m => m.CreatedAtUtc).ThenByDescending(m => m.Id)
            .Page(window)
            .Select(m => new MyMessageItemDto(
                m.Id,
                m.Subject,
                m.Topic,
                m.Status,
                m.CreatedAtUtc,
                dbContext.Orders.Where(o => o.Id == m.OrderId).Select(o => o.Course!.TitleEn).FirstOrDefault(),
                dbContext.Orders.Where(o => o.Id == m.OrderId).Select(o => o.Course!.TitleAr).FirstOrDefault(),
                dbContext.OfficialEmails.Count(e => e.ContactMessageId == m.Id && !e.IsTest)))
            .ToListAsync(ct);

        return new PagedResultDto<MyMessageItemDto>(items, window.Page, window.Size, window.Total, window.TotalPages);
    }
}

/// <summary>One staff reply in a student's message thread.</summary>
/// <param name="BodyHtml">The reply rendered by <see cref="OfficialMailMarkup"/>, the same renderer as the email; never the raw text.</param>
public sealed record MyMessageReplyDto(Guid Id, DateTime SentAtUtc, string Subject, MailLanguage Language, MailDirection Direction, string BodyHtml);

public sealed record MyMessageThreadDto(
    Guid Id,
    string Subject,
    ContactMessageTopic Topic,
    ContactMessageStatus Status,
    DateTime SentAtUtc,
    string Message,
    string? OrderReference,
    string? CourseTitleEn,
    string? CourseTitleAr,
    IReadOnlyList<MyMessageReplyDto> Replies);

/// <summary>One of the student's own messages with the staff replies (/student/messages/{id}); anyone else's is not found.</summary>
public sealed record GetMyMessageThreadQuery(Guid MessageId) : IQuery<MyMessageThreadDto>;

public sealed class GetMyMessageThreadQueryValidator : AbstractValidator<GetMyMessageThreadQuery>
{
    public GetMyMessageThreadQueryValidator() => RuleFor(x => x.MessageId).Id();
}

public sealed class GetMyMessageThreadQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetMyMessageThreadQuery, MyMessageThreadDto>
{
    /// <summary>A "# " line of a reply sits under the page's own headings.</summary>
    private const int ReplyHeadingLevel = 3;

    public async ValueTask<MyMessageThreadDto> Handle(GetMyMessageThreadQuery request, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        if (string.IsNullOrWhiteSpace(userId))
            throw new NotFoundException(nameof(ContactMessage), request.MessageId);

        // The owner is part of the same query: another student's id and a missing id look the same.
        var message = await dbContext.ContactMessages.AsNoTracking()
            .Where(m => m.Id == request.MessageId && m.SenderUserId == userId)
            .Select(m => new
            {
                m.Id,
                m.Subject,
                m.Topic,
                m.Status,
                m.CreatedAtUtc,
                m.Message,
                Order = dbContext.Orders.Where(o => o.Id == m.OrderId)
                    .Select(o => new { o.PaymentReference, TitleEn = o.Course!.TitleEn, TitleAr = o.Course.TitleAr })
                    .FirstOrDefault()
            })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(ContactMessage), request.MessageId);

        var replies = await dbContext.OfficialEmails.AsNoTracking()
            .Where(e => e.ContactMessageId == message.Id && !e.IsTest)
            .OrderBy(e => e.CreatedAtUtc).ThenBy(e => e.Id)
            .Select(e => new { e.Id, e.CreatedAtUtc, e.Subject, e.Language, e.Direction, e.Body })
            .ToListAsync(ct);

        return new MyMessageThreadDto(
            message.Id,
            message.Subject,
            message.Topic,
            message.Status,
            message.CreatedAtUtc,
            message.Message,
            message.Order?.PaymentReference,
            message.Order?.TitleEn,
            message.Order?.TitleAr,
            replies.Select(r => new MyMessageReplyDto(
                r.Id, r.CreatedAtUtc, r.Subject, r.Language, r.Direction,
                OfficialMailMarkup.ToHtml(r.Body, headingLevel: ReplyHeadingLevel))).ToList());
    }
}
