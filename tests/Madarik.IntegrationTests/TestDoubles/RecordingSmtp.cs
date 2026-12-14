using Madarik.Infrastructure.Email;
using MailKit.Security;
using MimeKit;

namespace Madarik.IntegrationTests.TestDoubles;

/// <summary>An SMTP server that never opens a socket: it records every call and every message, or fails a chosen step.</summary>
public sealed class RecordingSmtp : ISmtpTransportFactory
{
    public List<string> Calls { get; } = [];
    public List<MimeMessage> Sent { get; } = [];
    public (string Host, int Port, SecureSocketOptions Options)? Connected { get; private set; }
    public (string User, string Password)? Credentials { get; private set; }
    public int Disposed { get; private set; }

    /// <summary>Set to make that step ("connect", "auth", "send") throw.</summary>
    public Func<string, Exception?> FailAt { get; set; } = _ => null;

    public ISmtpTransport Create() => new Transport(this);

    private sealed class Transport(RecordingSmtp server) : ISmtpTransport
    {
        private Task Step(string name, CancellationToken ct, Action record)
        {
            ct.ThrowIfCancellationRequested();
            server.Calls.Add(name);
            if (server.FailAt(name) is { } error)
                throw error;
            record();
            return Task.CompletedTask;
        }

        public Task ConnectAsync(string host, int port, SecureSocketOptions options, CancellationToken ct)
            => Step("connect", ct, () => server.Connected = (host, port, options));

        public Task AuthenticateAsync(string user, string password, CancellationToken ct)
            => Step("auth", ct, () => server.Credentials = (user, password));

        public Task SendAsync(MimeMessage message, CancellationToken ct)
            => Step("send", ct, () => server.Sent.Add(message));

        public Task DisconnectAsync(CancellationToken ct)
            => Step("disconnect", ct, () => { });

        public void Dispose() => server.Disposed++;
    }
}
