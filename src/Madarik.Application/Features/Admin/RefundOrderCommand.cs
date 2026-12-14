using FluentValidation;
using Madarik.Application.Common.Caching;
using Madarik.Application.Common.Exceptions;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Validators;
using Madarik.Application.Features.Courses;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Domain.Events;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Admin;

/// <summary>
/// Refunds a paid order inside one transaction (with ExecutionStrategy):
/// cancel the order -> return the coupon seat -> soft-delete the enrollment and decrement the counter (which also invalidates the certificate) -> delete the student's review of the course
/// (they are no longer enrolled, so it must not stay published) -> audit log -> email to the student through the Outbox.
/// Returns false if the order does not exist or was not paid.
/// From a contact message the form sends <see cref="ContactMessageId"/> and the message's <see cref="RowVersion"/>
/// instead of an order: the order is the one stored on the message, and the refund, the message status (New becomes
/// Replied) and the audit link commit in the same transaction. Only an admin may refund; anyone else gets not found.
/// </summary>
public sealed record RefundOrderCommand(Guid? OrderId, string? Reason, bool IsArabic, Guid? ContactMessageId, byte[]? RowVersion)
    : ICommand<bool>, IInvalidatesPublicCache;

public sealed class RefundOrderCommandHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IActivityLogger activityLogger,
    ICourseChatMembership chatMembership,
    IOptions<AppOptions> appOptions,
    TimeProvider clock,
    IUserDirectory directory,
    ILogger<RefundOrderCommandHandler> logger,
    ICertificatePdfGenerator certificates)
    : ICommandHandler<RefundOrderCommand, bool>
{
    public async ValueTask<bool> Handle(RefundOrderCommand request, CancellationToken ct)
    {
        // The area policy is not the only guard: the handler checks the admin itself.
        if (!currentUser.IsAdmin || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new NotFoundException(nameof(Order), (object?)request.ContactMessageId ?? request.OrderId ?? Guid.Empty);

        var strategy = dbContext.Database.CreateExecutionStrategy();
        string? revokedCertificateCode = null;

        var refunded = await strategy.ExecuteAsync(async () =>
        {
            dbContext.ResetTracking();
            revokedCertificateCode = null;
            await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);

            ContactMessage? message = null;
            Guid orderId;
            if (request.ContactMessageId is { } messageId)
            {
                // The order comes from the message row, never from the form; a stale page is refused before anything changes.
                message = await dbContext.ContactMessages.FirstOrDefaultAsync(m => m.Id == messageId, ct)
                    ?? throw new NotFoundException(nameof(ContactMessage), messageId);
                dbContext.ExpectRowVersion(message, request.RowVersion);
                if (message.OrderId is not { } linked)
                    return null;
                orderId = linked;
            }
            else
            {
                orderId = request.OrderId ?? Guid.Empty;
            }

            var order = await dbContext.Orders.FirstOrDefaultAsync(o => o.Id == orderId, ct);
            if (order is null || order.Status != OrderStatus.Paid)
                return null;

            order.MarkFailedOrCancelled(clock.GetUtcNow().UtcDateTime);

            if (!string.IsNullOrWhiteSpace(order.AppliedCouponCode))
            {
                var code = order.AppliedCouponCode.Trim().ToUpperInvariant();
                await dbContext.Coupons
                    .Where(c => c.Code == code && c.UsedCount > 0)
                    // Checkout deactivates a coupon when its last seat is taken; giving the seat back reactivates it.
                    // A coupon the admin switched off while seats remained (UsedCount < MaxUses) stays off.
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(c => c.UsedCount, c => c.UsedCount - 1)
                        .SetProperty(c => c.IsActive, c => c.IsActive || c.UsedCount >= c.MaxUses), ct);
            }

            var enrollment = await dbContext.Enrollments
                .FirstOrDefaultAsync(e => e.StudentUserId == order.StudentUserId && e.CourseId == order.CourseId, ct);

            // The certificate is written on the enrollment: deleting it invalidates the certificate (the verification page cannot find it). The email says so explicitly.
            var revokesCertificate = !string.IsNullOrEmpty(enrollment?.CertificateVerificationCode);
            if (enrollment is not null)
            {
                enrollment.MarkDeleted();
                await dbContext.Courses
                    .Where(c => c.Id == order.CourseId && c.EnrolledStudentsCount > 0)
                    .ExecuteUpdateAsync(s => s.SetProperty(c => c.EnrolledStudentsCount, c => c.EnrolledStudentsCount - 1), ct);
            }

            var reviews = await dbContext.CourseReviews
                .Where(r => r.CourseId == order.CourseId && r.ReviewerUserId == order.StudentUserId)
                .ToListAsync(ct);
            dbContext.CourseReviews.RemoveRange(reviews); // soft delete through AuditAndOutboxInterceptor

            // A refund is a staff answer: New becomes Replied, and the message row is written so a second admin's page is stale.
            if (message is not null)
                AdminInbox.RecordStaffAnswer(dbContext, message);

            var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();
            await activityLogger.StageAsync(
                "RefundOrder", nameof(Order), order.Id.ToString(),
                $"Refunded order {order.PaymentReference} ({MoneyText.Usd(order.Amount)}). Reason: {reason ?? "none given"}"
                + (message is not null ? $"; Message: {message.Id}" : string.Empty), ct);

            if (!string.IsNullOrWhiteSpace(order.BuyerEmail))
            {
                // The buyer's saved language, not the admin dashboard's language.
                var ar = await directory.PrefersArabicAsync(order.BuyerEmail, ct) ?? request.IsArabic;
                await dbContext.OutboxMessages.AddAsync(BuildRefundEmail(order, reason, revokesCertificate, ar), ct);
            }

            await dbContext.SaveChangesAsync(ct);
            if (reviews.Count > 0)
                await CourseReviewStats.RecalculateAsync(dbContext, order.CourseId, ct);
            await transaction.CommitAsync(ct);
            if (revokesCertificate)
                revokedCertificateCode = enrollment!.CertificateVerificationCode;
            return (Order?)order;
        });

        if (refunded is null)
            return false;

        // After the commit: the stored PDF of the cancelled certificate carries the student's name, so it must not stay on disk.
        if (revokedCertificateCode is not null)
            certificates.RemoveCachedPdf(revokedCertificateCode);

        // After the commit and outside the retry: the refunded student leaves the course's live lounge at once. If this fails (Redis is down)
        // it does not make a refund that really happened show as an error to the admin; sending messages re-checks the enrollment anyway.
        try
        {
            await chatMembership.RemoveUserFromCourseAsync(refunded.StudentUserId, refunded.CourseId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Refunded order {OrderId}, but removing the student from the course lounge failed.", refunded.Id);
        }

        return true;
    }

    private OutboxMessage BuildRefundEmail(Order order, string? reason, bool revokesCertificate, bool ar)
    {
        // Payments are a demo: the mail never says money was returned.
        const string DemoEn = "This is a demo, so no money moved.";
        const string DemoAr = "هذا موقع تجريبي، فلم يتحرك أي مبلغ.";
        var body = reason is null
            ? (ar ? $"استُرد مبلغ طلبك وانتهى التحاقك بالدورة. {DemoAr}" : $"Your order was refunded and your enrollment in the course has ended. {DemoEn}")
            : (ar ? $"سبب الاسترداد: {reason.TrimEnd('.', ' ')}. {DemoAr}" : $"Reason for the refund: {reason.TrimEnd('.', ' ')}. {DemoEn}");
        if (revokesCertificate)
            body += ar
                ? " شهادة إتمام هذه الدورة لم تعد صالحة ولن تظهر في صفحة التحقق."
                : " Your certificate for this course is no longer valid and will not verify.";

        var subject = ar ? $"استرداد الطلب {order.PaymentReference}" : $"Refund for order {order.PaymentReference}";
        return EmailTemplates.BuildGenericNotificationEmail(
            order.BuyerEmail!,
            subject,
            eyebrow: ar ? "استرداد مالي" : "Refund",
            heading: subject,
            bodyText: body,
            ctaLabel: ar ? "تصفح الدورات" : "Browse courses",
            ctaUrl: appOptions.Value.BuildAbsoluteUrl("/courses", ar), // a relative link does not work inside an email
            isArabic: ar);
    }
}

public sealed class RefundOrderCommandValidator : AbstractValidator<RefundOrderCommand>
{
    public RefundOrderCommandValidator()
    {
        // Exactly one source: an order id from the finance page, or a message id (the order then comes from the message).
        RuleFor(x => x.OrderId).NotNull().When(x => x.ContactMessageId is null);
        RuleFor(x => x.OrderId!.Value).Id().When(x => x.ContactMessageId is null && x.OrderId is not null);
        RuleFor(x => x.OrderId).Null().When(x => x.ContactMessageId is not null);
        RuleFor(x => x.ContactMessageId!.Value).Id().When(x => x.ContactMessageId is not null);
        RuleFor(x => x.Reason).MaximumLength(500);
    }
}
