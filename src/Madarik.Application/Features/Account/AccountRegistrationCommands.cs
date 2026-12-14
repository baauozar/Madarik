// Self-registration, email activation and password recovery.
// The rules are here, and the implementation (UserManager) is behind IIdentityRegistrationService.
using System.Globalization;
using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Application.Common.Security;
using Madarik.Application.Common.Validators;
using Madarik.Domain.Common;
using Madarik.Domain.Constants;
using Madarik.Domain.Entities;
using Madarik.Domain.Events;
using Mediator;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Account;

internal static class AccountLinks
{
    public const string UserEntity = "ApplicationUser";

    /// <summary>
    /// One account message of each kind per email in this period. Without it anyone could fill another person's mailbox with messages
    /// (sign-up with their email, resend activation, forgot password), limited only by the per-IP request limit.
    /// The on-screen reply does not change, so the limit reveals nothing.
    /// </summary>
    public static readonly TimeSpan RecipientWindow = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The key is a keyed hash of the email (<see cref="IEmailKeyHasher"/>): a plain digest could be checked against any
    /// guessed address by whoever reads the shared store or a log line, and a "reset" or "confirm" key exists only for a
    /// registered address.
    /// </summary>
    public static async Task<bool> MayEmailAsync(IRequestThrottle throttle, IEmailKeyHasher emailKeys, string kind, string email, CancellationToken ct)
        => (await throttle.TryAcquireAsync($"account-mail:{kind}:{emailKeys.Hash(email)}", RecipientWindow, ct)).Acquired;

    /// <summary>
    /// The second seat, taken on the address a message is really about to go to, keyed on its inbox
    /// (<see cref="IEmailKeyHasher.HashMailbox"/>): "+tag" and Gmail dot variants of one inbox share it, so writing an
    /// address another way no longer earns another message. Taken only when a message is queued, never before the
    /// account lookup: an inbox key taken for every typed variant would let anyone silence the owner's own reset mail by
    /// asking for "owner+junk@...".
    /// </summary>
    public static async Task<bool> MayMailInboxAsync(IRequestThrottle throttle, IEmailKeyHasher emailKeys, string kind, string recipient, CancellationToken ct)
        => (await throttle.TryAcquireAsync($"account-inbox:{kind}:{emailKeys.HashMailbox(recipient)}", RecipientWindow, ct)).Acquired;

    public static bool IsArabic => CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;

    public static string DisplayName(IdentityUserSummary user)
        => IsArabic ? user.FullNameAr : user.FullNameEn;

    public static string Combine(string baseUrl, string relativePath) => baseUrl.TrimEnd('/') + relativePath;

    /// <summary>The mail's language for the page its link opens (?culture=), so an Arabic email never lands on an English page.</summary>
    public static string Language => IsArabic ? "culture=ar" : "culture=en";

    /// <summary>
    /// Adds the activation message to the Outbox (without saving; the caller saves once). <paramref name="addressSeatTaken"/>
    /// means the caller already took a seat for the address it was given; the inbox seat is taken here either way.
    /// </summary>
    public static async Task<bool> QueueConfirmationAsync(
        IIdentityRegistrationService identity, IAppDbContext db, IdentityUserSummary user, string linkBaseUrl, CancellationToken ct,
        IRequestThrottle throttle, IEmailKeyHasher emailKeys, bool addressSeatTaken = false)
    {
        if (!addressSeatTaken && !await MayEmailAsync(throttle, emailKeys, "confirm", user.Email, ct))
            return false;
        if (!await MayMailInboxAsync(throttle, emailKeys, "confirm", user.Email, ct))
            return false;

        var code = await identity.CreateEmailConfirmationCodeAsync(user.UserId, ct);
        if (code is null)
            return false;

        var url = Combine(linkBaseUrl, $"/account/confirm-email?userId={Uri.EscapeDataString(user.UserId)}&code={code}&{Language}");
        await db.OutboxMessages.AddAsync(EmailTemplates.BuildEmailConfirmation(user.Email, DisplayName(user), url, IsArabic), ct);
        return true;
    }
}

internal static class AccountRules
{
    /// <summary>
    /// An address in its one spelling: full-width letters and invisible characters are refused instead of folded, so the
    /// address a message goes to, the one the database matches and the one each limit counts are the same text.
    /// </summary>
    public static IRuleBuilderOptions<T, string> AccountEmail<T>(this IRuleBuilder<T, string> rule)
        => rule.NotEmpty().MaximumLength(256).EmailAddress().StrictEmail()
            .Must(e => e is null || string.Equals(e.Trim(), EmailSpelling.Canonical(e), StringComparison.Ordinal))
            .WithText("Val_EmailSpelling", "Type the email address with plain letters, without hidden characters.");

    public static IRuleBuilderOptions<T, string> LinkBase<T>(this IRuleBuilder<T, string> rule)
        => rule.NotEmpty().Must(u => Uri.TryCreate(u, UriKind.Absolute, out var x) && (x.Scheme == Uri.UriSchemeHttps || x.Scheme == Uri.UriSchemeHttp))
            .WithText("Val_LinkBase", "Link base URL must be an absolute http(s) URL.");
}

// ═══════════ Create account ═══════════

public sealed record TeachingApplicationInput(string TitleEn, string? TitleAr, string BioEn, string? BioAr);

public sealed record RegisterAccountCommand(
    string Email,
    string Password,
    string FullNameEn,
    string? FullNameAr,
    TeachingApplicationInput? TeachingApplication,
    string LinkBaseUrl,
    bool AcceptedTerms) : ICommand<RegisterAccountResult>
{
    /// <summary>
    /// The caller's IPv4 address or IPv6 /64 network (the controller's rate-limit partition), for the per-network hourly
    /// cap. Never stored; the throttle key holds only its hash. Unset means one shared "unknown" bucket.
    /// </summary>
    public string? ClientNetwork { get; init; }
}

public sealed record RegisterAccountResult(bool Succeeded, string Email, bool AppliedToTeach, IReadOnlyList<string> Errors)
{
    /// <summary>Set when sign-up is paused (per-network or site-wide hourly cap): seconds until it may be tried again.</summary>
    public int? PausedForSeconds { get; init; }
}

/// <summary>The sign-up name's bounds, shared by the form (RegisterViewModel) and <see cref="RegisterAccountCommandValidator"/>.</summary>
public static class RegisterNameRules
{
    public const int MinLength = 2;
    public const int MaxLength = 100;
}

public sealed class RegisterAccountCommandValidator : AbstractValidator<RegisterAccountCommand>
{
    public RegisterAccountCommandValidator()
    {
        RuleFor(x => x.Email).AccountEmail();
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordRules.MaxLength);
        RuleFor(x => x.FullNameEn).NotEmpty().Length(RegisterNameRules.MinLength, RegisterNameRules.MaxLength)
            .WithText("Val_FullNameRequired", "Enter your full name, 2 to 100 characters.").PersonName();
        RuleFor(x => x.FullNameAr!).MaximumLength(100).PersonName().When(x => x.FullNameAr is not null);
        RuleFor(x => x.LinkBaseUrl).LinkBase();
        // Terms and Privacy accepted, 18 or older: the account stores when (TermsAcceptedAtUtc).
        RuleFor(x => x.AcceptedTerms).Equal(true)
            .WithText("AccountRegister_AcceptTermsRequired", "Accept the terms and the privacy policy, and confirm you are 18 or older.");
        When(x => x.TeachingApplication is not null, () =>
        {
            RuleFor(x => x.TeachingApplication!.TitleEn).NotEmpty().MaximumLength(120).NoBidiControls();
            RuleFor(x => x.TeachingApplication!.TitleAr!).MaximumLength(120).NoBidiControls().When(x => x.TeachingApplication!.TitleAr is not null);
            RuleFor(x => x.TeachingApplication!.BioEn).NotEmpty().MaximumLength(500).NoBidiControls();
            RuleFor(x => x.TeachingApplication!.BioAr!).MaximumLength(500).NoBidiControls().When(x => x.TeachingApplication!.BioAr is not null);
        });
    }
}

public sealed class RegisterAccountCommandHandler(
    IIdentityRegistrationService identity,
    IAppDbContext dbContext,
    IActivityLogger activityLogger,
    IUserDirectory directory,
    IRequestThrottle throttle,
    TimeProvider clock,
    IOptions<RegistrationOptions> options,
    ILogger<RegisterAccountCommandHandler> logger,
    INetworkKeyHasher networkKeys,
    IEmailKeyHasher emailKeys) : ICommandHandler<RegisterAccountCommand, RegisterAccountResult>
{
    private static readonly TimeSpan CapWindow = TimeSpan.FromHours(1);

    public async ValueTask<RegisterAccountResult> Handle(RegisterAccountCommand request, CancellationToken ct)
    {
        var email = request.Email.Trim();
        var nameEn = request.FullNameEn.Trim();
        var nameAr = string.IsNullOrWhiteSpace(request.FullNameAr) ? nameEn : request.FullNameAr.Trim();

        // We do not reveal whether the email is registered: the password is checked first (otherwise the reply would differ between a new and an existing email),
        // then an existing email gets the same "we sent an activation link" screen, and its owner receives an email instead of an "email already used" message.
        var passwordErrors = await identity.ValidatePasswordAsync(email, request.Password, ct);
        if (passwordErrors.Count > 0)
            return new RegisterAccountResult(false, email, false, passwordErrors);

        // Both caps run before the email lookup, so a paused sign-up answers the same for new and existing emails.
        // The per-network cap first: one network can no longer fill the site-wide budget and pause sign-up for everyone.
        var (networkSeat, networkWait) = await TakeNetworkSeatAsync(request.ClientNetwork, ct);
        if (networkWait is { } waitForNetwork)
            return new RegisterAccountResult(false, email, false, []) { PausedForSeconds = waitForNetwork };

        if (await PausedForSecondsAsync(ct) is { } wait)
        {
            // Nothing was created: the seat goes back, so retries during a site-wide pause do not use up the network's hour.
            await throttle.ReleaseAsync(networkSeat!, ct);
            return new RegisterAccountResult(false, email, false, []) { PausedForSeconds = wait };
        }

        var existing = await identity.FindByEmailAsync(email, ct);
        if (existing is not null)
            return await NotifyExistingOwnerAsync(existing, request, nameEn, nameAr, passwordHashed: false, ct);

        var created = await identity.CreateStudentAsync(email, request.Password, nameEn, nameAr, clock.GetUtcNow().UtcDateTime, ct);
        if (!created.Succeeded)
        {
            // Race: an account with the same email was created between the check and the creation.
            existing = await identity.FindByEmailAsync(email, ct);
            return existing is not null
                ? await NotifyExistingOwnerAsync(existing, request, nameEn, nameAr, passwordHashed: true, ct)
                : new RegisterAccountResult(false, email, false, created.Errors);
        }

        var user = new IdentityUserSummary(created.UserId!, email, nameEn, nameAr);

        // Email language from now on: the language of the page they signed up from (it changes later with the language button).
        await identity.SetPreferredLanguageAsync(user.UserId, AccountLinks.IsArabic ? "ar" : "en", ct);

        // Request to join the teaching staff (the admin reviews it from the Instructor Applications page)
        var instructor = request.TeachingApplication;
        if (instructor is not null)
            await dbContext.InstructorApplications.AddAsync(NewApplication(user.UserId, nameEn, nameAr, instructor), ct);

        await AccountLinks.QueueConfirmationAsync(identity, dbContext, user, request.LinkBaseUrl, ct, throttle, emailKeys);
        await activityLogger.StageAsync("Account.Registered", AccountLinks.UserEntity, user.UserId,
            instructor is not null ? "New account + instructor application" : "New student account", ct,
            actorUserId: user.UserId, actorEmail: email);
        await dbContext.SaveChangesAsync(ct);

        return new RegisterAccountResult(true, email, instructor is not null, []);
    }

    /// <summary>
    /// Seconds until the hourly cap on unconfirmed accounts has room again, or null when sign-up is open. A soft cap: two
    /// sign-ups at the same instant can both pass the count.
    /// </summary>
    private async Task<int?> PausedForSecondsAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var recent = await identity.GetUnconfirmedSignupsSinceAsync(now - CapWindow, ct);
        if (recent.Count < options.Value.MaxUnconfirmedAccountsPerHour)
            return null;

        // Sign-up is paused for everyone: worth an operator's attention (a flood, or a cap set too low).
        logger.LogWarning("Sign-up paused site-wide: {Count} unconfirmed accounts in the last hour reached the cap of {Cap}.",
            recent.Count, options.Value.MaxUnconfirmedAccountsPerHour);
        var freesAt = (recent.OldestCreatedAtUtc ?? now) + CapWindow;
        return Math.Max(1, (int)Math.Ceiling((freesAt - now).TotalSeconds));
    }

    /// <summary>
    /// Takes one of the network's <see cref="RegistrationOptions.MaxSignupsPerIpPerHour"/> hourly seats (one throttle key
    /// per seat, so it works on the shared store with several servers). Returns the seat's key, or the seconds until the
    /// first seat frees up when all are taken. The key holds a keyed hash of the network (<see cref="INetworkKeyHasher"/>),
    /// never the address itself, and not a plain hash that anyone could reverse by trying every IPv4 address.
    /// </summary>
    private async Task<(string? Seat, int? WaitSeconds)> TakeNetworkSeatAsync(string? clientNetwork, CancellationToken ct)
    {
        var network = string.IsNullOrWhiteSpace(clientNetwork) ? "unknown" : clientNetwork.Trim();
        var prefix = "signup-network:" + networkKeys.Hash(network) + ":";
        var soonest = CapWindow;
        for (var seat = 0; seat < options.Value.MaxSignupsPerIpPerHour; seat++)
        {
            var key = prefix + seat.ToString(CultureInfo.InvariantCulture);
            var attempt = await throttle.TryAcquireAsync(key, CapWindow, ct);
            if (attempt.Acquired)
                return (key, null);
            if (attempt.RetryAfter < soonest)
                soonest = attempt.RetryAfter;
        }

        return (null, Math.Max(1, (int)Math.Ceiling(soonest.TotalSeconds)));
    }

    /// <param name="passwordHashed">Whether this request already paid one password hash (a failed creation).</param>
    private async Task<RegisterAccountResult> NotifyExistingOwnerAsync(
        IdentityUserSummary owner, RegisterAccountCommand request, string nameEn, string nameAr, bool passwordHashed, CancellationToken ct)
    {
        // An activated account answers as if the application were received, exactly like a new account; a takeover
        // reports it only when its save kept it.
        var applied = request.TeachingApplication is not null;
        if (!await identity.IsEmailConfirmedAsync(owner.UserId, ct))
        {
            // Never activated: whoever signed up first does not keep the account. It takes this sign-up's password and
            // names (the one hash this request pays, like creating an account), earlier links stop working, and a new
            // link goes to the mailbox. Confirming needs this password, so a stranger who signed up with someone's
            // address first can never have their password activated by the address's owner. The earlier registrant's
            // teaching application goes with their password, and this registrant's, if they applied, is saved with the
            // takeover (approval still needs the confirmed mailbox).
            var application = request.TeachingApplication is { } input ? NewApplication(owner.UserId, nameEn, nameAr, input) : null;
            var replaced = await identity.ReplaceUnconfirmedSignupAsync(owner.UserId, request.Password, nameEn, nameAr, clock.GetUtcNow().UtcDateTime, application, ct);
            if (replaced)
                owner = owner with { FullNameEn = nameEn, FullNameAr = nameAr };
            // A refused save dropped the application with everything else.
            applied &= replaced;
            await AccountLinks.QueueConfirmationAsync(identity, dbContext, owner, request.LinkBaseUrl, ct, throttle, emailKeys);
        }
        else
        {
            // The same hashing cost as creating an account, so an existing email does not answer faster than a new one.
            if (!passwordHashed)
                await identity.SpendPasswordHashCostAsync(request.Password, ct);
            if (await AccountLinks.MayEmailAsync(throttle, emailKeys, "signup-notice", owner.Email, ct) &&
                await AccountLinks.MayMailInboxAsync(throttle, emailKeys, "signup-notice", owner.Email, ct))
                await QueueSignUpNoticeAsync(owner, request, ct);
        }

        await activityLogger.StageAsync("Account.RegisterExistingEmail", AccountLinks.UserEntity, owner.UserId,
            "Sign-up attempted with an existing email", ct, actorUserId: owner.UserId, actorEmail: owner.Email);
        await dbContext.SaveChangesAsync(ct);

        // The typed spelling, never the stored one: echoing "Sara@x.com" back for a typed "sara@x.com" told anyone the address was registered.
        return new RegisterAccountResult(true, request.Email.Trim(), applied, []);
    }

    /// <summary>A request to join the teaching staff (the admin reviews it from the Instructor Applications page).</summary>
    private static InstructorApplication NewApplication(string userId, string nameEn, string nameAr, TeachingApplicationInput input)
        => new(
            userId,
            nameEn,
            nameAr,
            input.TitleEn.Trim(),
            string.IsNullOrWhiteSpace(input.TitleAr) ? input.TitleEn.Trim() : input.TitleAr.Trim(),
            input.BioEn.Trim(),
            string.IsNullOrWhiteSpace(input.BioAr) ? input.BioEn.Trim() : input.BioAr.Trim());

    private async Task QueueSignUpNoticeAsync(IdentityUserSummary owner, RegisterAccountCommand request, CancellationToken ct)
    {
        // The message goes to the account owner, not to whoever tried to sign up with their email.
        var isArabic = await EmailLanguage.PrefersArabicAsync(directory, owner.Email, ct);
        var resetUrl = AccountLinks.Combine(request.LinkBaseUrl, $"/account/forgot-password?{AccountLinks.Language}");
        await dbContext.OutboxMessages.AddAsync(EmailTemplates.BuildAccountSecurityEmail(
            owner.Email,
            isArabic ? "محاولة إنشاء حساب ببريدك في مَدارِك" : "Someone tried to sign up with your email at Madarik",
            isArabic ? "لديك حساب بهذا البريد بالفعل" : "You already have an account",
            isArabic
                ? "طلب أحدهم إنشاء حساب جديد ببريدك. إن كنت أنت، سجّل الدخول، أو أعد تعيين كلمة المرور إن نسيتها. إن لم تكن أنت، تجاهل هذه الرسالة؛ لم يتغير شيء في حسابك."
                : "Someone asked to create a new account with your email. If it was you, sign in, or reset your password if you forgot it. If it wasn't you, ignore this email; nothing changed in your account.",
            isArabic ? "إعادة تعيين كلمة المرور" : "Reset password",
            resetUrl,
            isArabic), ct);
    }
}

// ═══════════ Email activation ═══════════

/// <summary>Confirms the email of an account: the link from the mail plus the password chosen at sign-up.</summary>
public sealed record ConfirmEmailCommand(string UserId, string Code, string Password) : ICommand<ConfirmEmailOutcome>;

public sealed class ConfirmEmailCommandValidator : AbstractValidator<ConfirmEmailCommand>
{
    public ConfirmEmailCommandValidator()
    {
        RuleFor(x => x.UserId).NotEmpty().MaximumLength(450);
        RuleFor(x => x.Code).NotEmpty().MaximumLength(2048);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordRules.MaxLength);
    }
}

public sealed class ConfirmEmailCommandHandler(
    IIdentityRegistrationService identity,
    IActivityLogger activityLogger) : ICommandHandler<ConfirmEmailCommand, ConfirmEmailOutcome>
{
    public async ValueTask<ConfirmEmailOutcome> Handle(ConfirmEmailCommand request, CancellationToken ct)
    {
        var confirmation = await identity.ConfirmEmailAsync(request.UserId, request.Code, request.Password, ct);
        // A second click (reload, or the link opened twice) still succeeds but is not audited again.
        if (confirmation is { Outcome: ConfirmEmailOutcome.Confirmed, WasConfirmed: false, User: { } user })
        {
            await activityLogger.LogAsync("Account.EmailConfirmed", AccountLinks.UserEntity, user.UserId,
                "Email address confirmed", ct, actorUserId: user.UserId, actorEmail: user.Email);
        }

        return confirmation.Outcome;
    }
}

// ═══════════ Resend activation link ═══════════

/// <summary>Returns true if a message was actually sent; the controller always shows the same reply (to avoid revealing registered emails).</summary>
public sealed record ResendEmailConfirmationCommand(string Email, string LinkBaseUrl) : ICommand<bool>;

public sealed class ResendEmailConfirmationCommandValidator : AbstractValidator<ResendEmailConfirmationCommand>
{
    public ResendEmailConfirmationCommandValidator()
    {
        RuleFor(x => x.Email).AccountEmail();
        RuleFor(x => x.LinkBaseUrl).LinkBase();
    }
}

public sealed class ResendEmailConfirmationCommandHandler(
    IIdentityRegistrationService identity,
    IAppDbContext dbContext,
    IRequestThrottle throttle,
    IEmailKeyHasher emailKeys) : ICommandHandler<ResendEmailConfirmationCommand, bool>
{
    public async ValueTask<bool> Handle(ResendEmailConfirmationCommand request, CancellationToken ct)
    {
        // The address's seat is taken before the lookup, for every address typed: a registered one no longer makes a
        // store round trip that an unknown one skips (the controller also answers no sooner than a fixed time). The seat is
        // resend's own: shared with the sign-up's "confirm" seat, a resend posted for an address with no account yet
        // would silence the activation mail of the sign-up that followed.
        var email = request.Email.Trim();
        if (!await AccountLinks.MayEmailAsync(throttle, emailKeys, "resend", email, ct))
            return false;

        var user = await identity.FindByEmailAsync(email, ct);
        if (user is null || await identity.IsEmailConfirmedAsync(user.UserId, ct))
            return false;

        if (!await AccountLinks.QueueConfirmationAsync(identity, dbContext, user, request.LinkBaseUrl, ct, throttle, emailKeys, addressSeatTaken: true))
            return false;

        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

// ═══════════ Forgot password ═══════════

public sealed record RequestPasswordResetCommand(string Email, string LinkBaseUrl) : ICommand<bool>;

public sealed class RequestPasswordResetCommandValidator : AbstractValidator<RequestPasswordResetCommand>
{
    public RequestPasswordResetCommandValidator()
    {
        RuleFor(x => x.Email).AccountEmail();
        RuleFor(x => x.LinkBaseUrl).LinkBase();
    }
}

public sealed class RequestPasswordResetCommandHandler(
    IIdentityRegistrationService identity,
    IAppDbContext dbContext,
    IRequestThrottle throttle,
    IEmailKeyHasher emailKeys) : ICommandHandler<RequestPasswordResetCommand, bool>
{
    public async ValueTask<bool> Handle(RequestPasswordResetCommand request, CancellationToken ct)
    {
        // The address's seat first, for every address typed (see ResendEmailConfirmationCommandHandler).
        var email = request.Email.Trim();
        if (!await AccountLinks.MayEmailAsync(throttle, emailKeys, "reset", email, ct))
            return false;

        // An account that was never activated gets the link too: opening it proves the mailbox as well as activation
        // does, and setting the new password activates the account (ResetPasswordAsync). Refusing it left a real owner who
        // forgot the password chosen at sign-up with no way in, since activation asks for that password.
        var user = await identity.FindByEmailAsync(email, ct);
        if (user is null || !await AccountLinks.MayMailInboxAsync(throttle, emailKeys, "reset", user.Email, ct))
            return false;

        var code = await identity.CreatePasswordResetCodeAsync(user.UserId, ct);
        if (code is null)
            return false;

        var url = AccountLinks.Combine(request.LinkBaseUrl,
            $"/account/reset-password?email={Uri.EscapeDataString(user.Email)}&code={code}&{AccountLinks.Language}");
        await dbContext.OutboxMessages.AddAsync(
            EmailTemplates.BuildPasswordResetEmail(user.Email, AccountLinks.DisplayName(user), url, AccountLinks.IsArabic), ct);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}

// ═══════════ Set a new password ═══════════

/// <summary>
/// <see cref="FullName"/> and <see cref="AcceptedTerms"/> are what the reset form asks of the mailbox's owner when the link
/// activates an account never activated: one name (stored for both languages, as at sign-up) and the age and terms
/// checkbox. They are top-level properties so the input sanitization sees the name as it sees the sign-up name (it
/// cleans only the message's own text properties).
/// </summary>
public sealed record ResetPasswordCommand(string Email, string Code, string NewPassword) : ICommand<IdentityOperationResult>
{
    /// <summary>
    /// Sent (not null) only when <see cref="ResetLinkActivatesAccountQuery"/> said the link activates the account; ignored
    /// for an account already activated, required (and validated) for one never activated.
    /// </summary>
    public string? FullName { get; init; }

    /// <summary>The age and terms checkbox; read only together with <see cref="FullName"/>.</summary>
    public bool AcceptedTerms { get; init; }
}

public sealed class ResetPasswordCommandValidator : AbstractValidator<ResetPasswordCommand>
{
    public ResetPasswordCommandValidator()
    {
        RuleFor(x => x.Email).AccountEmail();
        RuleFor(x => x.Code).NotEmpty().MaximumLength(2048);
        RuleFor(x => x.NewPassword).NotEmpty().MaximumLength(PasswordRules.MaxLength);
        // The same rules as sign-up (RegisterAccountCommandValidator), named after the form's fields so each message
        // lands under its field.
        When(x => x.FullName is not null, () =>
        {
            RuleFor(x => x.FullName!).NotEmpty().Length(RegisterNameRules.MinLength, RegisterNameRules.MaxLength)
                .WithText("Val_FullNameRequired", "Enter your full name, 2 to 100 characters.").PersonName()
                .OverridePropertyName("FullName");
            RuleFor(x => x.AcceptedTerms).Equal(true)
                .WithText("AccountRegister_AcceptTermsRequired", "Accept the terms and the privacy policy, and confirm you are 18 or older.")
                .OverridePropertyName("AcceptTerms");
        });
    }
}

/// <summary>
/// True only when the reset link is live and belongs to an account never activated: the reset form then asks for the
/// owner's name and the terms. A wrong, expired or made-up link, an unknown address and an activated account all answer
/// false, so the answer tells nothing to anyone without the mailed link.
/// </summary>
public sealed record ResetLinkActivatesAccountQuery(string Email, string Code) : IQuery<bool>;

// No validator on purpose: the page must answer false for any typed link, and a validation failure would throw instead.
public sealed class ResetLinkActivatesAccountQueryHandler(IIdentityRegistrationService identity)
    : IQueryHandler<ResetLinkActivatesAccountQuery, bool>
{
    public async ValueTask<bool> Handle(ResetLinkActivatesAccountQuery request, CancellationToken ct)
    {
        // The address and code come straight from a link anyone can type: out-of-bounds values look nothing up.
        var email = request.Email?.Trim() ?? string.Empty;
        if (email.Length is 0 or > 256 || string.IsNullOrEmpty(request.Code) || request.Code.Length > 2048)
            return false;
        return await identity.IsResetCodeForUnactivatedAccountAsync(email, request.Code, ct);
    }
}

public sealed class ResetPasswordCommandHandler(
    IIdentityRegistrationService identity,
    IActivityLogger activityLogger,
    IActiveUserSessionTracker sessions,
    ILiveSessionTerminator liveSessions,
    TimeProvider clock,
    ISignInAttemptCounter attempts,
    IRequestThrottle throttle) : ICommandHandler<ResetPasswordCommand, IdentityOperationResult>
{
    public async ValueTask<IdentityOperationResult> Handle(ResetPasswordCommand request, CancellationToken ct)
    {
        var user = await identity.FindByEmailAsync(request.Email.Trim(), ct);
        // An unknown email gets the same answer as a wrong or expired link, with no second lookup (a made-up id cost one
        // more query than a registered email, whose account was already loaded). A fake success here told an
        // unregistered address apart from a registered one, which always answers "invalid link" to a guessed code.
        // The owner's consent is stamped now, by the site's clock (the account stores when, as at sign-up).
        var owner = request.FullName is { } fullName
            ? new AccountOwnerDetails(fullName.Trim(), fullName.Trim(), clock.GetUtcNow().UtcDateTime)
            : null;
        var result = await identity.ResetPasswordAsync(user?.UserId, request.Code, request.NewPassword, owner, ct);
        if (result.Succeeded && user is not null)
        {
            // The new password must end what the old one let in at once: every session, and the open hub connections that
            // the rotated stamp reaches only at the next sweep (HubSecurityStampSweep, every 2 minutes).
            sessions.EndSessionsStartedBefore(user.UserId, clock.GetUtcNow(), SessionEndReason.SignedOutEverywhere);
            await liveSessions.EndLiveSessionsAsync(user.UserId, CancellationToken.None);
            // Opening the link proved the mailbox: the pause on the address at sign-in lifts (someone who keeps sending
            // wrong passwords can pause it again, but this browser also gets a known-device cookie from the controller).
            // The second-factor pause lifts too: whoever knew the old password could keep the owner's code step paused,
            // and that password no longer works. At most once per lockout period per account: a mailbox holder who resets
            // every few minutes would otherwise earn a fresh set of code guesses with each reset. The seat is taken
            // fail-closed: while the store is down the pause stays (it ends on its own after the lockout), never lifting
            // on every reset.
            await attempts.ResetAsync(SignInAttemptKeys.Email(user.Email), CancellationToken.None);
            if ((await throttle.TryLockAsync($"reset-lifts-second-factor:{user.UserId}", ISignInAttemptCounter.Lockout, CancellationToken.None)).Acquired)
                await attempts.ResetAsync(SignInAttemptKeys.SecondFactor(user.UserId), CancellationToken.None);
            await activityLogger.LogAsync("Account.PasswordReset", AccountLinks.UserEntity, user.UserId,
                "Password reset via email link; every session ended", CancellationToken.None, actorUserId: user.UserId, actorEmail: user.Email);
        }

        return result;
    }
}
