using System.ComponentModel.DataAnnotations;
using Madarik.Application.Features.Messages;
using Madarik.Domain.Enums;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Madarik.WebUI.Models.Contact;

/// <summary>
/// The contact form. Field names match <c>CreateContactMessageCommand</c> and <c>CreateStudentMessageCommand</c>, so an
/// error from either this model or a command's validator lands under its own field, and a refused message comes back
/// with what was typed. Limits equal the validators'. A signed-in sender posts Topic, OrderId, Subject and
/// Message only: the name and the email come from the account, and the message limit is <see cref="SignedInMessageMax"/>.
/// </summary>
public sealed class ContactFormViewModel
{
    public const int FullNameMax = 120;
    public const int PhoneMax = 30;
    public const int EmailMax = 150;
    public const int SubjectMax = 180;
    public const int MessageMin = 10;
    public const int MessageMax = 4000;
    public const int SignedInMessageMax = CreateStudentMessageCommandValidator.MessageMax;

    [Required, MaxLength(FullNameMax)]
    public string FullName { get; set; } = string.Empty;

    /// <summary>Optional; the length limit applies only when it is filled.</summary>
    [MaxLength(PhoneMax)]
    public string? Phone { get; set; }

    [Required(ErrorMessage = "Val_EmailRequired"), EmailAddress(ErrorMessage = "Val_Email"), MaxLength(EmailMax)]
    public string Email { get; set; } = string.Empty;

    [Required, MaxLength(SubjectMax)]
    public string Subject { get; set; } = string.Empty;

    [Required, MinLength(MessageMin), MaxLength(MessageMax)]
    public string Message { get; set; } = string.Empty;

    /// <summary>Hidden from people; a bot fills it, and is answered as if the message were sent.</summary>
    public string? WebsiteHoneypot { get; set; }

    /// <summary>Signed in only: Refund, Course question or Other.</summary>
    public ContactMessageTopic Topic { get; set; } = ContactMessageTopic.Other;

    /// <summary>Signed in only, optional: one of the sender's own paid orders, checked again by the handler.</summary>
    public Guid? OrderId { get; set; }

    /// <summary>Set by the controller from the session; the form shows the topic and the order list only then.</summary>
    [BindNever]
    public bool IsSignedIn { get; set; }

    /// <summary>The signed-in sender's own paid, not refunded orders; empty for a visitor, so the cached page never has one.</summary>
    [BindNever]
    public IReadOnlyList<MyRefundableOrderDto> Orders { get; set; } = [];
}
