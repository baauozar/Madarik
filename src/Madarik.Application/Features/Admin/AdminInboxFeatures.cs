// The admin's contact message inbox: one list for visitors' and students' messages with paging, search
// and a status filter, the details page with the order card, and closing a message. Every handler checks the admin
// again; anyone else is told the item does not exist.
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

namespace Madarik.Application.Features.Admin;

/// <summary>"Contact us" messages with search by name/email/subject, an unread filter and a status filter.</summary>
public sealed record GetAdminMessagesPageQuery(
    int Page = 1, string? Search = null, bool UnreadOnly = false, int PageSize = 25, ContactMessageStatus? Status = null)
    : IQuery<PagedResultDto<ContactMessageItemDto>>;

public sealed class GetAdminMessagesPageQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser)
    : IQueryHandler<GetAdminMessagesPageQuery, PagedResultDto<ContactMessageItemDto>>
{
    public async ValueTask<PagedResultDto<ContactMessageItemDto>> Handle(GetAdminMessagesPageQuery request, CancellationToken ct)
    {
        AdminInbox.RequireAdmin(currentUser, "list");
        var query = dbContext.ContactMessages.AsNoTracking();

        if (request.UnreadOnly)
            query = query.Where(m => !m.IsRead);

        if (request.Status is { } status)
            query = query.Where(m => m.Status == status);

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var s = request.Search.Trim();
            query = query.Where(m => m.FullName.Contains(s) || m.Email.Contains(s) || m.Subject.Contains(s));
        }

        var (requested, size) = Paging.Normalize(request.Page, request.PageSize);
        var window = await query.CountPageAsync(requested, size, ct);

        var items = await query
            .OrderByDescending(m => m.CreatedAtUtc).ThenBy(m => m.Id)
            .Page(window)
            .Select(m => new ContactMessageItemDto(m.Id, m.FullName, m.Phone, m.Email, m.Subject, m.Message, m.IsRead, m.CreatedAtUtc)
            {
                Status = m.Status,
                Topic = m.Topic,
                IsFromStudent = m.SenderUserId != null,
                HasOrder = m.OrderId != null
            })
            .ToListAsync(ct);

        return new PagedResultDto<ContactMessageItemDto>(items, window.Page, window.Size, window.Total, window.TotalPages);
    }
}

public sealed class GetAdminMessagesPageQueryValidator : AbstractValidator<GetAdminMessagesPageQuery>
{
    public GetAdminMessagesPageQueryValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, Guards.MaxPage);
        RuleFor(x => x.Search!).MaximumLength(Guards.MaxSearch);
        RuleFor(x => x.PageSize).InclusiveBetween(1, 100);
        RuleFor(x => x.Status).IsInEnum();
    }
}

/// <summary>The order a message is about, read live from Orders and Enrollments (never copied onto the message).</summary>
/// <param name="AgeDays">Whole days since the payment (<see cref="RefundPolicy.OrderAgeDays"/>).</param>
/// <param name="CompletionPercent">The student's progress in the course (0 once the enrollment is gone).</param>
/// <param name="IsOutsidePolicy">The policy warning; it only warns, the admin can still refund.</param>
/// <param name="CanRefund">Paid and not refunded: the "Refund" button shows.</param>
public sealed record AdminMessageOrderCardDto(
    Guid OrderId,
    string PaymentReference,
    string CourseTitleEn,
    string CourseTitleAr,
    decimal Amount,
    OrderStatus Status,
    DateTime PaidAtUtc,
    DateTime? RefundedAtUtc,
    int AgeDays,
    int CompletionPercent,
    bool IsOutsidePolicy,
    bool CanRefund);

/// <summary>One reply sent on a contact message, as the admin sees it.</summary>
/// <param name="BodyHtml">Rendered by <see cref="OfficialMailMarkup"/>, the renderer of the email itself.</param>
public sealed record AdminMessageReplyDto(Guid Id, DateTime SentAtUtc, string SentByUserId, string ToEmail, string Subject, OfficialEmailStatus Status, string BodyHtml);

/// <summary>A contact message with its order, replies and the actions open to the admin.</summary>
/// <param name="RowVersion">The form token of reply, refund and close: a second admin's stale form is refused.</param>
public sealed record AdminMessageDetailsDto(
    Guid Id,
    string FullName,
    string Email,
    string Phone,
    string Subject,
    string Message,
    ContactMessageTopic Topic,
    ContactMessageStatus Status,
    bool IsRead,
    bool IsFromStudent,
    DateTime CreatedAtUtc,
    DateTime? ClosedAtUtc,
    byte[] RowVersion,
    AdminMessageOrderCardDto? Order,
    IReadOnlyList<AdminMessageReplyDto> Replies)
{
    /// <summary>Not Closed: the composer opens with To, subject and language fixed from the message.</summary>
    public bool CanReply => Status != ContactMessageStatus.Closed;
}

/// <summary>The details page of one message (/admin/messages/details/{id}).</summary>
public sealed record GetAdminMessageDetailsQuery(Guid MessageId) : IQuery<AdminMessageDetailsDto>;

public sealed class GetAdminMessageDetailsQueryValidator : AbstractValidator<GetAdminMessageDetailsQuery>
{
    public GetAdminMessageDetailsQueryValidator() => RuleFor(x => x.MessageId).Id();
}

public sealed class GetAdminMessageDetailsQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser, TimeProvider clock)
    : IQueryHandler<GetAdminMessageDetailsQuery, AdminMessageDetailsDto>
{
    private const int ReplyHeadingLevel = 3;

    public async ValueTask<AdminMessageDetailsDto> Handle(GetAdminMessageDetailsQuery request, CancellationToken ct)
    {
        AdminInbox.RequireAdmin(currentUser, request.MessageId);

        var message = await dbContext.ContactMessages.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == request.MessageId, ct)
            ?? throw new NotFoundException(nameof(ContactMessage), request.MessageId);

        var order = message.OrderId is { } orderId ? await OrderCardAsync(orderId, ct) : null;

        var replies = (await dbContext.OfficialEmails.AsNoTracking()
                .Where(e => e.ContactMessageId == message.Id && !e.IsTest)
                .OrderBy(e => e.CreatedAtUtc).ThenBy(e => e.Id)
                .Select(e => new
                {
                    e.Id,
                    e.CreatedAtUtc,
                    e.SentByUserId,
                    e.ToEmail,
                    e.Subject,
                    e.Body,
                    // The live outbox state while its row exists, then the record's own settled state (as in the sent list).
                    Status = dbContext.OutboxMessages
                        .Where(o => o.Id == e.OutboxMessageId)
                        .Select(o => (OfficialEmailStatus?)(o.ProcessedOnUtc != null
                            ? OfficialEmailStatus.Sent
                            : o.IsDeadLetter ? OfficialEmailStatus.Failed : OfficialEmailStatus.Queued))
                        .FirstOrDefault() ?? e.Status
                })
                .ToListAsync(ct))
            .Select(e => new AdminMessageReplyDto(e.Id, e.CreatedAtUtc, e.SentByUserId, e.ToEmail, e.Subject, e.Status,
                OfficialMailMarkup.ToHtml(e.Body, headingLevel: ReplyHeadingLevel)))
            .ToList();

        return new AdminMessageDetailsDto(
            message.Id, message.FullName, message.Email, message.Phone, message.Subject, message.Message, message.Topic,
            message.Status, message.IsRead, message.SenderUserId is not null, message.CreatedAtUtc, message.ClosedAtUtc,
            message.RowVersion, order, replies);
    }

    private async Task<AdminMessageOrderCardDto?> OrderCardAsync(Guid orderId, CancellationToken ct)
    {
        var order = await dbContext.Orders.AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new
            {
                o.Id,
                o.StudentUserId,
                o.CourseId,
                o.PaymentReference,
                TitleEn = o.Course != null ? o.Course.TitleEn : "Course",
                TitleAr = o.Course != null ? o.Course.TitleAr : "دورة",
                o.Amount,
                o.Status,
                Paid = o.PaidAtUtc ?? o.CreatedAtUtc,
                o.RefundedAtUtc
            })
            .FirstOrDefaultAsync(ct);
        if (order is null)
            return null;

        // The live enrollment only: a refunded student has none, so the completion reads 0.
        var completion = await dbContext.Enrollments.AsNoTracking()
            .Where(e => e.StudentUserId == order.StudentUserId && e.CourseId == order.CourseId)
            .Select(e => (int?)e.ProgressPercentage)
            .MaxAsync(ct) ?? 0;
        var age = RefundPolicy.OrderAgeDays(order.Paid, clock.GetUtcNow().UtcDateTime);

        return new AdminMessageOrderCardDto(
            order.Id, order.PaymentReference ?? "DEMO", order.TitleEn, order.TitleAr, order.Amount, order.Status, order.Paid,
            order.RefundedAtUtc, age, completion, RefundPolicy.IsOutsidePolicy(age, completion),
            CanRefund: order.Status == OrderStatus.Paid);
    }
}

/// <summary>Closes a message: it takes no further reply. <see cref="RowVersion"/> is the version the admin's page read.</summary>
public sealed record CloseContactMessageCommand(Guid MessageId, byte[]? RowVersion) : ICommand<bool>;

public sealed class CloseContactMessageCommandValidator : AbstractValidator<CloseContactMessageCommand>
{
    public CloseContactMessageCommandValidator() => RuleFor(x => x.MessageId).Id();
}

/// <summary>Returns false when the message was closed already (nothing changes).</summary>
public sealed class CloseContactMessageCommandHandler(IAppDbContext dbContext, ICurrentUser currentUser, TimeProvider clock)
    : ICommandHandler<CloseContactMessageCommand, bool>
{
    public async ValueTask<bool> Handle(CloseContactMessageCommand request, CancellationToken ct)
    {
        AdminInbox.RequireAdmin(currentUser, request.MessageId);

        var message = await dbContext.ContactMessages.FirstOrDefaultAsync(m => m.Id == request.MessageId, ct)
            ?? throw new NotFoundException(nameof(ContactMessage), request.MessageId);
        dbContext.ExpectRowVersion(message, request.RowVersion);
        if (message.IsClosed)
            return false;

        // The status change is audited by the interceptor (ContactMessage is a tracked type).
        message.Close(clock.GetUtcNow().UtcDateTime);
        message.MarkAsRead();
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

/// <summary>Shared rules of the message pages, the reply and the refund from a message.</summary>
public static class AdminInbox
{
    /// <summary>The caller must be an admin; anyone else is told the item does not exist.</summary>
    public static void RequireAdmin(ICurrentUser currentUser, object key)
    {
        if (!currentUser.IsAdmin || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new NotFoundException(nameof(ContactMessage), key);
    }

    /// <summary>
    /// A staff answer (a reply or a refund) always writes the message row, even when its status is already Replied: the
    /// UPDATE then carries the version the admin's form read, and the new version refuses a second admin's form loaded
    /// before it. Without it, two answers to a Replied message would both pass, since nothing on the row changed.
    /// </summary>
    public static void RecordStaffAnswer(IAppDbContext dbContext, ContactMessage message)
    {
        if (message.Status == ContactMessageStatus.New)
            message.MarkReplied();
        message.MarkAsRead();
        dbContext.ContactMessages.Entry(message).Property(m => m.Status).IsModified = true;
    }
}
