using Madarik.Domain.Entities;

namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Identity operations for self-registration (create account, activation tokens, password reset).
/// Tokens come out ready for links (Base64Url), so the Application layer knows nothing about Identity's encoding.
/// </summary>
public interface IIdentityRegistrationService
{
    /// <param name="termsAcceptedAtUtc">When the person accepted the Terms and Privacy and confirmed their age (stored on the account).</param>
    Task<IdentityOperationResult> CreateStudentAsync(
        string email, string password, string fullNameEn, string fullNameAr, DateTime termsAcceptedAtUtc, CancellationToken ct = default);

    Task<IdentityUserSummary?> FindByEmailAsync(string email, CancellationToken ct = default);

    /// <summary>Accounts created at or after <paramref name="sinceUtc"/> whose email is not confirmed, and the oldest creation time.</summary>
    Task<UnconfirmedSignups> GetUnconfirmedSignupsSinceAsync(DateTime sinceUtc, CancellationToken ct = default);

    /// <summary>
    /// Hashes the password and discards the result: the same cost as creating an account, for the already-registered-email path in sign-up.
    /// Without it, sign-up with an existing email returns clearly faster than with a new one, and timing would reveal that the email is registered.
    /// </summary>
    Task SpendPasswordHashCostAsync(string password, CancellationToken ct = default);

    /// <summary>Runs only the password validators (no account is created). An empty list means accepted.</summary>
    Task<IReadOnlyList<string>> ValidatePasswordAsync(string email, string password, CancellationToken ct = default);

    Task<bool> IsEmailConfirmedAsync(string userId, CancellationToken ct = default);

    Task<string?> CreateEmailConfirmationCodeAsync(string userId, CancellationToken ct = default);

    /// <summary>
    /// Confirms the email only for someone who holds the link and knows the account's password: the link is checked
    /// first (so the password cannot be tested without it), then the password. Anyone can sign up with another
    /// person's address, so a link alone would let the address's owner activate a stranger's password on their email.
    /// </summary>
    Task<EmailConfirmation> ConfirmEmailAsync(string userId, string code, string password, CancellationToken ct = default);

    /// <summary>
    /// A new sign-up with the email of an account that was never confirmed: that account takes the new password and names,
    /// and its security stamp changes, so earlier activation links stop working; its sign-up time becomes now, so housekeeping
    /// does not delete it under the new link. The person who reads the mailbox is the
    /// only one who can confirm, and confirming needs the password of the latest sign-up. False when the account is
    /// confirmed (nothing changes) or the save was refused; a refused save leaves nothing staged for the caller's next save.
    /// The earlier registrant's pending teaching applications are withdrawn, and <paramref name="teachingApplication"/>
    /// (the new registrant's, for this account) is added, in the same save.
    /// </summary>
    Task<bool> ReplaceUnconfirmedSignupAsync(
        string userId, string password, string fullNameEn, string fullNameAr, DateTime termsAcceptedAtUtc,
        InstructorApplication? teachingApplication = null, CancellationToken ct = default);

    Task<string?> CreatePasswordResetCodeAsync(string userId, CancellationToken ct = default);

    /// <summary>
    /// Whether <paramref name="code"/> is a live password-reset code of the account with this email AND that account was
    /// never activated. One lookup for every address and the code is checked for every account found, so only the
    /// holder of the mailed link can learn that the account was never activated.
    /// </summary>
    Task<bool> IsResetCodeForUnactivatedAccountAsync(string email, string code, CancellationToken ct = default);

    /// <summary>
    /// Changes the password and updates the SecurityStamp (signs out all devices) on success. A null user id (an unknown
    /// email) is refused as an invalid token without looking anything up. An account never activated is activated by the
    /// same save, and the names and terms consent typed at its sign-up are replaced by <paramref name="owner"/>'s: the
    /// first ones may be a stranger's. Without <paramref name="owner"/> such an account is refused: as an invalid token
    /// when the code is not live, otherwise with <see cref="IdentityOperationResult.NeedsOwnerDetails"/> (nothing saved).
    /// An activated account ignores <paramref name="owner"/> and keeps its names.
    /// </summary>
    Task<IdentityOperationResult> ResetPasswordAsync(
        string? userId, string code, string newPassword, AccountOwnerDetails? owner = null, CancellationToken ct = default);

    /// <summary>"ar" or "en": the language of the user's email, regardless of the language of whoever triggered the message.</summary>
    Task SetPreferredLanguageAsync(string userId, string language, CancellationToken ct = default);

    /// <summary>The email-change token is tied to the new email; it is sent to that address (proof of ownership).</summary>
    Task<string?> CreateEmailChangeCodeAsync(string userId, string newEmail, CancellationToken ct = default);

    /// <summary>Whether <paramref name="code"/> is a live email-change code of the account for exactly <paramref name="newEmail"/>.</summary>
    Task<bool> IsEmailChangeCodeValidAsync(string userId, string newEmail, string code, CancellationToken ct = default);

    /// <summary>Changes the email and username and updates the SecurityStamp (signs out all devices). Fails if the email has become taken.</summary>
    Task<IdentityOperationResult> ChangeEmailAsync(string userId, string newEmail, string code, CancellationToken ct = default);
}

public sealed record UnconfirmedSignups(int Count, DateTime? OldestCreatedAtUtc);

public enum ConfirmEmailOutcome
{
    Confirmed,
    /// <summary>A wrong, expired or already replaced link, or no such account.</summary>
    InvalidLink,
    /// <summary>The link is good but the password is not the account's.</summary>
    WrongPassword
}

/// <param name="WasConfirmed">The email was already confirmed before this call (a second click).</param>
public sealed record EmailConfirmation(ConfirmEmailOutcome Outcome, IdentityUserSummary? User, bool WasConfirmed = false)
{
    public static EmailConfirmation Invalid { get; } = new(ConfirmEmailOutcome.InvalidLink, null);
}

/// <summary>
/// What the mailbox's owner gives when a reset link activates an account that was never activated: the name (stored for
/// both languages, as at sign-up) and when they accepted the terms and confirmed their age.
/// </summary>
public sealed record AccountOwnerDetails(string FullNameEn, string FullNameAr, DateTime TermsAcceptedAtUtc);

public sealed record IdentityOperationResult(bool Succeeded, string? UserId, IReadOnlyList<string> Errors)
{
    /// <summary>
    /// The reset code is live, but the account was never activated and no owner details came with it: the form asks
    /// for the name and the terms. Set only after the code was checked, so it tells nothing to someone without the link.
    /// </summary>
    public bool NeedsOwnerDetails { get; init; }

    public static IdentityOperationResult Success(string userId) => new(true, userId, []);
    public static IdentityOperationResult Failed(IReadOnlyList<string> errors) => new(false, null, errors);
}
