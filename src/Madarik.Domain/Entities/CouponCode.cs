using Madarik.Domain.Common;
using Madarik.Domain.Exceptions;

namespace Madarik.Domain.Entities;

public sealed class CouponCode : AuditableEntity
{
    public string Code { get; private set; } = string.Empty;
    public int DiscountPercentage { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public string? AssignedEmail { get; private set; }
    public int MaxUses { get; private set; } = 1;
    public int UsedCount { get; private set; }
    public bool IsActive { get; private set; } = true;
    private CouponCode() { }

    public CouponCode(
        string code,
        int discountPercentage,
        DateTime expiresAtUtc,
        string? assignedEmail = null,
        int maxUses = 1)
    {
        Code = code.Trim().ToUpperInvariant();
        DiscountPercentage = Math.Clamp(discountPercentage, 1, 100);
        ExpiresAtUtc = expiresAtUtc;
        AssignedEmail = NormalizeEmail(assignedEmail);
        MaxUses = Math.Max(1, maxUses);
        IsActive = true;
    }

    private static string? NormalizeEmail(string? email) => string.IsNullOrWhiteSpace(email) ? null : email.Trim();

    /// <summary>
    /// The admin's edit of the expiry, the seat limit and the assigned email. The code and the discount never change:
    /// orders keep the code, and a student who saw a price must not get a different one.
    /// </summary>
    public void ChangeLimits(DateTime expiresAtUtc, int maxUses, string? assignedEmail, DateTime utcNow)
    {
        if (expiresAtUtc <= utcNow)
            throw new BusinessRuleException(
                "The expiry date must be in the future.",
                "تاريخ الانتهاء يجب أن يكون في المستقبل.");

        if (maxUses < Math.Max(1, UsedCount))
            throw new BusinessRuleException(
                "Maximum uses cannot be lower than the number of times the code has been used.",
                "لا يمكن أن يقل أقصى عدد للاستخدام عن عدد مرات استخدام الكود حتى الآن.");

        // The seats already used were taken under the old address (or by anyone): moving or removing it afterwards would
        // either hand a personal code's remaining seats to everyone or count other people's uses against one person.
        var email = NormalizeEmail(assignedEmail);
        if (UsedCount > 0 && !string.Equals(email, AssignedEmail, StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException(
                "The assigned email of a code that has already been used cannot change.",
                "لا يمكن تغيير البريد المخصص لكود استُخدم من قبل.");

        var wasUsedUp = UsedCount >= MaxUses;
        ExpiresAtUtc = expiresAtUtc;
        MaxUses = maxUses;
        AssignedEmail = email;

        // The same rule as checkout and refund: a code closes when its last seat goes, and a code that closed only because it
        // was used up opens again when seats are added. A code the admin switched off while seats remained stays off.
        if (UsedCount >= MaxUses)
            IsActive = false;
        else if (wasUsedUp)
            IsActive = true;
    }

    public bool CanBeRedeemedBy(string? userEmail, DateTime now)
    {
        if (!IsActive || IsDeleted)
            return false;

        if (now > ExpiresAtUtc)
            return false;

        if (UsedCount >= MaxUses)
            return false;

        if (!string.IsNullOrWhiteSpace(AssignedEmail) &&
            !string.Equals(AssignedEmail, userEmail?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return true;
    }

    public bool IsValidFor(string? userEmail, DateTime utcNow)
        => CanBeRedeemedBy(userEmail, utcNow);

    public decimal ApplyDiscount(decimal originalPrice)
    {
        if (originalPrice <= 0m)
            return 0m;

        decimal factor = decimal.Subtract(100m, DiscountPercentage);
        decimal discounted = decimal.Divide(decimal.Multiply(originalPrice, factor), 100m);
        return Math.Max(0m, Math.Round(discounted, 2));
    }

    public void Deactivate()
    {
        IsActive = false;
    }

    public void Activate()
    {
        IsActive = true;
    }

    public void ToggleActive()
    {
        IsActive = !IsActive;
    }
}
