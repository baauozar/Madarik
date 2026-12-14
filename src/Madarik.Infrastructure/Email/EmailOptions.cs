using System.ComponentModel.DataAnnotations;

namespace Madarik.Infrastructure.Email;

/// <summary>
/// Outgoing SMTP mail (Brevo relay in every environment). The password is a secret: user-secrets in Development
/// (<c>Email:Smtp:Password</c>), an environment variable (<c>Email__Smtp__Password</c>) in production, never appsettings.
/// </summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email:Smtp";

    [Required]
    public string Host { get; set; } = "smtp-relay.brevo.com";

    /// <summary>587 uses STARTTLS; 465 uses TLS from the first byte. Plain-text SMTP is never used.</summary>
    [Range(1, 65535)]
    public int Port { get; set; } = 587;

    /// <summary>The SMTP login (for Brevo: the account's <c>...@smtp-brevo.com</c> login, not the From address).</summary>
    public string User { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    [Required]
    [EmailAddress]
    public string FromAddress { get; set; } = string.Empty;

    [Required]
    public string FromName { get; set; } = "مدارك";

    /// <summary>Development only: a copy of every sent message in App_Data/dev-emails (shown in /dev/mailbox).</summary>
    public bool CopyToDevMailbox { get; set; } = true;
}
