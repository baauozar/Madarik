namespace Madarik.Domain.Common;

/// <summary>
/// The refund policy shown in the Terms and at checkout: a refund can be asked for within 14 days of the payment date
/// when less than 20% of the course is completed. An admin decides each request; the policy only warns (no hard block).
/// </summary>
public static class RefundPolicy
{
    /// <summary>Whole days since the payment that are still inside the policy (day 14 is inside, day 15 is not).</summary>
    public const int WindowDays = 14;

    /// <summary>Completion must stay below this percentage (19% is inside, 20% is not).</summary>
    public const int CompletionLimitPercent = 20;

    /// <summary>
    /// Whole days between the payment and now (never negative). Callers pass the paid date, falling back to the
    /// creation date only for an order that has none.
    /// </summary>
    public static int OrderAgeDays(DateTime paidAtUtc, DateTime nowUtc)
        => Math.Max(0, (int)Math.Floor((nowUtc - paidAtUtc).TotalDays));

    public static bool IsOutsidePolicy(int orderAgeDays, int completionPercent)
        => orderAgeDays > WindowDays || completionPercent >= CompletionLimitPercent;
}
