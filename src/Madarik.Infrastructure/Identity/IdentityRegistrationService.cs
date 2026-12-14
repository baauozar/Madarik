using System.Text;
using Madarik.Application.Common.Interfaces;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.BackgroundJobs;
using Madarik.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Infrastructure.Identity;

/// <param name="dbContext">The context Identity's store saves through (one per request), so the squatter's teaching
/// applications are withdrawn in the same save as the takeover.</param>
public sealed class IdentityRegistrationService(
    UserManager<ApplicationUser> userManager,
    TimeProvider clock,
    AppDbContext dbContext) : IIdentityRegistrationService
{
    public async Task<IdentityOperationResult> CreateStudentAsync(
        string email, string password, string fullNameEn, string fullNameAr, DateTime termsAcceptedAtUtc, CancellationToken ct = default)
    {
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullNameEn = fullNameEn,
            FullNameAr = fullNameAr,
            EmailConfirmed = false,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            TermsAcceptedAtUtc = termsAcceptedAtUtc
        };

        var created = await userManager.CreateAsync(user, password);
        if (!created.Succeeded)
            return IdentityOperationResult.Failed(created.Errors.Select(e => e.Description).ToList());

        // An account without the "student" role cannot enter its dashboard: if the role is refused the account is deleted and the whole registration fails.
        var role = await userManager.AddToRoleAsync(user, AppRoles.Student);
        if (!role.Succeeded)
        {
            _ = await userManager.DeleteAsync(user); // undo the half-made account; the refusal above is what is reported
            return IdentityOperationResult.Failed(role.Errors.Select(e => e.Description).ToList());
        }
        return IdentityOperationResult.Success(user.Id);
    }

    public async Task<IdentityUserSummary?> FindByEmailAsync(string email, CancellationToken ct = default)
        => Summarize(await userManager.FindByEmailAsync(email));

    public async Task<UnconfirmedSignups> GetUnconfirmedSignupsSinceAsync(DateTime sinceUtc, CancellationToken ct = default)
    {
        // IX_AspNetUsers_Unconfirmed_CreatedAtUtc (filtered on EmailConfirmed = 0) serves both.
        var recent = userManager.Users.Where(u => !u.EmailConfirmed && u.CreatedAtUtc >= sinceUtc);
        var count = await recent.CountAsync(ct);
        var oldest = count == 0 ? null : await recent.MinAsync(u => (DateTime?)u.CreatedAtUtc, ct);
        return new UnconfirmedSignups(count, oldest);
    }

    public Task SpendPasswordHashCostAsync(string password, CancellationToken ct = default)
    {
        _ = userManager.PasswordHasher.HashPassword(new ApplicationUser(), password);
        return Task.CompletedTask;
    }

    public async Task<System.Collections.Generic.IReadOnlyList<string>> ValidatePasswordAsync(
        string email, string password, CancellationToken ct = default)
    {
        var probe = new ApplicationUser { UserName = email, Email = email };
        var errors = new System.Collections.Generic.List<string>();
        foreach (var validator in userManager.PasswordValidators)
        {
            var result = await validator.ValidateAsync(userManager, probe, password);
            if (!result.Succeeded)
                errors.AddRange(result.Errors.Select(e => e.Description));
        }
        return errors;
    }

    public async Task<bool> IsEmailConfirmedAsync(string userId, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        return user is not null && await userManager.IsEmailConfirmedAsync(user);
    }

    public async Task<string?> CreateEmailConfirmationCodeAsync(string userId, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null || !await KeepUnconfirmedThroughLinkAsync(user))
            return null;
        return Encode(await userManager.GenerateEmailConfirmationTokenAsync(user));
    }

    public async Task<EmailConfirmation> ConfirmEmailAsync(string userId, string code, string password, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        var token = Decode(code);
        if (user is null || token is null)
            return EmailConfirmation.Invalid;

        if (!await userManager.VerifyUserTokenAsync(user, userManager.Options.Tokens.EmailConfirmationTokenProvider,
                UserManager<ApplicationUser>.ConfirmEmailTokenPurpose, token))
            return EmailConfirmation.Invalid;

        if (!await userManager.CheckPasswordAsync(user, password))
            return new EmailConfirmation(ConfirmEmailOutcome.WrongPassword, null);

        var wasConfirmed = user.EmailConfirmed;
        return (await userManager.ConfirmEmailAsync(user, token)).Succeeded
            ? new EmailConfirmation(ConfirmEmailOutcome.Confirmed, Summarize(user), wasConfirmed)
            : EmailConfirmation.Invalid;
    }

    public async Task<bool> ReplaceUnconfirmedSignupAsync(
        string userId, string password, string fullNameEn, string fullNameAr, DateTime termsAcceptedAtUtc,
        InstructorApplication? teachingApplication = null, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null || user.EmailConfirmed)
            return false;
        if (teachingApplication is not null && teachingApplication.ApplicantUserId != user.Id)
            throw new ArgumentException("The teaching application must belong to the account it is saved with.", nameof(teachingApplication));

        user.PasswordHash = userManager.PasswordHasher.HashPassword(user, password);
        user.FullNameEn = fullNameEn;
        user.FullNameAr = fullNameAr;
        user.TermsAcceptedAtUtc = termsAcceptedAtUtc;
        // A repeated sign-up is a new one: housekeeping counts its week from now, so the activation link sent for it is
        // never left pointing at a deleted account.
        user.CreatedAtUtc = clock.GetUtcNow().UtcDateTime;
        var withdrawn = await WithdrawOpenTeachingApplicationsAsync(user.Id, ct);
        // The registrant's own application, if they applied to teach: approval still needs a confirmed mailbox.
        if (teachingApplication is not null)
            await dbContext.InstructorApplications.AddAsync(teachingApplication, ct);
        // Saves the fields above (and the withdrawn and new applications) with a new stamp: activation links sent for the
        // earlier sign-up stop working.
        if ((await userManager.UpdateSecurityStampAsync(user)).Succeeded)
            return true;

        // Refused: nothing was saved, and nothing may be by the caller's next save (it stages the audit row and the
        // activation mail): the account goes back to what is stored, with the earlier applications and without the new one.
        var account = dbContext.Entry(user);
        account.CurrentValues.SetValues(account.OriginalValues);
        account.State = EntityState.Unchanged;
        KeepApplications(withdrawn);
        if (teachingApplication is not null)
            dbContext.Entry(teachingApplication).State = EntityState.Detached;
        return false;
    }

    public async Task<string?> CreatePasswordResetCodeAsync(string userId, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        if (user is null || !await KeepUnconfirmedThroughLinkAsync(user))
            return null;
        return Encode(await userManager.GeneratePasswordResetTokenAsync(user));
    }

    /// <summary>
    /// Housekeeping deletes an account never activated <see cref="DatabaseHousekeepingBackgroundService.UnconfirmedSignupLifetime"/>
    /// after its sign-up. A link mailed near the end of that week would outlive its account, so the sign-up time moves
    /// forward just enough for the link to expire first. It stays outside the hourly sign-up cap's window (a resend is not
    /// a new sign-up). False only when the save is refused.
    /// </summary>
    private async Task<bool> KeepUnconfirmedThroughLinkAsync(ApplicationUser user)
    {
        var earliest = clock.GetUtcNow().UtcDateTime - DatabaseHousekeepingBackgroundService.UnconfirmedSignupLifetime + AccountLinkRules.Lifetime;
        if (user.EmailConfirmed || user.CreatedAtUtc >= earliest)
            return true;

        user.CreatedAtUtc = earliest;
        return (await userManager.UpdateAsync(user)).Succeeded;
    }

    public async Task<bool> IsResetCodeForUnactivatedAccountAsync(string email, string code, CancellationToken ct = default)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
            return false;

        // The code is checked for every account found, activated or not, so the work does not depend on the account's state.
        var live = await IsLiveResetCodeAsync(user, code);
        return live && !user.EmailConfirmed;
    }

    public async Task<IdentityOperationResult> ResetPasswordAsync(
        string? userId, string code, string newPassword, AccountOwnerDetails? owner = null, CancellationToken ct = default)
    {
        var user = userId is null ? null : await userManager.FindByIdAsync(userId);
        if (user is null)
            return InvalidToken();

        // Opening the reset link proves the mailbox as well as the activation link does: an account that was never
        // activated is activated by the same save as its new password (Identity saves only once the code is accepted).
        var wasConfirmed = user.EmailConfirmed;
        if (!wasConfirmed && owner is null)
        {
            // The owner must give their own name and terms consent first. The code is checked before saying so: without
            // the link, this answers "invalid link" exactly as an activated or unknown account does.
            return await IsLiveResetCodeAsync(user, code)
                ? new IdentityOperationResult(false, null, []) { NeedsOwnerDetails = true }
                : InvalidToken();
        }

        var (nameEn, nameAr, termsAccepted) = (user.FullNameEn, user.FullNameAr, user.TermsAcceptedAtUtc);
        user.EmailConfirmed = true;
        IReadOnlyList<InstructorApplication> withdrawn = [];
        if (!wasConfirmed)
        {
            // Whoever signed up with this address may not be the mailbox's owner: the names and the terms consent they
            // typed are theirs, so the owner who takes the account over by this link gives their own. So is any teaching
            // application they sent: approving it would publish their name, title and bio as the owner's instructor profile.
            user.FullNameEn = owner!.FullNameEn;
            user.FullNameAr = owner.FullNameAr;
            user.TermsAcceptedAtUtc = owner.TermsAcceptedAtUtc;
            withdrawn = await WithdrawOpenTeachingApplicationsAsync(user.Id, ct);
        }

        var result = await userManager.ResetPasswordAsync(user, Decode(code) ?? string.Empty, newPassword);
        if (!result.Succeeded)
        {
            // Nothing was saved; the tracked copy goes back to what is stored.
            user.EmailConfirmed = wasConfirmed;
            (user.FullNameEn, user.FullNameAr, user.TermsAcceptedAtUtc) = (nameEn, nameAr, termsAccepted);
            KeepApplications(withdrawn);
            return IdentityOperationResult.Failed(result.Errors.Select(e => e.Description).ToList());
        }

        // ResetPasswordAsync rotates the security stamp itself, so other sessions end.
        return IdentityOperationResult.Success(user.Id);
    }

    public async Task SetPreferredLanguageAsync(string userId, string language, CancellationToken ct = default)
    {
        var normalized = string.Equals(language, "ar", StringComparison.OrdinalIgnoreCase) ? "ar" : "en";
        var user = await userManager.FindByIdAsync(userId);
        if (user is null || user.PreferredLanguage == normalized)
            return;

        user.PreferredLanguage = normalized;
        _ = await userManager.UpdateAsync(user); // best effort: only the email language; a refusal changes nothing else
    }

    public async Task<string?> CreateEmailChangeCodeAsync(string userId, string newEmail, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        return user is null ? null : Encode(await userManager.GenerateChangeEmailTokenAsync(user, newEmail));
    }

    public async Task<bool> IsEmailChangeCodeValidAsync(string userId, string newEmail, string code, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        var token = Decode(code);
        // The purpose Identity binds a change-email token to: the code works only for the address it was made for.
        return user is not null && token is not null &&
               await userManager.VerifyUserTokenAsync(user, userManager.Options.Tokens.ChangeEmailTokenProvider, "ChangeEmail:" + newEmail, token);
    }

    public async Task<IdentityOperationResult> ChangeEmailAsync(string userId, string newEmail, string code, CancellationToken ct = default)
    {
        var user = await userManager.FindByIdAsync(userId);
        var token = Decode(code);
        if (user is null || token is null)
            return IdentityOperationResult.Failed([userManager.ErrorDescriber.InvalidToken().Description]);

        // The email was taken after the link was sent: we do not change it (RequireUniqueEmail rejects it too, but this is clearer).
        var owner = await userManager.FindByEmailAsync(newEmail);
        if (owner is not null && owner.Id != user.Id)
            return IdentityOperationResult.Failed([userManager.ErrorDescriber.DuplicateEmail(newEmail).Description]);

        var oldEmail = user.Email;
        var changed = await userManager.ChangeEmailAsync(user, newEmail, token);
        if (!changed.Succeeded)
            return IdentityOperationResult.Failed(changed.Errors.Select(e => e.Description).ToList());

        // The user name is the email in this project; if we left it, the user would sign in with the old email.
        // A refusal here comes after the email was saved: ConfirmEmailChangeCommandHandler runs both in one transaction,
        // so "failed" rolls the email back too.
        if (string.Equals(user.UserName, oldEmail, StringComparison.OrdinalIgnoreCase))
        {
            var renamed = await userManager.SetUserNameAsync(user, newEmail);
            if (!renamed.Succeeded)
                return IdentityOperationResult.Failed(renamed.Errors.Select(e => e.Description).ToList());
        }

        // ChangeEmailAsync and SetUserNameAsync rotate the security stamp themselves, so other sessions end.
        return IdentityOperationResult.Success(user.Id);
    }

    /// <summary>
    /// Withdraws the account's pending teaching applications without saving: the account save that follows (a takeover)
    /// saves them too. The name, title and bio were typed by whoever signed up before the takeover, not by the account's
    /// owner, so they are erased (SEC-17) and the row is soft-deleted; the interceptor stamps the deletion.
    /// </summary>
    private async Task<IReadOnlyList<InstructorApplication>> WithdrawOpenTeachingApplicationsAsync(string userId, CancellationToken ct)
    {
        var open = await dbContext.InstructorApplications
            .Where(a => a.ApplicantUserId == userId && a.Status == InstructorApplicationStatus.Pending)
            .ToListAsync(ct);
        // The account keeps its id, so the rows stay tied to it (and go with it if it expires).
        foreach (var application in open)
            application.ErasePersonalData(userId);
        return open;
    }

    /// <summary>
    /// The account save was refused, so nothing was saved: the applications get their stored values back (names, title,
    /// bio and the deletion flag and stamps the interceptor may already have set).
    /// </summary>
    private void KeepApplications(IReadOnlyList<InstructorApplication> withdrawn)
    {
        foreach (var application in withdrawn)
        {
            var entry = dbContext.Entry(application);
            entry.CurrentValues.SetValues(entry.OriginalValues);
            entry.State = EntityState.Unchanged;
        }
    }

    private IdentityOperationResult InvalidToken()
        => IdentityOperationResult.Failed([userManager.ErrorDescriber.InvalidToken().Description]);

    private async Task<bool> IsLiveResetCodeAsync(ApplicationUser user, string code)
        => Decode(code) is { } token &&
           await userManager.VerifyUserTokenAsync(user, userManager.Options.Tokens.PasswordResetTokenProvider,
               UserManager<ApplicationUser>.ResetPasswordTokenPurpose, token);

    private static string Encode(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    private static string? Decode(string code)
    {
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(code));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static IdentityUserSummary? Summarize(ApplicationUser? user)
        => user is null ? null : new IdentityUserSummary(user.Id, user.Email ?? string.Empty, user.FullNameEn, user.FullNameAr);
}
