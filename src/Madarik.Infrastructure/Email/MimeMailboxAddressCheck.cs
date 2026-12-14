using Madarik.Application.Common.Interfaces;
using MimeKit;

namespace Madarik.Infrastructure.Email;

/// <summary>
/// MimeKit's reading of a recipient, the parser the sender uses to write the To header: it must find exactly one mailbox
/// with no display name and no route, whose address is the whole input.
/// </summary>
public sealed class MimeMailboxAddressCheck : IMailboxAddressCheck
{
    public bool IsOneBareAddress(string value)
        => !string.IsNullOrWhiteSpace(value)
           && MailboxAddress.TryParse(value, out var mailbox)
           && string.IsNullOrEmpty(mailbox.Name)
           && mailbox.Route.Count == 0
           && string.Equals(mailbox.Address, value, StringComparison.OrdinalIgnoreCase);
}
