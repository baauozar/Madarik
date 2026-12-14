using Madarik.Domain.Common;
using Madarik.Domain.Enums;
using Madarik.Domain.Exceptions;

namespace Madarik.Domain.Entities;

public sealed class Order : AuditableEntity, IErasablePersonalData
{
    public string StudentUserId { get; private set; } = string.Empty;
    public string BuyerEmail { get; private set; } = string.Empty;
    public Guid CourseId { get; private set; }
    public Course? Course { get; private set; }
    public decimal Amount { get; private set; }
    public string? AppliedCouponCode { get; private set; }
    public OrderStatus Status { get; private set; } = OrderStatus.Pending;
    public string? PaymentReference { get; private set; }
    public DateTime? PaidAtUtc { get; private set; }
    public DateTime? RefundedAtUtc { get; private set; }

    // RowVersion comes from BaseEntity ([Timestamp]), do not redefine it here

    private Order() { }

    public Order(
        string studentUserId,
        Guid courseId,
        decimal amount,
        string? buyerEmail = null,
        string? appliedCouponCode = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(studentUserId);

        StudentUserId = studentUserId.Trim();
        CourseId = courseId;
        Amount = Math.Max(0, amount);
        BuyerEmail = buyerEmail?.Trim() ?? string.Empty;
        AppliedCouponCode = string.IsNullOrWhiteSpace(appliedCouponCode) ? null : appliedCouponCode.Trim().ToUpperInvariant();
        Status = OrderStatus.Pending;
    }

    public void MarkAsPaid(string paymentReference, DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentReference);

        if (Status == OrderStatus.Paid)
            return;

        // A refunded or failed order does not become paid again (a new order is created).
        if (Status != OrderStatus.Pending)
            throw new BusinessRuleException("This order can no longer be paid. Place a new order.", "لم يعد ممكناً دفع هذا الطلب. أنشئ طلباً جديداً.");

        Status = OrderStatus.Paid;
        PaymentReference = paymentReference.Trim();
        PaidAtUtc = nowUtc;
    }

    /// <summary>The account owner changed their email: the order receipts go to the new email.</summary>
    public void UpdateBuyerEmail(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        BuyerEmail = email.Trim();
    }

    /// <summary>A paid order becomes Refunded, and an unpaid order becomes Failed.</summary>
    public void MarkFailedOrCancelled(DateTime nowUtc)
    {
        if (Status == OrderStatus.Paid)
        {
            Status = OrderStatus.Refunded;
            RefundedAtUtc = nowUtc;
        }
        else if (Status == OrderStatus.Pending)
        {
            Status = OrderStatus.Failed;
        }
    }

    /// <summary>Account deletion: the order stays for accounting (amount, date and course) without an email or an id for the person.</summary>
    public void ErasePersonalData(string tombstoneUserId)
    {
        StudentUserId = tombstoneUserId;
        BuyerEmail = ErasedPerson.Email;
    }
}
