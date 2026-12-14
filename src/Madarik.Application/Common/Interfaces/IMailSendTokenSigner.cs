namespace Madarik.Application.Common.Interfaces;

/// <summary>
/// The single-use send token of the official email composer. The preview issues it for one admin, for
/// 30 minutes, and for the hash of exactly the fields it rendered; the send accepts only a token that matches all three.
/// Its nonce is stored on the sent record under a unique index, so a replayed token loses there.
/// </summary>
public interface IMailSendTokenSigner
{
    string Issue(string adminUserId, string draftHash);

    MailSendTokenCheck Check(string? token, string? adminUserId, string draftHash);
}

public enum MailSendTokenVerdict
{
    Valid = 0,
    /// <summary>Missing, over-long, tampered, from another key ring, or not a token at all.</summary>
    Unreadable,
    OtherAdmin,
    Expired,
    /// <summary>The posted fields differ from the previewed ones.</summary>
    DraftChanged
}

/// <summary>The result of checking a send token: the verdict and, for a valid token, its nonce.</summary>
/// <param name="Nonce">The token's nonce; set only for a valid token.</param>
public readonly record struct MailSendTokenCheck(MailSendTokenVerdict Verdict, Guid Nonce)
{
    public bool IsValid => Verdict == MailSendTokenVerdict.Valid && Nonce != Guid.Empty;
}
