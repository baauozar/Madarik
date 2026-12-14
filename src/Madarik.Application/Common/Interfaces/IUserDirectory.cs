namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// Reads user data (Identity) from the Application layer without depending on UserManager/ApplicationUser.
/// Lets commands such as project review and submitting a course for review send notifications themselves.
/// </summary>
public interface IUserDirectory
{
    Task<string?> GetEmailAsync(string userId, CancellationToken ct = default);
    Task<IReadOnlyList<string>> GetEmailsInRoleAsync(string role, CancellationToken ct = default);
    Task<(string? FullNameEn, string? FullNameAr)> GetDisplayNamesAsync(string userId, CancellationToken ct = default);

    /// <summary>The saved email language of the owner of this email: true Arabic, false English, null unknown (not a user, or no choice made).</summary>
    Task<bool?> PrefersArabicAsync(string email, CancellationToken ct = default) => Task.FromResult<bool?>(null);

    /// <summary>Whether an account uses this email. False when unknown, so a caller that asks for a confirmation asks for it.</summary>
    Task<bool> IsAccountEmailAsync(string email, CancellationToken ct = default) => Task.FromResult(false);

    /// <summary>Email and language of several users (an announcement to all students of a course). The real implementation is one query; this default is for tests.</summary>
    async Task<IReadOnlyList<UserContact>> GetContactsAsync(IReadOnlyCollection<string> userIds, CancellationToken ct = default)
    {
        var contacts = new List<UserContact>();
        foreach (var id in userIds)
        {
            var email = await GetEmailAsync(id, ct);
            if (!string.IsNullOrWhiteSpace(email))
                contacts.Add(new UserContact(id, email, await PrefersArabicAsync(email, ct)));
        }

        return contacts;
    }

    /// <summary>The account names of several people (who did what in the activity log). One query in the real directory.</summary>
    async Task<IReadOnlyList<UserDisplayName>> GetDisplayNamesAsync(IReadOnlyCollection<string> userIds, CancellationToken ct = default)
    {
        var names = new List<UserDisplayName>();
        foreach (var id in userIds)
        {
            var (en, ar) = await GetDisplayNamesAsync(id, ct);
            names.Add(new UserDisplayName(id, en, ar));
        }

        return names;
    }
}

public sealed record UserDisplayName(string UserId, string? FullNameEn, string? FullNameAr);

public sealed record UserContact(string UserId, string Email, bool? PrefersArabic);
