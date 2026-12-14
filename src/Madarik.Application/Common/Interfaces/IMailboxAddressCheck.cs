namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// The mail library's own reading of an address (MimeKit in Infrastructure), so the composer's To is checked by the same
/// parser that later writes the header: exactly one mailbox, no display name, no route, nothing beyond the address.
/// </summary>
public interface IMailboxAddressCheck
{
    bool IsOneBareAddress(string value);
}
