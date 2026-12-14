using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Madarik.Infrastructure.Email;

/// <summary>One SMTP connection: the four calls the sender makes. Tests replace it so no mail leaves the machine.</summary>
public interface ISmtpTransport : IDisposable
{
    Task ConnectAsync(string host, int port, SecureSocketOptions options, CancellationToken ct);
    Task AuthenticateAsync(string user, string password, CancellationToken ct);
    Task SendAsync(MimeMessage message, CancellationToken ct);
    Task DisconnectAsync(CancellationToken ct);
}

public interface ISmtpTransportFactory
{
    ISmtpTransport Create();
}

public sealed class MailKitSmtpTransportFactory : ISmtpTransportFactory
{
    public ISmtpTransport Create() => new MailKitSmtpTransport();

    private sealed class MailKitSmtpTransport : ISmtpTransport
    {
        /// <summary>How long one SMTP step may wait before the outbox gives up and retries the mail later.</summary>
        private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(15);

        private readonly SmtpClient _client = new() { Timeout = (int)StepTimeout.TotalMilliseconds };

        public Task ConnectAsync(string host, int port, SecureSocketOptions options, CancellationToken ct)
            => _client.ConnectAsync(host, port, options, ct);

        public Task AuthenticateAsync(string user, string password, CancellationToken ct)
            => _client.AuthenticateAsync(user, password, ct);

        public Task SendAsync(MimeMessage message, CancellationToken ct)
            => _client.SendAsync(message, ct);

        public Task DisconnectAsync(CancellationToken ct)
            => _client.DisconnectAsync(true, ct);

        public void Dispose() => _client.Dispose();
    }
}
