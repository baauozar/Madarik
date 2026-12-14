// Account management by its owner: preferred email language and email change. The controller checks the password before requesting an email change.
using System.Globalization;
using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Domain.Events;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace Madarik.Application.Features.Account;

/// <summary>Email language: the one saved for the email's owner, otherwise the current request's language (an old account with no language saved yet).</summary>
public static class EmailLanguage
{
    public static async Task<bool> PrefersArabicAsync(IUserDirectory directory, string email, CancellationToken ct)
        => await directory.PrefersArabicAsync(email, ct) ?? CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft;
}

// ═══════════ Email language ═══════════

public sealed record SetMyPreferredLanguageCommand(string Language) : ICommand<bool>;

public sealed class SetMyPreferredLanguageCommandValidator : AbstractValidator<SetMyPreferredLanguageCommand>
{
    public SetMyPreferredLanguageCommandValidator() => RuleFor(x => x.Language).Must(l => l is "ar" or "en");
}

public sealed class SetMyPreferredLanguageCommandHandler(ICurrentUser currentUser, IIdentityRegistrationService identity)
    : ICommandHandler<SetMyPreferredLanguageCommand, bool>
{
    public async ValueTask<bool> Handle(SetMyPreferredLanguageCommand request, CancellationToken ct)
    {
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
            return false;

        await identity.SetPreferredLanguageAsync(currentUser.UserId, request.Language, ct);
        return true;
    }
}

// ═══════════ Email change: request ═══════════

public enum EmailChangeRequestOutcome
{
    /// <summary>The link was sent to the new email (or it was already in use: the same reply, so accounts are not revealed).</summary>
    Sent,
    SameAsCurrent,

    /// <summary>The account asked for <see cref="RequestEmailChangeCommandHandler.MaxPerHour"/> changes in the last hour: nothing was sent.</summary>
    TooManyRequests
}

public sealed record RequestEmailChangeCommand(string NewEmail, string LinkBaseUrl) : ICommand<EmailChangeRequestOutcome>;

public sealed class RequestEmailChangeCommandValidator : AbstractValidator<RequestEmailChangeCommand>
{
    public RequestEmailChangeCommandValidator()
    {
        RuleFor(x => x.NewEmail).AccountEmail();
        RuleFor(x => x.LinkBaseUrl).LinkBase();
    }
}

public sealed class RequestEmailChangeCommandHandler(
    ICurrentUser currentUser,
    IIdentityRegistrationService identity,
    IUserDirectory directory,
    IAppDbContext dbContext,
    IActivityLogger activityLogger,
    IRequestThrottle throttle,
    IEmailKeyHasher emailKeys) : ICommandHandler<RequestEmailChangeCommand, EmailChangeRequestOutcome>
{
    /// <summary>
    /// Email-change requests one account may make in an hour. Each one mails an address the requester chose; without a
    /// cap one account (from many networks) could make the site mail any list of addresses. There is no site-wide cap on
    /// purpose: a shared budget would let a few accounts stop every other user's email change, and the sign-up caps
    /// already bound how many accounts one party can hold.
    /// </summary>
    public const int MaxPerHour = 3;

    private static readonly TimeSpan CapWindow = TimeSpan.FromHours(1);

    public async ValueTask<EmailChangeRequestOutcome> Handle(RequestEmailChangeCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? throw new UnauthorizedAccessException();
        var newEmail = request.NewEmail.Trim();
        var currentEmail = await directory.GetEmailAsync(userId, ct) ?? string.Empty;

        if (string.Equals(newEmail, currentEmail, StringComparison.OrdinalIgnoreCase))
            return EmailChangeRequestOutcome.SameAsCurrent;

        if (!await TakeAccountSeatAsync(userId, ct))
            return EmailChangeRequestOutcome.TooManyRequests;

        if (!await AccountLinks.MayEmailAsync(throttle, emailKeys, "email-change", newEmail, ct))
            return EmailChangeRequestOutcome.Sent;

        // A free address gets the confirmation link; an address of another account gets a notice to its owner instead.
        // Both paths stage the same mails, audit row and save, so the reply and its timing say nothing about who is
        // registered (the early return for a taken address answered in one query, a free one after a commit).
        // An account that was never activated does not hold its address: anyone can sign up with any address, so the
        // link goes out as for a free one, and confirming it (which proves the mailbox) frees the address.
        var owner = await identity.FindByEmailAsync(newEmail, ct);
        if (owner is not null && !await identity.IsEmailConfirmedAsync(owner.UserId, ct))
            owner = null;
        var ar = await EmailLanguage.PrefersArabicAsync(directory, currentEmail, ct);
        if (owner is null)
        {
            var code = await identity.CreateEmailChangeCodeAsync(userId, newEmail, ct);
            if (code is null)
                return EmailChangeRequestOutcome.Sent;
            if (await AccountLinks.MayMailInboxAsync(throttle, emailKeys, "email-change", newEmail, ct))
                await QueueConfirmationAsync(request, userId, newEmail, code, ar, ct);
        }
        else if (await AccountLinks.MayMailInboxAsync(throttle, emailKeys, "email-change-notice", owner.Email, ct))
        {
            // The second seat is on the stored address the notice really goes to: any spelling the lookup matched
            // to this account shares it.
            await QueueAddressInUseNoticeAsync(request, owner, ct);
        }

        if (!string.IsNullOrWhiteSpace(currentEmail))
        {
            await dbContext.OutboxMessages.AddAsync(EmailTemplates.BuildAccountSecurityEmail(
                currentEmail,
                ar ? "طلب تغيير بريد حسابك في مَدارِك" : "Email change requested on your Madarik account",
                ar ? "طلب تغيير البريد" : "Email change requested",
                ar
                    ? "طُلب تغيير بريد حسابك. لن يتغير شيء حتى يُؤكَّد البريد الجديد. إن لم تكن أنت فغيّر كلمة المرور الآن."
                    : "Someone asked to change the email of your account. Nothing changes until the new address is confirmed. If it was not you, change your password now.",
                ar ? "أمان الحساب" : "Account security",
                AppOptions.InEmailLanguage(AccountLinks.Combine(request.LinkBaseUrl, "/account/security"), ar),
                ar), ct);
        }

        await activityLogger.StageAsync("Account.EmailChangeRequested", AccountLinks.UserEntity, userId,
            owner is null ? "Email change requested" : "Email change requested to an address in use; its owner was told", ct);
        await dbContext.SaveChangesAsync(ct);
        return EmailChangeRequestOutcome.Sent;
    }

    /// <summary>One of the account's <see cref="MaxPerHour"/> seats for the hour (one throttle key per seat, so it holds across servers).</summary>
    private async Task<bool> TakeAccountSeatAsync(string userId, CancellationToken ct)
    {
        for (var seat = 0; seat < MaxPerHour; seat++)
        {
            if ((await throttle.TryAcquireAsync($"email-change-account:{userId}:{seat.ToString(CultureInfo.InvariantCulture)}", CapWindow, ct)).Acquired)
                return true;
        }
        return false;
    }

    private async Task QueueConfirmationAsync(RequestEmailChangeCommand request, string userId, string newEmail, string code, bool ar, CancellationToken ct)
    {
        var url = AppOptions.InEmailLanguage(AccountLinks.Combine(request.LinkBaseUrl,
            $"/account/email/confirm?userId={Uri.EscapeDataString(userId)}&email={Uri.EscapeDataString(newEmail)}&code={code}"), ar);

        await dbContext.OutboxMessages.AddAsync(EmailTemplates.BuildAccountSecurityEmail(
            newEmail,
            ar ? "تأكيد بريدك الجديد في مَدارِك" : "Confirm your new email at Madarik",
            ar ? "أكّد البريد الجديد" : "Confirm your new email",
            ar
                ? "طلبت جعل هذا البريد بريد حسابك في مَدارِك. اضغط الزر خلال ساعتين لإتمام التغيير. إن لم تطلب ذلك فتجاهل الرسالة."
                : "You asked to make this address the email of your Madarik account. Press the button within 2 hours to finish. If you did not ask for this, ignore this email.",
            ar ? "تأكيد البريد" : "Confirm email",
            url,
            ar), ct);
    }

    /// <summary>The owner of the address learns that another account asked for it; nothing changes on either account.</summary>
    private async Task QueueAddressInUseNoticeAsync(RequestEmailChangeCommand request, IdentityUserSummary owner, CancellationToken ct)
    {
        var ar = await EmailLanguage.PrefersArabicAsync(directory, owner.Email, ct);
        await dbContext.OutboxMessages.AddAsync(EmailTemplates.BuildAccountSecurityEmail(
            owner.Email,
            ar ? "طلب حساب آخر بريدك في مَدارِك" : "Another account asked for your email at Madarik",
            ar ? "بريدك ما زال لحسابك" : "Your email still belongs to your account",
            ar
                ? "طلب حساب آخر في مَدارِك أن يستخدم هذا البريد. لم يتغير شيء، وما زال البريد لحسابك. إن كان هذا أنت من حساب آخر، فسجّل الدخول بهذا البريد بدلاً من ذلك."
                : "Another Madarik account asked to use this address. Nothing changed, and the address still belongs to your account. If this was you from another account, sign in with this address instead.",
            ar ? "تسجيل الدخول" : "Sign in",
            AppOptions.InEmailLanguage(AccountLinks.Combine(request.LinkBaseUrl, "/account/login"), ar),
            ar), ct);
    }
}

// ═══════════ Email change: confirmation ═══════════

/// <summary>
/// Whether an email-change link is live, before its page shows the address: the page used to show whatever the link's
/// "email" said, so anyone could put their own text on a page of the site.
/// </summary>
public sealed record IsEmailChangeLinkValidQuery(string UserId, string NewEmail, string Code) : IQuery<bool>;

public sealed class IsEmailChangeLinkValidQueryValidator : AbstractValidator<IsEmailChangeLinkValidQuery>
{
    public IsEmailChangeLinkValidQueryValidator()
    {
        RuleFor(x => x.UserId).NotEmpty().MaximumLength(450);
        RuleFor(x => x.NewEmail).AccountEmail();
        RuleFor(x => x.Code).NotEmpty().MaximumLength(2048);
    }
}

public sealed class IsEmailChangeLinkValidQueryHandler(IIdentityRegistrationService identity) : IQueryHandler<IsEmailChangeLinkValidQuery, bool>
{
    public async ValueTask<bool> Handle(IsEmailChangeLinkValidQuery request, CancellationToken ct)
        => await identity.IsEmailChangeCodeValidAsync(request.UserId, request.NewEmail.Trim(), request.Code, ct);
}

public sealed record ConfirmEmailChangeCommand(string UserId, string NewEmail, string Code, string LinkBaseUrl) : ICommand<bool>;

public sealed class ConfirmEmailChangeCommandValidator : AbstractValidator<ConfirmEmailChangeCommand>
{
    public ConfirmEmailChangeCommandValidator()
    {
        RuleFor(x => x.UserId).NotEmpty().MaximumLength(450);
        RuleFor(x => x.NewEmail).AccountEmail();
        RuleFor(x => x.Code).NotEmpty().MaximumLength(2048);
        RuleFor(x => x.LinkBaseUrl).LinkBase();
    }
}

public sealed class ConfirmEmailChangeCommandHandler(
    IIdentityRegistrationService identity,
    IUserDirectory directory,
    IAppDbContext dbContext,
    IActivityLogger activityLogger,
    IIdentityAccountAdminService accounts) : ICommandHandler<ConfirmEmailChangeCommand, bool>
{
    public async ValueTask<bool> Handle(ConfirmEmailChangeCommand request, CancellationToken ct)
    {
        var oldEmail = await directory.GetEmailAsync(request.UserId, ct);
        if (oldEmail is null)
            return false;

        var newEmail = request.NewEmail.Trim();
        // Identity saves on the same context: the new email, the sign-in name, the order receipts, the warning mail and
        // the audit row commit together. A refused step (the sign-in name after the email) rolls everything back, so
        // "not changed" is true and the link is not spent.
        var strategy = dbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            dbContext.ResetTracking();
            await using var transaction = await dbContext.BeginTransactionIfSupportedAsync(ct);
            if (!await ConfirmAsync(request, oldEmail, newEmail, ct))
                return false;
            if (transaction is not null)
                await transaction.CommitAsync(ct);
            return true;
        });
    }

    private async Task<bool> ConfirmAsync(ConfirmEmailChangeCommand request, string oldEmail, string newEmail, CancellationToken ct)
    {
        if (!await FreeAddressHeldByUnconfirmedSignupAsync(request, newEmail, ct))
            return false;

        var result = await identity.ChangeEmailAsync(request.UserId, newEmail, request.Code, ct);
        if (!result.Succeeded)
            return false;

        // Refund receipts and order notifications go to BuyerEmail.
        var orders = await dbContext.Orders.Where(o => o.StudentUserId == request.UserId).ToListAsync(ct);
        foreach (var order in orders)
            order.UpdateBuyerEmail(newEmail);

        var ar = await EmailLanguage.PrefersArabicAsync(directory, newEmail, ct);
        await dbContext.OutboxMessages.AddAsync(EmailTemplates.BuildAccountSecurityEmail(
            oldEmail,
            ar ? "تغيّر بريد حسابك في مَدارِك" : "The email of your Madarik account changed",
            ar ? "تغيّر البريد" : "Email changed",
            ar
                ? "يستخدم حسابك الآن بريداً آخر، وسُجّل خروجك من كل الأجهزة. إن لم تكن أنت فتواصل معنا فوراً."
                : "Your account now uses a different email, and you were signed out on every device. If this was not you, contact us right away.",
            ar ? "تواصل معنا" : "Contact us",
            AppOptions.InEmailLanguage(AccountLinks.Combine(request.LinkBaseUrl, "/contact"), ar),
            ar), ct);

        await activityLogger.StageAsync("Account.EmailChanged", AccountLinks.UserEntity, request.UserId,
            "Email changed", ct, actorUserId: request.UserId, actorEmail: newEmail);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// A sign-up that was never activated may hold the new address (anyone can sign up with any address). Once the link
    /// is shown to be live, which proves the requester owns the mailbox, that record lets go of it: it is erased like a
    /// deleted account (its rows stay, its address becomes a placeholder), in the same transaction as the change. False
    /// only when the erasure was refused; a confirmed owner is left alone and the change is refused as before.
    /// </summary>
    private async Task<bool> FreeAddressHeldByUnconfirmedSignupAsync(ConfirmEmailChangeCommand request, string newEmail, CancellationToken ct)
    {
        var holder = await identity.FindByEmailAsync(newEmail, ct);
        if (holder is null || string.Equals(holder.UserId, request.UserId, StringComparison.Ordinal) ||
            await identity.IsEmailConfirmedAsync(holder.UserId, ct) ||
            !await identity.IsEmailChangeCodeValidAsync(request.UserId, newEmail, request.Code, ct))
            return true;

        if (!await accounts.AnonymizeAsync(holder.UserId, ct))
            return false;
        await activityLogger.StageAsync("Account.UnconfirmedSignupReleased", AccountLinks.UserEntity, holder.UserId,
            "An unconfirmed sign-up let go of its address to a confirmed email change", ct);
        return true;
    }
}

// ═══════════ Password change: notice ═══════════

/// <summary>
/// After a successful password change (the controller checks the current one with lockout, then changes it): an audit log line and an alert email to the account
/// owner, as with email change and account deletion, so they know if someone else changed it from a stolen session.
/// </summary>
public sealed record NotifyPasswordChangedCommand(string LinkBaseUrl) : ICommand<bool>;

public sealed class NotifyPasswordChangedCommandValidator : AbstractValidator<NotifyPasswordChangedCommand>
{
    public NotifyPasswordChangedCommandValidator() => RuleFor(x => x.LinkBaseUrl).LinkBase();
}

public sealed class NotifyPasswordChangedCommandHandler(
    ICurrentUser currentUser,
    IUserDirectory directory,
    IAppDbContext dbContext,
    IActivityLogger activityLogger) : ICommandHandler<NotifyPasswordChangedCommand, bool>
{
    public async ValueTask<bool> Handle(NotifyPasswordChangedCommand request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? throw new UnauthorizedAccessException();
        var email = await directory.GetEmailAsync(userId, ct);

        if (!string.IsNullOrWhiteSpace(email))
        {
            var ar = await EmailLanguage.PrefersArabicAsync(directory, email, ct);
            await dbContext.OutboxMessages.AddAsync(EmailTemplates.BuildAccountSecurityEmail(
                email,
                ar ? "تغيّرت كلمة مرور حسابك في مَدارِك" : "Your Madarik password was changed",
                ar ? "تغيّرت كلمة المرور" : "Password changed",
                ar
                    ? "تغيّرت كلمة مرور حسابك الآن. إن لم تكن أنت فاطلب إعادة تعيين كلمة المرور فوراً."
                    : "The password of your account was just changed. If it was not you, reset your password right away.",
                ar ? "أمان الحساب" : "Account security",
                AppOptions.InEmailLanguage(AccountLinks.Combine(request.LinkBaseUrl, "/account/security"), ar),
                ar), ct);
        }

        await activityLogger.StageAsync("Account.PasswordChanged", AccountLinks.UserEntity, userId, "Password changed", ct);
        await dbContext.SaveChangesAsync(ct);
        return true;
    }
}
