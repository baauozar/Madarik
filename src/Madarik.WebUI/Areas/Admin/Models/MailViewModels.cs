using System.ComponentModel.DataAnnotations;
using Madarik.Application.Features.Admin;
using Madarik.Application.Features.Mail;
using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Madarik.WebUI.Areas.Admin.Models;

/// <summary>
/// The composer's fields, posted by the compose form to the preview and by the preview page to the send. For
/// a reply (<see cref="ContactMessageId"/> set) the server fixes To, subject and language from the message and ignores
/// the posted ones. The field names match <see cref="PreviewOfficialEmailQuery"/> and <see cref="SendOfficialEmailCommand"/>,
/// so a validator's error lands under its own field.
/// </summary>
public sealed class MailDraftViewModel
{
    [MaxLength(OfficialEmail.MaxToEmailLength)]
    public string? To { get; set; }

    [MaxLength(OfficialEmail.MaxSubjectLength)]
    public string? Subject { get; set; }

    [MaxLength(OfficialMailMarkup.MaxLength)]
    public string Body { get; set; } = string.Empty;

    public MailLanguage Language { get; set; } = MailLanguage.Arabic;
    public MailDirection Direction { get; set; } = MailDirection.RightToLeft;

    /// <summary>A reply to this contact message; null for a standalone email.</summary>
    public Guid? ContactMessageId { get; set; }

    /// <summary>The message's version from its details page (a reply only): a second admin's stale page is refused.</summary>
    public byte[]? RowVersion { get; set; }

    /// <summary>Posted by the preview page: the token of the button pressed (send or test send).</summary>
    public string? SendToken { get; set; }

    /// <summary>"Send a test to me": the same email to the admin's own address only.</summary>
    public bool IsTest { get; set; }

    /// <summary>The admin confirmed a standalone address that no account uses.</summary>
    public bool ConfirmedUnknownRecipient { get; set; }

    /// <summary>The message being answered, shown above the composer; null for a standalone email.</summary>
    [BindNever]
    public AdminMessageDetailsDto? ReplyTo { get; set; }

    // No priority field: a composed email always takes the Normal lane (the High lane is account security mail's).
    public PreviewOfficialEmailQuery ToPreviewQuery()
        => new(To, Subject, Body, Language, Direction, OutboxPriority.Normal, ContactMessageId);

    public SendOfficialEmailCommand ToSendCommand()
        => new(To, Subject, Body, Language, Direction, OutboxPriority.Normal, ContactMessageId, IsTest, SendToken, RowVersion, ConfirmedUnknownRecipient);
}

/// <summary>
/// The preview step: the rendered email (shown in a sandboxed frame) and the draft again as hidden fields, posted with
/// one of the two tokens. <see cref="NeedsConfirmation"/> asks the admin to confirm an address no account uses.
/// </summary>
public sealed class MailPreviewViewModel
{
    public required MailDraftViewModel Draft { get; init; }
    public required OfficialEmailPreview Preview { get; init; }
    public bool NeedsConfirmation { get; init; }
}
