namespace Madarik.Domain.Common;

/// <summary>
/// Account deletion (the right to erasure): every entity that holds personal data erases it itself. The user id stays (Enrollment is tied to the
/// Identity row by a foreign key) but the Identity row itself is emptied, so the id no longer points to a person, and statistics and financial records stay consistent.
/// A soft delete alone is not enough here: the row stays in the database, so the content is emptied before the row is marked deleted.
/// </summary>
public interface IErasablePersonalData
{
    void ErasePersonalData(string tombstoneUserId);
}

public static class ErasedPerson
{
    public const string NameEn = "Former student";
    public const string NameAr = "طالب سابق";

    /// <summary>For fields that have a single name (questions, replies, chat, reviews, comments).</summary>
    public const string Name = "طالب سابق - Former student";

    /// <summary>The .invalid domain is reserved (RFC 2606), so mail can never reach it.</summary>
    public const string Email = "erased@account.invalid";

    /// <summary>A unique placeholder email for the emptied Identity row (the user name and the email are both unique in Identity).</summary>
    public static string AccountEmail(string userId) => $"erased-{userId}@account.invalid";

    public const string ErasedEmailDomain = "@account.invalid";
}

public static class AuditActorScrubber
{
    /// <summary>
    /// AuditAndOutboxInterceptor writes the user's email (or id) into CreatedBy / LastModifiedBy / DeletedBy on every row that user wrote.
    /// </summary>
    public static void Scrub(BaseEntity entity, string email, string userId, string tombstoneUserId)
    {
        bool Matches(string? actor) => actor is not null &&
            (string.Equals(actor, email, StringComparison.OrdinalIgnoreCase) || string.Equals(actor, userId, StringComparison.Ordinal));

        if (Matches(entity.DeletedBy)) entity.DeletedBy = tombstoneUserId;
        if (entity is AuditableEntity audited)
        {
            if (Matches(audited.CreatedBy)) audited.CreatedBy = tombstoneUserId;
            if (Matches(audited.LastModifiedBy)) audited.LastModifiedBy = tombstoneUserId;
        }
    }
}
