using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Paging;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Enums;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Mail;

/// <summary>
/// The sent list at /admin/mail/sent: newest first, filter by status. Test sends are never listed and the
/// body is not read. The status is the live outbox state while the outbox row exists, then the record's own settled state.
/// </summary>
public sealed record GetSentEmailsPageQuery(int Page = 1, OfficialEmailStatus? Status = null, int PageSize = 25)
    : IQuery<PagedResultDto<SentEmailItemDto>>;

public sealed record SentEmailItemDto(
    Guid Id,
    DateTime SentAtUtc,
    string SentByUserId,
    string? SentByNameEn,
    string? SentByNameAr,
    string ToEmail,
    string Subject,
    MailLanguage Language,
    MailDirection Direction,
    OutboxPriority Priority,
    OfficialEmailStatus Status,
    Guid? ContactMessageId);

public sealed class GetSentEmailsPageQueryValidator : AbstractValidator<GetSentEmailsPageQuery>
{
    public GetSentEmailsPageQueryValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, Guards.MaxPage);
        RuleFor(x => x.Status).IsInEnum();
        RuleFor(x => x.PageSize).InclusiveBetween(1, Paging.MaxPageSize);
    }
}

public sealed class GetSentEmailsPageQueryHandler(IAppDbContext dbContext, ICurrentUser currentUser, IUserDirectory directory)
    : IQueryHandler<GetSentEmailsPageQuery, PagedResultDto<SentEmailItemDto>>
{
    public async ValueTask<PagedResultDto<SentEmailItemDto>> Handle(GetSentEmailsPageQuery request, CancellationToken ct)
    {
        OfficialEmailDrafts.RequireAdmin(currentUser);

        var rows = dbContext.OfficialEmails.AsNoTracking()
            .Where(e => !e.IsTest)
            .Select(e => new
            {
                e.Id,
                e.CreatedAtUtc,
                e.SentByUserId,
                e.ToEmail,
                e.Subject,
                e.Language,
                e.Direction,
                e.Priority,
                e.ContactMessageId,
                Status = dbContext.OutboxMessages
                    .Where(o => o.Id == e.OutboxMessageId)
                    .Select(o => (OfficialEmailStatus?)(o.ProcessedOnUtc != null
                        ? OfficialEmailStatus.Sent
                        : o.IsDeadLetter ? OfficialEmailStatus.Failed : OfficialEmailStatus.Queued))
                    .FirstOrDefault() ?? e.Status
            });

        if (request.Status is { } status)
            rows = rows.Where(r => r.Status == status);

        var (requested, size) = Paging.Normalize(request.Page, request.PageSize);
        var window = await rows.CountPageAsync(requested, size, ct);
        var page = await rows
            .OrderByDescending(r => r.CreatedAtUtc).ThenByDescending(r => r.Id)
            .Page(window)
            .ToListAsync(ct);

        var names = (await directory.GetDisplayNamesAsync(page.Select(r => r.SentByUserId).Distinct().ToList(), ct))
            .ToDictionary(n => n.UserId, StringComparer.Ordinal);
        var items = page
            .Select(r => new SentEmailItemDto(
                r.Id, r.CreatedAtUtc, r.SentByUserId,
                names.GetValueOrDefault(r.SentByUserId)?.FullNameEn, names.GetValueOrDefault(r.SentByUserId)?.FullNameAr,
                r.ToEmail, r.Subject, r.Language, r.Direction, r.Priority, r.Status, r.ContactMessageId))
            .ToList();

        return new PagedResultDto<SentEmailItemDto>(items, window.Page, window.Size, window.Total, window.TotalPages);
    }
}
