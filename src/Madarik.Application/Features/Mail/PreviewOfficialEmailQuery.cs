using FluentValidation;
using Madarik.Application.Common.Interfaces;
using Madarik.Application.Common.Options;
using Madarik.Domain.Enums;
using Madarik.Domain.Events;
using Madarik.Domain.Exceptions;
using Mediator;
using Microsoft.Extensions.Options;

namespace Madarik.Application.Features.Mail;

/// <summary>
/// The preview step of the composer: renders the exact email the send would queue and returns the tokens
/// that allow sending exactly it. Changes nothing. With a <see cref="ContactMessageId"/> the To, subject and language are
/// resolved from the message and the posted ones are ignored.
/// </summary>
public sealed record PreviewOfficialEmailQuery(
    string? To,
    string? Subject,
    string Body,
    MailLanguage Language,
    MailDirection Direction,
    OutboxPriority Priority,
    Guid? ContactMessageId) : IQuery<OfficialEmailPreview>, IOfficialEmailDraft;

/// <summary>The rendered preview of an official email before the admin sends it.</summary>
/// <param name="Html">The email as it will be sent (its logo is the <c>cid:</c> image the sender attaches).</param>
/// <param name="SendToken">Posted back with "Send"; valid 30 minutes, for this admin and these fields, once.</param>
/// <param name="TestSendToken">Posted back with "Send test to me"; the same rules, its own nonce.</param>
/// <param name="TestRecipient">The admin's own address, where a test send goes; null when it cannot receive mail (no test button).</param>
/// <param name="RecipientIsAccount">False for a standalone address no account uses: the send then asks for a confirmation.</param>
public sealed record OfficialEmailPreview(
    string To,
    string Subject,
    MailLanguage Language,
    MailDirection Direction,
    OutboxPriority Priority,
    Guid? ContactMessageId,
    string Html,
    string SendToken,
    string TestSendToken,
    string? TestRecipient,
    bool RecipientIsAccount);

public sealed class PreviewOfficialEmailQueryValidator : AbstractValidator<PreviewOfficialEmailQuery>
{
    public PreviewOfficialEmailQueryValidator(IMailboxAddressCheck mailbox, IOptions<OfficialMailOptions> options)
        => Include(new OfficialEmailDraftRules<PreviewOfficialEmailQuery>(mailbox, options));
}

public sealed class PreviewOfficialEmailQueryHandler(
    IAppDbContext dbContext,
    ICurrentUser currentUser,
    IUserDirectory directory,
    IMailboxAddressCheck mailbox,
    IMailSendTokenSigner signer,
    IOptions<AppOptions> appOptions,
    IOptions<OfficialMailOptions> mailOptions)
    : IQueryHandler<PreviewOfficialEmailQuery, OfficialEmailPreview>
{
    public async ValueTask<OfficialEmailPreview> Handle(PreviewOfficialEmailQuery request, CancellationToken ct)
    {
        var adminId = OfficialEmailDrafts.RequireAdmin(currentUser);
        var email = await OfficialEmailDrafts.ResolveAsync(request, dbContext, directory, mailbox, mailOptions.Value, ct);
        var testRecipient = await TestRecipientAsync(adminId, currentUser, directory, mailbox, mailOptions.Value, ct);

        var html = EmailTemplates.RenderOfficialEmail(email.Subject, email.Body, email.Language, email.Direction, appOptions.Value.PublicBaseUrl);
        return new OfficialEmailPreview(
            email.To, email.Subject, email.Language, email.Direction, email.Priority, email.ContactMessageId, html,
            signer.Issue(adminId, email.Hash(isTest: false)),
            signer.Issue(adminId, email.Hash(isTest: true)),
            testRecipient,
            email.RecipientIsAccount);
    }

    /// <summary>The admin's own current address, where a test send goes and nowhere else; null when it cannot receive mail.</summary>
    internal static async Task<string?> TestRecipientAsync(
        string adminId, ICurrentUser currentUser, IUserDirectory directory, IMailboxAddressCheck mailbox, OfficialMailOptions options, CancellationToken ct)
    {
        var own = (await directory.GetEmailAsync(adminId, ct) ?? currentUser.Email ?? string.Empty).Trim().ToLowerInvariant();
        return OfficialMailRules.IsBareAddress(own, mailbox) && OfficialMailRules.IsAllowedRecipient(own, options) ? own : null;
    }

    internal static BusinessRuleException NoTestRecipient() => new(
        "Your own account address cannot receive mail, so a test cannot be sent to it.",
        "عنوان حسابك لا يستقبل البريد، فلا يمكن إرسال نسخة تجريبية إليه.");
}
