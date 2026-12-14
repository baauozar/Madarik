using Madarik.Application.Common.Interfaces;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>
/// The account store behind the self-service handlers, in memory: accounts by email, fixed codes ("CONFIRM-CODE",
/// "RESET-CODE", "CHANGE-CODE"), and switches for creation and password errors.
/// </summary>
public sealed class FakeIdentityRegistration : IIdentityRegistrationService
{
    public Dictionary<string, (IdentityUserSummary User, bool Confirmed)> Users { get; } = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<string>? CreateErrors { get; set; }
    public int ResetCalls { get; private set; }

    public Task<IdentityOperationResult> CreateStudentAsync(string email, string password, string fullNameEn, string fullNameAr, DateTime termsAcceptedAtUtc, CancellationToken ct = default)
    {
        if (CreateErrors is not null) return Task.FromResult(IdentityOperationResult.Failed(CreateErrors));
        var id = Guid.NewGuid().ToString();
        Users[email] = (new IdentityUserSummary(id, email, fullNameEn, fullNameAr), false);
        Passwords[id] = password;
        return Task.FromResult(IdentityOperationResult.Success(id));
    }

    /// <summary>The password each account was created (or re-registered) with, by user id.</summary>
    public Dictionary<string, string> Passwords { get; } = new(StringComparer.Ordinal);
    public int ReplacedSignups { get; private set; }

    /// <summary>The teaching application each replaced sign-up was saved with, by user id.</summary>
    public Dictionary<string, Madarik.Domain.Entities.InstructorApplication> ReplacementApplications { get; } = new(StringComparer.Ordinal);

    /// <summary>When set, every takeover save is refused (as a store or database refusal): nothing changes.</summary>
    public bool RefuseReplacement { get; set; }

    public Task<bool> ReplaceUnconfirmedSignupAsync(string userId, string password, string fullNameEn, string fullNameAr, DateTime termsAcceptedAtUtc,
        Madarik.Domain.Entities.InstructorApplication? teachingApplication = null, CancellationToken ct = default)
    {
        var entry = Users.FirstOrDefault(u => u.Value.User.UserId == userId);
        if (RefuseReplacement || entry.Key is null || entry.Value.Confirmed)
            return Task.FromResult(false);
        Users[entry.Key] = (entry.Value.User with { FullNameEn = fullNameEn, FullNameAr = fullNameAr }, false);
        Passwords[userId] = password;
        if (teachingApplication is not null)
            ReplacementApplications[userId] = teachingApplication;
        ReplacedSignups++;
        return Task.FromResult(true);
    }

    public Task<IdentityUserSummary?> FindByEmailAsync(string email, CancellationToken ct = default)
        => Task.FromResult(Users.TryGetValue(email, out var u) ? u.User : null);

    public UnconfirmedSignups RecentUnconfirmed { get; set; } = new(0, null);
    public DateTime? AskedSince { get; private set; }
    public Task<UnconfirmedSignups> GetUnconfirmedSignupsSinceAsync(DateTime sinceUtc, CancellationToken ct = default)
    { AskedSince = sinceUtc; return Task.FromResult(RecentUnconfirmed); }

    public int HashCostCalls { get; private set; }
    public Task SpendPasswordHashCostAsync(string password, CancellationToken ct = default)
    { HashCostCalls++; return Task.CompletedTask; }

    public IReadOnlyList<string> PasswordErrors { get; set; } = [];
    public Task<IReadOnlyList<string>> ValidatePasswordAsync(string email, string password, CancellationToken ct = default)
        => Task.FromResult(PasswordErrors);

    public Task<bool> IsEmailConfirmedAsync(string userId, CancellationToken ct = default)
        => Task.FromResult(Users.Values.Any(u => u.User.UserId == userId && u.Confirmed));

    public Task<string?> CreateEmailConfirmationCodeAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>("CONFIRM-CODE");
    /// <summary>The link first, then the password (an account added straight to <see cref="Users"/> has none and takes any).</summary>
    public Task<EmailConfirmation> ConfirmEmailAsync(string userId, string code, string password, CancellationToken ct = default)
    {
        var entry = Users.FirstOrDefault(u => u.Value.User.UserId == userId);
        if (code != "CONFIRM-CODE" || entry.Key is null)
            return Task.FromResult(EmailConfirmation.Invalid);
        if (Passwords.TryGetValue(userId, out var known) && known != password)
            return Task.FromResult(new EmailConfirmation(ConfirmEmailOutcome.WrongPassword, null));
        var wasConfirmed = entry.Value.Confirmed;
        Users[entry.Key] = (entry.Value.User, true);
        return Task.FromResult(new EmailConfirmation(ConfirmEmailOutcome.Confirmed, entry.Value.User, wasConfirmed));
    }
    public Task<string?> CreatePasswordResetCodeAsync(string userId, CancellationToken ct = default) => Task.FromResult<string?>("RESET-CODE");
    public Task<bool> IsResetCodeForUnactivatedAccountAsync(string email, string code, CancellationToken ct = default)
        => Task.FromResult(code == "RESET-CODE" && Users.TryGetValue(email, out var u) && !u.Confirmed);

    /// <summary>The owner details each reset that activated an account stored, by user id.</summary>
    public Dictionary<string, AccountOwnerDetails> Owners { get; } = new(StringComparer.Ordinal);

    /// <summary>As the real service: an account never activated needs the owner's details, asked only on a live code.</summary>
    public Task<IdentityOperationResult> ResetPasswordAsync(string? userId, string code, string newPassword, AccountOwnerDetails? owner = null, CancellationToken ct = default)
    {
        ResetCalls++;
        var entry = Users.FirstOrDefault(u => u.Value.User.UserId == userId);   // Identity refuses an unknown id as an invalid token
        if (userId is null || entry.Key is null || code != "RESET-CODE")
            return Task.FromResult(IdentityOperationResult.Failed(["Invalid token."]));
        if (!entry.Value.Confirmed)
        {
            if (owner is null)
                return Task.FromResult(new IdentityOperationResult(false, null, []) { NeedsOwnerDetails = true });
            Owners[userId] = owner;
            Users[entry.Key] = (entry.Value.User with { FullNameEn = owner.FullNameEn, FullNameAr = owner.FullNameAr }, true);
        }
        return Task.FromResult(IdentityOperationResult.Success(userId));
    }

    public Dictionary<string, string> Languages { get; } = new();
    public Task SetPreferredLanguageAsync(string userId, string language, CancellationToken ct = default)
    { Languages[userId] = language; return Task.CompletedTask; }
    public Task<string?> CreateEmailChangeCodeAsync(string userId, string newEmail, CancellationToken ct = default) => Task.FromResult<string?>("CHANGE-CODE");
    public Task<bool> IsEmailChangeCodeValidAsync(string userId, string newEmail, string code, CancellationToken ct = default)
        => Task.FromResult(code == "CHANGE-CODE");
    public Task<IdentityOperationResult> ChangeEmailAsync(string userId, string newEmail, string code, CancellationToken ct = default)
        => Task.FromResult(code == "CHANGE-CODE" ? IdentityOperationResult.Success(userId) : IdentityOperationResult.Failed(["Invalid token."]));
}
