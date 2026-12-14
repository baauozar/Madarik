using FluentValidation;
using FluentValidation.Results;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Security;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.EntityFrameworkCore;
using ValidationException = Madarik.Application.Common.Exceptions.ValidationException;

namespace Madarik.Application.Features.Messages;

/// <summary>
/// A signed-in student's message from the contact form, optionally about one of their own paid
/// orders. The sender's id, name and email come from the session, never the form. <see cref="IsArabic"/> picks the
/// language of the account name stored on the message.
/// </summary>
public sealed record CreateStudentMessageCommand(
    ContactMessageTopic Topic,
    Guid? OrderId,
    string Subject,
    string Message,
    bool IsArabic) : ICommand<CreateStudentMessageResult>;

public enum CreateStudentMessageOutcome
{
    Created = 0,
    /// <summary>The same post moments ago (a double click): nothing new is saved and the sender sees the same success.</summary>
    Repeated,
    /// <summary>The 24-hour limit: nothing saved.</summary>
    DailyLimitReached
}

/// <summary>The outcome of sending a student message.</summary>
/// <param name="RetryAfter">For the limit: when the oldest message in the window leaves it.</param>
public sealed record CreateStudentMessageResult(CreateStudentMessageOutcome Outcome, Guid? MessageId = null, TimeSpan? RetryAfter = null)
{
    public bool IsSent => Outcome is CreateStudentMessageOutcome.Created or CreateStudentMessageOutcome.Repeated;
}

public sealed class CreateStudentMessageCommandValidator : AbstractValidator<CreateStudentMessageCommand>
{
    public const int SubjectMax = 180;
    public const int MessageMin = 10;
    /// <summary>A signed-in sender's limit; a visitor's message keeps 4000.</summary>
    public const int MessageMax = 2000;

    public CreateStudentMessageCommandValidator()
    {
        RuleFor(x => x.Topic).IsInEnum();
        RuleFor(x => x.OrderId!.Value).Id().When(x => x.OrderId is not null);
        RuleFor(x => x.Subject).NotEmpty().MaximumLength(SubjectMax);
        RuleFor(x => x.Message).NotEmpty().Length(MessageMin, MessageMax);
    }
}

public sealed class CreateStudentMessageCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IRequestThrottle throttle,
    IRepeatedPostKeyHasher repeatKeys,
    TimeProvider clock)
    : ICommandHandler<CreateStudentMessageCommand, CreateStudentMessageResult>
{
    /// <summary>Messages one account may store in any 24 hours, counted from the table.</summary>
    public const int PerDay = 5;
    public static readonly TimeSpan Window = TimeSpan.FromHours(24);
    private static readonly TimeSpan LockWindow = TimeSpan.FromSeconds(30);
    private const int NameMax = 120;
    private const int EmailMax = 150;

    /// <summary>One lock per account around the count and the insert, so two posts at once cannot both take the last place.</summary>
    public static string LockKey(string userId) => $"student-message:{userId}";

    public async ValueTask<CreateStudentMessageResult> Handle(CreateStudentMessageCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId;
        var email = currentUser.Email?.Trim();
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(email))
            throw new NotFoundException(nameof(ContactMessage), "sender");

        var key = RepeatedPost.Key(repeatKeys, "student-message", userId,
            ((int)request.Topic).ToString(System.Globalization.CultureInfo.InvariantCulture), request.OrderId?.ToString("N"),
            request.Subject, request.Message);
        if (!(await throttle.TryAcquireAsync(key, RepeatedPost.Window, ct)).Acquired)
            return new CreateStudentMessageResult(CreateStudentMessageOutcome.Repeated);

        try
        {
            var result = await SaveUnderLockAsync(request, userId, email, ct);
            if (result.Outcome != CreateStudentMessageOutcome.Created)
                await throttle.ReleaseAsync(key, CancellationToken.None);
            return result;
        }
        catch
        {
            // A refused post is not a repeat: the corrected one must go through.
            await throttle.ReleaseAsync(key, CancellationToken.None);
            throw;
        }
    }

    private async Task<CreateStudentMessageResult> SaveUnderLockAsync(
        CreateStudentMessageCommand request, string userId, string email, CancellationToken ct)
    {
        // Fail closed: without the lock (another post holds it, or the throttle store is down) the count is not safe.
        var held = await throttle.TryLockAsync(LockKey(userId), LockWindow, ct);
        if (!held.Acquired)
            throw new BusinessRuleException(
                "Your previous message is still being sent. Open your messages in a moment.",
                "رسالتك السابقة قيد الإرسال. افتح رسائلك بعد لحظة.");
        try
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var since = now - Window;
            // Every message counts, also one an admin deleted since: deleting it gives the sender no new place.
            var recent = dbContext.ContactMessages.IgnoreQueryFilters().AsNoTracking()
                .Where(m => m.SenderUserId == userId && m.CreatedAtUtc > since);
            if (await recent.CountAsync(ct) >= PerDay)
            {
                var oldest = await recent.MinAsync(m => m.CreatedAtUtc, ct);
                var wait = oldest + Window - now;
                return new CreateStudentMessageResult(CreateStudentMessageOutcome.DailyLimitReached,
                    RetryAfter: wait > TimeSpan.Zero ? wait : TimeSpan.Zero);
            }

            if (request.OrderId is { } orderId)
            {
                // Foreign, refunded and missing orders share one answer, so the reply never tells that an order exists.
                if (!await StudentMessageOrders.Refundable(dbContext, userId).AnyAsync(o => o.Id == orderId, ct))
                    throw OrderNotAvailable();
                if (await HasOpenMessageAsync(orderId, ct))
                    throw OrderAlreadyOpen();
            }

            var name = (await currentUser.GetResolvedFullNameAsync(request.IsArabic, ct)).Trim();
            var message = ContactMessage.FromStudent(userId, Cut(name, NameMax), Cut(email, EmailMax), request.Subject, request.Message,
                request.Topic, request.OrderId);
            await dbContext.ContactMessages.AddAsync(message, ct);

            try
            {
                await dbContext.SaveChangesAsync(ct);
            }
            catch (DbUpdateException) when (request.OrderId is { } raced)
            {
                // Two posts about one order at once: the filtered unique index keeps one, and this one gets the field error.
                dbContext.ResetTracking();
                if (await HasOpenMessageAsync(raced, ct))
                    throw OrderAlreadyOpen();
                throw;
            }

            return new CreateStudentMessageResult(CreateStudentMessageOutcome.Created, message.Id);
        }
        finally
        {
            await throttle.ReleaseAsync(LockKey(userId), held.Holder, CancellationToken.None);
        }
    }

    private Task<bool> HasOpenMessageAsync(Guid orderId, CancellationToken ct)
        => dbContext.ContactMessages.AsNoTracking().AnyAsync(m => m.OrderId == orderId && m.Status != ContactMessageStatus.Closed, ct);

    private static string Cut(string value, int max) => value.Length <= max ? value : value[..max];

    public static ValidationException OrderNotAvailable() => new(
    [
        new ValidationFailure(nameof(CreateStudentMessageCommand.OrderId), ValidationText.Get("Val_MessageOrderNotAvailable",
            "Choose one of your own paid orders from the list, or send the message without an order."))
    ]);

    public static ValidationException OrderAlreadyOpen() => new(
    [
        new ValidationFailure(nameof(CreateStudentMessageCommand.OrderId), ValidationText.Get("Val_MessageOrderAlreadyOpen",
            "You already have an open message about this order. Follow it in your messages."))
    ]);
}

/// <summary>The orders a student may attach to a message: their own, paid and not refunded. The form's list and the handler use the same query.</summary>
public static class StudentMessageOrders
{
    public static IQueryable<Order> Refundable(IAppDbContext dbContext, string userId)
        => dbContext.Orders.AsNoTracking()
            .Where(o => o.StudentUserId == userId && o.Status == OrderStatus.Paid && o.RefundedAtUtc == null);
}
